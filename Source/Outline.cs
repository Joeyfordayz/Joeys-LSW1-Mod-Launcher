// Toolbar buttons with a visible outline, in the person's own Windows colors.
using System.Drawing;
using System.Windows.Forms;

namespace LswLauncher
{
    public class OutlineRenderer : ToolStripProfessionalRenderer
    {
        static void Draw(ToolStripItemRenderEventArgs e)
        {
            var i = e.Item;
            var r = new Rectangle(0, 0, i.Width - 1, i.Height - 1);
            bool open = i is ToolStripDropDownButton && ((ToolStripDropDownButton)i).DropDown.Visible;
            using (var fill = new SolidBrush(i.Pressed || open ? SystemColors.ControlLight : SystemColors.Window)) e.Graphics.FillRectangle(fill, r);
            using (var line = new Pen(i.Selected || i.Pressed || open ? SystemColors.Highlight : SystemColors.ControlDark)) e.Graphics.DrawRectangle(line, r);
        }
        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) { Draw(e); }
        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) { Draw(e); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { if (e.ToolStrip is ToolStripDropDown) base.OnRenderToolStripBorder(e); }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown) { base.OnRenderToolStripBackground(e); return; }
            e.Graphics.Clear(e.ToolStrip.BackColor);
        }
    }
}
