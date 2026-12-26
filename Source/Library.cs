// Reads the Mods folder. Every mod is a folder with a Meta.ini in it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LswLauncher
{
    // ---- tiny INI reader that keeps repeated sections and repeated keys ----
    public class IniSection
    {
        public string Name;
        public List<KeyValuePair<string, string>> Items = new List<KeyValuePair<string, string>>();
        public string Get(string key, string fallback)
        {
            foreach (var kv in Items)
                if (kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return fallback;
        }
        public string Get(string key) { return Get(key, ""); }
        public List<string> All(string key)
        {
            return Items.Where(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Value).ToList();
        }
        public void Set(string key, string value)
        {
            Items.RemoveAll(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            Items.Add(new KeyValuePair<string, string>(key, value));
        }
    }

    public class Ini
    {
        public List<IniSection> Sections = new List<IniSection>();

        public static Ini Load(string path)
        {
            var ini = new Ini();
            IniSection cur = null;
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                if (line[0] == '[' && line.EndsWith("]"))
                {
                    cur = new IniSection { Name = line.Substring(1, line.Length - 2).Trim() };
                    ini.Sections.Add(cur);
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq < 1 || cur == null) continue;
                cur.Items.Add(new KeyValuePair<string, string>(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim()));
            }
            return ini;
        }

        public IEnumerable<IniSection> All(string name)
        {
            return Sections.Where(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        public IniSection One(string name)
        {
            var s = All(name).FirstOrDefault();
            if (s == null) { s = new IniSection { Name = name }; Sections.Add(s); }
            return s;
        }

        public void Save(string path)
        {
            var sb = new StringBuilder();
            foreach (var s in Sections)
            {
                sb.AppendLine("[" + s.Name + "]");
                foreach (var kv in s.Items) sb.AppendLine(kv.Key + "=" + kv.Value);
                sb.AppendLine();
            }
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }
    }

    // ---- what a mod can contain ----
    public class ModOption { public string Value; public string Text; }

    public class ModSetting
    {
        public string Name, Title, Description, Default;
        public string DescriptionWhen;   // only show the description while this option is picked (empty = always)
        public List<ModOption> Options = new List<ModOption>();
    }

    public class ModDll
    {
        public string File;       // file name in the mod's folder, * allowed (newest version wins)
        public string When;       // "Setting:Value" or empty
        public string Replaces;   // other file names that are older/alternate builds of this mod
    }

    public class LinePatch
    {
        public string Folder, Files, Exclude, Match, Replace, Backup, When;
        public bool FirstLineOnly;
    }

    public class ExePatch
    {
        public string Sha256;
        public List<ExeByte> Bytes = new List<ExeByte>();
    }
    public class ExeByte { public long Offset; public byte Old, New; }

    // An option of the launcher's own Core\LSWDisplay.dll, passed on in an environment variable
    public class CoreOption { public string Variable, Setting, Value; }   // the value comes from a setting, or is always the same

    public class Mod
    {
        public string Id, Dir, Title, Author, Version, Category, Description, Website, Note;   // Note: shown in red under the description
        public bool DefaultOn;    // ticked on a fresh install
        public List<ModSetting> Settings = new List<ModSetting>();
        public List<ModDll> Dlls = new List<ModDll>();
        public List<LinePatch> LinePatches = new List<LinePatch>();
        public List<ExePatch> ExePatches = new List<ExePatch>();
        public List<CoreOption> CoreOptions = new List<CoreOption>();

        public static Mod Load(string dir)
        {
            var ini = Ini.Load(Path.Combine(dir, "Meta.ini"));
            var misc = ini.One("Miscellaneous");
            var m = new Mod
            {
                Id = Path.GetFileName(dir),
                Dir = dir,
                Title = misc.Get("Title", Path.GetFileName(dir)),
                Author = misc.Get("Author"),
                Version = misc.Get("Version"),
                Category = misc.Get("Category", "Other"),
                Website = misc.Get("Website"),
                Note = misc.Get("Note"),
                DefaultOn = misc.Get("DefaultOn").Equals("true", StringComparison.OrdinalIgnoreCase),
                Description = misc.Get("Description").Replace("\\n", "\r\n")
            };
            foreach (var s in ini.All("Setting"))
            {
                var set = new ModSetting { Name = s.Get("Name"), Title = s.Get("Title", s.Get("Name")), Description = s.Get("Description"), DescriptionWhen = s.Get("DescriptionWhen"), Default = s.Get("Default") };
                foreach (var o in s.All("Option"))
                {
                    int bar = o.IndexOf('|');
                    set.Options.Add(bar < 0 ? new ModOption { Value = o, Text = o }
                                            : new ModOption { Value = o.Substring(0, bar).Trim(), Text = o.Substring(bar + 1).Trim() });
                }
                if (set.Name.Length == 0 || set.Options.Count == 0) throw new InvalidDataException("A [Setting] needs a Name and at least one Option.");
                if (!set.Options.Any(o => o.Value == set.Default)) set.Default = set.Options[0].Value;
                m.Settings.Add(set);
            }
            foreach (var s in ini.All("Dll"))
            {
                var d = new ModDll { File = s.Get("File"), When = s.Get("When"), Replaces = s.Get("Replaces") };
                if (d.File.Length == 0 || d.File.IndexOfAny(new[] { '\\', '/', ':' }) >= 0)
                    throw new InvalidDataException("[Dll] File must be a plain file name.");
                m.Dlls.Add(d);
            }
            foreach (var s in ini.All("Core"))
            {
                var o = new CoreOption { Variable = s.Get("Variable"), Setting = s.Get("Setting"), Value = s.Get("Value") };
                if (!Regex.IsMatch(o.Variable, "^LSW_[A-Z]+$") || (o.Setting.Length > 0 ? !m.Settings.Any(x => x.Name == o.Setting) : o.Value.Length == 0))
                    throw new InvalidDataException("[Core] needs a Variable starting with LSW_ and either a Value or the Name of a [Setting].");
                m.CoreOptions.Add(o);
            }
            foreach (var s in ini.All("LinePatch"))
            {
                var p = new LinePatch
                {
                    Folder = s.Get("Folder"), Files = s.Get("Files"), Exclude = s.Get("Exclude"), Match = s.Get("Match"),
                    Replace = s.Get("Replace"), Backup = s.Get("Backup"), When = s.Get("When"),
                    FirstLineOnly = s.Get("FirstLineOnly").Equals("true", StringComparison.OrdinalIgnoreCase)
                };
                if (p.Folder.Split('\\', '/').Contains("..") || p.Folder.Contains(":") || p.Folder.StartsWith("\\") || p.Folder.StartsWith("/"))
                    throw new InvalidDataException("[LinePatch] Folder must be inside the game folder.");
                if ((p.Files + p.Backup).IndexOfAny(new[] { '\\', '/', ':' }) >= 0 || p.Files.Length == 0 || p.Backup.Length == 0 || p.Match.Length == 0)
                    throw new InvalidDataException("[LinePatch] needs plain Files and Backup names and a Match.");
                m.LinePatches.Add(p);
            }
            foreach (var s in ini.All("ExePatch"))
            {
                var p = new ExePatch { Sha256 = s.Get("Sha256").ToLowerInvariant() };
                foreach (var b in s.All("Patch"))
                {
                    var x = Regex.Match(b, @"^0x([0-9A-Fa-f]+)\s*:\s*([0-9A-Fa-f]{2})\s*>\s*([0-9A-Fa-f]{2})$");
                    if (!x.Success) throw new InvalidDataException("Bad Patch line: " + b);
                    p.Bytes.Add(new ExeByte { Offset = Convert.ToInt64(x.Groups[1].Value, 16), Old = Convert.ToByte(x.Groups[2].Value, 16), New = Convert.ToByte(x.Groups[3].Value, 16) });
                }
                if (p.Bytes.Count == 0 || p.Sha256.Length != 64)
                    throw new InvalidDataException("[ExePatch] needs a Sha256 and at least one Patch.");
                m.ExePatches.Add(p);
            }
            if (m.Version.Length == 0 && m.Dlls.Count > 0)
            {
                var f = m.Resolve(m.Dlls[0]);
                var v = f == null ? null : Regex.Match(Path.GetFileNameWithoutExtension(f), @"\d+(\.\d+)+");
                if (v != null && v.Success) m.Version = v.Value;
            }
            return m;
        }

        // The actual file for a [Dll] entry. With a wildcard, the highest version number wins.
        public string Resolve(ModDll d)
        {
            return Directory.GetFiles(Dir).Where(f => Util.Glob(d.File, Path.GetFileName(f)))
                .OrderByDescending(f => Path.GetFileName(f), new NaturalOrder()).FirstOrDefault();
        }

        // Does this file name belong to this mod (any version, any variant)?
        public bool Owns(string fileName)
        {
            var asi = Path.ChangeExtension(fileName, ".asi");
            foreach (var d in Dlls)
            {
                if (Util.Glob(Path.ChangeExtension(d.File, ".asi"), asi)) return true;
                foreach (var r in d.Replaces.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    if (Util.Glob(r.Trim(), asi)) return true;
            }
            return false;
        }
    }

    public class NaturalOrder : IComparer<string>
    {
        public int Compare(string a, string b)
        {
            var x = Regex.Split(a.ToLowerInvariant(), @"(\d+)"); var y = Regex.Split(b.ToLowerInvariant(), @"(\d+)");
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            {
                long n, m;
                int c = long.TryParse(x[i], out n) && long.TryParse(y[i], out m) ? n.CompareTo(m) : string.CompareOrdinal(x[i], y[i]);
                if (c != 0) return c;
            }
            return x.Length.CompareTo(y.Length);
        }
    }

    public static class Util
    {
        public static bool Glob(string pattern, string name)
        {
            return Regex.IsMatch(name, "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);
        }
        public static bool SameFile(string a, string b)
        {
            var x = new FileInfo(a); var y = new FileInfo(b);
            return x.Length == y.Length && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
        }
        public static bool SamePath(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        // Clears read-only (some disc installs leave it set) so the file can be changed.
        public static void MakeWritable(string path)
        {
            if (!File.Exists(path)) return;
            var a = File.GetAttributes(path);
            if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, a & ~FileAttributes.ReadOnly);
        }
        // 32-bit Windows DLL? The game is 32-bit, so nothing else can load into it.
        public static bool Is32BitDll(string path)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                if (r.BaseStream.Length < 256 || r.ReadUInt16() != 0x5A4D) return false;
                r.BaseStream.Position = 60;
                uint pe = r.ReadUInt32();
                if (pe + 24 > r.BaseStream.Length) return false;
                r.BaseStream.Position = pe;
                if (r.ReadUInt32() != 0x4550 || r.ReadUInt16() != 0x14C) return false;
                r.BaseStream.Position = pe + 22;
                return (r.ReadUInt16() & 0x2000) != 0;
            }
        }
    }
}
