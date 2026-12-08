"""Checks whether a controller's left stick returns to centre, straight from Windows (XInput),
without the game. Run it, tap the left stick once and let go, and wait.

Usage: py -3.12 tools\\stickcheck.py [seconds]

It prints every change of the left stick and, after each push, how long the stick took to come
back to rest. A healthy stick is back within a fraction of a second.
"""
import ctypes
import sys
import time


class XINPUT_GAMEPAD(ctypes.Structure):
    _fields_ = [("wButtons", ctypes.c_ushort), ("bLeftTrigger", ctypes.c_ubyte),
                ("bRightTrigger", ctypes.c_ubyte), ("sThumbLX", ctypes.c_short),
                ("sThumbLY", ctypes.c_short), ("sThumbRX", ctypes.c_short), ("sThumbRY", ctypes.c_short)]


class XINPUT_STATE(ctypes.Structure):
    _fields_ = [("dwPacketNumber", ctypes.c_uint), ("Gamepad", XINPUT_GAMEPAD)]


def main():
    seconds = float(sys.argv[1]) if len(sys.argv) > 1 else 20.0
    xinput = ctypes.windll.xinput1_4
    pads = []
    for i in range(4):
        st = XINPUT_STATE()
        if xinput.XInputGetState(i, ctypes.byref(st)) == 0:
            pads.append(i)
    if not pads:
        print("No controller found.")
        return
    print("Controllers on slots: %s. Tap the left stick once and let go. Watching for %d seconds." % (pads, seconds))
    rest = 0.12  # below this the stick counts as at rest (the game's dead zone is larger)
    last = {}
    pushed_at = {}
    start = time.time()
    while time.time() - start < seconds:
        for i in pads:
            st = XINPUT_STATE()
            if xinput.XInputGetState(i, ctypes.byref(st)) != 0:
                continue
            x = st.Gamepad.sThumbLX / 32767.0
            y = st.Gamepad.sThumbLY / 32767.0
            v = (round(x, 3), round(y, 3))
            t = time.time() - start
            if last.get(i) != v:
                print("%6.2fs  slot %d  x %+.3f  y %+.3f" % (t, i, x, y))
                last[i] = v
            moved = abs(x) > rest or abs(y) > rest
            if moved and i not in pushed_at:
                pushed_at[i] = t
            elif not moved and i in pushed_at:
                print("        slot %d back at rest %.2f seconds after it was pushed" % (i, t - pushed_at.pop(i)))
        time.sleep(0.01)
    for i, t in pushed_at.items():
        print("Slot %d was still off centre when the check ended (pushed at %.2fs)." % (i, t))


if __name__ == "__main__":
    main()
