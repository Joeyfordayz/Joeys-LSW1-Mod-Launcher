// Controller settings and the Controller tab. The work happens in Core\LSWDisplay.dll (pads.cpp),
// which the game gets these from in an environment variable. The tab asks the same DLL for its live view.
using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace LswLauncher
{
    public class ControllerSettings
    {
        public bool Enabled = true, Automatic, Dpad;
        public bool ShowSecond;            // player 2's stick in the test
        public string Calibrations = "";   // "GC1:18 numbers;GC2:...", by where the controller is plugged in
        public int Stick, Deadzone;        // Stick: 0 fixed, 1 DXTweak2 style, 2 original

        public static ControllerSettings Load(IniSection s)
        {
            int stick, dead;
            int.TryParse(s.Get("Stick"), out stick); int.TryParse(s.Get("Deadzone"), out dead);
            return new ControllerSettings { Enabled = s.Get("Enabled", "1") == "1", Automatic = s.Get("Automatic") == "1", Dpad = s.Get("Dpad") == "1", ShowSecond = s.Get("ShowPlayer2") == "1", Calibrations = s.Get("Calibrations"),
                Stick = stick == 1 || stick == 2 ? stick : 0, Deadzone = Math.Max(0, Math.Min(50, dead)) };
        }

        public void Save(IniSection s)
        {
            s.Set("Enabled", Enabled ? "1" : "0"); s.Set("Automatic", Automatic ? "1" : "0"); s.Set("Dpad", Dpad ? "1" : "0");
            s.Set("ShowPlayer2", ShowSecond ? "1" : "0"); s.Set("Calibrations", Calibrations);
            s.Set("Stick", Stick.ToString()); s.Set("Deadzone", Deadzone.ToString());
        }

        public bool IsCalibrated(string key) { return key.Length > 0 && (";" + Calibrations).Contains(";" + key + ":"); }
        public void Calibrate(string key, string numbers)        // null: forget it
        {
            var all = new System.Collections.Generic.List<string>(Calibrations.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            all.RemoveAll(x => x.StartsWith(key + ":"));
            if (numbers != null) all.Add(key + ":" + numbers);
            if (all.Count > 16) all.RemoveAt(0);                 // as many as the DLL takes
            Calibrations = string.Join(";", all.ToArray());
        }

        public string ForDll() { return (Enabled ? 1 : 0) + ";" + (Automatic ? 1 : 0) + ";" + Stick + ";" + Deadzone + ";" + (Dpad ? 1 : 0); }
    }

    public class ControllerPanel : Panel
    {
        readonly Session s;
        readonly ControllerSettings c;
        readonly CheckBox use = new CheckBox(), dpad = new CheckBox(), second = new CheckBox { Text = "Show player 2", AutoSize = true };
        readonly ComboBox layout = new ComboBox(), stick = new ComboBox();
        readonly NumericUpDown dead = new NumericUpDown();
        readonly Label layoutNote = new Label(), stickNote = new Label(), fixNote = new Label(), deadNote = new Label();
        readonly TableLayoutPanel page = new TableLayoutPanel(), body = new TableLayoutPanel(), test = new TableLayoutPanel();
        readonly Tester[] testers = new Tester[2];
        readonly Timer timer = new Timer { Interval = 16 };
        readonly InputPanel input;
        bool filling;

        public ControllerPanel(Session session, Font font)
        {
            s = session; c = s.Controller;
            Font = font;
            int u = font.Height;
            Dock = DockStyle.Fill; AutoScroll = true; Padding = new Padding(u);
            BackColor = SystemColors.Window; ForeColor = SystemColors.WindowText;
            foreach (var t in new[] { page, body, test }) { t.AutoSize = true; t.ColumnCount = 1; t.Margin = Padding.Empty; }
            page.ColumnCount = 2;
            page.Location = new Point(u, u);
            var bold = new Font(font, FontStyle.Bold);

            use.Text = "Use the launcher's controller support"; use.Font = bold; use.AutoSize = true; use.Margin = new Padding(0, 0, 0, u / 2);
            page.Controls.Add(use, 0, 0);
            var leftSide = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Margin = Padding.Empty };
            leftSide.Controls.Add(body); page.Controls.Add(leftSide, 0, 1);
            page.Controls.Add(new Label { Text = "Test", AutoSize = true, Font = bold, Margin = new Padding(u * 3, 2, 0, 0) }, 1, 0);
            test.Margin = new Padding(u * 3, 0, 0, 0);
            page.Controls.Add(test, 1, 1);

            Row(body, new Label { Text = "Xbox, PlayStation, GameCube and most other controllers.\r\nPlug in any time. Player 2 joins by pressing a button.", AutoSize = true }, u);
            Row(body, new Label { Text = "Buttons/Inputs", AutoSize = true }, 2);
            foreach (var b in new[] { layout, stick }) { b.DropDownStyle = ComboBoxStyle.DropDownList; b.Width = u * 18; }
            layout.Items.AddRange(new object[] { "Automatic", "Set in the game's Controller Options" });
            Row(body, layout, 5);
            Row(body, layoutNote, u / 3);
            dpad.Text = "Enable D-pad Movement"; dpad.AutoSize = true;
            Row(body, dpad, u);
            Row(body, new Label { Text = "Joystick", AutoSize = true }, 2);
            stick.Items.AddRange(new object[] { "Round stick fix (Standard)", "DXTweak2 style", "Original" });
            Row(body, stick, 5);
            fixNote.Text = "Fixes diagonal movement"; fixNote.AutoSize = true; fixNote.ForeColor = Color.FromArgb(0, 128, 0);
            Row(body, fixNote, 2);
            Row(body, stickNote, u);
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            line.Controls.Add(new Label { Text = "Deadzone", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            dead.Maximum = 50; dead.Width = u * 4; dead.TextAlign = HorizontalAlignment.Center; dead.Margin = new Padding(0, 2, 6, 2);
            line.Controls.Add(dead);
            line.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(0, 6, 0, 0) });
            body.Controls.Add(line);
            deadNote.Text = "Leave at 0 unless your character moves by itself,\r\nor if you have snapback";
            Row(body, deadNote, u);
            foreach (var l in new[] { layoutNote, stickNote, deadNote }) { l.AutoSize = true; l.ForeColor = SystemColors.GrayText; l.UseMnemonic = false; l.MaximumSize = new Size(u * 26, 0); }

            for (int i = 0; i < 2; i++) { int p = i; testers[i] = new Tester(font); Row(test, testers[i], u / 2); testers[i].Calibrate += () => Calibrate(p); testers[i].Forget += () => { c.Calibrate(testers[p].Key, null); Store(); }; }
            Row(test, second, u);
            Row(test, new Label { Text = "Input display", AutoSize = true, Font = bold }, u / 3);
            input = new InputPanel(s, font); leftSide.Controls.Add(input.KeysPanel);
            Row(test, input, 0);
            Controls.Add(page);

            filling = true;
            use.Checked = c.Enabled; layout.SelectedIndex = c.Automatic ? 0 : 1; dpad.Checked = c.Dpad; stick.SelectedIndex = c.Stick; dead.Value = c.Deadzone; second.Checked = testers[1].Visible = c.ShowSecond;
            filling = false;
            EventHandler ch = (o, e) => Store();
            use.CheckedChanged += ch; dpad.CheckedChanged += ch; layout.SelectedIndexChanged += ch; stick.SelectedIndexChanged += ch; dead.ValueChanged += ch; second.CheckedChanged += ch;
            timer.Tick += (o, e) => Look();
            VisibleChanged += (o, e) => { if (Visible) timer.Start(); else { timer.Stop(); Pads.TestDone(); if (!input.InUse) Pads.DisplayDone(); } };
            Hints();
        }

        public bool InputOut { get { return input.AnyOut; } }
        public void CloseInput() { input.CloseWindow(); }

        static void Row(TableLayoutPanel t, Control c, int below) { c.Margin = new Padding(0, 0, 0, below); t.Controls.Add(c); }

        void Store()
        {
            if (filling) return;
            c.Enabled = use.Checked; c.Automatic = layout.SelectedIndex == 0; c.Dpad = dpad.Checked; c.Stick = stick.SelectedIndex; c.Deadzone = (int)dead.Value; c.ShowSecond = testers[1].Visible = second.Checked;
            try { s.Save(); } catch (Exception e) { MessageBox.Show(FindForm(), e.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            Hints();
        }

        void Hints()
        {
            body.Enabled = use.Checked;
            layoutNote.Text = c.Automatic ? "Nothing to set up. The keyboard still works too."
                : "Pick your own buttons in the game. Your controller is J1 there, and a second one is J2.";
            fixNote.Visible = c.Stick != 2;
            stickNote.Text = c.Stick == 0 ? "Tiptoe, walk and run happen at the same push in every direction."
                : c.Stick == 1 ? "The same as 9598 / 32768 / 55938 in DXTweak2. Diagonals run, but so does a smaller push."
                : "How the game does it. Diagonals only walk on a round stick.";
        }

        // ---- live view
        static readonly string[] names = { "Jump (bottom)", "Special (right)", "Attack (left)", "Tag (top)", "L1", "R1", "Select", "Start", "Left stick", "Right stick", "L2", "R2",
            null, null, null, null, "Up", "Down", "Left", "Right" };

        void Look()
        {
            bool front = Form.ActiveForm == FindForm();
            if (front) input.Look(); else if (!input.InUse) Pads.DisplayDone();
            if (!front || !use.Checked) { Pads.TestDone(); foreach (var t in testers) t.Off(use.Checked ? "" : "Off"); return; }
            for (int p = 0; p < (c.ShowSecond ? 2 : 1); p++)
            {
                var name = new StringBuilder(64); var v = new float[4]; uint b; string key; PointF raw;
                int state = Pads.Test(s.AppDir, c, p, name, v, out b);
                if (state < 0) { timer.Stop(); testers[0].Off(@"Core\LSWDisplay.dll couldn't be opened."); return; }
                var text = new StringBuilder();
                for (int i = 0; i < names.Length; i++) if ((b >> i & 1) != 0 && names[i] != null) text.Append(text.Length > 0 ? ", " : "").Append(names[i]);
                if (!Pads.Raw(p, out key, out raw)) key = "";
                testers[p].Show(state == 0 ? (p == 0 ? "No controller found. Plug one in." : "No second controller found.") : state == 1 ? (p == 0 ? name + "\r\nPress a button on it." : "Press a button on the second controller.") : name.ToString(),
                    text.ToString(), state == 2 ? v : null, c.Stick, state == 2 ? key : "", c.IsCalibrated(key));
            }
        }

        void Calibrate(int p)
        {
            timer.Stop();                                        // it reads the controllers itself
            using (var w = new CalibrateWindow(s, p, c.IsCalibrated(testers[p].Key), FindForm().Icon, Font))
            {
                var r = w.ShowDialog(FindForm());
                if (r == DialogResult.OK) c.Calibrate(w.Key, w.Result); else if (r == DialogResult.No) c.Calibrate(w.Key ?? testers[p].Key, null);
                Store();
            }
            timer.Start();
        }

    }

    // One player's stick and buttons, live.
    class Tester : TableLayoutPanel
    {
        readonly StickView view = new StickView();
        readonly Label found = new Label(), pressed = new Label();
        readonly Button calibrate = new Button { Text = "Calibrate..." }, forget = new Button { Text = "Remove calibration" };
        public string Key = "";                                  // what its calibration is kept under
        public event Action Calibrate, Forget;

        public Tester(Font font)
        {
            int u = font.Height; AutoSize = true; ColumnCount = 2; Font = font;
            found.AutoSize = pressed.AutoSize = true; found.UseMnemonic = pressed.UseMnemonic = false; found.MaximumSize = pressed.MaximumSize = new Size(u * 11, 0);
            view.Size = new Size(u * 10, u * 10); view.Margin = Padding.Empty;
            var words = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Margin = new Padding(u / 2, 0, 0, 0) };
            var line = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, u / 2) };
            foreach (var b in new[] { calibrate, forget }) { b.Size = new Size(u * 10, u * 2 - 3); b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = SystemColors.ControlDark; b.BackColor = SystemColors.Window; b.Margin = new Padding(0, 0, 0, u / 4); b.Visible = false; line.Controls.Add(b); }
            found.Margin = new Padding(0, 0, 0, u / 2); pressed.Margin = Padding.Empty;
            words.Controls.Add(found); words.Controls.Add(line); words.Controls.Add(pressed);
            Controls.Add(view, 0, 0); Controls.Add(words, 1, 0);
            calibrate.Click += (o, e) => Calibrate(); forget.Click += (o, e) => Forget();
        }

        public void Off(string text) { Show(text, "", null, 0, "", false); }
        public void Show(string name, string buttons, float[] v, int style, string key, bool calibrated)
        {
            Key = key;
            Put(found, calibrated && key.Length > 0 ? name + "\r\nCalibrated" : name); Put(pressed, buttons);
            if (calibrate.Visible != (key.Length > 0)) calibrate.Visible = key.Length > 0;
            if (forget.Visible != (calibrated && key.Length > 0)) forget.Visible = calibrated && key.Length > 0;
            view.Show(v, style);
        }
        static void Put(Label l, string t) { if (l.Text != t) l.Text = t; }
    }

    // The gray dot is the stick, the big dot is what the game gets. The squares are where the game starts to walk and run.
    class StickView : Control
    {
        float[] v;
        public StickView() { DoubleBuffered = true; }

        public void Show(float[] now, int style)
        {
            if (now == null && v == null) return;
            if (now != null && v != null && now[0] == v[0] && now[1] == v[1] && now[2] == v[2] && now[3] == v[3]) return;
            v = now; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float m = Font.Height * 1.3f, edge = Font.Height * 0.5f, size = Math.Min(Width, Height - m) - edge * 2, half = size / 2, cx = half + edge, cy = half + edge;
            using (var line = new Pen(SystemColors.ControlDark)) using (var dash = new Pen(SystemColors.ControlDark) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
            {
                g.DrawRectangle(line, cx - half, cy - half, size, size);
                g.DrawEllipse(line, cx - half, cy - half, size, size);
                foreach (var k in new[] { 0.5f, 0.8f }) g.DrawRectangle(dash, cx - half * k, cy - half * k, size * k, size * k);
            }
            if (v == null) return;
            float d = Font.Height * 0.3f;
            g.FillEllipse(SystemBrushes.GrayText, cx + v[0] * half - d, cy + v[1] * half - d, d * 2, d * 2);
            d = Font.Height * 0.45f;
            g.FillEllipse(SystemBrushes.Highlight, cx + v[2] * half - d, cy + v[3] * half - d, d * 2, d * 2);
            float most = Math.Max(Math.Abs(v[2]), Math.Abs(v[3]));
            string speed = Math.Sqrt(v[2] * v[2] + v[3] * v[3]) < 1 / 3.0 ? "Standing" : most < 0.5 ? "Tiptoe" : most < 0.8 ? "Walk" : "Run";
            TextRenderer.DrawText(g, speed, Font, new Rectangle(0, (int)(size + edge * 2), (int)(size + edge * 2), (int)m), ForeColor, TextFormatFlags.HorizontalCenter);
        }
    }
}
