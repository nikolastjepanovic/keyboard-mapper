<div align="center">

<img src="assets/icon-256.png" width="96" alt="mouse-detector icon" />

# mouse-detector

**Detects every mouse connected to your PC and lets you give any of its buttons a new function, whatever the brand. Buttons that are not recognised can be added by simply pressing them.**

Free and open source · Windows 7 SP1, 8.1, 10 & 11 · Any brand of mouse · Light & dark mode · No driver, no admin rights

[![CI](https://github.com/nikolastjepanovic/mouse-detector/actions/workflows/ci.yml/badge.svg)](https://github.com/nikolastjepanovic/mouse-detector/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/nikolastjepanovic/mouse-detector?include_prereleases&label=download)](https://github.com/nikolastjepanovic/mouse-detector/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/nikolastjepanovic/mouse-detector/total)](https://github.com/nikolastjepanovic/mouse-detector/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%207%20%7C%208.1%20%7C%2010%20%7C%2011-0078D6)

**[Download](#download)** · [Features](#features) · [How it works](#how-it-works) · [Limits](#limits) · [Build](#build) · [FAQ](#faq) · [License](#license)

<img src="docs/images/mice.png" width="820" alt="mouse-detector – Mice page" />

</div>

---

## Why?

Every mouse brand ships its own program for remapping buttons, and each of them only works with that brand. Cheap and older mice often have no program at all. With two different mice you end up with two programs running, or none.

mouse-detector asks Windows **which mice are connected and what each of them sends**, and shows that in one clean window. No model list is involved, so it also works with mice that come out after this app. Pick a button, choose what it should do, done.

### A second mouse instead of a macro pad

Have an old mouse in a drawer? Plug it in next to your main one and give its buttons shortcuts: mute, play/pause, copy and paste, switch desktop, start a recording. Mappings belong to one mouse, so the buttons of your main mouse keep doing what they always did. That is a programmable macro pad for the price of nothing.

(The two mice have to be different models; two identical ones report the same ids and share one profile.)

## Download

Get the latest version from **[Releases](https://github.com/nikolastjepanovic/mouse-detector/releases/latest)**: `mouse-detector-<version>-portable.zip`.

1. Extract the ZIP anywhere, e.g. `C:\Tools\mouse-detector`.
2. Run `mouse-detector.exe`.

No installation. Settings and mouse profiles are stored in the `data` folder next to the exe. **To remove it:** turn off *Start with Windows* if you enabled it, exit from the tray and delete the folder.

**Requirements:** Windows 10 or 11 (nothing else needed), or Windows 7 SP1 / 8.1 with [.NET Framework 4.8](https://dotnet.microsoft.com/download/dotnet-framework/net48).

> [!NOTE]
> The app is not code-signed yet, so Windows SmartScreen may show *"Windows protected your PC"* the first time. Click **More info → Run anyway**. You can [verify the file](#verify-your-download) first.

> [!NOTE]
> This is an early version. Detection and *Map mouse* have been tried on real hardware; reports about how remapping behaves with your mouse are very welcome in [Issues](https://github.com/nikolastjepanovic/mouse-detector/issues).

### Verify your download

Every release lists the **SHA-256** hash of each file (also in `SHA256SUMS.txt`) and links to a **VirusTotal** scan of the exact files; see [virustotal/README.md](virustotal/README.md).

```powershell
Get-FileHash .\mouse-detector-0.1.0-portable.zip -Algorithm SHA256
```

## Features

| | |
|---|---|
| 🔍 **Automatic detection** | Finds every connected mouse: name, manufacturer, hardware id (VID/PID), connection (USB, Bluetooth, Bluetooth LE), how many buttons it reports and every channel it exposes. New mice appear by themselves when you plug them in. |
| ⌨️ **Mice only** | Keyboards that merely report a mouse to Windows are recognised and left out. If the guess is wrong for a device, one click marks it as a mouse for good. |
| 🖱️ **Which mouse is which** | Move or click a mouse and its card shows *in use*. Press a button and its row lights up. |
| 🧭 **Map mouse** | Extra buttons that are not listed yet? Click **Map mouse…**, press the buttons one by one, name them and choose what they do. Works for buttons that send keyboard keys and for buttons that talk to the mouse's own software over a vendor channel. |
| 🎛️ **Any function on any button** | Another mouse button, a key or shortcut (Ctrl + C, Win + D…), media and volume keys, F13–F24, scrolling, or nothing at all. |
| 👀 **See what a button does now** | Every button shows what it sends and what it currently does, before and after you change it. |
| 🧩 **Per-mouse profiles** | Mappings belong to one mouse model. A second mouse, or the same key on your keyboard, is not affected. Profiles are remembered while the mouse is unplugged. |
| ⏸️ **Emergency pause** | `Ctrl + Alt + Shift + F12` pauses and resumes all remapping, also when a mapping went wrong. |
| 🌗 **Light & dark mode** | Follows the Windows theme automatically, or pick one in Settings. |
| 🧷 **System tray** | Keeps running in the notification area; optional start with Windows. |
| 🩺 **Diagnostics** | A report of every detected mouse and its channels that you can copy when asking for help (device paths hidden). |
| 🧹 **Leaves nothing behind** | No driver, no service, no admin rights, no internet access, no telemetry. The portable version keeps everything in its own folder. |

## How it works

1. **Detection** uses the Windows *Raw Input* device list and the HID strings the mouse reports about itself. A physical mouse usually shows up as several input devices (the mouse itself, a keyboard for its extra buttons, a vendor channel); mouse-detector groups them by vendor and product id.
2. **Map mouse** listens to everything the selected mouse sends while you press its buttons. Anything that is not in its button list yet is offered as a new button.
3. **Remapping** combines two Windows mechanisms, because neither is enough alone: Raw Input says *which device* sent a button, and low-level hooks can *replace* it. A button that has a mapping is matched to its device and then replaced by the function you chose. Buttons without a mapping are never touched.

Mappings are only active while mouse-detector is running. Nothing is written to the mouse.

## Limits

mouse-detector deliberately uses no driver, and that sets some honest limits:

- **Buttons handled inside the mouse are invisible.** A DPI or profile button that never reports anything to Windows cannot be seen or remapped by any program without the manufacturer's protocol. *Map mouse* shows nothing when you press such a button.
- **Two buttons that send the same thing cannot be told apart.** If the manufacturer's software set two buttons to the same key, give them different keys there first (F13–F24 are ideal).
- **Vendor-channel buttons can get a function added, but the original cannot be blocked.** Whatever the mouse's own software does with them still happens.
- **Windows knows five mouse buttons** (left, right, middle, back, forward). A mouse that reports "16 buttons" sends the others as keys or over its vendor channel; use *Map mouse* for those.
- **Device matching depends on Windows.** If Windows does not report which device a pressed button came from, mouse-detector falls back to the mouse that was used last. *Diagnostics* shows which mode is active.
- **Two identical mice share one profile**, because they report the same ids.
- **Games.** Remapped buttons are sent as synthetic input. Games that read devices directly (Raw Input) can still see the original button, and some anti-cheat systems ignore synthetic input.
- **Elevated programs.** Windows does not let a normal program change input for programs running as administrator.

## Build

Requirements: Windows and the .NET SDK (8 or newer). The app targets .NET Framework 4.8, which is part of Windows 10 and 11.

```powershell
dotnet build mouse-detector.sln -c Release
```

```powershell
dotnet test tests/MouseDetector.Tests -c Release
```

The app is `src\MouseDetector.App\bin\Release\net48\mouse-detector.exe`. `scripts\build-release.ps1` creates a portable ZIP in `dist\`.

Keep the project in a folder with a short path (for example `C:\dev\mouse-detector`): the build fails with *MSB3030* when paths exceed the Windows 260-character limit.

Project layout:

| Project | Contents |
|---|---|
| `MouseDetector.Core` | Models, profiles, JSON storage. No Windows API calls, unit-tested. |
| `MouseDetector.Platform` | Device discovery, Raw Input, hooks and synthetic input. All P/Invoke lives here. |
| `MouseDetector.App` | The WPF app. |

## FAQ

**A button does nothing in "Map mouse".** It is handled inside the mouse, or by the manufacturer's software only. If that software can assign a keyboard key to the button, assign an unused one (F13–F24) and press it again.

**My keyboard is not in the list – good. But how does it know?** Many keyboards also report a mouse to Windows (for macros or media keys). mouse-detector leaves a device out when it calls itself a keyboard, or when the keyboard is its first USB interface and the mouse comes later. A line under the list says which devices were left out.

**It left out a real mouse.** The check is a guess. Click **It is a mouse – show it** next to the device (on the Mice page or in Settings) and it stays listed from then on.

**A keyboard still shows up as a mouse.** Select it and click **Hide**; bring it back in Settings.

**The mouse is hard to use after a mapping.** Press `Ctrl + Alt + Shift + F12` to pause remapping, then reset the button.

**Where are my settings?** In `%APPDATA%\mouse-detector` (`settings.json`, `profiles.json`). If a file named `portable.txt` is next to the exe, they are kept in a `data` folder beside it instead.

**Does it change the mouse itself?** No. It never writes to a device; DPI, lighting and on-board profiles are untouched.

## Related projects

- [monitor-settings](https://github.com/nikolastjepanovic/monitor-settings) – control everything your monitor allows from Windows.

## License

[MIT](LICENSE) © 2026 Nikola Stjepanovic. Use, change and share it however you like.
