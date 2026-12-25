# Security policy

## Reporting a vulnerability

Please **do not** open a public issue for security problems. Use GitHub's
[private vulnerability reporting](https://github.com/nikolastjepanovic/keyboard-mapper/security/advisories/new) instead.
You will get a reply as soon as possible, usually within a week.

## What keyboard-mapper does and does not do

- Runs as a normal user process. It needs no administrator rights and installs no driver, service or scheduled task.
- Never connects to the internet. There is no telemetry, update check or upload.
- To detect which keyboard a key came from and to replace remapped keys, it registers for Windows Raw Input and installs
  a low-level keyboard hook while it is running. Input is looked at in memory only to match it against your mappings.
  **Nothing you type is recorded, written to disk or sent anywhere.** The log file contains errors only.
- Device strings are read with a handle that has no read or write access to the input stream. The only thing written to a keyboard
  is live lighting (standard HID LampArray reports), and only for keyboards you switched it on for. Nothing is stored in the keyboard;
  it returns to its own lighting when the app exits.
- "Open a program" and "Type a text" actions run only what you entered yourself, with your own user rights.
- Stores settings and profiles as JSON in `%APPDATA%\keyboard-mapper` (or in `data\` next to the exe in portable mode).
- Changes the registry only for `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\keyboard-mapper`, and only when you enable *Start with Windows*.

Because it uses input hooks, some antivirus products may ask about it. The source code is here to be checked.
