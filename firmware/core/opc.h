#ifndef OPC_H
#define OPC_H

#include <stdint.h>

enum { OPC_CHIP_UUID_BYTES = 16, OPC_USB_SERIAL_DESCRIPTOR_BYTES = 54 };

void opc_usb_serial(const uint8_t *uuid, uint8_t *descriptor);
/* Use the EFM8's external RAM directly for hot buffers. Put the largest
 * scratch frames on the stack to fit the internal direct-addressed RAM. */
#ifdef __SDCC_mcs51
#define OPC_XRAM __xdata
#define OPC_STACK __reentrant
#else
#define OPC_XRAM
#define OPC_STACK
#endif

#define OPC_AXES 3
#define OPC_PROFILE_VERSION 2
#define OPC_LEGACY_PROFILE_SIZE 45
#define OPC_PROFILE_SIZE 54
#define OPC_FEATURE_PAYLOAD_SIZE 62
#define OPC_INPUT_SIZE 13
#define OPC_AXIS_SIZE 16
#define OPC_HEADER_SIZE 6
#define OPC_OFF 255
#define OPC_MAX 4095
#define OPC_CURVE_POINTS 6
#define OPC_ADC_UNIT 16L

typedef struct {
    uint8_t x[OPC_CURVE_POINTS], count;
    /* Two cubic Bezier halves share the midpoint of each segment. */
    uint16_t controls[OPC_CURVE_POINTS - 1][7];
} opc_curve;
typedef opc_curve opc_curves[OPC_AXES];

typedef struct {
    int32_t estimate;
    uint16_t previous, older;
} opc_filter;

/* Profiles are serialized bytes, independent of compiler padding and byte order. */
void opc_defaults(uint8_t *profile);
uint8_t opc_valid(const uint8_t *profile);
uint8_t opc_import_v1(const uint8_t *legacy, uint8_t *profile);
/* Two little-endian 12-bit values in three bytes. */
void opc_pack_pair(uint8_t *dst, uint16_t first, uint16_t second);
/* Prepare curve controls after loading or changing a valid profile. */
void opc_prepare(const uint8_t OPC_XRAM *profile, opc_curve OPC_XRAM *curves) OPC_STACK;
/* Set filter.estimate to -1 before the first sample, then update once per 4 ms. */
uint16_t opc_filter_step(opc_filter OPC_XRAM *filter, uint16_t raw) OPC_STACK;
/* raw is the diagnostic ADC value. signal is the filtered value in sixteenths of an ADC count. */
void opc_input(const uint8_t OPC_XRAM *profile, const opc_curve OPC_XRAM *curves, const uint16_t OPC_XRAM *raw,
               const uint16_t OPC_XRAM *signal, uint8_t OPC_XRAM *report);

#endif
