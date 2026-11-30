# Contributing

Thank you for your help.

1. Open an issue first for a large change, so that we can agree on the design.
2. Build with `build.ps1` and run the tests (see [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)). All tests must pass.
3. Keep the code C# 5: the build uses the compiler of .NET Framework 4.
4. Keep the UI code free of SOLIDWORKS types. Use `IHistoryHost` and `IUserUi`, so that the offline tests can run the windows.
5. A success shows in the status bar, not in a message box. Use a message box only for an error, a warning, a question or "nothing to do".
6. Each load or wait that can take more than a second shows a progress bar.
7. Write English text in ASD-STE100 style: short sentences, active voice, simple tenses.

Do not commit the SOLIDWORKS interop DLLs, `build\` or `dist\`.
