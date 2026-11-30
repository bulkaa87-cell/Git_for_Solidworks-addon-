// Light and dark colors for all windows of the add-in.
// "Auto" follows the SOLIDWORKS color theme (Light, Medium Light = light; Medium, Dark = dark), then Windows.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SolidWorksGit
{
    public sealed class Palette
    {
        public bool Dark;
        public Color Back, Panel, Card, CardBorder, Text, GrayText, Accent, Selected, Placeholder, Separator;
        public Color Input, InputText, Button, ButtonBorder, Link, Line, MenuHover;
        public Color[] Lanes;

        public Color Lane(int i) { return Lanes[((i % Lanes.Length) + Lanes.Length) % Lanes.Length]; }
    }

    public static class Theme
    {
        public static readonly Palette LightPalette = new Palette
        {
            Dark = false,
            Back = Color.FromArgb(250, 250, 250),
            Panel = Color.FromArgb(240, 240, 240),
            Card = Color.White,
            CardBorder = Color.FromArgb(214, 214, 214),
            Text = Color.FromArgb(32, 32, 32),
            GrayText = Color.FromArgb(105, 105, 105),
            Accent = Color.FromArgb(232, 86, 42),
            Selected = Color.FromArgb(255, 240, 233),
            Placeholder = Color.FromArgb(236, 236, 236),
            Separator = Color.FromArgb(228, 228, 228),
            Input = Color.White,
            InputText = Color.FromArgb(20, 20, 20),
            Button = Color.FromArgb(232, 232, 232),
            ButtonBorder = Color.FromArgb(180, 180, 180),
            Link = Color.FromArgb(0, 102, 204),
            Line = Color.FromArgb(190, 190, 190),
            MenuHover = Color.FromArgb(220, 230, 245),
            Lanes = new[]
            {
                Color.FromArgb(232, 86, 42), Color.FromArgb(25, 118, 210), Color.FromArgb(46, 140, 60),
                Color.FromArgb(142, 68, 173), Color.FromArgb(0, 150, 136), Color.FromArgb(214, 51, 132),
                Color.FromArgb(191, 144, 0),
            },
        };

        public static readonly Palette DarkPalette = new Palette
        {
            Dark = true,
            Back = Color.FromArgb(30, 30, 32),
            Panel = Color.FromArgb(45, 45, 48),
            Card = Color.FromArgb(43, 43, 46),
            CardBorder = Color.FromArgb(70, 70, 74),
            Text = Color.FromArgb(230, 230, 230),
            GrayText = Color.FromArgb(160, 160, 160),
            Accent = Color.FromArgb(240, 108, 64),
            Selected = Color.FromArgb(74, 52, 44),
            Placeholder = Color.FromArgb(55, 55, 58),
            Separator = Color.FromArgb(58, 58, 62),
            Input = Color.FromArgb(37, 37, 40),
            InputText = Color.FromArgb(235, 235, 235),
            Button = Color.FromArgb(62, 62, 66),
            ButtonBorder = Color.FromArgb(90, 90, 96),
            Link = Color.FromArgb(110, 170, 240),
            Line = Color.FromArgb(95, 95, 100),
            MenuHover = Color.FromArgb(62, 62, 70),
            Lanes = new[]
            {
                Color.FromArgb(240, 108, 64), Color.FromArgb(77, 157, 240), Color.FromArgb(96, 190, 100),
                Color.FromArgb(186, 120, 220), Color.FromArgb(60, 190, 175), Color.FromArgb(235, 100, 165),
                Color.FromArgb(225, 185, 60),
            },
        };

        /// <summary>The SOLIDWORKS "Color Theme ID": 0 Light, 1 Medium Light, 2 Medium, 3 Dark. -1 = not known.</summary>
        public static int SolidWorksThemeId = -1;

        public static bool IsDark
        {
            get
            {
                string t = Settings.Current.Theme;
                if (t == "Dark") return true;
                if (t == "Light") return false;
                if (SolidWorksThemeId >= 0) return SolidWorksThemeId >= 2;
                return WindowsAppsDark();
            }
        }

        public static Palette Current { get { return IsDark ? DarkPalette : LightPalette; } }

        static bool WindowsAppsDark()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k != null ? k.GetValue("AppsUseLightTheme") : null;
                    if (v is int) return (int)v == 0;
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>Reads the SOLIDWORKS theme from HKCU\Software\SolidWorks\SOLIDWORKS 20xx\General.</summary>
        public static void ReadSolidWorksTheme(int year)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\SolidWorks\SOLIDWORKS " + year + @"\General"))
                {
                    object v = k != null ? k.GetValue("Color Theme ID") : null;
                    if (v is int) SolidWorksThemeId = (int)v;
                }
            }
            catch (Exception) { }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        static void DarkTitleBar(Form f, bool dark)
        {
            if (!f.IsHandleCreated) return;
            int on = dark ? 1 : 0;
            // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Windows 10 2004 and later), 19 on older Windows 10.
            if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
        }

        static void ScrollBars(Control c, bool dark)
        {
            if (c.IsHandleCreated) SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
        }

        /// <summary>Gives the colors of the current theme to a window and all its controls.
        /// Call it again after the handles exist (the add-in calls it in OnHandleCreated and OnShown).</summary>
        public static void Apply(Control root)
        {
            Palette p = Current;
            ApplyTree(root, p);
        }

        static void ApplyTree(Control c, Palette p)
        {
            ApplyOne(c, p);
            foreach (Control child in c.Controls) ApplyTree(child, p);
            if (c.ContextMenuStrip != null) ApplyStrip(c.ContextMenuStrip, p);
        }

        static void ApplyOne(Control c, Palette p)
        {
            if (c is Form)
            {
                c.BackColor = p.Back;
                c.ForeColor = p.Text;
                DarkTitleBar((Form)c, p.Dark);
            }
            else if (c is Button)
            {
                var b = (Button)c;
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = p.Button;
                b.ForeColor = p.Text;
                b.FlatAppearance.BorderColor = p.ButtonBorder;
                b.UseVisualStyleBackColor = false;
            }
            else if (c is TextBox)
            {
                c.BackColor = p.Input;
                c.ForeColor = p.InputText;
                ((TextBox)c).BorderStyle = BorderStyle.FixedSingle;
                ScrollBars(c, p.Dark);
            }
            else if (c is ComboBox)
            {
                var cb = (ComboBox)c;
                cb.FlatStyle = p.Dark ? FlatStyle.Flat : FlatStyle.Standard;
                cb.BackColor = p.Input;
                cb.ForeColor = p.InputText;
                ScrollBars(c, p.Dark);
            }
            else if (c is NumericUpDown)
            {
                c.BackColor = p.Input;
                c.ForeColor = p.InputText;
            }
            else if (c is LinkLabel)
            {
                var l = (LinkLabel)c;
                l.LinkColor = p.Link;
                l.ActiveLinkColor = p.Accent;
                l.VisitedLinkColor = p.Link;
                l.BackColor = Color.Transparent;
            }
            else if (c is CheckBox || c is RadioButton)
            {
                c.ForeColor = p.Text;
                c.BackColor = Color.Transparent;
            }
            else if (c is Label)
            {
                string tag = c.Tag as string;
                if (tag == "gray") c.ForeColor = p.GrayText;
                else if (tag != "keep") c.ForeColor = p.Text;   // "keep": the label has its own color (an error text)
                c.BackColor = Color.Transparent;
            }
            else if (c is ListBox || c is ListView || c is TreeView)
            {
                c.BackColor = p.Input;
                c.ForeColor = p.InputText;
                ScrollBars(c, p.Dark);
            }
            else if (c is ToolStrip)
            {
                ApplyStrip((ToolStrip)c, p);
            }
            else if (c is GroupBox)
            {
                c.ForeColor = p.Text;
                c.BackColor = p.Back;
            }
            else if (c is ScrollableControl)
            {
                if (!(c.Tag is string && (string)c.Tag == "keep")) c.BackColor = c.Tag is string && (string)c.Tag == "panel" ? p.Panel : p.Back;
                c.ForeColor = p.Text;
                ScrollBars(c, p.Dark);
            }
        }

        public static void ApplyStrip(ToolStrip s, Palette p)
        {
            s.Renderer = new ThemedRenderer(p);
            s.BackColor = p.Panel;
            s.ForeColor = p.Text;
            foreach (ToolStripItem item in s.Items) ApplyItem(item, p);
        }

        static void ApplyItem(ToolStripItem item, Palette p)
        {
            item.ForeColor = p.Text;
            var combo = item as ToolStripComboBox;
            if (combo != null)
            {
                combo.ComboBox.FlatStyle = p.Dark ? FlatStyle.Flat : FlatStyle.Standard;
                combo.ComboBox.BackColor = p.Input;
                combo.ComboBox.ForeColor = p.InputText;
            }
            var text = item as ToolStripTextBox;
            if (text != null)
            {
                text.TextBox.BackColor = p.Input;
                text.TextBox.ForeColor = p.InputText;
                text.BorderStyle = BorderStyle.FixedSingle;
            }
            var drop = item as ToolStripDropDownItem;
            if (drop != null && drop.HasDropDownItems)
            {
                drop.DropDown.Renderer = new ThemedRenderer(p);
                drop.DropDown.BackColor = p.Panel;
                foreach (ToolStripItem sub in drop.DropDownItems) ApplyItem(sub, p);
            }
        }
    }

    /// <summary>Draws tool bars, menus and the status bar in the theme colors.</summary>
    public sealed class ThemedRenderer : ToolStripProfessionalRenderer
    {
        readonly Palette p;

        public ThemedRenderer(Palette p) : base(new ThemedColors(p))
        {
            this.p = p;
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? p.Text : p.GrayText;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = p.Text;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown)
            {
                using (var pen = new Pen(p.CardBorder))
                    e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }
        }

        sealed class ThemedColors : ProfessionalColorTable
        {
            readonly Palette p;
            public ThemedColors(Palette p) { this.p = p; UseSystemColors = false; }
            public override Color ToolStripGradientBegin { get { return p.Panel; } }
            public override Color ToolStripGradientMiddle { get { return p.Panel; } }
            public override Color ToolStripGradientEnd { get { return p.Panel; } }
            public override Color ToolStripBorder { get { return p.Panel; } }
            public override Color ToolStripDropDownBackground { get { return p.Panel; } }
            public override Color ImageMarginGradientBegin { get { return p.Panel; } }
            public override Color ImageMarginGradientMiddle { get { return p.Panel; } }
            public override Color ImageMarginGradientEnd { get { return p.Panel; } }
            public override Color MenuBorder { get { return p.CardBorder; } }
            public override Color MenuItemBorder { get { return p.MenuHover; } }
            public override Color MenuItemSelected { get { return p.MenuHover; } }
            public override Color MenuItemSelectedGradientBegin { get { return p.MenuHover; } }
            public override Color MenuItemSelectedGradientEnd { get { return p.MenuHover; } }
            public override Color MenuItemPressedGradientBegin { get { return p.MenuHover; } }
            public override Color MenuItemPressedGradientEnd { get { return p.MenuHover; } }
            public override Color ButtonSelectedHighlight { get { return p.MenuHover; } }
            public override Color ButtonSelectedGradientBegin { get { return p.MenuHover; } }
            public override Color ButtonSelectedGradientMiddle { get { return p.MenuHover; } }
            public override Color ButtonSelectedGradientEnd { get { return p.MenuHover; } }
            public override Color ButtonSelectedBorder { get { return p.ButtonBorder; } }
            public override Color ButtonPressedGradientBegin { get { return p.MenuHover; } }
            public override Color ButtonPressedGradientMiddle { get { return p.MenuHover; } }
            public override Color ButtonPressedGradientEnd { get { return p.MenuHover; } }
            public override Color ButtonCheckedGradientBegin { get { return Checked; } }
            public override Color ButtonCheckedGradientMiddle { get { return Checked; } }
            public override Color ButtonCheckedGradientEnd { get { return Checked; } }
            public override Color ButtonCheckedHighlight { get { return Checked; } }
            public override Color ButtonCheckedHighlightBorder { get { return p.ButtonBorder; } }
            public override Color ButtonPressedHighlight { get { return Checked; } }
            public override Color ButtonPressedHighlightBorder { get { return p.ButtonBorder; } }
            public override Color ButtonSelectedHighlightBorder { get { return p.ButtonBorder; } }
            public override Color ButtonPressedBorder { get { return p.ButtonBorder; } }
            public override Color CheckBackground { get { return Checked; } }
            public override Color CheckSelectedBackground { get { return Checked; } }
            public override Color CheckPressedBackground { get { return Checked; } }
            Color Checked { get { return p.Dark ? Color.FromArgb(70, 82, 104) : Color.FromArgb(204, 222, 245); } }
            public override Color SeparatorDark { get { return p.Separator; } }
            public override Color SeparatorLight { get { return p.Separator; } }
            public override Color StatusStripGradientBegin { get { return p.Panel; } }
            public override Color StatusStripGradientEnd { get { return p.Panel; } }
            public override Color GripDark { get { return p.Separator; } }
            public override Color GripLight { get { return p.Panel; } }
            public override Color OverflowButtonGradientBegin { get { return p.Panel; } }
            public override Color OverflowButtonGradientMiddle { get { return p.Panel; } }
            public override Color OverflowButtonGradientEnd { get { return p.Panel; } }
        }
    }

    /// <summary>A window in the colors of the theme. The title bar becomes dark in the dark theme.</summary>
    public class ThemedForm : Form
    {
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Apply(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Theme.Apply(this);
        }
    }
}
