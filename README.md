# Git for SOLIDWORKS

A SOLIDWORKS add-in that keeps a version history of your CAD files in Git.
One click saves the document and makes a version. A history window shows the tree of versions and branches,
with a picture of each file. A double-click opens any version of any file.

![Version History in the dark theme](docs/images/history-dark.png)

## Features

- **Save Version**: one click saves the active part, assembly or drawing and the files it uses, then makes a Git version.
  Success shows only in the status bar. If nothing changed, no version is made.
- **Save Version with Note**: the same, with a short note such as "add the stringers".
- **Version History**: a tree of versions, newest first. Each version shows a picture of each changed file.
  Double-click a picture to open that version as a read-only copy. An old assembly opens with its old parts.
  The newest version of a branch is different: a double-click opens the file of the branch, so that your changes continue the branch.
- **Branches**: make a branch from any version, switch, merge, rename and delete. "(empty)" marks a branch whose versions are all in another branch.
  If two branches changed the same file, the merge window shows both pictures, and you select the version to keep.
- **Change an old version**: open an old part from Version History, change it, and click Save Version.
  The add-in asks for the name of a new branch. It makes the branch from that version and saves your changes there as a new version.
- **Parts and assembly from branches**: one part file for each branch in a folder, and an assembly with all these parts.
- **Delete a version** from the history. The later versions keep their files.
- **No account necessary**: all versions stay on your computer. The first use asks only for your name.
- **Milestones**: give a version a name, for example "submitted".
- **Projects**: one project = one folder with a version history. The history window keeps a list of your projects.
- **Restore** an old version as the current file. The add-in first saves the current file as a version.
- **Compare** the picture of an old version with the current file, side by side.
- **Find** versions by note, file name, branch, milestone, author or version ID.
- **Server copy**: if the project has a remote `origin` (GitHub, GitLab, Gitea, Forgejo...), each new version goes to it in the background.
  **Send to the Server** and **Get from the Server** exchange all branches with other people.
- **Dark theme**: "Auto" follows the SOLIDWORKS color theme.
- **Settings**: picture size, number of versions, note at each save, author name, server address with a test, history clean up.

| Light theme | Branch tree | Merge with pictures |
|---|---|---|
| ![](docs/images/history-light.png) | ![](docs/images/history-graph-dark.png) | ![](docs/images/merge-dark.png) |

## Requirements

- Windows 10 or 11, 64-bit
- SOLIDWORKS 2016 or later (tested with SOLIDWORKS 2025 SP5)
- [Git for Windows](https://git-scm.com/download/win)
- .NET Framework 4.8 (SOLIDWORKS installs it)

## Install

1. Download `SolidWorksGit-Setup-<version>.exe` from the [Releases](../../releases) page.
2. Run it. Windows asks for administrator rights one time, because SOLIDWORKS reads its add-in list from `HKEY_LOCAL_MACHINE`.
3. Start (or restart) SOLIDWORKS.
4. Open a part, an assembly or a drawing. The **Git** tab is in the CommandManager. The **Git** menu has the same commands.

![The Git tab in SOLIDWORKS](docs/images/tab.png)

Silent install: `SolidWorksGit-Setup-<version>.exe /S [/D=<folder>] [/nostartup]`.
To remove the add-in, use **Windows Settings > Apps**, or run `Uninstall.exe` in the install folder.

![The setup window](docs/images/setup-window.png)

## Use

| Button | What it does |
|---|---|
| **Save Version** | Saves the active document and the files it uses, then makes one version of the files that changed. |
| **Save Version with Note** | The same, but first it asks for a note. |
| **Version History** | Opens the history window for the project of the active document. |
| **Branches** | Opens the list of branches: Switch To, New Branch, Merge into Current, Rename, Delete, Parts and Assembly. |
| **Git Settings** | The settings of the add-in and of the project. |

If Git on the computer has no name for the versions, the add-in first asks for your name. No account and no online
registration are necessary. The e-mail address is optional: without it, the add-in uses a local address (`name@computer.local`).
You can change the name of a project in **Git Settings**.

The first **Save Version** in a folder asks one question: make a version history (a Git repository) in this folder?
The add-in then writes `.gitattributes` (CAD files are binary) and `.gitignore` (the lock files `~$*` and backup files).
Keep each project in its own folder.

### The history window

- **Project**: select a project from the list, or add a folder (Project > Add Project Folder).
- **Branch**: select a branch to switch to it. The Branch menu has New Branch, Merge, Rename, Delete and Manage Branches.
- **Show**: "This document and the files it uses", or "All files in the project". **All branches** shows the versions of all branches.
- **Find**: shows only the versions whose note, file name, branch, milestone, author or ID has the text.
- The top row **Now** shows the files in the folder. **NOT SAVED** marks a file that changed after the last version.
- Right-click a picture: Open, Compare with the Current File, Restore This Version, Save a Copy As, New Branch from This Version,
  Delete This Version.
- Right-click a version row: New Branch from This Version, Add Milestone, Delete This Version, Switch to, Merge or Delete a branch, Copy the Version ID.
- Double-click the newest version of the current branch: the add-in opens the file in the folder. For another branch, it asks to switch to that branch first.
- **Delete This Version** removes the version from the history. Each later version keeps its own files, author, date and note.
  The files in the folder do not change. A branch that ends with this version moves to the version before it.
  The add-in does not delete the first version, a merge version, a version with a milestone, or a version that is on the server.
  If a branch is empty after the delete, the add-in asks if it must delete the branch too.

![Compare an old version with the current file](docs/images/compare-dark.png)

### Branches and SOLIDWORKS documents

A switch or a merge changes the files in the project folder. SOLIDWORKS keeps open files locked, so the add-in first asks to close
the open documents of the project. It saves unsaved changes, closes the documents, changes the files, and opens the documents again.
If tracked files have changes that are not in a version, the add-in asks to save them as a version on the current branch first.

Git cannot combine two versions of a CAD file. If both branches changed the same file, you select the version to keep for each file.

### Parts and assembly from branches

Some projects keep a different part on each branch in the same file, for example the upper shell and the lower shell in
`Part1.SLDPRT`. An assembly cannot use them directly, because the project folder has only one branch at a time.

Use **Branches > Parts and Assembly**. The Branch menu of Version History also has this command. It writes the file of each
selected branch into a folder outside the project. The file name is the branch name, with an optional prefix.
Then the add-in makes an assembly with these parts and opens it. The add-in fixes each part at the origin of the assembly.
Thus each part stays at the place it has in its own file. The project and its branches do not change.

After a new version of the part on a branch, the add-in writes the new part into the folder of the assembly.
If SOLIDWORKS has the part open, for example in the assembly, it loads the new part. Then the assembly shows it.
The add-in does not replace a part with unsaved changes in SOLIDWORKS. A message tells you the file.
The links are in the `.git` folder of the project. The add-in also links an assembly folder from a version before 1.4.4.
The folder must be the default folder, and the file names must be the branch names.

![The branches window](docs/images/branches-dark.png)

### Old versions

SOLIDWORKS cannot open two documents with the same file name at the same time. Thus the copy of an old version gets the name
`name@hash`, for example `upper@a1b2c3d.SLDPRT`, in `%LOCALAPPDATA%\SolidWorksGit\versions`. For an assembly or a drawing,
the add-in copies all SOLIDWORKS files of that version and points the references of the copy to the copied files.
You can delete the `versions` folder when SOLIDWORKS is closed.

The copy is read-only. To continue from an old part, change the copy and click **Save Version**. The add-in asks for the name
of a new branch. Then it makes the branch from that version, switches to it, saves the part into the project folder and makes
a version on the new branch. If you did not change the copy, the add-in makes the branch and opens the part from the project folder.
The add-in cannot keep the changes of an old assembly or drawing. For these, first use **New Branch from This Version**,
then change the files in the project folder.

### A copy on a server

Set the server address in **Git Settings > Project > Server address**, and click **Test**. After that, each new version
goes to the server in the background. If the send fails, the version stays on your computer, and the add-in shows one warning.

In Version History, **Project > Send to the Server** sends all branches and milestones. **Project > Get from the Server**
gets the versions that other people sent. If you and the server changed the same file, the merge window opens.

![The settings window](docs/images/settings-dark.png)

## Questions

**Where are my files?** In your project folder, as before. The history is in the hidden `.git` folder of the project.
Do not delete this folder. The add-in keeps pictures and copies of old versions in `%LOCALAPPDATA%\SolidWorksGit`. You can delete that folder.

**Does the history get large?** Each version of a CAD file is a full copy, because Git cannot store the difference of two binary
files well. The add-in saves only the files that changed. Use **Git Settings > Clean Up** from time to time.
For very large assemblies, a server with Git LFS keeps the history small (the add-in does not set up LFS).

**Can two people work on one project?** Yes, through a server. Each person works on a branch, then merges.
If two people changed the same file, the merge window shows both versions, and you select one.

**Can Save Version have a keyboard shortcut?** Yes: **Tools > Customize > Keyboard**, search for "Save Version".

**Can I save files that I did not change in SOLIDWORKS, for example an exported STEP or PDF file?**
Yes: in Version History, right-click the **Now** row and click **Save a Version of All Changed and New Files**.

**Can I use other Git tools?** Yes. The project is a normal Git repository: GitHub Desktop, TortoiseGit and the `git` command work with it.

## Troubleshooting

- The Git tab is not there: open **Tools > Add-Ins** and select **Git for SOLIDWORKS** (both columns).
- "Git is not installed": install [Git for Windows](https://git-scm.com/download/win), then restart SOLIDWORKS.
- Errors go to `%LOCALAPPDATA%\SolidWorksGit\log.txt`. Attach this file to a bug report.

## Build from source

```
powershell -ExecutionPolicy Bypass -File build.ps1
```

The build needs only the C# compiler of .NET Framework 4 (part of Windows) and a SOLIDWORKS installation for the
interop assemblies. `build.ps1 -Core` builds and tests the parts that do not need SOLIDWORKS. See
[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) for the structure of the code, the tests and the known traps.

## License

[MIT](LICENSE). SOLIDWORKS is a registered trademark of Dassault Systemes SolidWorks Corporation.
This project is not affiliated with or endorsed by Dassault Systemes.
