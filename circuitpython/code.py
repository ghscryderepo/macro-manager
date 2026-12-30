"""Existing keyboard macros plus serial-controlled USB HID mouse clicks.

Host protocol:
  VERSION           -> PICO-MACROS-2 (unchanged keyboard protocol)
  MOUSE_VERSION     -> PICO-MOUSE-1
  CLICK LEFT 1      -> OK after release
  CLICK RIGHT 1     -> OK after release
  RELEASE           -> RELEASED
"""
import time
import usb_cdc
import usb_hid
from adafruit_hid.keyboard import Keyboard
from adafruit_hid.keycode import Keycode
from adafruit_hid.mouse import Mouse

keyboard = Keyboard(usb_hid.devices)
mouse = Mouse(usb_hid.devices)
port = usb_cdc.data
KEYS = {chr(c).lower(): getattr(Keycode, chr(c)) for c in range(65, 91)}
KEYS.update({str(i): getattr(Keycode, "ZERO" if i == 0 else "ONE TWO THREE FOUR FIVE SIX SEVEN EIGHT NINE".split()[i - 1]) for i in range(10)})
KEYS.update({"tab": Keycode.TAB, "space": Keycode.SPACE, "enter": Keycode.ENTER,
             "insert": Keycode.INSERT, "delete": Keycode.DELETE,
             "home": Keycode.HOME, "end": Keycode.END,
             "pageup": Keycode.PAGE_UP, "pagedown": Keycode.PAGE_DOWN,
             "`": Keycode.GRAVE_ACCENT})
KEYS.update({"f" + str(i): getattr(Keycode, "F" + str(i)) for i in range(1, 13)})

mode = "IDLE"
key = None
interval = 0.12
last_command = time.monotonic()
next_press = 0
buffer = b""
mouse_button = None
mouse_release_at = 0

while True:
    now = time.monotonic()
    if port and port.in_waiting:
        chunk = port.read(port.in_waiting)
        buffer += chunk
        if len(buffer) > 128:
            buffer = b""
        while b"\n" in buffer:
            line, buffer = buffer.split(b"\n", 1)
            command = ""
            try:
                command = line.decode("ascii").strip()
                if command == "VERSION":
                    port.write(b"PICO-MACROS-2\n")
                    last_command = now
                    continue
                if command == "MOUSE_VERSION":
                    port.write(b"PICO-MOUSE-1\n")
                    last_command = now
                    continue
                if command == "RELEASE":
                    mouse.release_all()
                    mouse_button = None
                    port.write(b"RELEASED\n")
                    last_command = now
                    continue
                if command.startswith("CLICK "):
                    _, side, milliseconds = command.split()
                    button = {"LEFT": Mouse.LEFT_BUTTON, "RIGHT": Mouse.RIGHT_BUTTON}[side]
                    duration = int(milliseconds)
                    if duration < 1 or duration > 10000:
                        raise ValueError("click duration out of range")
                    if mouse_button is not None:
                        mouse.release_all()
                    mouse.press(button)
                    mouse_button = button
                    mouse_release_at = time.monotonic() + duration / 1000
                    last_command = now
                    continue
                requested, name, milliseconds = command.split()
                requested = requested.upper()
                new_key = KEYS[name.lower()]
                new_interval = max(0.04, int(milliseconds) / 1000)
                if requested == "PULSE":
                    keyboard.release_all()
                    mode = "IDLE"
                    keyboard.press(new_key)
                    time.sleep(0.025)
                    keyboard.release(new_key)
                    last_command = now
                elif requested in ("SEARCH", "HOLD", "IDLE"):
                    if requested != mode or new_key != key:
                        keyboard.release_all()
                        next_press = 0
                    mode, key, interval = requested, new_key, new_interval
                    last_command = now
            except (ValueError, KeyError, UnicodeError):
                if command.startswith("CLICK "):
                    port.write(b"ERR\n")

    now = time.monotonic()
    if mouse_button is not None and now >= mouse_release_at:
        mouse.release(mouse_button)
        mouse_button = None
        port.write(b"OK\n")

    if now - last_command > 5:
        if mode != "IDLE":
            keyboard.release_all()
            mode = "IDLE"
    elif mode == "HOLD" and key is not None:
        keyboard.press(key)
    elif mode == "SEARCH" and key is not None and now >= next_press:
        keyboard.press(key)
        time.sleep(0.025)
        keyboard.release(key)
        next_press = time.monotonic() + interval
    time.sleep(0.001 if mouse_button is not None else 0.01)
