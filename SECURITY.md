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
  **Nothing you type is recorded, written to disk or sent anywhere.**
- Device strings are read with a handle that has no read or write access to the input stream. The only thing written to a keyboard
  is live lighting (standard HID LampArray reports), and only for keyboards you switched it on for. Nothing is stored in the keyboard;
  it returns to its own lighting when the app exits.
- With *Switch on the macro keys of Razer keyboards* ticked (off by default), one mode-switch command is sent to Razer keyboards so they
  report their macro keys. It is not stored in the keyboard and is undone when the app exits.
- On Razer keyboards that do not show colours sent the standard way, colours are sent with Razer's own lighting command. The frame is
  not stored in the keyboard; on exit the keyboard runs a colour cycle of its own again and a replug restores its saved effect.
- The log file contains errors and device events only. The one exception is opt-in: if you put a file named `hid-trace.txt` next to the
  exe, reports from the extra (non-typing) channels are logged to help add support for a keyboard. Ordinary typing is never logged.
- "Open a program" and "Type a text" actions run only what you entered yourself, with your own user rights.
- Stores settings and profiles as JSON in `%APPDATA%\keyboard-mapper` (or in `data\` next to the exe in portable mode).
- Changes the registry only for `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\keyboard-mapper`, and only when you enable *Start with Windows*.

Because it uses input hooks, some antivirus products may ask about it. The source code is here to be checked.
