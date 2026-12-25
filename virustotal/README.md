# VirusTotal scans

Every release is scanned on [VirusTotal](https://www.virustotal.com) before it is published. The links below point to the analysis of the exact files attached to each GitHub release. The SHA-256 in each link is the hash of the file, so you can compare it with `SHA256SUMS.txt` from the release and with your own download.

## 0.1.0

Scanned on 25 December 2026.

| File | SHA-256 | VirusTotal | Result |
|---|---|---|---|
| `mouse-detector-0.1.0-portable.zip` | `d7fac8a6f2ef8c1cc64c8687cb1291e620dc8dce4b628849af8d7b05fb5f1cfd` | [scan](https://www.virustotal.com/gui/file/d7fac8a6f2ef8c1cc64c8687cb1291e620dc8dce4b628849af8d7b05fb5f1cfd) | 0/62 – clean |
| `mouse-detector.exe` | `7036693b7480e1c056060d79faf71a07c3fd20adb54917cf14b55bac32bc0451` | [scan](https://www.virustotal.com/gui/file/7036693b7480e1c056060d79faf71a07c3fd20adb54917cf14b55bac32bc0451) | 0/68 – clean |

The app is not code-signed yet. Unsigned programs that watch mouse and keyboard input can get a heuristic warning from an engine later on; such results will be listed here openly.
