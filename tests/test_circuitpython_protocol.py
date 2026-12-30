"""Host-side smoke test for the CircuitPython serial and HID protocol."""

import runpy
import sys
import types
import unittest
from pathlib import Path


class StopSimulation(Exception):
    pass


class ProtocolTest(unittest.TestCase):
    def test_keyboard_version_and_two_mouse_clicks(self):
        events = []
        responses = []
        incoming = bytearray(b"VERSION\nMOUSE_VERSION\nPULSE f1 100\nCLICK LEFT 1\n")
        clock = [0.0]

        class Port:
            @property
            def in_waiting(self):
                return len(incoming)

            def read(self, count):
                data = bytes(incoming[:count])
                del incoming[:count]
                return data

            def write(self, data):
                responses.append(data)
                if data == b"OK\n" and responses.count(b"OK\n") == 1:
                    incoming.extend(b"CLICK RIGHT 1\n")

        class Keyboard:
            def __init__(self, devices):
                pass

            def press(self, key):
                events.append(("key down", key))

            def release(self, key):
                events.append(("key up", key))

            def release_all(self):
                events.append(("keys released", None))

        class Mouse:
            LEFT_BUTTON = 1
            RIGHT_BUTTON = 2

            def __init__(self, devices):
                pass

            def press(self, button):
                events.append(("mouse down", button))

            def release(self, button):
                events.append(("mouse up", button))

            def release_all(self):
                events.append(("mouse released", None))

        class Keycode:
            def __getattr__(self, name):
                return name

        fake_time = types.ModuleType("time")
        fake_time.monotonic = lambda: clock[0]

        def sleep(seconds):
            clock[0] += seconds
            if clock[0] > 0.15:
                raise StopSimulation()

        fake_time.sleep = sleep
        fake_cdc = types.ModuleType("usb_cdc")
        fake_cdc.data = Port()
        fake_hid = types.ModuleType("usb_hid")
        fake_hid.devices = []
        fake_package = types.ModuleType("adafruit_hid")
        fake_keyboard = types.ModuleType("adafruit_hid.keyboard")
        fake_keyboard.Keyboard = Keyboard
        fake_keycode = types.ModuleType("adafruit_hid.keycode")
        fake_keycode.Keycode = Keycode()
        fake_mouse = types.ModuleType("adafruit_hid.mouse")
        fake_mouse.Mouse = Mouse
        modules = {
            "time": fake_time,
            "usb_cdc": fake_cdc,
            "usb_hid": fake_hid,
            "adafruit_hid": fake_package,
            "adafruit_hid.keyboard": fake_keyboard,
            "adafruit_hid.keycode": fake_keycode,
            "adafruit_hid.mouse": fake_mouse,
        }
        original = {name: sys.modules.get(name) for name in modules}
        try:
            sys.modules.update(modules)
            with self.assertRaises(StopSimulation):
                runpy.run_path(str(Path(__file__).resolve().parents[1] / "circuitpython" / "code.py"))
        finally:
            for name, previous in original.items():
                if previous is None:
                    sys.modules.pop(name, None)
                else:
                    sys.modules[name] = previous

        self.assertIn(b"PICO-MACROS-2\n", responses)
        self.assertIn(b"PICO-MOUSE-1\n", responses)
        self.assertEqual(responses.count(b"OK\n"), 2)
        self.assertIn(("key down", "F1"), events)
        self.assertIn(("key up", "F1"), events)
        self.assertEqual(
            [event for event in events if event[0].startswith("mouse")],
            [("mouse down", 1), ("mouse up", 1), ("mouse down", 2), ("mouse up", 2)],
        )


if __name__ == "__main__":
    unittest.main()
