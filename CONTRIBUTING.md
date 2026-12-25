# Contributing to keyboard-mapper

Thanks for helping! Bug reports, hardware reports and code are all welcome.

## Hardware compatibility reports

They are the most useful contribution, because every keyboard reports its extra keys and its lights a little differently.

1. Open **Diagnostics** in the app.
2. Keep **Hide device paths** ticked.
3. Open an [issue](https://github.com/nikolastjepanovic/keyboard-mapper/issues/new) and paste the report.
4. Tell us which keys were found with *Find extra keys*, which were not, whether lighting worked, and how the keyboard is connected (cable, receiver, Bluetooth).

## Code

- Target: .NET Framework 4.8, C# (latest language version), WPF. Keep the app free of extra runtime dependencies.
- `KeyboardMapper.Core` must stay free of Windows API calls so it can be unit-tested.
- P/Invoke lives only in `KeyboardMapper.Platform`. UI code never calls native APIs directly.
- **Safety rules are not optional:**
  - Detection only reads. The only thing ever written to a device is live lighting over the standard LampArray reports, and only after the user switched it on for that keyboard. Never write firmware or on-board profiles. Two vendor commands are in use, both Razer's: the "device mode" switch for macro keys (opt-in) and the "custom frame" lighting command for models that ignore LampArray colours. Both are volatile and undone on exit. Anything like them must follow the same rules, and must have been tried on the real keyboard.
  - Hand the lights back to the keyboard when lighting is switched off and on exit.
  - Never touch input that has no mapping.
  - The emergency pause (Ctrl + Alt + Shift + F12) must keep working whatever is mapped.
  - Never record, log or send what the user types or clicks.
- Add or update unit tests for anything that does not need hardware.
- Run `dotnet build keyboard-mapper.sln -c Release` and `dotnet test tests/Tests -c Release` before opening a pull request.

## Pull requests

- Keep pull requests focused on one thing.
- Describe what you tested and on which hardware.
- Do not commit build output (`bin/`, `obj/`, `dist/`).

By contributing, you agree that your contribution is licensed under the [MIT License](LICENSE).
