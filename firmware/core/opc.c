#include "opc.h"

static uint16_t read_u16(const uint8_t *p)
{
    return (uint16_t)(p[0] | ((uint16_t)p[1] << 8));
}

static void write_u16(uint8_t *p, uint16_t value)
{
    p[0] = (uint8_t)value;
    p[1] = (uint8_t)(value >> 8);
}

void opc_pack_pair(uint8_t *dst, uint16_t first, uint16_t second)
{
    dst[0] = (uint8_t)first;
    dst[1] = (uint8_t)((first >> 8) | (second << 4));
    dst[2] = (uint8_t)(second >> 4);
}

static uint16_t pair_first(const uint8_t *pair)
{
    return (uint16_t)(pair[0] | ((uint16_t)(pair[1] & 15) << 8));
}

static uint16_t pair_second(const uint8_t *pair)
{
    return (uint16_t)((pair[1] >> 4) | ((uint16_t)pair[2] << 4));
}

#define LOWER(zone) ((zone)[4])
#define UPPER(zone) ((zone)[5])
#define POINT_Y(zone) ((zone) + 6)
#define INTERNAL_X(zone) ((zone) + 12)

static uint8_t valid_header(const uint8_t *profile, uint8_t version)
{
    return profile[0] == 2 && profile[1] == 'O' && profile[2] == 'P' &&
        profile[3] == 'C' && profile[4] == version && profile[5] == OPC_AXES;
}

static void set_header(uint8_t *profile)
{
    profile[0] = 2;
    profile[1] = 'O';
    profile[2] = 'P';
    profile[3] = 'C';
    profile[4] = OPC_PROFILE_VERSION;
    profile[5] = OPC_AXES;
}

void opc_defaults(uint8_t *profile)
{
    uint8_t i, point;
    uint8_t *axis = profile + OPC_HEADER_SIZE;
    set_header(profile);
    for (i = 0; i < OPC_AXES; ++i, axis += OPC_AXIS_SIZE) {
        axis[0] = OPC_OFF;
        opc_pack_pair(axis + 1, 0, 4092);
        LOWER(axis) = UPPER(axis) = 0;
        for (point = 0; point < OPC_CURVE_POINTS; ++point)
            POINT_Y(axis)[point] = point == 1 ? 100 : 0;
        for (point = 0; point < OPC_CURVE_POINTS - 2; ++point) INTERNAL_X(axis)[point] = OPC_OFF;
    }
}

static uint8_t count_points(const uint8_t *interior)
{
    uint8_t i = 0;
    while (i < OPC_CURVE_POINTS - 2 && interior[i] != OPC_OFF) ++i;
    return i + 2;
}

uint8_t opc_valid(const uint8_t *profile)
{
    uint8_t used = 0, i, point;
    const uint8_t *axis = profile + OPC_HEADER_SIZE;
    if (!valid_header(profile, OPC_PROFILE_VERSION)) return 0;
    for (i = 0; i < OPC_AXES; ++i, axis += OPC_AXIS_SIZE) {
        uint8_t count = count_points(INTERNAL_X(axis)), last = 0;
        if (axis[0] != OPC_OFF) {
            if (axis[0] >= OPC_AXES || (used & (1u << axis[0])) ||
                pair_first(axis + 1) == pair_second(axis + 1))
                return 0;
            used |= (uint8_t)(1u << axis[0]);
        }
        if (LOWER(axis) > 90 || UPPER(axis) > 90 || LOWER(axis) + UPPER(axis) >= 100)
            return 0;
        for (point = 0; point < OPC_CURVE_POINTS - 2; ++point) {
            uint8_t x = INTERNAL_X(axis)[point];
            if (point < count - 2 ? x <= last || x >= 100 : x != OPC_OFF) return 0;
            last = x;
        }
        for (point = 0; point < OPC_CURVE_POINTS; ++point)
            if (POINT_Y(axis)[point] > (point < count ? 100 : 0)) return 0;
    }
    return 1;
}

uint8_t opc_import_v1(const uint8_t *legacy, uint8_t *profile)
{
    uint8_t i, point;
    uint8_t *axis = profile + OPC_HEADER_SIZE;
    if (!valid_header(legacy, 1)) return 0;
    set_header(profile);
    legacy += OPC_HEADER_SIZE;
    for (i = 0; i < OPC_AXES; ++i, axis += OPC_AXIS_SIZE, legacy += 13) {
        uint16_t rest = read_u16(legacy + 1), full = read_u16(legacy + 3);
        if (rest > OPC_MAX || full > OPC_MAX) return 0;
        axis[0] = legacy[0];
        opc_pack_pair(axis + 1, rest, full);
        LOWER(axis) = legacy[5];
        UPPER(axis) = legacy[6];
        for (point = 0; point < OPC_CURVE_POINTS; ++point) POINT_Y(axis)[point] = legacy[7 + point];
        for (point = 0; point < OPC_CURVE_POINTS - 2; ++point) INTERNAL_X(axis)[point] = 20 * (point + 1);
    }
    return opc_valid(profile);
}

#define PERCENT_ONE 256L
#define FRACTION_ONE 4096L

/* Rounded binary fraction avoids overflowing a 32-bit numerator times 4096. */
static uint16_t fraction_q12(uint32_t remainder, uint32_t denominator)
{
    uint8_t bit;
    uint16_t fraction = 0;
    for (bit = 0; bit < 12; ++bit) {
        remainder <<= 1;
        fraction <<= 1;
        if (remainder >= denominator) {
            remainder -= denominator;
            ++fraction;
        }
    }
    return fraction + ((remainder << 1) >= denominator);
}

static int32_t slope_q12(int32_t numerator, uint32_t denominator) OPC_STACK
{
    uint32_t magnitude = numerator < 0 ? (uint32_t)-numerator : (uint32_t)numerator;
    uint32_t whole = magnitude / denominator;
    int32_t slope = (int32_t)(whole * FRACTION_ONE +
        fraction_q12(magnitude - whole * denominator, denominator));
    return numerator < 0 ? -slope : slope;
}

static int32_t endpoint_slope(int16_t edge, int16_t neighbor, uint8_t width, uint8_t next) OPC_STACK
{
    int32_t numerator = (2L * width + next) * edge * next - (int32_t)width * width * neighbor;
    int32_t limit = 3L * edge * next * (width + next);
    if (edge > 0) {
        if (numerator < 0) numerator = 0;
        if (numerator > limit) numerator = limit;
    } else {
        if (numerator > 0) numerator = 0;
        if (numerator < limit) numerator = limit;
    }
    return slope_q12(numerator, (uint32_t)width * next * (width + next));
}

static int32_t interior_slope(int16_t left, int16_t right, uint8_t width, uint8_t next) OPC_STACK
{
    uint16_t a, b;
    int32_t slope;
    if (!left || !right || (left < 0) != (right < 0)) return 0;
    a = left < 0 ? -left : left;
    b = right < 0 ? -right : right;
    slope = slope_q12(3L * (width + next) * a * b,
        (2L * next + width) * width * b + ((int32_t)next + 2 * width) * next * a);
    return left < 0 ? -slope : slope;
}

static uint16_t limit_control(int32_t value, uint16_t start, uint16_t end)
{
    if (start > end) {
        uint16_t swap = start;
        start = end;
        end = swap;
    }
    if (value < start) return start;
    if (value > end) return end;
    return (uint16_t)value;
}

static void segment_controls(uint16_t OPC_XRAM *controls, uint8_t start, uint8_t end, int32_t first, int32_t last) OPC_STACK
{
    uint16_t b, c, center;
    controls[0] = start * PERCENT_ONE;
    controls[6] = end * PERCENT_ONE;
    b = limit_control(controls[0] + first / 48, controls[0], controls[6]);
    c = limit_control(controls[6] - last / 48, controls[0], controls[6]);
    /* Split at the midpoint so each half has ordered controls. */
    controls[1] = (controls[0] + b + 1u) >> 1;
    center = (b + c + 1u) >> 1;
    controls[5] = (c + controls[6] + 1u) >> 1;
    controls[2] = (controls[1] + center + 1u) >> 1;
    controls[4] = (center + controls[5] + 1u) >> 1;
    controls[3] = (controls[2] + controls[4] + 1u) >> 1;
}

void opc_prepare(const uint8_t OPC_XRAM *profile, opc_curve OPC_XRAM *curves) OPC_STACK
{
    uint8_t pedal, i;
    const uint8_t OPC_XRAM *axis = profile + OPC_HEADER_SIZE;
    for (pedal = 0; pedal < OPC_AXES; ++pedal, axis += OPC_AXIS_SIZE) {
        opc_curve OPC_XRAM *curve = &curves[pedal];
        const uint8_t OPC_XRAM *y = POINT_Y(axis);
        uint8_t width[OPC_CURVE_POINTS - 1], last, next;
        int16_t delta[OPC_CURVE_POINTS - 1];
        int32_t first, second;
        curve->count = count_points(INTERNAL_X(axis));
        last = curve->count - 1;
        curve->x[0] = 0;
        curve->x[last] = 100;
        for (i = 1; i < last; ++i) curve->x[i] = INTERNAL_X(axis)[i - 1];
        for (i = 0; i < last; ++i) {
            width[i] = curve->x[i + 1] - curve->x[i];
            delta[i] = (int16_t)y[i + 1] - y[i];
        }
        first = last == 1 ? slope_q12(delta[0], width[0]) : endpoint_slope(delta[0], delta[1], width[0], width[1]);
        for (i = 0; i < last; ++i) {
            next = i + 1;
            if (last == 1) second = first;
            else if (next < last) second = interior_slope(delta[i], delta[next], width[i], width[next]);
            else second = endpoint_slope(delta[i], delta[i - 1], width[i], width[i - 1]);
            segment_controls(curve->controls[i], y[i], y[next], first * width[i], second * width[i]);
            first = second;
        }
    }
}

static uint16_t blend(uint16_t a, uint16_t b, uint16_t fraction)
{
    return (uint16_t)(((uint32_t)a * (FRACTION_ONE - fraction) +
                       (uint32_t)b * fraction + FRACTION_ONE / 2) >> 12);
}

uint16_t opc_filter_step(opc_filter OPC_XRAM *filter, uint16_t raw) OPC_STACK
{
    uint16_t low, high, median;
    int32_t delta;
    if (filter->estimate < 0) {
        filter->estimate = (int32_t)raw * 256;
        filter->older = filter->previous = raw;
    }
    /* A single spike cannot put the filter in the fast path. */
    if (filter->older < filter->previous) {
        low = filter->older;
        high = filter->previous;
    } else {
        low = filter->previous;
        high = filter->older;
    }
    median = raw < low ? low : raw > high ? high : raw;
    filter->older = filter->previous;
    filter->previous = raw;
    /* Small oscillations use a 1/8 EMA. Larger movements converge quickly. */
    delta = (int32_t)median * 256 - filter->estimate;
    if (delta >= 6L * 256 || delta <= -6L * 256) filter->estimate += 3 * delta / 4;
    else filter->estimate += delta / 8;
    return (uint16_t)((filter->estimate + 8) >> 4);
}

static uint16_t apply_axis(const uint8_t OPC_XRAM *axis, const opc_curve OPC_XRAM *curve, uint16_t signal) OPC_STACK
{
    int16_t rest = (int16_t)pair_first(axis + 1);
    int16_t distance = (int16_t)pair_second(axis + 1) - rest;
    int32_t offset = (int32_t)signal - (int32_t)rest * OPC_ADC_UNIT;
    int32_t position, span;
    uint32_t end;
    uint16_t fraction, a, b, c, output;
    uint8_t segment;
    const uint16_t OPC_XRAM *controls;
    if (distance < 0) {
        distance = -distance;
        offset = -offset;
    }
    position = offset * 100 - (int32_t)distance * LOWER(axis) * OPC_ADC_UNIT;
    span = (int32_t)distance * (100 - LOWER(axis) - UPPER(axis)) * OPC_ADC_UNIT;
    if (position <= 0)
        return (uint16_t)(((uint32_t)POINT_Y(axis)[0] * OPC_MAX + 50) / 100);
    if (position >= span)
        return (uint16_t)(((uint32_t)POINT_Y(axis)[curve->count - 1] * OPC_MAX + 50) / 100);

    position *= 100;
    end = (uint32_t)span * curve->x[1];
    for (segment = 0; (uint32_t)position >= end; )
        end = (uint32_t)span * curve->x[++segment + 1];
    fraction = fraction_q12((uint32_t)position - (uint32_t)span * curve->x[segment],
        end - (uint32_t)span * curve->x[segment]);
    controls = curve->controls[segment];
    fraction *= 2;
    if (fraction >= FRACTION_ONE) {
        controls += 3;
        fraction -= FRACTION_ONE;
    }
    a = blend(controls[0], controls[1], fraction);
    b = blend(controls[1], controls[2], fraction);
    c = blend(controls[2], controls[3], fraction);
    output = blend(blend(a, b, fraction), blend(b, c, fraction), fraction);
    return (uint16_t)(((uint32_t)output * OPC_MAX + 50 * PERCENT_ONE) / (100 * PERCENT_ONE));
}

void opc_input(const uint8_t OPC_XRAM *profile, const opc_curve OPC_XRAM *curves, const uint16_t OPC_XRAM *raw,
               const uint16_t OPC_XRAM *signal, uint8_t OPC_XRAM *report)
{
    uint8_t i;
    const uint8_t OPC_XRAM *axis = profile + OPC_HEADER_SIZE;
    report[0] = 1;
    for (i = 0; i < OPC_AXES; ++i, axis += OPC_AXIS_SIZE) {
        uint16_t cooked = axis[0] == OPC_OFF ? 0 : apply_axis(axis, &curves[i], signal[axis[0]]);
        write_u16(report + 1 + 2 * i, cooked);
        write_u16(report + 7 + 2 * i, raw[i]);
    }
}

void opc_usb_serial(const uint8_t *uuid, uint8_t *descriptor)
{
    static const char alphabet[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    uint16_t accumulator = 0;
    uint8_t bits = 0, position = 2, i;

    descriptor[0] = OPC_USB_SERIAL_DESCRIPTOR_BYTES;
    descriptor[1] = 3;  // USB STRING descriptor, UTF-16LE.
    for (i = 0; i < OPC_CHIP_UUID_BYTES; ++i) {
        accumulator = (uint16_t)((accumulator << 8) | uuid[i]);
        bits += 8;
        while (bits >= 5) {
            bits -= 5;
            descriptor[position++] = alphabet[(accumulator >> bits) & 31];
            descriptor[position++] = 0;
        }
    }
    descriptor[position++] = alphabet[(accumulator << (5 - bits)) & 31];
    descriptor[position] = 0;
}
