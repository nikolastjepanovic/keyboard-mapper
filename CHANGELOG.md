# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.1] – 2026-12-25

### Fixed
- Macro keys that a keyboard reports on a channel Raw Input cannot deliver (seen on the Razer BlackWidow V4 macro column) were invisible. Every such channel of every keyboard is now read directly, so "Find extra keys" sees them and they can be given a function.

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
