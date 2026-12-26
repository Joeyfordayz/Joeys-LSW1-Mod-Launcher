// Adds .asi, .dll and .zip files (or mod folders) to the Mods folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace LswLauncher
{
    public static class Installer
    {
        static readonly string[] NotMods = { "dinput8.dll", "d3d9.dll", "d3d8.dll", "ddraw.dll", "dxgi.dll", "binkw32.dll", "specialk32.dll", "specialk64.dll" };

        // Returns one message per thing that happened.
        public static List<string> Install(Session s, string path)
        {
            if (Directory.Exists(path)) return FromFolder(s, path);
            if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return AddDlls(s, new List<string> { path }, null);

            var tmp = Path.Combine(Path.GetTempPath(), "LSWModLauncher-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try { Extract(path, tmp); return FromFolder(s, tmp); }
            finally { Directory.Delete(tmp, true); }
        }

        static void Extract(string zip, string dest)
        {
            var root = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
            using (var z = new ZipArchive(File.OpenRead(zip), ZipArchiveMode.Read))
                foreach (var e in z.Entries)
                {
                    var target = Path.GetFullPath(Path.Combine(dest, e.FullName.Replace('\\', '/')));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("This zip tries to write outside its own folder, so it wasn't installed.");
                    if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (var i = e.Open()) using (var o = File.Create(target)) i.CopyTo(o);
                }
        }

        static List<string> FromFolder(Session s, string dir)
        {
            var metas = Directory.GetFiles(dir, "Meta.ini", SearchOption.AllDirectories);
            if (metas.Length == 0)
                return AddDlls(s, Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".asi", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToList(), dir);

            var done = new List<string>();
            foreach (var meta in metas)
            {
                var src = Path.GetDirectoryName(meta);
                var mod = Mod.Load(src); // throws with a reason if it is broken
                var id = Util.SamePath(src, dir) && dir.StartsWith(Path.GetTempPath()) ? Clean(mod.Title) : Path.GetFileName(src);
                var dest = Path.Combine(s.ModsDir, id);
                bool had = Directory.Exists(dest);
                if (had && Util.SamePath(src, dest)) continue;
                foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    var t = Path.Combine(dest, f.Substring(src.Length).TrimStart('\\', '/'));
                    Directory.CreateDirectory(Path.GetDirectoryName(t));
                    Put(f, t);
                }
                done.Add((had ? "Updated " : "Added ") + mod.Title);
            }
            return done;
        }

        static List<string> AddDlls(Session s, List<string> files, string root)
        {
            var done = new List<string>();
            files = files.Where(f => !NotMods.Contains(Path.GetFileName(f).ToLowerInvariant())).ToList();
            // .asi and .dll with the same name are the same mod; take the .asi
            files = files.GroupBy(f => Path.ChangeExtension(f, null).ToLowerInvariant())
                .Select(g => g.OrderBy(f => f.EndsWith(".asi", StringComparison.OrdinalIgnoreCase) ? 0 : 1).First()).ToList();
            // several versions of one file in the same zip: keep the newest folder's
            if (root != null)
                files = files.GroupBy(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant())
                    .Select(g => g.OrderByDescending(f => f, new NaturalOrder()).First()).ToList();
            if (files.Count == 0) throw new InvalidDataException("There's no .asi or .dll mod in there.");

            foreach (var f in files)
            {
                var name = Path.GetFileName(f);
                if (!Util.Is32BitDll(f)) { done.Add("Skipped " + name + ": it isn't a 32-bit DLL, so the game can't load it"); continue; }
                var asi = Path.GetFileNameWithoutExtension(name) + ".asi";
                var owner = s.Engine.Library.FirstOrDefault(m => m.Dlls.Any(d => Util.Glob(d.File, asi)));
                var older = owner == null ? s.Engine.Library.FirstOrDefault(m => m.Owns(name)) : null;
                if (older != null) { done.Add("Skipped " + name + ": it's an older build of " + older.Title); continue; }
                if (owner != null)
                {
                    var target = Path.Combine(owner.Dir, asi);
                    var have = owner.Resolve(owner.Dlls.First(d => Util.Glob(d.File, asi)));
                    if (have != null && new NaturalOrder().Compare(asi, Path.GetFileName(have)) < 0)
                    { done.Add("Skipped " + name + ": " + owner.Title + " already has a newer one (" + Path.GetFileNameWithoutExtension(have) + ")"); continue; }
                    if (File.Exists(target) && Util.SameFile(f, target)) { done.Add(owner.Title + " already has " + name); continue; }
                    Put(f, target);
                    done.Add("Updated " + owner.Title + " with " + name);
                    continue;
                }
                var title = Path.GetFileNameWithoutExtension(name);
                var dir = Path.Combine(s.ModsDir, Clean(title));
                Directory.CreateDirectory(dir);
                Put(f, Path.Combine(dir, title + ".asi"));
                File.WriteAllLines(Path.Combine(dir, "Meta.ini"), new[] {
                    "[Miscellaneous]", "Title=" + title, "Author=", "Version=", "Category=Other",
                    "Description=No description yet. Right-click the mod and choose Open mod folder, then edit Meta.ini.", "",
                    "[Dll]", "File=" + title + ".asi" });
                done.Add("Added " + title);
            }
            return done;
        }

        // Overwrite, keeping the previous file as .old
        static void Put(string src, string dest)
        {
            if (File.Exists(dest))
            {
                if (Util.SamePath(src, dest) || Util.SameFile(src, dest)) return;
                Util.MakeWritable(dest);
                if (File.Exists(dest + ".old")) File.Delete(dest + ".old");
                File.Move(dest, dest + ".old");
            }
            File.Copy(src, dest);
        }

        static string Clean(string n)
        {
            foreach (var c in Path.GetInvalidFileNameChars().Concat("[]=:")) n = n.Replace(c, '_');
            return n.Trim(' ', '.');
        }
    }
}
