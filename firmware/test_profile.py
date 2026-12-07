"""Run the production curve code on the host using Python 3 and Clang or GCC."""

import base64
import ctypes
import math
import os
from pathlib import Path
import random
import shlex
import subprocess
import sys
import tempfile
import unittest


Byte = ctypes.c_uint8
Sensor = ctypes.c_uint16
Profile = Byte * 54
LegacyProfile = Byte * 45
Report = Byte * 13


class AxisCurve(ctypes.Structure):
    _fields_ = [("x", Byte * 6), ("count", Byte), ("controls", (ctypes.c_uint16 * 7) * 5)]


Curves = AxisCurve * 3
EVEN_SPACING = (0, 20, 40, 60, 80, 100)


class SensorFilter(ctypes.Structure):
    _fields_ = [("estimate", ctypes.c_int32), ("previous", Sensor), ("older", Sensor)]


def reference_curve(positions, points, x):
    """Floating-point PCHIP used by the editor, in output-percent units."""
    def between(value, a, b):
        return min(max(a, b), max(min(a, b), value))

    widths = [right - left for left, right in zip(positions, positions[1:])]
    secants = [(right - left) / width for left, right, width in zip(points, points[1:], widths)]

    def endpoint(edge, neighbor):
        width, next_width = widths[edge], widths[neighbor]
        slope = ((2 * width + next_width) * secants[edge] - width * secants[neighbor]) / (width + next_width)
        return between(slope, 0, 3 * secants[edge])

    slopes = [secants[0], secants[0]]
    if len(points) > 2:
        slopes = [endpoint(0, 1)]
        for width, next_width, left, right in zip(widths, widths[1:], secants, secants[1:]):
            left_weight, right_weight = 2 * next_width + width, next_width + 2 * width
            slopes.append((left_weight + right_weight) / (left_weight / left + right_weight / right)
                          if left * right > 0 else 0)
        slopes.append(endpoint(-1, -2))

    segment = next(i for i, end in enumerate(positions[1:]) if x <= end)
    width = widths[segment]
    t = (x - positions[segment]) / width
    u = 1 - t
    left, right = points[segment:segment + 2]
    y = (u**3 * left + 3 * u**2 * t * (left + slopes[segment] * width / 3) +
         3 * u * t**2 * (right - slopes[segment + 1] * width / 3) + t**3 * right)
    return between(y, left, right)


class ProfileTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temporary = tempfile.TemporaryDirectory(prefix="pedalshaper-core-")
        cls.addClassCleanup(temporary.cleanup)
        linker = "-dynamiclib" if sys.platform == "darwin" else "-shared"
        library = Path(temporary.name) / ("curve.dll" if os.name == "nt" else "curve.so")
        subprocess.run([
            *shlex.split(os.environ.get("CC", "cc")), linker, "-std=c99", "-Wall", "-Wextra", "-Werror",
            str(Path(__file__).with_name("core") / "opc.c"), "-o", str(library),
        ], check=True)
        cls.fw = ctypes.CDLL(str(library))
        cls.fw.opc_usb_serial.argtypes = [ctypes.POINTER(Byte), ctypes.POINTER(Byte)]
        cls.fw.opc_usb_serial.restype = None
        cls.fw.opc_defaults.argtypes = [ctypes.POINTER(Byte)]
        cls.fw.opc_defaults.restype = None
        cls.fw.opc_valid.argtypes = [ctypes.POINTER(Byte)]
        cls.fw.opc_valid.restype = Byte
        cls.fw.opc_import_v1.argtypes = [ctypes.POINTER(Byte), ctypes.POINTER(Byte)]
        cls.fw.opc_import_v1.restype = Byte
        cls.fw.opc_prepare.argtypes = [ctypes.POINTER(Byte), ctypes.POINTER(AxisCurve)]
        cls.fw.opc_prepare.restype = None
        cls.fw.opc_filter_step.argtypes = [ctypes.POINTER(SensorFilter), Sensor]
        cls.fw.opc_filter_step.restype = Sensor
        cls.fw.opc_input.argtypes = [ctypes.POINTER(Byte), ctypes.POINTER(AxisCurve),
                                     ctypes.POINTER(Sensor), ctypes.POINTER(Sensor), ctypes.POINTER(Byte)]
        cls.fw.opc_input.restype = None

    def setUp(self):
        self.profile = Profile()
        self.fw.opc_defaults(self.profile)
        self.curves = Curves()
        self.fw.opc_prepare(self.profile, self.curves)

    def test_usb_serial_preserves_the_complete_chip_uuid(self):
        cases = [bytes(16), bytes([255] * 16), bytes(range(16))]
        cases += [(1 << bit).to_bytes(16, "big") for bit in range(128)]
        serials = set()
        for uuid in cases:
            descriptor = (Byte * 54)()
            self.fw.opc_usb_serial((Byte * 16).from_buffer_copy(uuid), descriptor)
            self.assertEqual(bytes(descriptor[:2]), b"\x36\x03")
            serial = bytes(descriptor[2:]).decode("utf-16le")
            self.assertEqual(serial, base64.b32encode(uuid).decode("ascii").rstrip("="))
            serials.add(serial)
        self.assertEqual(len(serials), len(cases))

    def assign(self, pedal, sensor, rest, full):
        offset = 6 + 16 * pedal
        self.profile[offset:offset + 16] = (
            bytes([sensor]) + (rest | (full << 12)).to_bytes(3, "little")
            + bytes([5, 10, 0, 6, 23, 50, 76, 89, *EVEN_SPACING[1:-1]])
        )
        self.fw.opc_prepare(self.profile, self.curves)

    def set_curve(self, positions, points):
        self.profile[10:12] = (0, 0)
        self.profile[12:18] = (*points, *((0,) * (6 - len(points))))
        self.profile[18:22] = (*positions[1:-1], *((255,) * (6 - len(points))))
        self.assertTrue(self.fw.opc_valid(self.profile))
        self.fw.opc_prepare(self.profile, self.curves)

    def read(self, sensors, signal=None):
        report = Report()
        filtered = [raw * 16 for raw in sensors] if signal is None else signal
        self.fw.opc_input(self.profile, self.curves, (Sensor * 3)(*sensors), (Sensor * 3)(*filtered), report)
        return tuple(int.from_bytes(report[i:i + 2], "little") for i in range(1, 13, 2))

    def test_unsaved_profile_keeps_all_axes_at_zero(self):
        self.assertTrue(self.fw.opc_valid(self.profile))
        self.assertEqual(self.read([4092, 1000, 620]), (0, 0, 0, 4092, 1000, 620))

    def test_single_pedal_works_for_each_socket_in_both_directions(self):
        for pedal in range(3):
            for sensor in range(3):
                for rest, full in [(100, 3500), (3500, 100)]:
                    with self.subTest(pedal=pedal, sensor=sensor, rest=rest):
                        self.fw.opc_defaults(self.profile)
                        self.assign(pedal, sensor, rest, full)
                        self.assertTrue(self.fw.opc_valid(self.profile))
                        reports = []
                        for value in range(rest, full + (1 if full > rest else -1), 1 if full > rest else -1):
                            raw = [2700, 3300, 4092]
                            raw[sensor] = value
                            output = self.read(raw)
                            self.assertEqual(output[3:], tuple(raw))
                            self.assertTrue(all(output[i] == 0 for i in range(3) if i != pedal))
                            reports.append(output[pedal])
                        self.assertEqual(reports[0], 0)
                        self.assertEqual(reports[-1], 3645)  # 89% output ceiling.
                        self.assertEqual(reports, sorted(reports))
                        self.assertEqual(reports[170], 0)  # 5% lower deadzone.
                        self.assertEqual(reports[3060], reports[-1])  # 10% upper deadzone.

    def test_profiles_reject_duplicate_sensors_and_invalid_calibration(self):
        self.assign(0, 1, 100, 3500)
        self.assign(2, 1, 3500, 100)
        self.assertFalse(self.fw.opc_valid(self.profile))
        self.assign(2, 2, 100, 100)
        self.assertFalse(self.fw.opc_valid(self.profile))
        self.assign(2, 2, 3500, 100)
        self.assertTrue(self.fw.opc_valid(self.profile))

    def test_smooth_curves_match_editor_across_the_adc_range(self):
        original_curves = [
            (0, 20, 40, 60, 80, 100), (0, 8, 24, 46, 72, 100), (0, 36, 60, 77, 90, 100),
            (0, 35, 40, 41, 80, 100), (0, 0, 0, 100, 100, 100), (30, 5, 48, 19, 19, 5),
            (100, 100, 91, 89, 0, 0), (39, 39, 39, 39, 39, 39),
        ]
        profiles = [(EVEN_SPACING, points) for points in original_curves] + [
            ((0, 100), (0, 92)), ((0, 37, 100), (25, 75, 93)), ((0, 1, 2, 99, 100), (0, 84, 88, 89, 100)),
            ((0, 1, 50, 51, 95, 100), (100, 0, 100, 0, 100, 0)),
        ]
        rng = random.Random(510)
        for count in range(2, 7):
            for _ in range(5):
                profiles.append(((0, *sorted(rng.sample(range(1, 100), count - 2)), 100),
                                 tuple(rng.randint(0, 100) for _ in range(count))))
        for positions, points in profiles:
            with self.subTest(positions=positions, points=points):
                self.assign(0, 0, 0, 4095)
                self.set_curve(positions, points)
                actual = [self.read([adc, 0, 0])[0] for adc in range(4096)]
                reference = [math.floor(reference_curve(positions, points, 100 * adc / 4095) * 4095 / 100 + 0.5)
                             for adc in range(4096)]
                self.assertLessEqual(max(abs(a - b) for a, b in zip(actual, reference)), 2)
                if list(points) == sorted(points):
                    self.assertEqual(actual, sorted(actual))
                if list(points) == sorted(points, reverse=True):
                    self.assertEqual(actual, sorted(actual, reverse=True))
                if positions == EVEN_SPACING:
                    for index, point in enumerate(points):
                        self.assertEqual(actual[819 * index], math.floor(point * 4095 / 100 + .5))
                if points == original_curves[3]:
                    middle = round(4095 * .10)
                    linear = 4095 * points[1] / 100 * (middle / 819)
                    self.assertGreater(actual[middle] - linear, 100)

    def test_legacy_profile_retains_calibration_and_every_control_point(self):
        axes = [bytes([2]) + (3968).to_bytes(2, "little") + (3592).to_bytes(2, "little") +
                bytes([3, 7, 0, 11, 22, 64, 73, 98]),
                bytes([255, 0, 0, 252, 15, 0, 0, *EVEN_SPACING])]
        legacy = LegacyProfile.from_buffer_copy(b"\x02OPC\x01\x03" + axes[0] + axes[1] * 2)
        self.assertTrue(self.fw.opc_import_v1(legacy, self.profile))
        encoded = bytes([2]) + (3968 | (3592 << 12)).to_bytes(3, "little") + bytes([
            *axes[0][5:], *EVEN_SPACING[1:-1]])
        self.assertEqual(bytes(self.profile[6:22]), encoded)
        self.fw.opc_prepare(self.profile, self.curves)
        self.assertEqual(self.read([0, 0, 3968])[0], 0)
        self.assertEqual(self.read([0, 0, 3592])[0], 4013)

    def test_variable_profile_rejects_invalid_positions_and_padding(self):
        for positions in ((20, 20, 255, 255), (0, 42, 255, 255), (20, 255, 61, 255), (20, 100, 255, 255)):
            self.profile[18:22] = positions
            self.assertFalse(self.fw.opc_valid(self.profile))
        self.set_curve((0, 20, 100), (0, 63, 100))
        self.profile[15] = 1
        self.assertFalse(self.fw.opc_valid(self.profile))

    def test_filter_attenuates_hold_noise_and_tracks_a_fast_release(self):
        state = SensorFilter(-1)

        def step(raw):
            return self.fw.opc_filter_step(ctypes.byref(state), raw) / 16

        self.assertEqual(step(3722), 3722)
        hold = [3720, 3722, 3721, 3724, 3722, 3725, 3719, 3723] * 20
        filtered = [step(raw) for raw in hold][40:]
        self.assertLess(max(filtered) - min(filtered), 1.5)
        before = step(3968)  # A single sample is held pending the median window.
        self.assertLess(abs(before - filtered[-1]), 1)
        first = step(3968)
        third = [step(3968) for _ in range(2)][-1]
        self.assertGreater((first - before) / (3968 - before), .74)
        self.assertGreater((third - before) / (3968 - before), .98)

    def test_filter_rejects_one_sample_spike(self):
        state = SensorFilter(-1)
        samples = [3968] * 4 + [3900] + [3968] * 4
        outputs = [self.fw.opc_filter_step(ctypes.byref(state), value) for value in samples]
        self.assertEqual(outputs, [3968 * 16] * len(samples))

    def test_raw_diagnostics_and_filtered_game_output_are_independent(self):
        self.assign(0, 0, 3967, 3568)
        self.set_curve((0, 100), (0, 100))
        report = self.read([3720, 4092, 4092], [3723 * 16 + 8, 4092 * 16, 4092 * 16])
        self.assertEqual(report[1:], (0, 0, 3720, 4092, 4092))
        self.assertAlmostEqual(report[0], (3967 - 3723.5) / 399 * 4095, delta=1)


if __name__ == "__main__":
    unittest.main()
