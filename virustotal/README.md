# VirusTotal scans

Every release is scanned on [VirusTotal](https://www.virustotal.com) before it is published. The links below point to the analysis of the exact files attached to each GitHub release. The SHA-256 in each link is the hash of the file, so you can compare it with `SHA256SUMS.txt` from the release and with your own download.

## 0.1.0

Scanned on 25 December 2026.

| File | SHA-256 | VirusTotal | Result |
|---|---|---|---|
| `keyboard-mapper-0.1.0-portable.zip` | `a1c28a39ae9848ffed3193d00886a4a6297a9072cee7ced568ae8acbd1b58a42` | [scan](https://www.virustotal.com/gui/file/a1c28a39ae9848ffed3193d00886a4a6297a9072cee7ced568ae8acbd1b58a42) | 0/68 – clean |
| `keyboard-mapper.exe` | `5439ae8901b880249b53f4a67c3011f130de854a51b8d4e970fdc60740b0f499` | [scan](https://www.virustotal.com/gui/file/5439ae8901b880249b53f4a67c3011f130de854a51b8d4e970fdc60740b0f499) | 0/70 – clean |

The app is not code-signed yet. Unsigned programs that watch keyboard input can get a heuristic warning from an engine; such results will be listed here openly.
