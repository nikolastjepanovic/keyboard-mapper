<div align="center">

<img src="assets/icon-256.png" width="96" alt="keyboard-mapper icon" />

# keyboard-mapper

**Detects every keyboard connected to your PC, lets you give any key a new function and lights every key the way you like, whatever the brand.**

Free and open source · Windows 7 SP1, 8.1, 10 & 11 · Any brand of keyboard · Light & dark mode · No driver, no admin rights

[![Latest release](https://img.shields.io/github/v/release/nikolastjepanovic/keyboard-mapper?include_prereleases&label=download)](https://github.com/nikolastjepanovic/keyboard-mapper/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/nikolastjepanovic/keyboard-mapper/total?label=downloads)](https://github.com/nikolastjepanovic/keyboard-mapper/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%207%20%7C%208.1%20%7C%2010%20%7C%2011-0078D6)

**[Download](#download)** · [Features](#features) · [Lighting](#lighting) · [Sequences](#sequences) · [How it works](#how-it-works) · [Limits](#limits) · [Build](#build) · [FAQ](#faq)

<img src="docs/images/keyboards.png" width="820" alt="keyboard-mapper – Keyboards page" />

<img src="docs/images/lighting.png" width="820" alt="keyboard-mapper – Lighting page" />

</div>

---

## Why?

Every keyboard brand ships its own program for remapping keys and setting the lights, and each of them only works with that brand. Cheap and older keyboards often have no program at all.

keyboard-mapper asks Windows **which keyboards are connected and what each of them sends**, and shows that in one clean window. No model list is involved, so it also works with keyboards that come out after this app. Click a key on the picture, choose what it should do, done.

### A second keyboard instead of a macro pad

Have an old keyboard or a cheap numeric keypad in a drawer? Plug it in next to your main one and give its keys shortcuts, texts and programs. Mappings belong to one keyboard, so the same key on your main keyboard keeps doing what it always did.

(The two keyboards have to be different models; two identical ones report the same ids and share one profile.)

## Download

Get the latest version from **[Releases](https://github.com/nikolastjepanovic/keyboard-mapper/releases/latest)**: `keyboard-mapper-<version>-portable.zip`.

1. Extract the ZIP anywhere, e.g. `C:\Tools\keyboard-mapper`.
2. Run `keyboard-mapper.exe`.

No installation. Settings and keyboard profiles are stored in the `data` folder next to the exe. **To remove it:** turn off *Start with Windows* if you enabled it, exit from the tray and delete the folder.

**Requirements:** Windows 10 or 11 (nothing else needed), or Windows 7 SP1 / 8.1 with [.NET Framework 4.8](https://dotnet.microsoft.com/download/dotnet-framework/net48).

> [!NOTE]
> The app is not code-signed yet, so Windows SmartScreen may show *"Windows protected your PC"* the first time. Click **More info → Run anyway**. You can [verify the file](#verify-your-download) first.

> [!NOTE]
> This is an early version. Detection and reading the lighting layout have been tried on real hardware (Razer BlackWidow V4); reports about how remapping and lighting behave with your keyboard are very welcome in [Issues](https://github.com/nikolastjepanovic/keyboard-mapper/issues).

### Verify your download

Every release lists the **SHA-256** hash of each file (also in `SHA256SUMS.txt`) and links to a **VirusTotal** scan of the exact files; see [virustotal/README.md](virustotal/README.md).

```powershell
Get-FileHash .\keyboard-mapper-0.2.1-portable.zip -Algorithm SHA256
```

## Features

| | |
|---|---|
| 🔍 **Automatic detection** | Finds every connected keyboard: name, manufacturer, hardware id (VID/PID), connection, whether it has per-key lighting and every channel it exposes. New keyboards appear by themselves when you plug them in. |
| ⌨️ **Keyboards only** | Mice that merely report a keyboard to Windows (for their extra buttons) are recognised and left out. If the guess is wrong, one click lists the device for good. |
| 🖼️ **Click the key** | A picture of the keyboard in your own layout. Click a key to change it; press a key and it lights up on the picture. |
| 🎛️ **Any function on any key** | Another key or shortcut (Ctrl + C, Win + D…), media and volume keys, F13–F24, **type a whole text**, **open a program, file, folder or website**, a mouse click, scrolling, or nothing at all. |
| 🧭 **Find extra keys** | Macro and media keys that are not on the picture? Click **Find extra keys…**, press them, name them and choose what they do. Razer macro keys (M1, M2…) work without Razer Synapse once you tick *Switch on the macro keys of Razer keyboards* in Settings. |
| 🧩 **Per-keyboard profiles** | Mappings belong to one keyboard model. A second keyboard is not affected. Profiles are remembered while the keyboard is unplugged. |
| 💡 **Per-key lighting** | Paint single keys, pick an effect, add a reaction to typing, all at once. See [Lighting](#lighting). |
| 🎬 **Your own light shows** | Build sequences on a timeline, like in a video editor, and set rules for when each one plays. See [Sequences](#sequences). |
| ⏸️ **Emergency pause** | `Ctrl + Alt + Shift + F12` pauses and resumes all remapping, also when a mapping went wrong. It cannot be remapped away. |
| 🌗 **Light & dark mode** | Follows the Windows theme automatically, or pick one in Settings. |
| 🧷 **System tray** | Keeps running in the notification area; optional start with Windows. |
| 🩺 **Diagnostics** | A report of every detected keyboard, its channels and its lights that you can copy when asking for help (device paths hidden). |
| 🧹 **Leaves nothing behind** | No driver, no service, no admin rights, no internet access, no telemetry. Nothing is stored in the keyboard. |

## Lighting

Brand programs give you a list of effects. keyboard-mapper gives you three layers that work **together**:

1. **A base effect** over the whole keyboard: one colour, breathing, spectrum, wave, gradient, flow, starlight or off. Each uses **your own palette of up to 8 colours**, with brightness, speed and direction (any angle).
2. **Your own colour and brightness on any single light.** Drag over the picture to paint keys; painted keys keep their colour whatever the effect does. Tick *Paint brightness* and the same dragging sets how brightly each key shines. Lights that are not under a key (side strips, macro column, logo) can be painted too.
3. **A reaction to typing**: the pressed key flashes, or a ripple runs out from it, in a colour of your choice, on top of the other two.

The picture shows the lights where they really are on your keyboard, because the keyboard itself reports the position of every light.

**Which keyboards?** Lighting works on keyboards that support the open **HID LampArray** standard, which Windows 11 calls *Dynamic Lighting*. Many current keyboards from Razer, Logitech, ASUS, SteelSeries, HyperX, Keychron and others do; the [list from Microsoft](https://learn.microsoft.com/windows/uwp/devices-sensors/dynamic-lighting-devices) grows steadily. keyboard-mapper talks to that standard directly, so it also works on Windows 10 and needs no brand software. Keyboards that only speak their maker's private protocol show no lighting page; key remapping works on them all the same. One exception is built in: the Razer BlackWidow V4 announces the standard but only shows colours sent with Razer's own command, so keyboard-mapper uses that command for it.

Lighting is off until you switch it on for a keyboard. When keyboard-mapper exits or you switch it off, the keyboard goes back to its own lighting.

## Sequences

<img src="docs/images/sequences.jpg" width="820" alt="keyboard-mapper – Sequences page with the timeline" />

When the ready-made effects are not enough, build your own light show on the **Sequences** page. It works like a small video editor:

- **A timeline** of a length you choose (say 6 seconds). It has tracks, and on each track you place **clips**: blocks that run from one moment to another. Drag a clip to move it, drag its ends to change its length.
- **Each clip says which lights, when and what.** Pick the lights by dragging over the picture of the keyboard (or take the whole keyboard, only the keys or only the edge lights), then choose what they do: solid colour, fade from one colour into another, blink, pulse, twinkle, a travelling band of light or a travelling rainbow. Every clip can fade in and out, change its brightness from start to end, be partly see-through, and either cover, add light to or darken what is below it.
- **Tracks are layers.** An upper track covers the ones below it, and everything sits on top of the effect and the painted keys from the Lighting page, so a sequence only has to describe what changes.
- **Rules decide when a sequence plays:** all the time, once when you press a certain key (macro keys included), while Caps Lock, Num Lock or Scroll Lock is on, or after you have not typed for a number of seconds.
- **You see it while you build it**, on the picture and on the keyboard itself, and you can play it or stop at any moment of the timeline.

Sequences are saved with the profile of the keyboard. **Export…** writes one to a file and **Import…** loads it again, also on another computer; the lights a clip uses are stored by their number on that keyboard model, so a sequence fits best on the same model.

## How it works

1. **Detection** uses the Windows *Raw Input* device list and the HID strings the keyboard reports about itself. A physical keyboard usually shows up as several input devices (the keys, media keys, a vendor channel, the lights); keyboard-mapper groups them by vendor and product id.
2. **Remapping** combines two Windows mechanisms, because neither is enough alone: Raw Input says *which keyboard* sent a key, and a low-level hook can *replace* it. A key that has a mapping is matched to its keyboard and then replaced by the function you chose. Keys without a mapping are never touched.
3. **Lighting** reads the keyboard's own description of its lights (count, position, which key each one sits under) and sends colours about 30 times a second over the standard LampArray reports.

Everything is only active while keyboard-mapper is running. Nothing is written into the keyboard's memory.

## Limits

keyboard-mapper deliberately uses no driver, and that sets some honest limits:

- **Keys handled inside the keyboard are invisible.** The Fn key and most Fn combinations never reach Windows and cannot be seen or remapped by any program.
- **Media, macro and vendor keys can get a function added, but the original cannot be blocked.** Volume up still changes the volume, and a macro key still does what the brand program assigned to it; set the key to *nothing* there.
- **Some macro keys only talk when asked.** A few keyboards send their macro keys only after a program switched them into a special mode. For Razer keyboards keyboard-mapper can do that itself (Settings → Macro keys, off by default); in that mode the keyboard hands its volume roller, media keys and Fn combinations to the program. keyboard-mapper keeps the roller and the media keys working; Fn combinations that change the keyboard itself (game mode, brightness, on-the-fly macro recording) do nothing while the setting is on. For other brands those keys stay silent without the brand program.
- **Lighting needs HID LampArray.** There is no support for private brand protocols.
- **Someone else may own the lights.** If Windows Dynamic Lighting (Settings → Personalisation → Dynamic Lighting) or the brand program is controlling the keyboard, colours can flicker or be overridden; switch that off for the keyboard. The Lighting page warns about it.
- **Ctrl + Alt + Del and the secure desktop** belong to Windows and cannot be changed.
- **Device matching depends on Windows.** If Windows does not report which keyboard a key came from, keyboard-mapper falls back to the keyboard that was used last. *Diagnostics* shows which mode is active.
- **Two identical keyboards share one profile**, because they report the same ids.
- **Games.** Remapped keys are sent as synthetic input. Games that read devices directly can still see the original key, and some anti-cheat systems ignore synthetic input.
- **Elevated programs.** Windows does not let a normal program change input for programs running as administrator.

## Build

Requirements: Windows and the .NET SDK (8 or newer). The app targets .NET Framework 4.8, which is part of Windows 10 and 11.

```powershell
dotnet build keyboard-mapper.sln -c Release
```

```powershell
dotnet test tests/Tests -c Release
```

The app is `src\App\bin\Release\net48\keyboard-mapper.exe`. `scripts\build-release.ps1` creates a portable ZIP in `dist\`.

| Project | Contents |
|---|---|
| `KeyboardMapper.Core` | Models, profiles, the lighting renderer, JSON storage. No Windows API calls, unit-tested. |
| `KeyboardMapper.Platform` | Device discovery, Raw Input, the hook, synthetic input and the LampArray reports. All P/Invoke lives here. |
| `KeyboardMapper.App` | The WPF app. |

## FAQ

**The keyboard is hard to use after a mapping.** Press `Ctrl + Alt + Shift + F12` to pause remapping, then reset the key.

**A key does nothing in "Find extra keys".** It is handled inside the keyboard, or the keyboard sends it only while the manufacturer's program is running (try with that program open and the key set to nothing there). If that software can assign a normal key to it, assign an unused one (F13–F24) and press it again.

**My mouse is not in the list – good. But how does it know?** Many mice also report a keyboard to Windows. keyboard-mapper leaves a device out when it calls itself a mouse, or when the mouse is its first USB interface and the keyboard comes later. A line under the list says which devices were left out; **It is a keyboard – show it** lists one for good.

**There is no Lighting for my keyboard.** It does not offer HID LampArray. Check for a firmware update from the manufacturer; several brands added it later.

**The colours flicker or jump back.** Another program is setting the lights too: Windows Dynamic Lighting or the brand program. Switch it off for this keyboard.

**Where are my settings?** In `%APPDATA%\keyboard-mapper` (`settings.json`, `profiles.json`). If a file named `portable.txt` is next to the exe, they are kept in a `data` folder beside it instead.

**Does it change the keyboard itself?** No. Colours are sent live and are gone when the app exits; on-board profiles and macros are untouched.

## Related projects

- [mouse-detector](https://github.com/nikolastjepanovic/mouse-detector) – the same idea for mice.
- [monitor-settings](https://github.com/nikolastjepanovic/monitor-settings) – control everything your monitor allows from Windows.

## License

[MIT](LICENSE) © 2026 Nikola Stjepanovic. Use, change and share it however you like.
