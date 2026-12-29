// Works out which DLLs to load, and makes the few changes that have to be in the game's own files. No UI in here.
//
// Rules it sticks to:
//   * what is ON is always read back from the game folder, never assumed
//   * DLL mods are never copied into the game folder (GameStarter loads them)
//   * if an ASI loader is installed too, its copies of our mods are moved to
//     Scripts\Active\Disabled so nothing gets loaded twice
//   * original text lines are written to a backup file BEFORE a file is changed
//   * the exe is only patched if it is a release we recognise
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace LswLauncher
{
    public class Engine
    {
        public const string ExeName = "LegoStarwars.exe";
        public string Game;
        public List<Mod> Library = new List<Mod>();
        public List<string> Log = new List<string>();       // what was changed
        public List<string> Warnings = new List<string>();  // what couldn't be

        static readonly Encoding Raw = Encoding.GetEncoding(28591); // byte-for-byte safe

        public string Exe { get { return Path.Combine(Game, ExeName); } }
        string Scripts { get { return Path.Combine(Game, "Scripts"); } }
        public string ActiveDir { get { return Path.Combine(Scripts, "Active"); } }
        public string DisabledDir { get { return Path.Combine(ActiveDir, "Disabled"); } }

        // ------------------------------------------------------------ library

        public List<string> LoadLibrary(IEnumerable<string> modFolders)
        {
            var errors = new List<string>();
            Library.Clear();
            foreach (var root in modFolders.Where(Directory.Exists))
                foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d))
                {
                    if (!File.Exists(Path.Combine(dir, "Meta.ini"))) continue;
                    if (Library.Any(m => m.Id.Equals(Path.GetFileName(dir), StringComparison.OrdinalIgnoreCase))) continue;
                    if (OldLaaMod(dir)) continue;
                    try { Library.Add(Mod.Load(dir)); }
                    catch (Exception e) { errors.Add(Path.GetFileName(dir) + ": " + e.Message); }
                }
            return errors;
        }

        // Versions before 1.6 had the 4GB patch as a mod. It's built in now, so ignore a leftover folder.
        static bool OldLaaMod(string dir)
        {
            try { return Ini.Load(Path.Combine(dir, "Meta.ini")).All("ExePatch").Any(x => x.Get("Type") == "LargeAddressAware"); }
            catch (IOException) { return false; }
        }

        // ------------------------------------------------------ reading state

        static IEnumerable<string> AsiIn(string dir)
        {
            return Directory.GetFiles(dir).Where(f => f.EndsWith(".asi", StringComparison.OrdinalIgnoreCase));
        }

        // Copies an ASI loader would load. It looks in: game folder, Scripts, plugins, and one level below those two.
        IEnumerable<string> LoadedAsi()
        {
            var dirs = new List<string> { Game };
            foreach (var d in new[] { Scripts, Path.Combine(Game, "plugins") })
                if (Directory.Exists(d)) { dirs.Add(d); dirs.AddRange(Directory.GetDirectories(d)); }
            return dirs.SelectMany(AsiIn);
        }

        public static bool WhenMet(string when, Dictionary<string, string> values)
        {
            if (string.IsNullOrEmpty(when)) return true;
            var p = when.Split(':'); string v;
            return p.Length == 2 && values.TryGetValue(p[0].Trim(), out v) && v == p[1].Trim();
        }

        string BackupPath(LinePatch p) { return Path.Combine(Path.Combine(Game, p.Folder.Replace('\\', Path.DirectorySeparatorChar)), p.Backup); }

        // Two patches may share a backup file, so only count the files this one covers.
        static bool Covers(LinePatch p, string name) { return p.Files.Split(';').Any(g => Util.Glob(g.Trim(), name)); }

        bool LineApplied(LinePatch p) { return ReadBackup(BackupPath(p)).Keys.Any(k => Covers(p, k)); }

        static Dictionary<string, object> ReadBackup(string path)
        {
            if (!File.Exists(path)) return new Dictionary<string, object>();
            return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path)) ?? new Dictionary<string, object>();
        }

        // Has this mod changed any of the game's own files?
        public bool HasFileChanges(Mod m)
        {
            if (m.LinePatches.Any(LineApplied)) return true;
            if (m.ExePatches.Count == 0) return false;
            var b = File.ReadAllBytes(Exe);
            var p = PickExePatch(m, b);
            return p != null && ExeState(p, b);
        }

        // Are the game's files already how this mod's tick and settings want them?
        public bool Matches(Mod m, bool on, Dictionary<string, string> values)
        {
            if (LoadedAsi().Any(f => m.Owns(Path.GetFileName(f)))) return false;
            foreach (var p in m.LinePatches)
                if (LineApplied(p) != (on && WhenMet(p.When, values))) return false;
            return m.ExePatches.Count == 0 || HasFileChanges(m) == on;
        }

        // The DLL files to load into the game, in list order.
        public List<string> DllsToLoad(Func<Mod, bool> on, Func<Mod, Dictionary<string, string>> values)
        {
            return Library.Where(on).SelectMany(m => WantedDlls(m, values(m))).ToList();
        }

        List<string> WantedDlls(Mod m, Dictionary<string, string> values)
        {
            var list = new List<string>();
            foreach (var d in m.Dlls.Where(x => WhenMet(x.When, values)))
            {
                var f = m.Resolve(d);
                if (f != null) list.Add(f);
            }
            return list;
        }

        // ---------------------------------------------------------- applying

        // on: mod id -> ticked.  values: mod id -> setting values.
        public void Apply(Func<Mod, bool> on, Func<Mod, Dictionary<string, string>> values)
        {
            Log.Clear(); Warnings.Clear();
            if (!File.Exists(Exe)) throw new FileNotFoundException(ExeName + " wasn't found in " + Game);

            foreach (var f in LoadedAsi().Where(x => Library.Any(m => m.Owns(Path.GetFileName(x)))).ToList()) Shelve(f);
            foreach (var m in Library.Where(on))
                foreach (var d in m.Dlls.Where(d => WhenMet(d.When, values(m)) && m.Resolve(d) == null))
                    Warnings.Add(m.Title + ": " + d.File + " is missing from the mod's folder.");

            foreach (var m in Library)
                foreach (var p in m.LinePatches)
                    if (on(m) && WhenMet(p.When, values(m))) ApplyLines(m, p); else RestoreLines(m, p);

            foreach (var m in Library.Where(x => x.ExePatches.Count > 0)) ApplyExe(m, on(m));
        }

        // Move an .asi out of the loader's reach. An identical copy already there is enough.
        void Shelve(string file)
        {
            Directory.CreateDirectory(DisabledDir);
            Util.MakeWritable(file);
            var name = Path.GetFileNameWithoutExtension(file);
            var target = Path.Combine(DisabledDir, name + ".asi");
            for (int i = 2; File.Exists(target); i++)
            {
                if (Util.SameFile(file, target)) { File.Delete(file); Log.Add("Moved the ASI loader's copy of " + name + " out of the way"); return; }
                target = Path.Combine(DisabledDir, name + " (" + i + ").asi");
            }
            File.Move(file, target);
            Log.Add("Moved the ASI loader's copy of " + name + " out of the way");
        }

        // Same backup files and format as SpeedrunMod-Menu.pyw, so either tool can undo the other.
        void ApplyLines(Mod m, LinePatch p)
        {
            var dir = Path.GetDirectoryName(BackupPath(p));
            if (!Directory.Exists(dir)) { Warnings.Add(m.Title + ": folder not found: " + p.Folder); return; }
            var backup = ReadBackup(BackupPath(p));
            var skip = p.Exclude.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
            var todo = new List<Tuple<string, string[], int>>();
            int seen = 0;

            foreach (var file in Directory.GetFiles(dir).OrderBy(f => f))
            {
                var name = Path.GetFileName(file);
                if (!Covers(p, name) || skip.Any(g => Util.Glob(g, name))) continue;
                seen++;
                if (backup.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
                var lines = File.ReadAllText(file, Raw).Split('\n');
                int hit = -1;
                for (int i = 0; i < (p.FirstLineOnly ? Math.Min(1, lines.Length) : lines.Length) && hit < 0; i++)
                    if (Util.Glob(p.Match, lines[i].Trim())) hit = i;
                if (hit < 0) continue;
                var original = lines[hit].TrimEnd('\r') + (hit < lines.Length - 1 ? "\n" : ""); // last line has no newline
                if (p.FirstLineOnly) backup[name] = original;
                else backup[name] = new Dictionary<string, object> { { "line_index", hit }, { "original_line", original } };
                lines[hit] = p.Replace + (lines[hit].EndsWith("\r") ? "\r" : "");
                todo.Add(Tuple.Create(file, lines, hit));
            }
            if (seen == 0) Warnings.Add(m.Title + ": none of the files to edit were found in " + p.Folder);
            if (todo.Count == 0) return;
            WriteBackup(BackupPath(p), backup);
            foreach (var t in todo) WriteText(t.Item1, string.Join("\n", t.Item2));
            Log.Add(m.Title + ": edited " + todo.Count + (todo.Count == 1 ? " file" : " files") + " in " + p.Folder);
        }

        void RestoreLines(Mod m, LinePatch p)
        {
            var bp = BackupPath(p);
            var backup = ReadBackup(bp);
            if (!backup.Keys.Any(k => Covers(p, k))) return;
            int done = 0;
            foreach (var name in backup.Keys.Where(k => Covers(p, k)).ToList())
            {
                var file = Path.Combine(Path.GetDirectoryName(bp), Path.GetFileName(name));
                if (!File.Exists(file)) { Warnings.Add(m.Title + ": can't restore " + name + ", the file is missing."); continue; }
                int index = 0; string original;
                var entry = backup[name] as Dictionary<string, object>;
                if (entry != null) { index = Convert.ToInt32(entry["line_index"]); original = (string)entry["original_line"]; }
                else original = (string)backup[name];
                original = original.TrimEnd('\r', '\n');

                var lines = File.ReadAllText(file, Raw).Split('\n');
                var now = index < lines.Length ? lines[index].Trim() : null;
                if (now != original.Trim())
                {
                    if (now != p.Replace.Trim()) { Warnings.Add(m.Title + ": " + name + " was edited by something else, so it was left alone."); continue; }
                    lines[index] = original + (lines[index].EndsWith("\r") ? "\r" : "");
                    WriteText(file, string.Join("\n", lines));
                }
                backup.Remove(name);
                done++;
            }
            if (backup.Count == 0) { Util.MakeWritable(bp); File.Delete(bp); } else WriteBackup(bp, backup);
            if (done > 0) Log.Add(m.Title + ": restored " + done + (done == 1 ? " file" : " files") + " in " + p.Folder);
        }

        static void WriteText(string path, string text) { Util.MakeWritable(path); File.WriteAllText(path, text, Raw); }

        static void WriteBackup(string path, Dictionary<string, object> data)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(data));
            if (File.Exists(path)) { Util.MakeWritable(path); File.Delete(path); }
            File.Move(tmp, path);
        }

        // --------------------------------------------------------------- exe

        static long LaaOffset(byte[] b) { return BitConverter.ToUInt32(b, 60) + 22; }

        static bool ExeState(ExePatch p, byte[] b) { return p.Bytes.All(x => b[x.Offset] == x.New); }

        // The 4GB patch: one flag in the exe that lets the game use 4 GB of memory instead of 2 GB.
        public bool HasLaa() { var b = File.ReadAllBytes(Exe); return (b[LaaOffset(b)] & 0x20) != 0; }

        public void SetLaa(bool on)
        {
            var b = File.ReadAllBytes(Exe);
            long o = LaaOffset(b);
            if (((b[o] & 0x20) != 0) == on) return;
            WriteExe(new Dictionary<long, byte> { { o, (byte)(on ? b[o] | 0x20 : b[o] & 0xDF) } });
            Log.Add(on ? "Applied the 4GB patch" : "Removed the 4GB patch");
        }

        void WriteExe(Dictionary<long, byte> edits)
        {
            var safety = Exe + ".launcher-backup";
            // the backup is from before the game was updated: make a new one
            if (File.Exists(safety) && GameUpdate.Needed(safety) && !GameUpdate.Needed(Exe)) { Util.MakeWritable(safety); File.Delete(safety); }
            if (!File.Exists(safety)) File.Copy(Exe, safety);
            Util.MakeWritable(Exe);
            using (var f = new FileStream(Exe, FileMode.Open, FileAccess.Write, FileShare.Read))
                foreach (var e in edits) { f.Position = e.Key; f.WriteByte(e.Value); }
        }

        // Undo every known patch in memory, then check the hash: only a real, known release passes.
        ExePatch PickExePatch(Mod m, byte[] exe)
        {
            foreach (var p in m.ExePatches)
            {
                var b = (byte[])exe.Clone();
                b[LaaOffset(b)] &= 0xDF;
                foreach (var x in Library.SelectMany(l => l.ExePatches).Where(q => q.Sha256 == p.Sha256).SelectMany(q => q.Bytes))
                    if (x.Offset < b.Length && b[x.Offset] == x.New) b[x.Offset] = x.Old;
                using (var sha = SHA256.Create())
                    if (BitConverter.ToString(sha.ComputeHash(b)).Replace("-", "").ToLowerInvariant() == p.Sha256) return p;
            }
            return null;
        }

        void ApplyExe(Mod m, bool on)
        {
            var b = File.ReadAllBytes(Exe);
            var p = PickExePatch(m, b);
            if (p == null) { if (on) Warnings.Add(m.Title + ": this version of " + ExeName + " isn't one the patch supports, so the exe was left alone."); return; }
            if (ExeState(p, b) == on) return;

            var edits = new Dictionary<long, byte>();
            foreach (var x in p.Bytes) edits[x.Offset] = on ? x.New : x.Old;
            WriteExe(edits);
            Log.Add((on ? "Turned on " : "Turned off ") + m.Title);
        }
    }
}
