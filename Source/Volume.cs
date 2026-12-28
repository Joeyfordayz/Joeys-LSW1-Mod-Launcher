// The game volume slider next to the tabs. Core\LSWDisplay.dll sets the volume from inside the game and follows the slider live.
using System;
using System.Drawing;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Windows.Forms;

namespace LswLauncher
{
    class VolumePanel : FlowLayoutPanel
    {
        readonly Session s;
        readonly TrackBar bar = new TrackBar { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10, TickStyle = TickStyle.None, AutoSize = false, Margin = Padding.Empty };
        readonly Label text = new Label { AutoSize = true };
        readonly Timer saveSoon = new Timer { Interval = 300 };  // a slider being dragged changes many times a second
        MemoryMappedFile shared;                                 // read by the game: the volume + 1, or 0 if the slider was never moved

        public VolumePanel(Session session, Font font, ToolTip tips)
        {
            s = session; Font = font;
            int u = font.Height;
            AutoSize = true; WrapContents = false; Margin = new Padding(u, 0, 0, 0);
            var name = new Label { Text = "Game volume", AutoSize = true, Margin = new Padding(0, u / 2, 0, 0) };
            text.Margin = name.Margin;
            bar.Size = new Size(u * 11, u * 2);
            bar.Value = s.Volume < 0 ? 100 : s.Volume;
            Controls.Add(name); Controls.Add(bar); Controls.Add(text);
            tips.SetToolTip(bar, "Works while the game is running too.");

            try { shared = MemoryMappedFile.CreateOrOpen(@"Local\JoeysLSW1Launcher.Volume", 4); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }   // then it's only set when the game starts
            Share();
            bar.ValueChanged += (o, e) => { s.Volume = bar.Value; Share(); saveSoon.Stop(); saveSoon.Start(); };
            saveSoon.Tick += (o, e) => { saveSoon.Stop(); Save(); };
            Disposed += (o, e) => { if (saveSoon.Enabled) Save(); saveSoon.Dispose(); if (shared != null) shared.Dispose(); };
        }

        void Share()
        {
            text.Text = bar.Value + "%";
            if (shared != null) using (var v = shared.CreateViewAccessor(0, 4)) v.Write(0, s.Volume + 1);
        }

        void Save() { try { s.Save(); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
