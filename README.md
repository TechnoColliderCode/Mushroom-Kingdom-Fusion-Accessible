# Mushroom Kingdom Fusion - Accessibility

An accessibility narrator for **Mushroom Kingdom Fusion** (MKFusion) so that blind
and low-vision players using **NVDA**, **JAWS**, or other screen readers can have
on-screen text (menus, dialogs, HUD values) read out loud.

> Status: early prototype (Phase 1). It reads text that is currently visible on
> the game screen and speaks it. It does **not** modify the game and contains
> **no game files**. See the roadmap for what comes next.

---

## What it does

- Watches the MKFusion game window.
- Uses the built-in **Windows OCR** engine to read text from the game screen.
- Waits for text to be stable, removes duplicates, and speaks new text through
  your screen reader.
- Skips greyed-out (disabled/unavailable) menu items, so only options you can
  actually choose are read.
- Provides global hotkeys to toggle narration, read the current screen on demand,
  and repeat the last announcement.

This is designed first for **menus, dialog boxes and HUD text**. It is a separate
helper program - it never edits, patches, or ships any part of the game.

## Requirements

- Windows 10 (1903 or newer) or Windows 11, 64-bit.
- The [.NET 8 SDK](https://dotnet.microsoft.com/download) to build from source.
- An English OCR language pack. This ships with most Windows installs and can be
  added under **Settings > Time & Language > Language & region** if needed.
- A screen reader (NVDA or JAWS) is recommended. If none is running, speech falls
  back to Windows SAPI.

## Quick start

From a PowerShell prompt in the repository root:

```powershell
# 1. Build
dotnet build .\src\MKFusionAccessibility\MKFusionAccessibility.csproj -c Release

# 2. Download the speech bridge DLLs (NVDA + JAWS + SAPI) next to the exe
powershell -ExecutionPolicy Bypass -File .\tools\get-speech-dlls.ps1

# 3. Run it, then start the game in windowed mode
& .\src\MKFusionAccessibility\bin\Release\net8.0-windows10.0.19041.0\MKFusionAccessibility.exe
```

To sanity-check that OCR works on your machine before starting the game:

```powershell
& .\src\MKFusionAccessibility\bin\Release\net8.0-windows10.0.19041.0\MKFusionAccessibility.exe --selftest
```

## Usage

```
MKFusionAccessibility [options]

  --window <text>     Match the game window by title/process substring (default: auto-detect the game process)
  --interval <ms>     Capture + OCR interval in milliseconds (default: 400)
  --stable <n>        Reads required before new text is spoken (default: 1)
  --region <x,y,w,h>  Only OCR part of the game window (e.g. a HUD or dialog box)
  --no-skip-greyed   Also read greyed-out/disabled menu items
  --grey-lum <n>     Luminance below which grey text counts as disabled (default 168)
  --grey-sat <n>     Saturation below which text counts as "grey" (default 42)
  --list-windows      List visible windows (helps find the game window)
  --once              Capture + OCR a single time, print it, then exit
  --save-shot <png>   Save the captured game image to a PNG (debugging)
  --ocr-file <png>    OCR an existing image file and print the lines (debugging)
  --hwnd <hex>        Target a specific window handle (from --list-windows)
  --selftest          Run the OCR engine on a generated test image
  --verbose, -v       Print every OCR read to the console
  -h, --help          Show help
```

### Global hotkeys

| Keys            | Action                        |
|-----------------|-------------------------------|
| `Ctrl+Alt+F9`   | Toggle narration on/off       |
| `Ctrl+Alt+F10`  | Read the current screen now   |
| `Ctrl+Alt+F11`  | Repeat the last announcement  |

These work even while the game has focus. Press `Ctrl+C` in the console window to
quit.

### Finding the game window

If the tool cannot find the game, run `--list-windows`, look for the window titled
"Mushroom Kingdom Fusion ...", and pass a distinctive part of it with `--window`:

```powershell
MKFusionAccessibility.exe --window "Mushroom Kingdom Fusion"
```

### Focusing on part of the screen

Whole-screen OCR can be noisy. To read only the HUD or a dialog box, use
`--region` with pixel coordinates relative to the top-left of the game's client
area:

```powershell
# Example: a strip along the very top of the game window
MKFusionAccessibility.exe --region 0,0,1280,120 --verbose
```

Use `--save-shot shot.png --once` to capture the game image and figure out the
coordinates.

### Skipping greyed-out (disabled) options

Many menus show unavailable options in a dim, grey colour. Reading those wastes
time, so by default the narrator analyses the colour of each line and skips text
that is **both dim and neutral (grey)**. Bright white and coloured text are always
kept, which is what active options and headings look like.

You can tune or disable this behaviour:

```powershell
# Read everything, including disabled items
MKFusionAccessibility.exe --no-skip-greyed

# Make detection more/less aggressive (higher = more text treated as disabled)
MKFusionAccessibility.exe --grey-lum 185 --grey-sat 55
```

Run with `--verbose` to see the measured luminance/saturation and the grey/keep
decision for every line while you calibrate:

```
[line] grey=True  lum=112 sat=8  "BONUS GAME"
[line] grey=False lum=236 sat=6  "START GAME"
```

## Speech engines

The tool picks the best available output automatically:

1. **NVDA controller client** - used when `nvdaControllerClient64.dll` is present
   and NVDA is running (lowest latency).
2. **UniversalSpeech** - used when `UniversalSpeech.dll` is present. This single
   DLL speaks through **NVDA or JAWS** (and SAPI as a last resort), and switches
   readers automatically if they start or stop.
3. **Windows SAPI** - built-in fallback if neither DLL is available.

The `tools/get-speech-dlls.ps1` script downloads both DLLs from their official
sources and places them next to the executable:

- UniversalSpeech (MIT) - <https://github.com/qtnc/UniversalSpeech>
- NVDA controller client (LGPL 2.1) - <https://download.nvaccess.org/releases/stable/>

Neither DLL is committed to this repository; the script fetches them for you.

## How it works

MKFusion runs on **Clickteam Fusion 2.5**, which draws the entire game onto one
Direct3D surface. That surface exposes nothing to Windows accessibility APIs, so
screen readers see an empty window. This tool bridges that gap:

1. It locates the game's render window (`TRunnerForm`).
2. It captures the game's client area. When the game is on top it does a fast
   screen copy; when another window covers it, it uses `PrintWindow` to read the
   game's own render buffer, so it never reads the window sitting in front.
3. It runs Windows OCR over the image.
4. It normalizes the text, waits for it to stop changing, then speaks only new
   text, so you are not flooded with repeats.

### Important: run the game windowed

For reliable capture, run MKFusion in **windowed mode** (the game's default
`fullscreen=0` in `MKFusion.ini` already does this). Exclusive fullscreen
rendering may not be capturable by the screen-copy path.

## Compliance

- This project contains **no Mushroom Kingdom Fusion assets, code, or binaries**.
- It does **not** modify, patch, or redistribute the game.
- It only reads what is already displayed on your own screen, using the operating
  system's OCR, and speaks it.
- Please follow the MKFusion team's terms and the [Fusion Fangaming](https://discord.gg/nbvj2qGnNn)
  community rules when distributing or streaming.

## Roadmap

- [x] Phase 1: OCR narrator for menus, dialogs, and HUD text.
- [ ] Region presets for common screens (HUD, dialog box, pause menu).
- [ ] Better OCR preprocessing for the game's pixel fonts.
- [ ] Spoken menu navigation (announce the focused/selected option).
- [ ] Optional "audio radar" for gameplay (player/enemy/hazard cues) read from
      the game window - the larger, harder phase.
- [ ] Config file for persistent settings.

## Contributing

Issues and pull requests are welcome. Because this is a small accessibility
project, please describe the screen you are testing (menu, level, boss, etc.) and,
if helpful, attach a `--save-shot` capture (make sure it contains nothing
personal).

## License

This project's source code is released under the **MIT License** - see
[LICENSE](LICENSE). Third-party speech libraries downloaded by the helper script
keep their own licenses (UniversalSpeech: MIT; NVDA controller client: LGPL 2.1).

Mushroom Kingdom Fusion is the work of the Fusion Team and is not affiliated with
this project.
