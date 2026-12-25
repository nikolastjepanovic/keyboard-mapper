# Security policy

## Reporting a vulnerability

Please **do not** open a public issue for security problems. Use GitHub's
[private vulnerability reporting](https://github.com/nikolastjepanovic/mouse-detector/security/advisories/new) instead.
You will get a reply as soon as possible, usually within a week.

## What mouse-detector does and does not do

- Runs as a normal user process. It needs no administrator rights and installs no driver, service or scheduled task.
- Never connects to the internet. There is no telemetry, update check or upload.
- To detect which device a button came from and to replace remapped buttons, it registers for Windows Raw Input and installs
  low-level mouse and keyboard hooks while it is running. Input is looked at in memory only to match it against your mappings.
  **Nothing you type or click is recorded, written to disk or sent anywhere.** The log file contains errors only.
- Never writes to a mouse. Device strings are read with a handle that has no read or write access to the input stream.
- Stores settings and profiles as JSON in `%APPDATA%\mouse-detector` (or in `data\` next to the exe in portable mode).
- Changes the registry only for `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\mouse-detector`, and only when you enable *Start with Windows*.

Because it uses input hooks, some antivirus products may ask about it. The source code is here to be checked.
