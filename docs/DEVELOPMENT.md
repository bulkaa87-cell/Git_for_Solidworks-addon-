# Development

## Structure

| Folder | Content | Needs SOLIDWORKS |
|---|---|---|
| `src/Core` | Git layer (`Git.cs`, `GitBranches.cs`), the tree layout (`Graph.cs`), settings and projects (`Settings.cs`), pictures (`Thumbnails.cs`), restore (`VersionFiles.cs`), copies of old versions (`VersionCopy.cs`), part files of branches (`BranchExport.cs`), the name for the versions (`GitIdentity.cs`) | no |
| `src/Ui` | The history window (`HistoryForm.cs`, `Timeline.cs`), dialogs, Parts and Assembly (`PartsAssembly.cs`), the name window (`IdentityForm.cs`), the settings window, the theme | no |
| `src/SolidWorks` | The add-in (`Addin.cs`: tab, menu, commands) and the SOLIDWORKS work (`SwOps.cs`: save, open old versions, a new branch from an old version, close and open documents, the assembly of the branch parts) | yes |
| `installer` | `Setup.cs` (one exe with the add-in files as a zip resource) and its manifest | no |
| `tools` | `MakeIcons.cs` (draws the button icons and the setup icon), `dev-register.ps1` | no |
| `tests` | `OfflineTests.cs`, `LiveTest.cs`, `InstallerTest.ps1` | LiveTest only |

The UI code talks to SOLIDWORKS only through `IHistoryHost` and `IUserUi`. Thus the history window and all dialogs run in the
offline tests with a fake host.

## Build

```
build.ps1                       # add-in, icons, tests, installer -> build\
build.ps1 -Core                 # only the parts without SOLIDWORKS (CI)
build.ps1 -SolidWorksApi <dir>  # the folder with SolidWorks.Interop.sldworks.dll
```

- The compiler is `csc.exe` of .NET Framework 4 (C# 5). Do not use newer C# syntax (`$""`, `?.`, `nameof`, `=>` members).
- The SOLIDWORKS interop types go into the DLL (`/link`). The add-in needs no interop DLL at run time.
  The interop DLLs are not in this repository. `build.ps1` finds them in the SOLIDWORKS installation (registry), or in `$env:SOLIDWORKS_API`.
- SOLIDWORKS locks a loaded add-in DLL. Build into `build\`, and copy the files over a registered DLL only when SOLIDWORKS is closed.

## Tests

```
build\tests\OfflineTests.exe <work folder>     # Git layer, branches, merges, graph, settings, theme, window screenshots
build\tests\LiveTest.exe <work folder>         # with a running SOLIDWORKS: save, no change, old assembly, restore, branches,
                                               # a new branch from an old version, parts and assembly from branches
tests\InstallerTest.ps1 -Setup <exe> -Work <folder>
```

- `OfflineTests` makes test repositories with Cyrillic letters, spaces and brackets in the paths.
  With 3 or more SOLIDWORKS parts in `$env:SOLIDWORKSGIT_SAMPLES` (default: the demo project of `DocsDemo`), it also checks the
  real preview pictures, renders the history window in the light and the dark theme, and saves `history-*.png` and `merge-dark.png`.
- `DocsDemo.exe <images folder>` builds the demo project "Camera mount" with the running SOLIDWORKS in
  `%PUBLIC%\Documents\Git for SOLIDWORKS demo` and renders the pictures of `docs/images`. Git runs with an empty global
  configuration, so the pictures show no personal name or e-mail.
- `LiveTest` makes its own documents without windows and closes them at the end. It never touches other open documents.
- `InstallerTest` runs `Setup.exe /test`: all registry keys go below `HKCU\Software\SolidWorksGitSetupTest`, so the real registration stays.
- `release.ps1` builds, runs the offline and installer tests, and puts the setup and a zip with SHA-256 sums into `dist\`.

## Publish on GitHub

The repository is https://github.com/bulkaa87-cell/Git_for_Solidworks-addon- (branch `main`). To make a release:

1. Run `release.ps1`. It writes `dist\SolidWorksGit-Setup-1.4.0.exe`, `dist\GitForSolidWorks-1.4.0.zip` and `dist\SHA256SUMS.txt`.
2. Send the commits and the tag:
   ```
   git push origin main
   git push origin v1.4.0
   ```
3. Make the release with the GitHub CLI (or on the Releases page):
   ```
   gh release create v1.4.0 dist\SolidWorksGit-Setup-1.4.0.exe dist\GitForSolidWorks-1.4.0.zip dist\SHA256SUMS.txt --title "Git for SOLIDWORKS 1.4.0" --notes-file CHANGELOG.md
   ```

The CI workflow (`.github/workflows/build.yml`) builds and tests the parts without SOLIDWORKS on each push.
The installer is not signed. Windows SmartScreen can show a warning for a new unsigned program.

## Known traps

- SOLIDWORKS writes a file again at each `Save3`, also without changes, and the bytes change. The add-in saves only if the
  document or a loaded dependency is dirty (`GetSaveFlag`). Else each click would make a version.
- SOLIDWORKS keeps an open document file open for writing. .NET `File.ReadAllBytes` fails with a sharing error. Use
  `FileShare.ReadWrite`. Git can read the file. A switch or a merge needs the documents closed.
- A document without a window: the sketch API stops with `RPC_E_SERVERFAULT`, and `AddComponent5` fails.
  The live test uses the modeler (`CreateBodyFromBox3` + `CreateFeatureFromBody3`) and `AddComponents3`. Such documents save no preview.
- SOLIDWORKS reads add-ins only from `HKEY_LOCAL_MACHINE`. A COM registration below HKCU plus `LoadAddIn` loads the DLL,
  but SOLIDWORKS never calls `ConnectToSW`.
- A call to the add-in object from another process (`GetAddInObject` + `InvokeMember`) arrives on an RPC thread. A window made
  there does not paint, and `Form.Close()` from the main thread then waits forever. Each command first goes to the main thread
  (`SendToMainThread`), and `DisconnectFromSW` posts the close of a window on another thread.
- SOLIDWORKS 2025 SP5 crashed one time in its idle handler (`CAmApp::OnIdle` > `swCMBar::SetAnalysisPreparationTabVisibility` >
  `OnCmdMsg`) directly after `LiveTest` closed a document with a window from another process. The next run passed. If SOLIDWORKS
  stops during `LiveTest`, close the "SOLIDWORKS Error Report" window, start SOLIDWORKS again and run the test again.
  The journal `%APPDATA%\SOLIDWORKS\SOLIDWORKS 2025\swxJRNL.swj` has the stack; copy it before the next start.
- An object from `GetDocuments()` can become invalid when SOLIDWORKS closes the document (for example a component with its
  assembly): a cast then fails with `0x80010114`. Read such objects in a `try` block.
- SOLIDWORKS keeps a document path in the form that it gets, also with short 8.3 names (`C:\Users\ABCDEF~1\...`, for example
  from `%TEMP%`). Then `GetOpenDocumentByName` with the long path gives null. The add-in compares the full paths
  (`VersionOpener.OpenDocument`, `DocumentsIn`). To test it, give `LiveTest` a work folder with a short 8.3 name one time.
- SOLIDWORKS can open a file with "@" in the name (the copies `name@hash`), but Save As refuses such a name
  (error 8, `swFileNameContainsAtSign`). Save Version on a copy thus saves it with the name of the project file.
- The CommandManager shows the tool tip text below a button: the tool tip is the short name.
- Dark gray icon lines disappear on the dark SOLIDWORKS theme. The icons use blue lines and orange nodes.
- `git log --diff-merges=first-parent` with paths also lists merges that do not touch the paths. The history uses this option
  only without paths. With paths, `--parents` rewrites the parents so the tree stays connected.
- The interop `out` parameters (`Save3`, `OpenDoc6`, `CreateCommandGroup2`) are `ref` parameters in C#.
- `Environment` is also a type in `SolidWorks.Interop.sldworks`. Write `System.Environment` in files that use that namespace.
- The SOLIDWORKS color theme is `HKCU\Software\SolidWorks\SOLIDWORKS <year>\General\Color Theme ID`
  (0 Light, 1 Medium Light, 2 Medium, 3 Dark). The year is the major revision number + 1992.

## Text style

English text (UI, messages, documents, comments, commit messages) follows ASD-STE100 Simplified Technical English:
short sentences, active voice, simple tenses, one word for one thing.
