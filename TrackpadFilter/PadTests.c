// User-mode tests for Pad.h. Build with any C compiler: cl PadTests.c
#include <stdio.h>
#include <string.h>
#include "Pad.h"

static int failed;
static void Check(const char* name, int ok) { printf("%s %s\n", ok ? "PASS" : "FAIL", name); if (!ok) failed++; }

int main(void)
{
    unsigned char b[300];
    unsigned long n, length, i;
    int ok = 1, room = 1, guard = 1;

    // Every finger count: data kept, tail zeroed, nothing written past the target.
    for (n = 0; n <= 11; n++) {
        memset(b, 0xCC, sizeof b); b[0] = 0xA1; b[1] = 0x28; length = 5 + 9 * n;
        ok &= PadPacket(b, &length, 209) == PadDone && length == 104 && b[0] == 0xA1 && b[1] == 0x28;
        for (i = 2; i < 5 + 9 * n; i++) ok &= b[i] == 0xCC;
        for (i = 5 + 9 * n; i < 104; i++) ok &= b[i] == 0;
        for (i = 104; i < sizeof b; i++) guard &= b[i] == 0xCC;
    }
    Check("touch report, 0 to 11 fingers", ok);
    Check("nothing written past the report", guard);

    memset(b, 0xCC, sizeof b); b[0] = 0xA1; b[1] = 0xF7; length = 38;
    ok = PadPacket(b, &length, 209) == PadDone && length == 209 && b[37] == 0xCC && b[209] == 0xCC;
    for (i = 38; i < 209; i++) ok &= b[i] == 0;
    Check("double report", ok);

    // Every buffer that is too small is refused untouched.
    for (n = 14; n < 104; n++) {
        memset(b, 0xCC, sizeof b); b[0] = 0xA1; b[1] = 0x28; length = 14;
        room &= PadPacket(b, &length, n) == PadNoRoom && length == 14;
        for (i = 2; i < sizeof b; i++) room &= b[i] == 0xCC;
    }
    Check("small buffer is left alone", room);
    b[0] = 0xA1; b[1] = 0x28; length = 14;
    Check("exact capacity is enough", PadPacket(b, &length, 104) == PadDone && length == 104);
    b[1] = 0x28; length = 113;
    Check("twelve fingers are cut to eleven", PadPacket(b, &length, 209) == PadDone && length == 104);

    memset(b, 0xCC, sizeof b); b[0] = 0xA1; b[1] = 0x02; length = 5;
    Check("mouse report is left alone", PadPacket(b, &length, 209) == PadNotTouch && length == 5 && b[5] == 0xCC);
    b[0] = 0xA3; b[1] = 0x28; length = 14;
    Check("feature reply is left alone", PadPacket(b, &length, 209) == PadNotTouch && length == 14);
    b[0] = 0xA1; ok = 1;
    for (n = 0; n < 2; n++) { length = n; ok &= PadPacket(b, &length, 209) == PadNotTouch && length == n; }
    Check("empty and one-byte packets", ok);
    length = 210;
    Check("length beyond the buffer is refused", PadPacket(b, &length, 209) == PadNotTouch);

    printf(failed ? "%d failed.\n" : "All passed.\n", failed);
    return failed;
}
