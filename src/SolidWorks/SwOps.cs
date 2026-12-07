// The SOLIDWORKS part of the add-in: save a version, open an old version, restore a version.
// The calls also work from another process (the live test uses this).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SolidWorksGit
{
    public static class SwDocs
    {
        public static int DocType(string path)
        {
            if (FileKinds.IsPart(path)) return (int)swDocumentTypes_e.swDocPART;
            if (FileKinds.IsAssembly(path)) return (int)swDocumentTypes_e.swDocASSEMBLY;
            if (FileKinds.IsDrawing(path)) return (int)swDocumentTypes_e.swDocDRAWING;
            return (int)swDocumentTypes_e.swDocNONE;
        }

        /// <summary>The paths of the files that a document uses.
        /// search = false gives the paths as the document stores them.
        /// search = true gives the paths where SOLIDWORKS finds the files now.</summary>
        public static List<string> Dependencies(ISldWorks sw, string path, bool traverse, bool search)
        {
            var list = new List<string>();
            var arr = sw.GetDocumentDependencies2(path, traverse, search, false) as object[];
            if (arr == null) return list;
            foreach (object item in arr)
            {
                string s = item as string;
                if (string.IsNullOrEmpty(s) || s.IndexOf('\\') < 0) continue;
                try
                {
                    if (!Path.IsPathRooted(s)) continue;
                }
                catch (ArgumentException) { continue; }
                if (!list.Contains(s, StringComparer.OrdinalIgnoreCase)) list.Add(s);
            }
            return list;
        }

        /// <summary>Files of SOLIDWORKS itself (Toolbox, libraries). The add-in does not warn about them.</summary>
        public static bool IsLibraryFile(string path)
        {
            string p = path.ToLowerInvariant();
            string programData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData).ToLowerInvariant();
            return p.Contains("\\solidworks data\\") || p.StartsWith(programData + "\\") || p.Contains("\\solidworks corp\\");
        }

        /// <summary>The document and the files it uses that are in the repository, as relative paths.</summary>
        public static List<string> ScopeOf(ISldWorks sw, GitRepo repo, string path)
        {
            var rels = new List<string>();
            string main = repo.Rel(path);
            if (main != null) rels.Add(main);
            foreach (string d in Dependencies(sw, path, true, true))
            {
                string r = repo.Rel(d);
                if (r != null && !rels.Contains(r, StringComparer.OrdinalIgnoreCase)) rels.Add(r);
            }
            return rels;
        }
    }

    public static class VersionSaver
    {
        static readonly HashSet<string> warnedOutside = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>True if the document, or a file that it uses and that is in memory, has unsaved changes.</summary>
        static bool NeedsSave(ISldWorks sw, ModelDoc2 doc, List<string> deps)
        {
            if (doc.GetSaveFlag()) return true;
            foreach (string dep in deps)
            {
                var d = sw.GetOpenDocumentByName(dep) as ModelDoc2;
                if (d != null && d.GetSaveFlag()) return true;
            }
            return false;
        }

        /// <summary>Saves the active document and its references, then makes a Git version.
        /// Returns the repository, or null if no version was made.</summary>
        public static GitRepo SaveActive(ISldWorks sw, IUserUi ui, bool withNote, out SaveResult result)
        {
            return SaveDocument(sw, sw.ActiveDoc as ModelDoc2, ui, withNote, out result);
        }

        public static GitRepo SaveDocument(ISldWorks sw, ModelDoc2 doc, IUserUi ui, bool withNote, out SaveResult result)
        {
            result = null;
            withNote = withNote || Settings.Current.AlwaysAskNote;
            if (doc == null)
            {
                ui.Info("Open a part, an assembly, or a drawing. Then click Save Version again.");
                return null;
            }
            string path = doc.GetPathName();
            if (string.IsNullOrEmpty(path))
            {
                ui.Info("Save the document in a folder first (File > Save As). Then click Save Version again.");
                return null;
            }
            if (Paths.IsInVersionCache(path))
                return VersionBrancher.SaveAsNewBranch(sw, doc, ui, withNote, out result);

            string name = Path.GetFileName(path);
            string dir = Path.GetDirectoryName(path);
            string root = GitRepo.FindRoot(dir);
            GitRepo repo;
            if (root == null)
            {
                if (!ui.Ask("This folder has no version history:\n\n" + dir + "\n\n" +
                            "Make a version history (a Git repository) in this folder?\n" +
                            "Versions of all SOLIDWORKS files in this folder and its subfolders go into it."))
                    return null;
                repo = GitRepo.Init(dir);
            }
            else
            {
                repo = new GitRepo(root);
            }
            if (repo.MergeInProgress())
            {
                ui.Info("A merge is not finished in this project. Open Version History, then Branch > Continue Open Merge or Cancel Open Merge.");
                return null;
            }

            string note = null;
            if (withNote)
            {
                note = ui.AskNote(name);
                if (note == null) return null;
            }

            // SOLIDWORKS writes the file again on each Save3, also without changes, and the bytes change.
            // Thus save only if the document or a file that it uses has changes in memory.
            List<string> deps = SwDocs.Dependencies(sw, path, true, true);
            if (NeedsSave(sw, doc, deps))
            {
                int errors = 0, warnings = 0;
                int options = (int)(swSaveAsOptions_e.swSaveAsOptions_Silent | swSaveAsOptions_e.swSaveAsOptions_SaveReferenced);
                if (!doc.Save3(options, ref errors, ref warnings))
                {
                    ui.Error("SOLIDWORKS cannot save " + name + " (error code " + errors + "). The add-in did not make a version.");
                    return null;
                }
                // The saved document can use new files (for example, a part that the user added to the assembly).
                deps = SwDocs.Dependencies(sw, path, true, true);
            }

            var rels = new List<string>();
            var outside = new List<string>();
            var files = new List<string> { path };
            if (Settings.Current.IncludeReferences) files.AddRange(deps.Where(File.Exists));
            foreach (string f in files)
            {
                string rel = repo.Rel(f);
                if (rel != null)
                {
                    if (!rels.Contains(rel, StringComparer.OrdinalIgnoreCase)) rels.Add(rel);
                }
                else if (!SwDocs.IsLibraryFile(f) && !outside.Contains(f, StringComparer.OrdinalIgnoreCase))
                {
                    outside.Add(f);
                }
            }

            result = repo.SaveVersion(rels, repo.Rel(path), note);
            if (result.NoChange)
            {
                ui.Info("Nothing changed since the last version of " + name + ". The add-in did not make a new version.");
                return repo;
            }
            ui.Status("Git: version " + result.Hash + " saved: " + result.Subject);

            Settings.Current.Touch(repo.Root);
            if (outside.Count > 0 && Settings.Current.WarnOutside && warnedOutside.Add(path))
            {
                string list = string.Join("\n", outside.Take(8));
                if (outside.Count > 8) list += "\n... and " + (outside.Count - 8) + " more";
                ui.Warn("Version " + result.Hash + " is saved. But " + name + " uses files that are outside the folder of the version history. " +
                        "The version does not include them:\n\n" + list + "\n\n" +
                        "To include them, move them into this folder and update the references (File > Pack and Go):\n" + repo.Root +
                        "\n\nThe add-in shows this message one time for each document until SOLIDWORKS starts again.");
            }
            return repo;
        }
    }

    /// <summary>Save Version on an old version from Version History. The copy is read-only, thus the add-in
    /// offers a new branch from that version: it makes the branch, switches to it, saves the changed document
    /// into the project folder and makes a version on the new branch.</summary>
    public static class VersionBrancher
    {
        public static GitRepo SaveAsNewBranch(ISldWorks sw, ModelDoc2 doc, IUserUi ui, bool withNote, out SaveResult result)
        {
            result = null;
            string path = doc.GetPathName();
            string copyName = Path.GetFileName(path);
            var known = Settings.Current.Projects.Select(p => p.Path).ToList();
            if (!string.IsNullOrEmpty(Settings.Current.LastProject)) known.Add(Settings.Current.LastProject);
            VersionCopy copy = VersionCopy.Identify(path, known);
            if (copy == null)
            {
                ui.Info("This document is an old version from Version History. It is read-only.\n\n" +
                        "The add-in cannot find the project of this version. To make it the current file, open Version History, " +
                        "right-click the version, and click Restore This Version.");
                return null;
            }

            var repo = new GitRepo(copy.Root);
            string name = FileKinds.NameOf(copy.Rel);
            bool changed = doc.GetSaveFlag();
            if (changed && !FileKinds.IsPart(copy.Rel))
            {
                ui.Info(copyName + " is version " + copy.Short + " of " + name + " from Version History. It is read-only.\n\n" +
                        "The add-in can keep the changes of an old part, but not of an old assembly or drawing. " +
                        "Close this document without saving. Then open Version History, right-click the version, and click New Branch from This Version. " +
                        "Then open " + name + " from the project folder and do the changes again.");
                return null;
            }
            if (repo.MergeInProgress())
            {
                ui.Info("A merge is not finished in this project. Open Version History, then Branch > Continue Open Merge or Cancel Open Merge.");
                return null;
            }

            string text = copyName + " is version " + copy.Short + " of " + name + " from Version History. It is read-only.\n\n" +
                (changed
                    ? "To keep your changes, the add-in makes a new branch from this version and switches to it. " +
                      "Then it saves the document as " + name + " in the project folder and makes a version on the new branch."
                    : "The add-in can make a new branch from this version and switch to it. Then it opens " + name + " from the project folder.") +
                "\n\nName of the new branch:";
            string suggestion = repo.SuggestBranchName(Path.GetFileNameWithoutExtension(name) + "-" + copy.Short);
            string branch = ui.AskText("New Branch from an Old Version", text, suggestion, repo.CheckNewBranchName);
            if (branch == null) return null;
            branch = branch.Trim();
            string note = null;
            if (changed && withNote)
            {
                note = ui.AskNote(name);
                if (note == null) return null;
            }

            // Git changes the files: close the documents of the project. The copy is not in the project, it stays open.
            List<string> reopen;
            if (!VersionOpener.CloseProjectDocuments(sw, repo, ui, out reopen)) return null;
            string target = repo.Full(copy.Rel);
            try
            {
                List<string> pending = repo.ChangedTrackedFiles();
                if (pending.Count > 0)
                {
                    string current = repo.CurrentBranch() ?? "HEAD";
                    string names = string.Join("\n", pending.Take(10)) + (pending.Count > 10 ? "\n..." : "");
                    if (!ui.Ask("These files have changes that are not in a version:\n\n" + names + "\n\n" +
                                "Save them as a version on branch '" + current + "' before you switch to branch '" + branch + "'?\n" +
                                "If you click No, nothing changes."))
                        return null;
                    repo.SaveAllChanges("Save the changes before: make branch '" + branch + "'");
                }
                repo.CreateBranch(branch, copy.Commit);
                try
                {
                    repo.SwitchBranch(branch);
                }
                catch (Exception)
                {
                    // For example, a file that git does not track is in the way. Remove the new branch again.
                    repo.DeleteBranch(branch, true);
                    throw;
                }
                // The file of the new branch opens last, so it is the active document.
                reopen.RemoveAll(p => VersionOpener.SamePath(p, target));
                reopen.Add(target);

                if (!changed)
                {
                    sw.CloseDoc(doc.GetTitle());
                    ui.Status("Git: branch '" + branch + "' starts from version " + copy.Short + ". " + name + " is open from the project folder.");
                    return repo;
                }

                // Git wrote the file of the version. Remove it, so that Save As does not ask to replace it.
                // If Save As fails, git writes the file again.
                try { if (File.Exists(target)) File.Delete(target); }
                catch (Exception ex) { Paths.Log("Delete before Save As: " + ex.Message); }
                int errors = 0, warnings = 0;
                bool saved = doc.Extension.SaveAs3(target, (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                    (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, null, ref errors, ref warnings);
                if (!saved || !VersionOpener.SamePath(doc.GetPathName(), target))
                {
                    if (!File.Exists(target)) repo.MustRun(new[] { "checkout", "--", copy.Rel });
                    reopen.Remove(target);
                    ui.Error("Branch '" + branch + "' is made from version " + copy.Short + ", but SOLIDWORKS cannot save " + copyName +
                             " as " + target + " (error code " + errors + ").\n\n" +
                             "Your changes are still in the open document. Save them with File > Save As into the project folder, then click Save Version.");
                    return repo;
                }
                // SOLIDWORKS can keep the read-only state of the copy. Then the add-in opens the saved file again (see reopen).
                if (doc.IsOpenedReadOnly()) sw.CloseDoc(doc.GetTitle());

                var rels = new List<string> { copy.Rel };
                if (Settings.Current.IncludeReferences)
                {
                    foreach (string d in SwDocs.Dependencies(sw, target, true, true))
                    {
                        string r = repo.Rel(d);
                        if (r != null && File.Exists(d) && !rels.Contains(r, StringComparer.OrdinalIgnoreCase)) rels.Add(r);
                    }
                }
                if (string.IsNullOrEmpty(note)) note = "new branch from version " + copy.Short;
                result = repo.SaveVersion(rels, copy.Rel, note);
                Settings.Current.Touch(repo.Root);
                ui.Status(result.NoChange
                    ? "Git: branch '" + branch + "' starts from version " + copy.Short + ". The file did not change."
                    : "Git: branch '" + branch + "' starts from version " + copy.Short + ". Version " + result.Hash + " saved: " + result.Subject);
                return repo;
            }
            finally
            {
                VersionOpener.ReopenDocuments(sw, reopen);
            }
        }
    }

    public static class VersionOpener
    {
        /// <summary>The folder for the files of one commit in the version cache.</summary>
        public static string CommitFolder(GitRepo repo, string commit)
        {
            return Path.Combine(Paths.Versions, Paths.RepoKey(repo.Root), commit.Substring(0, 7));
        }

        /// <summary>Writes the old version of rel (and, for an assembly or a drawing, all SOLIDWORKS files of
        /// the commit) into the version cache. The copies get the name "name@hash", and the references of the
        /// copied assemblies and drawings go to the copies. Returns the path of the copy of rel.</summary>
        public static string Extract(ISldWorks sw, GitRepo repo, string commit, string rel)
        {
            string shortHash = commit.Substring(0, 7);
            string dir = CommitFolder(repo, commit);
            string target = CopyPath(dir, rel, shortHash);
            bool withReferences = FileKinds.IsAssembly(rel) || FileKinds.IsDrawing(rel);
            string complete = Path.Combine(dir, ".complete");
            // Save Version on a copy finds the project and the version with this file.
            VersionCopy.WriteSource(dir, repo.Root, commit);

            if (!withReferences)
            {
                if (!File.Exists(target))
                {
                    string sha = repo.BlobOf(commit, rel);
                    if (sha == null) throw new GitException("Version " + shortHash + " does not have the file " + rel + ".");
                    WriteCopy(repo, sha, target);
                }
                return target;
            }
            if (File.Exists(complete) && File.Exists(target)) return target;

            var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (TreeEntry t in repo.ListTree(commit))
            {
                if (!FileKinds.IsSolidWorks(t.Path)) continue;
                string copy = CopyPath(dir, t.Path, shortHash);
                if (!File.Exists(copy)) WriteCopy(repo, t.Sha, copy);
                copies[t.Path] = copy;
            }
            if (!copies.ContainsKey(rel)) throw new GitException("Version " + shortHash + " does not have the file " + rel + ".");

            foreach (var kv in copies)
            {
                if (FileKinds.IsAssembly(kv.Key) || FileKinds.IsDrawing(kv.Key))
                    FixReferences(sw, kv.Value, copies);
            }
            foreach (string copy in copies.Values)
            {
                try { File.SetAttributes(copy, File.GetAttributes(copy) | FileAttributes.ReadOnly); }
                catch (Exception) { }
            }
            File.WriteAllText(complete, commit);
            return target;
        }

        static string CopyPath(string dir, string rel, string shortHash)
        {
            return Path.Combine(dir, FileKinds.VersionName(rel, shortHash).Replace('/', '\\'));
        }

        static void WriteCopy(GitRepo repo, string sha, string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string tmp = target + ".part";
            File.WriteAllBytes(tmp, repo.ReadBlob(sha));
            if (File.Exists(target)) File.Delete(target);
            File.Move(tmp, target);
        }

        /// <summary>Points each reference of a copied document to the copy of the same file.</summary>
        static void FixReferences(ISldWorks sw, string doc, Dictionary<string, string> copies)
        {
            foreach (string reference in SwDocs.Dependencies(sw, doc, false, false))
            {
                string copy = VersionFiles.FindCopy(reference, copies);
                if (copy == null || string.Equals(copy, reference, StringComparison.OrdinalIgnoreCase)) continue;
                if (!sw.ReplaceReferencedDocument(doc, reference, copy))
                    Paths.Log("ReplaceReferencedDocument failed: " + doc + " | " + reference + " -> " + copy);
            }
        }

        public static void OpenVersion(ISldWorks sw, GitRepo repo, string commit, string rel)
        {
            string copy = Extract(sw, repo, commit, rel);
            OpenFile(sw, copy, true);
        }

        /// <summary>Opens a file. SOLIDWORKS opens its own files, Windows opens the other files.</summary>
        public static ModelDoc2 OpenFile(ISldWorks sw, string path, bool readOnly)
        {
            int type = SwDocs.DocType(path);
            if (type == (int)swDocumentTypes_e.swDocNONE)
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                return null;
            }
            int options = (int)swOpenDocOptions_e.swOpenDocOptions_Silent;
            if (readOnly) options |= (int)swOpenDocOptions_e.swOpenDocOptions_ReadOnly;
            int errors = 0, warnings = 0;
            ModelDoc2 doc = sw.OpenDoc6(path, type, options, "", ref errors, ref warnings);
            if (doc == null)
                throw new InvalidOperationException("SOLIDWORKS cannot open " + Path.GetFileName(path) + " (error code " + errors + ").");
            int activateErrors = 0;
            sw.ActivateDoc3(doc.GetTitle(), false, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activateErrors);
            return doc;
        }

        /// <summary>The full path with long names. SOLIDWORKS keeps a document path in the form that it gets, also with
        /// short 8.3 names (ABCDEF~1). Thus the add-in compares full paths.</summary>
        public static string FullPath(string path)
        {
            try { return Path.GetFullPath(path).TrimEnd('\\'); }
            catch (Exception) { return path; }
        }

        public static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(FullPath(a), FullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The document of a file if SOLIDWORKS has it in memory, else null.</summary>
        public static ModelDoc2 OpenDocument(ISldWorks sw, string path)
        {
            var d = sw.GetOpenDocumentByName(path) as ModelDoc2;
            if (d != null) return d;
            foreach (object o in sw.GetDocuments() as object[] ?? new object[0])
            {
                try
                {
                    var m = o as ModelDoc2;
                    if (m != null && SamePath(m.GetPathName(), path)) return m;
                }
                catch (Exception) { }   // a document object can become invalid (0x80010114)
            }
            return null;
        }

        /// <summary>The path of an open document with one of these file names (in any folder), or null.
        /// SOLIDWORKS cannot open two documents with the same file name.</summary>
        public static string OpenDocumentNamed(ISldWorks sw, IEnumerable<string> fileNames)
        {
            var names = new HashSet<string>(fileNames, StringComparer.OrdinalIgnoreCase);
            foreach (object o in sw.GetDocuments() as object[] ?? new object[0])
            {
                try
                {
                    var m = o as ModelDoc2;
                    string p = m != null ? m.GetPathName() : null;
                    if (!string.IsNullOrEmpty(p) && names.Contains(Path.GetFileName(p))) return p;
                }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>The documents in memory whose files are in the folder (also components without a window).</summary>
        public static List<ModelDoc2> DocumentsIn(ISldWorks sw, string root)
        {
            var list = new List<ModelDoc2>();
            var docs = sw.GetDocuments() as object[];
            if (docs == null) return list;
            string rootFull = FullPath(root);
            foreach (object o in docs)
            {
                var d = o as ModelDoc2;
                if (d == null) continue;
                string p = d.GetPathName();
                if (!string.IsNullOrEmpty(p) && FullPath(p).StartsWith(rootFull + "\\", StringComparison.OrdinalIgnoreCase)) list.Add(d);
            }
            return list;
        }

        /// <summary>Saves and closes the documents of the project, so that git can change the files.
        /// reopen gets the documents with a window; the active document is last.</summary>
        public static bool CloseProjectDocuments(ISldWorks sw, GitRepo repo, IUserUi ui, out List<string> reopen)
        {
            reopen = new List<string>();
            List<ModelDoc2> docs = DocumentsIn(sw, repo.Root);
            if (docs.Count == 0) return true;
            var active = sw.ActiveDoc as ModelDoc2;
            string activePath = active != null ? active.GetPathName() : null;
            var shown = docs.Where(d => d.Visible).ToList();
            string names = string.Join("\n", (shown.Count > 0 ? shown : docs).Select(d => Path.GetFileName(d.GetPathName())).Take(12));
            if (!ui.Ask("SOLIDWORKS must close the documents of this project before Git changes the files:\n\n" + names + "\n\n" +
                        "Close them now? The add-in saves the unsaved changes first, and opens the documents again after the change."))
                return false;
            foreach (ModelDoc2 d in docs)
            {
                if (!d.GetSaveFlag()) continue;
                int e = 0, w = 0;
                if (!d.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref e, ref w))
                {
                    ui.Error("SOLIDWORKS cannot save " + Path.GetFileName(d.GetPathName()) + " (error code " + e + "). Nothing changed.");
                    return false;
                }
            }
            foreach (ModelDoc2 d in shown)
            {
                string p = d.GetPathName();
                if (!string.Equals(p, activePath, StringComparison.OrdinalIgnoreCase)) reopen.Add(p);
            }
            if (activePath != null && shown.Any(d => string.Equals(d.GetPathName(), activePath, StringComparison.OrdinalIgnoreCase)))
                reopen.Add(activePath);
            // Close the drawings and assemblies first: their components then leave the memory with them.
            foreach (int pass in new[] { 0, 1 })
            {
                foreach (ModelDoc2 d in DocumentsIn(sw, repo.Root))
                {
                    bool top = d.GetType() != (int)swDocumentTypes_e.swDocPART;
                    if ((pass == 0) == top) sw.CloseDoc(d.GetTitle());
                }
            }
            List<ModelDoc2> left = DocumentsIn(sw, repo.Root);
            if (left.Count > 0)
            {
                ui.Error("These files are still open in SOLIDWORKS, probably in a document of another folder:\n\n" +
                         string.Join("\n", left.Select(d => d.GetPathName()).Take(8)) + "\n\nClose that document, then try again.");
                return false;
            }
            return true;
        }

        public static void ReopenDocuments(ISldWorks sw, List<string> paths)
        {
            if (paths == null) return;
            foreach (string p in paths)
            {
                if (!File.Exists(p)) continue;
                try { OpenFile(sw, p, false); }
                catch (Exception ex) { Paths.Log("Reopen " + p + ": " + ex.Message); }
            }
        }

        /// <summary>Makes an old version the current file. First it saves the current file as a version.</summary>
        public static bool Restore(ISldWorks sw, GitRepo repo, IUserUi ui, CommitInfo commit, FileChange file)
        {
            return VersionFiles.Restore(repo, ui, commit, file, p => sw != null && OpenDocument(sw, p) != null);
        }
    }

    /// <summary>Makes an assembly from part files: each part at the origin of the assembly, fixed.
    /// The parts of the branches are versions of the same part, thus each part keeps the place it has in its own file.</summary>
    public static class AssemblyMaker
    {
        /// <summary>Makes and saves the assembly. It stays open. Returns null, or the reason of a failure.</summary>
        public static string Make(ISldWorks sw, string assemblyPath, IList<string> parts)
        {
            string tpl = sw.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplateAssembly);
            if (string.IsNullOrEmpty(tpl) || !File.Exists(tpl))
                return "SOLIDWORKS has no default assembly template. Set it in Tools > Options > System Options > Default Templates.";
            var m = sw.NewDocument(tpl, 0, 0, 0) as ModelDoc2;
            if (m == null) return "SOLIDWORKS cannot make a new assembly from the template " + tpl + ".";
            var asm = (AssemblyDoc)m;
            var transforms = new List<double>();
            foreach (string p in parts) transforms.AddRange(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 });
            // AddComponents3 also works in an assembly without a window (AddComponent5 does not).
            var added = asm.AddComponents3(parts.ToArray(), transforms.ToArray(), parts.Select(p => "").ToArray()) as object[];
            if (added == null || added.Length != parts.Count)
            {
                sw.CloseDoc(m.GetTitle());
                return "SOLIDWORKS cannot add the parts to the new assembly.";
            }
            m.ClearSelection2(true);
            foreach (object o in added)
            {
                var c = o as Component2;
                if (c != null) c.Select4(true, null, false);
            }
            asm.FixComponent();
            m.ClearSelection2(true);
            m.EditRebuild3();
            try
            {
                m.ShowNamedView2("*Isometric", (int)swStandardViews_e.swIsometricView);
                m.ViewZoomtofit2();
            }
            catch (Exception) { }   // no window (the live test): no view
            int errors = 0, warnings = 0;
            if (!m.Extension.SaveAs3(assemblyPath, (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                    (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, null, ref errors, ref warnings))
                return "SOLIDWORKS cannot save the assembly as " + assemblyPath + " (error code " + errors + "). The new assembly stays open.";
            return null;
        }
    }

    /// <summary>After a branch gets a new version: writes the new part into the folders of the assemblies from branches.
    /// A part file that SOLIDWORKS has open gets the new version, and SOLIDWORKS loads it again.</summary>
    public static class AssemblySync
    {
        // The warning comes one time for each part file and version.
        static readonly HashSet<string> warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static void Run(ISldWorks sw, GitRepo repo, IUserUi ui)
        {
            List<AssemblyLink> stale;
            try { stale = AssemblyLinks.Stale(repo); }
            catch (Exception ex)
            {
                Paths.Log("Assembly links: " + ex.Message);
                return;
            }
            if (stale.Count == 0) return;
            var updated = new List<string>();
            var kept = new List<string>();
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (AssemblyLink l in stale)
            {
                string name = Path.GetFileName(l.Path);
                try
                {
                    if (AssemblyLinks.Update(repo, l, (path, bytes) => WritePart(sw, path, bytes)))
                    {
                        updated.Add(name);
                        folders.Add(Path.GetDirectoryName(l.Path));
                    }
                    else if (warned.Add(l.Path + "|" + l.Blob)) kept.Add(l.Path);
                }
                catch (Exception ex)
                {
                    Paths.Log("Update " + l.Path + ": " + ex);
                    if (warned.Add(l.Path + "|" + l.Blob)) kept.Add(l.Path);
                }
            }
            // The open assemblies of these folders show the new parts.
            foreach (string folder in folders)
            {
                foreach (ModelDoc2 d in VersionOpener.DocumentsIn(sw, folder))
                {
                    try { if (d.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY) d.ForceRebuild3(false); }
                    catch (Exception ex) { Paths.Log("Rebuild: " + ex.Message); }
                }
            }
            if (updated.Count > 0)
                ui.Status("Git: the assembly from branches has the new version of " + string.Join(", ", updated) + ".");
            if (kept.Count > 0)
                ui.Warn("The branches have new versions of these parts, but the add-in did not write them into the folder of the assembly:\n\n" +
                        string.Join("\n", kept.Take(8)) + (kept.Count > 8 ? "\n..." : "") + "\n\n" +
                        "SOLIDWORKS has unsaved changes in the part, or the file is locked. " +
                        "Close the part without saving, then click Save Version again. Or make the parts again with Parts and Assembly from Branches.");
        }

        /// <summary>Returns false if SOLIDWORKS has unsaved changes in the part: they stay.</summary>
        static bool WritePart(ISldWorks sw, string path, byte[] bytes)
        {
            ModelDoc2 d = VersionOpener.OpenDocument(sw, path);
            if (d == null) return AssemblyLinks.WriteFile(path, bytes);
            if (d.GetSaveFlag()) return false;
            d.ForceReleaseLocks();
            try
            {
                AssemblyLinks.WriteFile(path, bytes);
            }
            finally
            {
                // Also after a failed write: SOLIDWORKS locks the file again.
                int error = d.ReloadOrReplace(false, path, true);
                if (error != 0) Paths.Log("Reload " + path + ": error " + error);
            }
            return true;
        }
    }
}
