# GradientFix

**A free Windows tool that evens out a laptop screen whose top and bottom aren't equally bright.**

I made this for my Surface Book 3: the top of its screen was clearly dimmer than the bottom. Other Surface Book 2 and 3 owners report the same uneven backlight, and there's no software that corrects it. GradientFix doesn't repair the hardware. It's a workaround that makes the screen *look* even again.

<!-- Add your before/after phone photos here, for example:
| Off | On |
|-----|----|
| ![Before](docs/before.jpg) | ![After](docs/after.jpg) |
Screenshots won't show the effect, so take the photos with a phone. -->

## How it works

GradientFix places an invisible, click-through layer over your screen. The layer slightly darkens the brighter part (the bottom by default), fading smoothly into the dimmer part, so both end up the same brightness. You set how strong it is while looking at a plain white or gray test pattern.

## Features

- **Live adjustment** with a full-screen white/gray test pattern that marks where the fade begins
- **Quick panel**: click the tray icon to turn it on/off and change the strength
- **Any edge**: darken the bottom, top, left or right, whichever is brighter on your screen
- **Follows screen rotation**: keeps matching the physical panel when you rotate the screen or use tablet mode, and remembers a setting for each rotation
- **Stays out of screenshots and screen sharing** (can be turned off)
- **Recovers by itself** after sleep, docking, or resolution and scaling changes, and if Explorer restarts
- **Brightness slider** to make up for the darkening
- **Ctrl+Alt+G** hotkey, auto-start at sign-in, smooth dithered gradient with no visible bands

## Be aware

- **It's a workaround, not a hardware fix.** It can only *darken* the brighter part. It can't brighten the dim part, so the screen gets a little dimmer overall. Raise the brightness to make up for it (there's a slider for that in the settings).
- **It doesn't appear over exclusive full-screen games**, and it works on one display at a time.
- Hiding from screenshots needs Windows 10 version 2004 or newer. On older versions the gradient shows in screenshots.
- **If the difference keeps getting worse**, the backlight may be failing. A screen repair is the only real fix then.

## Requirements

- Windows 10 or 11
- Nothing else. It uses PowerShell and the .NET Framework that come with Windows.

## Install

1. Download this repository: click the green **Code** button, then **Download ZIP**, and extract it.
2. Double-click **`install.cmd`**.

That's it. The installer:
- copies the app to `%APPDATA%\GradientFix`
- makes it start automatically when you sign in to Windows
- starts it right away

No administrator rights are needed.

> **Windows SmartScreen warning?** Files downloaded from the internet sometimes trigger a warning. Click **More info → Run anyway**, or right-click the ZIP before extracting → **Properties** → tick **Unblock**.

## Use

1. Find the GradientFix icon in the **tray near the clock** (click the **^** arrow if you don't see it). **Click** it for quick controls, or **right-click → Settings** for everything.
2. Click **Test pattern**. The screen turns plain white.
   - **Up / Down arrows**: darken more or less
   - **Left / Right arrows**: move where the fade starts
   - **Space**: switch between white and shades of gray
   - **Esc**: close the test pattern
3. Adjust until the top and bottom look the same.

**Shortcut:** **Ctrl+Alt+G** turns the effect on and off, so you can compare.

### Settings

| Setting | What it does |
|---|---|
| Brighter edge | Which edge of the screen is too bright. Saved separately for each screen rotation |
| How much to darken | How dark the brighter edge becomes (0–80%) |
| Fade starts at | Where the darkening begins, measured from the dim edge |
| Fade shape | Left = gradual fade; right = darkening stays near the edge (keeps the middle brighter) |
| Screen brightness | Your laptop's normal brightness, to make up for the darkening |
| Display | Which screen to apply it to (it picks the Surface screen automatically) |
| Keep it out of screenshots | Screenshots, recordings and screen sharing show your screen without the gradient |
| Start automatically | Start when you sign in to Windows |

Settings are saved in `%APPDATA%\GradientFix\settings.txt`.

## Uninstall

Double-click **`uninstall.cmd`**. It stops GradientFix, removes it from startup, and deletes `%APPDATA%\GradientFix`.

## FAQ

**Why is there no .exe?**
Windows' Smart App Control blocks unsigned programs that aren't widely known, so a homemade .exe often won't run. GradientFix runs from its source code through PowerShell instead. This also means you can read exactly what it does before running it.

**Is it safe?**
The whole app is one readable file, [`GradientFix.cs`](GradientFix.cs). It doesn't connect to the internet, doesn't collect anything, and only changes what's drawn on screen. It never touches the screen hardware.

**Does it work on other laptops?**
Probably. Nothing in it is Surface-specific except picking the 3:2 Surface screen by default. Choose your display in the settings.

**Does it use a lot of battery?**
No. It draws one static image and only redraws when you change a setting or the screen layout changes.

**I rotated the screen and the wrong edge is darkened.**
Open the settings while the screen is rotated and pick the correct **Brighter edge**. It's remembered for that rotation.

## Files

| File | Purpose |
|---|---|
| `GradientFix.cs` | The app itself (C#) |
| `GradientFix.ps1` | Compiles and runs the app with PowerShell |
| `Start GradientFix.cmd` | Starts the app manually |
| `install.cmd` / `install.ps1` | Install and enable auto-start |
| `uninstall.cmd` / `uninstall.ps1` | Remove everything |

## Credits

Created by Karwan Mohammed. Built with the help of [Claude](https://claude.ai), an AI assistant by Anthropic.

## License

[MIT](LICENSE): free to use, change and share.
