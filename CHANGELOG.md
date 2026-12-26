# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.2.1] – 2026-12-26

### Added
- Brightness of single keys: on the Lighting page, tick *Paint brightness instead of colour*, choose a percentage and drag over the keys. It applies to whatever the key shows (effect, painted colour, sequences) on top of the overall brightness.
- More settings on every clip of a sequence: brightness at the start and at the end (it changes in between), opacity, how transitions run (steady, smooth, gentle start, gentle end), how the clip mixes with what is below (covers, adds light, darkens or tints), the width of the travelling band, the on-share of a blink and how many lights twinkle.

## [0.2.0] – 2026-12-26

### Added
- **Sequences**: a new page for building your own light shows on a timeline. A sequence has tracks with clips; each clip lights the lights you pick, from one moment to another, as a solid colour, a fade between two colours, blinking, pulsing, twinkling, a travelling band of light or a travelling rainbow, with optional fade-in and fade-out. Upper tracks cover lower ones, and sequences play on top of the effect and the painted keys of the Lighting page.
- **Rules** say when a sequence plays: all the time, once when a chosen key is pressed (macro keys included), while Caps Lock, Num Lock or Scroll Lock is on, or after nothing was typed for a number of seconds.
- Live preview while editing, on the picture and on the keyboard, with play, pause and a playhead you can drag.
- Sequences can be exported to a file and imported again.

## [0.1.1] – 2026-12-25

### Added
- Macro keys of Razer keyboards (M1, M2…) without Razer Synapse: a new setting asks the keyboard to report them while keyboard-mapper runs. Off by default; nothing is stored in the keyboard and it is switched back on exit. Tried on a BlackWidow V4. In that mode the keyboard leaves its volume roller and media keys to the program, so keyboard-mapper keeps them doing what they always do (the roller's scrolling is turned back into volume; scrolling of the mouse is not touched) unless you give them another function. M1, M2… are named automatically in "Find extra keys".
- Lighting of the Razer BlackWidow V4. This keyboard describes its lights through LampArray but only shows colours sent with Razer's own command, so keyboard-mapper uses that command for it (nothing is stored in the keyboard). All effects, painting and the reaction to typing work as on any other keyboard.
- Optional support trace: with a file named `hid-trace.txt` next to the exe, reports of the extra (non-typing) channels are written to the log so an unknown key format can be worked out.

### Fixed
- Extra-key channels that Raw Input cannot deliver (top-level usage 0, or a registration Windows refuses) were not listened to. Every such channel of every keyboard is now read directly.
- Macro keys pressed together or in quick succession were added as new "combination" keys. Each newly pressed key is now reported on its own.
- Lighting did not come back after the keyboard was unplugged and plugged in again; it now retries by itself.
- Lighting could be lost to Windows Dynamic Lighting or to a mode change of the keyboard. The take-over is now repeated, colours are re-sent more often while Windows also drives the keyboard, and the warning looks at the setting of that keyboard instead of the global switch.
- An error message could appear when the app was closing while a page refreshed.

## [0.1.0] – 2026-12-25

### Added
- Keyboard discovery through the Raw Input device list and HID strings: name, manufacturer, vendor/product id, connection type and every channel of the device.
- Mice that only report a keyboard to Windows are recognised and left out of the list, with a per-device "It is a keyboard – show it" override and a manual Hide.
- A clickable picture of the keyboard in the current Windows layout; pressed keys light up on it.
- Key functions: another key or shortcut, media and special keys, typing a text, opening a program, file, folder or website, a mouse click, scrolling, or disabled.
- "Find extra keys" for macro, media and vendor keys that are not on the picture.
- Per-keyboard profiles stored as JSON; own names for keyboards and keys.
- Remapping engine that matches a key to its keyboard (Raw Input) before replacing it (low-level hook), with a fallback when Windows does not report the device.
- Per-key lighting for keyboards with HID LampArray (Dynamic Lighting), without brand software: eight base effects with an own palette, brightness, speed and direction; painting single lights; a reaction to typing (key flash or ripple). All three layers combine.
- Emergency pause with Ctrl + Alt + Shift + F12 and from the tray icon.
- Light and dark theme, tray icon, start with Windows, portable mode.
- Diagnostics report with device paths hidden by default.
