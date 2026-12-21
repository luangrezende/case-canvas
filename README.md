# case-canvas

Custom live dashboards, effects and your own GIFs on two PC case screens: the LCD of the ASUS ROG Ryujin III 360
liquid cooler and the 3.5" Turing Smart Screen. One small Windows app (.NET 11, WinForms) replaces Armoury Crate's
stock images and the Turing's vendor software. The UI is in Brazilian Portuguese.

![The app window: Water cooler tab, Effects section, with the Matrix effect playing in the live preview](docs/images/window.png)

![The Matrix effect as it plays on the cooler's 320×240 LCD](docs/images/cooler-matrix.gif)

## What it does
- **Ryujin III LCD (320×240):** 6 live dashboards (coolant, pump, CPU and GPU load, GPU temperature) and 6 animated
  effects. Each dashboard's background is uploaded once; the numbers are drawn by the cooler itself, so the cooler keeps
  them updated with no video stream.
- **Turing Smart Screen 3.5" (320×480):** 15 interfaces, 10 of them animated (per-core CPU equalizer, radar, Matrix
  rain, fireworks, gauges), rotatable 0/90/180/270.
- **Three sections per screen:** Status (live numbers), GIF (your own files) and Effects (built-in animations).
- **Your GIFs:** "Adicionar GIF…" imports any GIF. On the cooler it is cropped to 320×240, re-encoded and uploaded to
  the cooler's storage, where it plays on its own. On the Turing it plays at up to 8 fps, as fast as the serial cable
  allows.
- Brightness, on/off per screen, tray icon, start with Windows, and "Devolver ao Armoury Crate" to put the original
  screen back.

![Six cooler interfaces: Foco, Pista, Neon, Fogo, Synthwave and Vórtice](docs/images/cooler-themes.png)

![Five Turing interfaces in portrait: equalizer, radar, gauges, Matrix rain and fireworks](docs/images/usb-themes.png)

## Quick start
Requires Windows 10/11, the .NET 11 SDK, and at least one of the two screens. GPU readings come from NVML, so they
need an NVIDIA card.

```console
git clone https://github.com/luangrezende/case-canvas.git
cd case-canvas
run.cmd
```

`run.cmd` publishes a Release build to `.build\publish`, copies it to `app\` and opens the window. If the build fails,
the copy already running keeps running.

## Usage
| Command | What it does |
| --- | --- |
| `run.cmd` | Build and open the app (closing to the tray keeps the screens running) |
| `run.cmd probe` | Read-only check of the cooler: firmware, screen in use, brightness, storage |
| `run.cmd turing-probe` | Handshake and a test frame on the 3.5" screen |
| `run.cmd preview <folder>` | Render every interface to PNG (and the cooler effects to GIF) without touching the screens |
| `run.cmd upload-trace <interface>` | Upload one background or GIF to the cooler and print every HID report (close the app first) |

Settings, state and log live in `%LOCALAPPDATA%\PcScreens`; imported GIFs in `%LOCALAPPDATA%\PcScreens\gifs`.

## How it works
- **Cooler:** HID reports over USB `0B05:1AA2`, firmware `AURJ2-S750-0108`. Files go in 4 KB bulk chunks over WinUSB.
  Backgrounds use JPG slots 0..5 and GIFs use slots 10..15; Armoury Crate keeps 0..9. A slot is rewritten only when the
  file's hash changes. When all GIF slots are full, the one shown longest ago is replaced.
- **Live numbers on the cooler** are six text lines the panel renders itself. They are resent only when the text
  changes, at most every 4 s, because it is unknown whether the firmware writes them to flash.
- **Turing:** 115200 baud with RTS/CTS, RGB565 frames. The cable carries about 125 KB/s, so only changed 16-pixel
  blocks are sent and every interface has its own frame rate. A test fails any interface that would exceed the cable,
  including with every sensor at 100 %.
- **GIF encoder:** written from scratch (median-cut palette, LZW). Effects come out byte-identical on every run, so the
  cooler never gets the same file twice.
- **Sensors:** coolant and pump from the cooler, GPU from NVML, CPU total and per core from Windows, RAM from
  `GlobalMemoryStatusEx`.

## What it does not do
- No CPU temperature: the test board (X670E-F) does not expose it without a kernel driver.
- Never writes pump or fan duty; that stays with Armoury Crate.
- Only these two devices are supported. The Turing port is found by its USB ID, so no other serial port is opened.
- Other cooler firmware versions are untested.

## Development
```console
dotnet test PcScreens.slnx
```

The cooler protocol comes from community reverse engineering
([zaclanzon/ryujin-iii-lcd-linux](https://github.com/zaclanzon/ryujin-iii-lcd-linux)). The Turing protocol follows
[mathoudebine/turing-smart-screen-python](https://github.com/mathoudebine/turing-smart-screen-python), which was read
as a reference only; no code was copied from it.

## License
[MIT](LICENSE)
