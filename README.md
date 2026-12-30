# Windows Macro Manager

The application icon uses the Lineage II Wings of Destiny Circlet (Hero Tiara) item icon, sourced from [ElmoreLab's icon archive](https://resources.elmorelab.com/images/accessory_hero_cap_i00.jpg). Credits are available from **About** in the window or tray menu.

Small Windows Forms utility for two mouse button macros. Requires Windows 10/11 x64 to run. No PowerShell, Logitech G HUB, or AutoHotkey runtime is used.

## Use

1. Run `WindowsMacroManager.exe`.
2. Assign `None`, `Move + Click + Restore`, `Alt + AutoClick`, or `Right AutoRepeat (CIRCUITPY)` independently to Windows `XBUTTON1` and `XBUTTON2`. The window labels these Mouse 4 and Mouse 5, but mouse software may name the physical buttons in the opposite order. Press a side button and check **Last side button** to see which Windows event it sends.
3. For the move macro, enter desktop pixel coordinates or click **Capture position**, move the pointer, and press **F8**. Press **Esc** in the window or click Cancel to abandon capture.
4. Select the CircuitPython **data COM port** (not the REPL console port), set click delays, and click **Save / Apply**. Press **Refresh** if the board was just connected. The initial delay is 1 ms; USB serial traffic and CircuitPython scheduling do not guarantee exact 1 ms intervals.
5. **Panic Disable** or global **Ctrl+Shift+F12** stops the active macro and disables the app. Use the tray menu to enable/disable, open, or exit. Closing the window hides it in the tray.

Configuration is stored in `%LOCALAPPDATA%\WindowsMacroManager\settings.json`. Missing or invalid JSON loads defaults with a warning. The default bindings are XBUTTON2 for move/click/restore, matching `legacy/mouse-position.ps1`, and XBUTTON1 for Alt auto click. In an existing installation, click **Use PowerShell setup** to restore those bindings, the original target, and enable the app. The default target is `(37364, 48092)` in Logitech's 0–65535 coordinates, converted to pixels across the Windows virtual desktop. You can capture a new target in physical desktop pixels.

## Behavior

- Move macro: on press, save pointer position, move to target, click once; on release, restore the saved position even if the pointer moved manually while held.
- Auto click: while the side button is held, repeat the recorded G HUB sequence: Left Alt down, 1 ms delay, 17 left down/up pairs separated by 1 ms delays, Left Alt up. On release, stop and release synthetic inputs. If Left Alt was already down, the macro does not synthesize or release it. The click count and delays are configurable.
- Right AutoRepeat: while the assigned side button is held, send repeated right clicks through CircuitPython. The interval is configurable in the window and defaults to 1 ms.
- All application-generated mouse clicks now pass through the selected CircuitPython COM port. Cursor movement and synthetic Left Alt remain on the Windows side. If the board or port is unavailable, the macro reports an error; it does not fall back to a Windows-injected click.
- One macro activation runs at a time. If another assigned button is pressed while one is active, that press is ignored until the active macro finishes cleanup; it does not start later automatically. Either macro may be assigned to both buttons.
- Native Mouse 4/5 events pass through by default. The optional suppression setting blocks assigned button events from reaching other applications.
- The app listens for side buttons with both a low-level mouse hook and Raw Input. The **Last side button** line shows the detected Windows button and source. Raw Input can see some buttons consumed by mouse software; it cannot override a device configuration that sends no Windows side-button event.
- A focus change stops auto click before the next click. The move macro checks focus before its click, and restores the original pointer location on release. Input already sent before a focus change cannot be recalled.
- Save/Apply, disable, and exit cancel the active action. Synthetic held inputs are released in cleanup.

## CircuitPython board setup

The supplied [code.py](circuitpython/code.py) is based on the user's existing keyboard macro firmware. It preserves `VERSION`, `PULSE`, `SEARCH`, `HOLD`, and `IDLE` and adds mouse commands. Back up the current `CIRCUITPY/code.py`, then copy the supplied file to the board. The board needs the `adafruit_hid` library and both USB HID keyboard and mouse enabled.

Tagged GitHub releases include `WindowsMacroManager.exe`, `code.py`, and `boot.py` as separate downloads.

The app uses CircuitPython's separate `usb_cdc.data` serial device. If the board does not already expose a second COM port, merge the supplied [boot.py](circuitpython/boot.py) line into the board's existing `boot.py` and restart the board. Select the **data** COM port in the app. The app sends `MOUSE_VERSION` and requires `PICO-MOUSE-1` before any click; older board code is rejected with a visible error. The existing keyboard `VERSION` response remains `PICO-MACROS-2`.

Mouse protocol: `CLICK LEFT <hold-ms>` or `CLICK RIGHT <hold-ms>` followed by a newline. The board replies `OK` after releasing the button. On cancellation the app sends `RELEASE`, and the board replies `RELEASED`. Acknowledgements keep clicks in order and avoid a large serial backlog during repeat macros. The board may take longer than the configured millisecond delay to process a click.

The COM port is opened exclusively. Close any other controller using the same data port before starting this app. The Windows side checks foreground focus while waiting for a click acknowledgement and sends `RELEASE` if focus changes.

## Build and publish

GitHub Actions builds the Windows x64 executable on every push and pull request, and can also be started from the **Actions** tab with **Run workflow**. Tagged versions (`v*`) also publish `WindowsMacroManager.exe` to GitHub Releases for direct download. The repository must be pushed to GitHub for this workflow to run.

Install the .NET 8 SDK (or newer) on Windows. From this directory in PowerShell:

```powershell
dotnet restore .\WindowsMacroManager.csproj
dotnet build .\WindowsMacroManager.csproj -c Release
dotnet publish .\WindowsMacroManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\publish
```

Run `publish\WindowsMacroManager.exe`. No .NET runtime installation is needed on the target Windows x64 machine.

## Limitations

`SendInput` may be ignored by some games or anti-cheat systems. A normal process cannot reliably inject input into elevated windows; launch at the appropriate integrity level if needed. Windows and applications may process injected input with different timing. The panic shortcut requires global hotkey registration; the window reports if it is unavailable. A process killed abruptly by the OS cannot run cleanup, although Windows releases its hook. Real mouse and game compatibility require testing on the target machine.
