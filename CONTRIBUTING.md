# Contributing to mouse-detector

Thanks for helping! Bug reports, hardware reports and code are all welcome.

## Hardware compatibility reports

They are the most useful contribution, because every mouse reports its extra buttons a little differently.

1. Open **Diagnostics** in the app.
2. Keep **Hide device paths** ticked.
3. Open an [issue](https://github.com/nikolastjepanovic/mouse-detector/issues/new) and paste the report.
4. Tell us which buttons were found with *Map mouse*, which were not, and how the mouse is connected (cable, receiver, Bluetooth).

## Code

- Target: .NET Framework 4.8, C# (latest language version), WPF. Keep the app free of extra runtime dependencies.
- `MouseDetector.Core` must stay free of Windows API calls so it can be unit-tested.
- P/Invoke lives only in `MouseDetector.Platform`. UI code never calls native APIs directly.
- **Safety rules are not optional:**
  - Never write to a device. Detection only reads.
  - Never touch input that has no mapping.
  - The emergency pause (Ctrl + Alt + Shift + F12) must keep working whatever is mapped.
  - Never record, log or send what the user types or clicks.
- Add or update unit tests for anything that does not need hardware.
- Run `dotnet build mouse-detector.sln -c Release` and `dotnet test tests/MouseDetector.Tests -c Release` before opening a pull request.

## Pull requests

- Keep pull requests focused on one thing.
- Describe what you tested and on which hardware.
- Do not commit build output (`bin/`, `obj/`, `dist/`).

By contributing, you agree that your contribution is licensed under the [MIT License](LICENSE).
