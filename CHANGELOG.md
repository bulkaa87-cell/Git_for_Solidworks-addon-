# Changelog

## 1.4.4 (2026-12-07)

- Parts and Assembly from Branches: a branch can get a new version of the part (Save Version, merge, Get from the Server).
  Then the add-in writes the new part into the folder of the assembly. If SOLIDWORKS has the part open, it loads the new part,
  and the open assembly shows it. A part with unsaved changes in SOLIDWORKS stays as it is, and a message tells you the file.
- The add-in links an assembly folder from an older version one time. The folder must be the default folder,
  and the file names must be the branch names.

## 1.4.3 (2026-12-07)

- Version History: each version has the color of its line in the tree. A dotted line goes from the node to the version,
  a bar marks the version and its pictures, and each picture has a strip in that color. A branch label has the color of its line.
  A version without a branch label shows the name of the branch of its line.

## 1.4.2 (2026-12-07)

- Version History: a double-click on the newest version of a branch opens the file of the branch, not a read-only copy.
  For the current branch, the add-in opens the file in the folder. For another branch, it asks to switch to that branch first.
  Thus your changes continue the branch, and Save Version does not make a new branch.

## 1.4.1 (2026-12-02)

- Empty branches: a branch is empty when another branch has all its versions. The Branches window and the
  Branch > Delete menu show "(empty)" after the name of such a branch.
- Delete This Version: if a branch is empty after the delete, the add-in asks if it must delete the branch too.
  No version goes away with the branch.
- Version History: right-click a version row with a branch label, then click Delete Branch.

## 1.4.0 (2026-12-01)

- Delete This Version (right-click a picture or a version row in Version History). The version goes away from the history.
  Each later version keeps its own files, author, date and note. The files in the folder do not change.
  A branch that ends with this version moves to the version before it. The add-in does not delete the first version,
  a merge version, a version with a milestone, or a version that is on the server.
- Your name for the versions: if Git on the computer has no name and no e-mail address, the add-in asks for the name one time.
  No account and no online registration are necessary. The e-mail address is optional: without it, the add-in uses a local
  address (name@computer.local). Before, the first Save Version stopped with the Git error "Author identity unknown".

## 1.3.0 (2026-12-01)

- Parts and Assembly from Branches: a new command in the Branches window and in the Branch menu of Version History.
  The add-in writes the part file of each selected branch into a folder. Then it makes an assembly with these parts.
  The file names are the branch names, with an optional prefix. The add-in fixes each part at the origin of the assembly.
  Thus each part stays at the place it has in its own file. The project and its branches do not change.
- Fix: SOLIDWORKS can open a document with a short 8.3 path (for example below `%TEMP%`). Then the add-in did not find the
  open document. Restore could write an open file, and a switch could meet locked files. The add-in now compares the full paths.

## 1.2.0 (2026-12-01)

- Save Version on an old version from Version History: the add-in asks for the name of a new branch. It makes the branch
  from that version, switches to it, saves the changed part into the project folder and makes a version on the new branch.
  If the copy has no changes, the add-in makes the branch and opens the file of the new branch.
  For a changed old assembly or drawing, the message tells the steps.
- The copies of old versions keep the project folder and the version ID in a `.source` file.

## 1.1.0 (2026-11-30)

- Branches: make a branch from the current version or from any old version, switch, merge, rename, delete.
  Before git changes the files, the add-in saves and closes the open documents of the project and opens them again after.
- Merge window: if both branches changed the same file, you see the picture of each version and select the version to keep.
- Version tree: one lane for each branch, merge nodes, labels for the branches and the milestones.
- Milestones: a name for a version (a Git tag), for example "submitted".
- Projects: a list of projects in Version History. Add a folder, rename, remove from the list.
- Search in Version History (note, file name, branch, milestone, author, version ID).
- Compare with the Current File: the picture of an old version and of the current file side by side.
- Save a version from Version History: of one file, or of all changed and new files (for example exported STEP or PDF files).
- Version History remembers its place and size. Changed and new files come first in the Now row.
- Send to the Server (all branches and milestones) and Get from the Server (with the merge window for conflicts).
- Settings window: color theme, picture size, versions to show, all branches, note at each save, referenced files,
  warnings, send to the server. Project settings: name, author, server address with a test, history size and clean up, ignore list.
- Dark theme. "Auto" follows the SOLIDWORKS color theme.
- Two new buttons on the Git tab: Branches and Git Settings.
- Installer (Setup.exe) with an entry in Apps and Features, an uninstaller and a silent mode.
- The product name is now "Git for SOLIDWORKS".

## 1.0.0 (2026-11-30)

- Save Version and Save Version with Note: one click saves the document and the files it uses, and makes a Git version.
- Version History with a picture of each file of each version. Double-click opens any version as a read-only copy.
  An old assembly opens with its old parts.
- Restore This Version, Save a Copy As.
- Background send to the remote "origin".
