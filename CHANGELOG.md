# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.0] – 2026-12-25

### Added
- Mouse discovery through the Raw Input device list and HID strings: name, manufacturer, vendor/product id, connection type, reported button count and every channel of the device.
- Keyboards that only report a mouse to Windows are recognised and left out of the list, with a per-device "It is a mouse – show it" override and a manual Hide.
- Live view: the mouse in use is marked, and the row of a pressed button lights up.
- "Map mouse": press buttons to add the ones that are not listed yet, including buttons that send keyboard keys and buttons that report over a vendor or consumer-control channel.
- Button functions: another mouse button, a key or shortcut, media and special keys, scrolling, or disabled.
- Per-mouse profiles stored as JSON; own names for mice and buttons.
- Remapping engine that matches a button to its device (Raw Input) before replacing it (low-level hooks), with a fallback when Windows does not report the device.
- Emergency pause with Ctrl + Alt + Shift + F12 and from the tray icon.
- Light and dark theme, tray icon, start with Windows, portable mode.
- Diagnostics report with device paths hidden by default.
