using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Joey's LSW1 Mod Launcher")]
[assembly: AssemblyProduct("Joey's LSW1 Mod Launcher")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.5")]

namespace LswLauncher
{
    public static class App
    {
        public const string Name = "Joey's LSW1 Mod Launcher";
        // The one place the version lives is AssemblyVersion above.
        public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(Assembly.GetExecutingAssembly().GetName().Version.Build > 0 ? 3 : 2); } }
    }

    // Play: ticked mods on.  Plain: mods off for one session.  Restore: undo everything.  Setup: first run, 4GB patch only.
    public enum Job { Play, Plain, Restore, Setup }

    // Settings + library + engine: everything the window and the command line share.
    public class Session
    {
        public const string DefaultGame = @"C:\Program Files (x86)\Giant\LEGO Star Wars Game";
        public string AppDir, DataDir;
        public Engine Engine = new Engine();
        public List<string> LibraryErrors = new List<string>();
        public Dictionary<string, bool> On = new Dictionary<string, bool>();
        public Dictionary<string, Dictionary<string, string>> Values = new Dictionary<string, Dictionary<string, string>>();
        public bool CloseAfterLaunch, QuickRestart, CheckUpdates = true;
        public string SkipVersion = "";
        public Rectangle TrackerWindow;
        public int Volume = -1;            // of the game, in percent. -1: never changed, so Windows decides
        public DisplaySettings Display;
        public ControllerSettings Controller;
        public InputDisplaySettings Input;
        public OverlaySettings Overlay;
        public KeyDisplaySettings Keys;
        Ini ini = new Ini();

        public Session(string dataDir)
        {
            AppDir = AppDomain.CurrentDomain.BaseDirectory;
            DataDir = dataDir ?? (CanWrite(AppDir) ? AppDir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Joeys LSW1 Mod Launcher"));
            Directory.CreateDirectory(ModsDir);
            if (File.Exists(SettingsFile)) ini = Ini.Load(SettingsFile);
            var g = ini.One("Launcher");
            CloseAfterLaunch = g.Get("CloseAfterLaunch") == "1";
            QuickRestart = g.Get("QuickRestart") == "1";
            CheckUpdates = g.Get("CheckUpdates", "1") == "1";
            SkipVersion = g.Get("SkipVersion");
            var w = g.Get("TrackerWindow").Split(',').Select(x => { int n; return int.TryParse(x, out n) ? n : -1; }).ToArray();
            if (w.Length == 4 && w[2] > 0 && w[3] > 0 && w[2] < 10000 && w[3] < 10000) TrackerWindow = new Rectangle(w[0], w[1], w[2], w[3]);
            int volume; if (int.TryParse(g.Get("Volume"), out volume) && volume >= 0 && volume <= 100) Volume = volume;
            Display = DisplaySettings.Load(ini.One("Display"));
            Controller = ControllerSettings.Load(ini.One("Controller"));
            Input = InputDisplaySettings.Load(ini.One("InputDisplay"));
            Overlay = OverlaySettings.Load(ini.One("Overlay"));
            Keys = KeyDisplaySettings.Load(ini.One("KeyboardDisplay"));
            Engine.Game = g.Get("Game");
            if (!ValidGame(Engine.Game))
                Engine.Game = new[] { DefaultGame, AppDir, Path.GetDirectoryName(AppDir.TrimEnd('\\', '/')) }.FirstOrDefault(ValidGame);
        }

        public string SettingsFile { get { return Path.Combine(DataDir, "Settings.ini"); } }
        public string ModsDir { get { return Path.Combine(DataDir, "Mods"); } }
        public IEnumerable<Mod> AllMods { get { return Engine.Library; } }

        public static bool ValidGame(string dir) { return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, Engine.ExeName)); }

        public static bool CanWrite(string dir)
        {
            try { var f = Path.Combine(dir, ".write-test"); File.WriteAllText(f, ""); File.Delete(f); return true; }
            catch { return false; }
        }

        // Reads the Mods folder and the game folder. Mods with no saved choice start off, unless their Meta.ini says DefaultOn.
        public void Reload()
        {
            LibraryErrors = Engine.LoadLibrary(new[] { ModsDir, Path.Combine(AppDir, "Mods") });
            var saved = ini.One("Enabled");
            foreach (var m in AllMods)
            {
                var v = saved.Get(m.Id, null);
                if (!On.ContainsKey(m.Id)) On[m.Id] = v != null ? v == "1" : m.DefaultOn;
                if (Values.ContainsKey(m.Id)) continue;
                var sec = ini.One("Settings:" + m.Id);
                var vals = m.Settings.ToDictionary(s => s.Name, s => s.Default);
                foreach (var s in m.Settings)
                {
                    var sv = sec.Get(s.Name, null);
                    if (sv != null && s.Options.Any(o => o.Value == sv)) vals[s.Name] = sv;
                }
                Values[m.Id] = vals;
            }
        }

        public void Save()
        {
            var g = ini.One("Launcher");
            g.Set("Game", Engine.Game ?? "");
            g.Set("CloseAfterLaunch", CloseAfterLaunch ? "1" : "0");
            g.Set("QuickRestart", QuickRestart ? "1" : "0");
            g.Set("CheckUpdates", CheckUpdates ? "1" : "0");
            if (TrackerWindow.Width > 0) g.Set("TrackerWindow", TrackerWindow.X + "," + TrackerWindow.Y + "," + TrackerWindow.Width + "," + TrackerWindow.Height);
            if (Volume >= 0) g.Set("Volume", Volume.ToString());
            if (SkipVersion.Length > 0) g.Set("SkipVersion", SkipVersion);
            foreach (var m in AllMods)
            {
                ini.One("Enabled").Set(m.Id, On[m.Id] ? "1" : "0");
                foreach (var kv in Values[m.Id]) ini.One("Settings:" + m.Id).Set(kv.Key, kv.Value);
            }
            Display.Save(ini.One("Display"));
            Controller.Save(ini.One("Controller"));
            Input.Save(ini.One("InputDisplay"));
            Overlay.Save(ini.One("Overlay"));
            Keys.Save(ini.One("KeyboardDisplay"));
            ini.Sections.RemoveAll(s => s.Items.Count == 0);
            ini.Save(SettingsFile);
        }

        // The 4GB patch is offered once per game folder; if the admin prompt is refused, launching never nags about it.
        public bool SetupDone
        {
            get { return Engine.Game != null && ini.One("Launcher").Get("SetupDone") == Engine.Game; }
            set { ini.One("Launcher").Set("SetupDone", value ? Engine.Game : ""); }
        }

        // Said no for good to updating this game folder to 1.0.0.2
        public bool NoGameUpdate
        {
            get { return Engine.Game != null && ini.One("Launcher").Get("NoGameUpdate") == Engine.Game; }
            set { ini.One("Launcher").Set("NoGameUpdate", value ? Engine.Game : ""); }
        }
        public bool GameUpdateNeeded { get { return Engine.Game != null && GameUpdate.Needed(Engine.Exe) && File.Exists(GameUpdate.Updater(AppDir)); } }

        public void ApplyHere(Job job)
        {
            if (job != Job.Setup) Engine.Apply(m => job == Job.Play && On[m.Id], m => Values[m.Id]);
            if (job != Job.Plain) Engine.SetLaa(job != Job.Restore);
        }

        public bool UpToDate(Job job)
        {
            if (job == Job.Setup) return SetupDone || Engine.HasLaa();
            if (job == Job.Play && !SetupDone && !Engine.HasLaa()) return false;
            if (job == Job.Restore && Engine.HasLaa()) return false;
            return AllMods.All(m => Engine.Matches(m, job == Job.Play && On[m.Id], Values[m.Id]));
        }

        // Applies directly if Windows allows it, otherwise asks for admin just for this one step.
        // Returns false if the person said no to the admin prompt.
        public bool Apply(Job job, Action beforeAdmin, out List<string> log, out List<string> warnings)
        {
            bool ok = DoApply(job, beforeAdmin, out log, out warnings);
            if (job == Job.Setup || (ok && job != Job.Plain)) { SetupDone = job != Job.Restore; Save(); }
            return ok;
        }

        bool DoApply(Job job, Action beforeAdmin, out List<string> log, out List<string> warnings)
        {
            Save();
            log = Engine.Log; warnings = Engine.Warnings;
            try { ApplyHere(job); return true; }
            catch (UnauthorizedAccessException) { }
            if (beforeAdmin != null) beforeAdmin();

            var result = Path.Combine(DataDir, "last-apply.txt");
            if (File.Exists(result)) File.Delete(result);
            var psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                "-apply \"" + DataDir.TrimEnd('\\') + "\"" + " -job " + job) { UseShellExecute = true, Verb = "runas" };
            try { using (var p = Process.Start(psi)) p.WaitForExit(); }
            catch (Win32Exception e) { if (e.NativeErrorCode == 1223) return false; throw; }

            if (!File.Exists(result)) throw new IOException("The admin step didn't finish.");
            var lines = File.ReadAllLines(result);
            var err = lines.FirstOrDefault(l => l.StartsWith("ERROR "));
            if (err != null) throw new IOException(err.Substring(6));
            log = lines.Where(l => l.StartsWith("LOG ")).Select(l => l.Substring(4)).ToList();
            warnings = lines.Where(l => l.StartsWith("WARN ")).Select(l => l.Substring(5)).ToList();
            return true;
        }

        public static Process[] RunningGame() { return Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Engine.ExeName)); }

        public static void CloseGame()
        {
            foreach (var p in RunningGame()) { p.Kill(); p.WaitForExit(5000); }
        }

        // Starts the game with the ticked DLL mods loaded. False means the person backed out.
        public bool StartGame(bool vanilla, Func<List<string>, bool> continueWithout)
        {
            var dlls = Engine.DllsToLoad(m => !vanilla && On[m.Id], m => Values[m.Id]);
            bool core = false;
            foreach (var m in AllMods) foreach (var o in m.CoreOptions)
            {
                bool on = !vanilla && On[m.Id];
                core |= on;
                Environment.SetEnvironmentVariable(o.Variable, on ? o.Setting.Length > 0 ? Values[m.Id][o.Setting] : o.Value : null);
            }
            if ((Display.Needed || Controller.Enabled || core || Volume >= 0) && !vanilla)
            {
                dlls.Insert(0, Path.Combine(AppDir, "Core", "LSWDisplay.dll"));
                Environment.SetEnvironmentVariable("LSW_DISPLAY", Display.ForDll());   // the game inherits these
                Environment.SetEnvironmentVariable("LSW_PAD", Controller.ForDll());
                Environment.SetEnvironmentVariable("LSW_CAL", Controller.Calibrations);
                Environment.SetEnvironmentVariable("LSW_VOLUME", Volume >= 0 ? Volume.ToString() : null);
                Environment.SetEnvironmentVariable("LSW_DISPLAY_LOG", Path.Combine(DataDir, "display.log"));
            }
            try { return GameStarter.Start(Engine.Exe, dlls, continueWithout) != 0; }
            catch (NeedsAdminException)
            {
                // The game's exe is set to run as administrator, so the launcher has to be too.
                Save();
                var psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "-launch" + (vanilla ? " -vanilla" : "")) { UseShellExecute = true, Verb = "runas" };
                try { Process.Start(psi); return true; }
                catch (Win32Exception e) { if (e.NativeErrorCode == 1223) return false; throw; }
            }
            finally { Environment.SetEnvironmentVariable("LSW_DISPLAY", null); }   // the Controller tab opens the same DLL
        }

        public static string FailText(List<string> failed)
        {
            return "These mods didn't load:\n\n" + string.Join("\n", failed) + "\n\nAntivirus software sometimes blocks this. Start the game without them?";
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Func<string, bool> has = a => args.Any(x => x.Equals(a, StringComparison.OrdinalIgnoreCase));
            if (has("-apply")) return ElevatedApply(args);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                var s = new Session(null);
                if ((has("-launch") || has("-restart")) && s.Engine.Game != null)
                {
                    if (has("-restart")) Session.CloseGame();
                    else if (Session.RunningGame().Length > 0) return 0;
                    s.Reload();
                    List<string> log, warn;
                    bool plain = has("-vanilla");
                    var job = plain ? Job.Plain : Job.Play;
                    if (!s.UpToDate(job) && !s.Apply(job, null, out log, out warn)) return 1;
                    return s.StartGame(plain, f => MessageBox.Show(Session.FailText(f), App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes) ? 0 : 1;
                }
                if (!OneWindow.Mine(has("-updated"))) return 0;
                Updater.CleanUp(s.AppDir);
                var window = new MainForm(s, has("-updated"));
                OneWindow.Listen(window);
                Application.Run(window);
                return 0;
            }
            catch (Exception e)
            {
                MessageBox.Show(e.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        static int ElevatedApply(string[] args)
        {
            int j = Array.FindIndex(args, a => a.Equals("-job", StringComparison.OrdinalIgnoreCase));
            var job = j < 0 ? Job.Play : (Job)Enum.Parse(typeof(Job), args[j + 1], true);
            var data = args[Array.FindIndex(args, a => a.Equals("-apply", StringComparison.OrdinalIgnoreCase)) + 1];
            var outp = new List<string>();
            try
            {
                var s = new Session(data);
                s.Reload();
                s.ApplyHere(job);
                outp.AddRange(s.Engine.Log.Select(l => "LOG " + l));
                outp.AddRange(s.Engine.Warnings.Select(l => "WARN " + l));
            }
            catch (Exception e) { outp.Add("ERROR " + e.Message.Replace("\r", " ").Replace("\n", " ")); }
            File.WriteAllLines(Path.Combine(data, "last-apply.txt"), outp);
            return outp.Any(l => l.StartsWith("ERROR")) ? 1 : 0;
        }
    }
}
