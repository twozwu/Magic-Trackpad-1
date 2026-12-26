// Pads the trackpad's variable-length touch reports to the fixed length declared by
// DescriptorPatch (11 fingers). No Windows dependency, so PadTests.c can run it in user mode.
#pragma once

#define PAD_HIDP_INPUT     0xA1  // HIDP header: DATA, input report
#define PAD_TOUCH_ID       0x28
#define PAD_DOUBLE_ID      0xF7
#define PAD_TOUCH_PACKET   104   // HIDP header + id + 102
#define PAD_DOUBLE_PACKET  209   // HIDP header + id + 207

typedef enum _PAD_RESULT {
    PadNotTouch,   // another report: leave it alone
    PadDone,       // buffer now holds a full-length report
    PadNoRoom      // the caller's buffer is too small: nothing was changed
} PAD_RESULT;

// packet holds *length valid bytes and has room for capacity bytes.
static __inline PAD_RESULT PadPacket(unsigned char* packet, unsigned long* length, unsigned long capacity)
{
    unsigned long target, i;

    if (*length < 2 || *length > capacity || packet[0] != PAD_HIDP_INPUT) return PadNotTouch;
    if (packet[1] == PAD_TOUCH_ID) target = PAD_TOUCH_PACKET;
    else if (packet[1] == PAD_DOUBLE_ID) target = PAD_DOUBLE_PACKET;
    else return PadNotTouch;

    if (*length < target) {
        if (capacity < target) return PadNoRoom;
        for (i = *length; i < target; i++) packet[i] = 0;
    }
    // A longer packet (more than 11 fingers) is cut, or Windows would read the rest as another report.
    *length = target;
    return PadDone;
}
