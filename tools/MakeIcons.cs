// Draws the button icons of the add-in as PNG strips (sizes 20 to 128).
// toolbar_N.png = Save Version | Save Version with Note | Version History | Branches | Git Settings.
// main_N.png = the group icon.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcons
{
    // Blue lines and orange nodes: both are easy to see on the dark and on the light SOLIDWORKS theme.
    static readonly Color Ink = Color.FromArgb(66, 142, 222);
    static readonly Color Orange = Color.FromArgb(240, 96, 48);
    static readonly Color OrangeRing = Color.FromArgb(180, 58, 20);

    static int Main(string[] args)
    {
        string dir = args[0];
        Directory.CreateDirectory(dir);
        Action<Graphics>[] icons = { Commit, CommitWithNote, History, Branches, Gear };
        foreach (int s in new[] { 20, 32, 40, 64, 96, 128 })
        {
            using (var strip = new Bitmap(s * icons.Length, s, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(strip))
            {
                Setup(g);
                for (int i = 0; i < icons.Length; i++) Draw(g, i * s, s, icons[i]);
                strip.Save(Path.Combine(dir, "toolbar_" + s + ".png"), ImageFormat.Png);
            }
            using (var main = new Bitmap(s, s, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(main))
            {
                Setup(g);
                Draw(g, 0, s, Branches);
                main.Save(Path.Combine(dir, "main_" + s + ".png"), ImageFormat.Png);
            }
        }
        if (args.Length > 1) WriteIco(args[1], new[] { 16, 24, 32, 48, 64, 128, 256 }, Branches);
        Console.WriteLine("icons: " + dir);
        return 0;
    }

    /// <summary>An .ico file with one PNG image for each size (Windows Vista and later read this format).</summary>
    static void WriteIco(string path, int[] sizes, Action<Graphics> icon)
    {
        var images = new System.Collections.Generic.List<byte[]>();
        foreach (int s in sizes)
        {
            using (var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            using (var ms = new MemoryStream())
            {
                Setup(g);
                Draw(g, 0, s, icon);
                bmp.Save(ms, ImageFormat.Png);
                images.Add(ms.ToArray());
            }
        }
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write((short)0);
            w.Write((short)1);
            w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((short)1);
                w.Write((short)32);
                w.Write(images[i].Length);
                w.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] img in images) w.Write(img);
        }
    }

    static void Setup(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
    }

    // Each icon is drawn on a 32 x 32 grid and scaled to the real size.
    static void Draw(Graphics g, int x, int s, Action<Graphics> icon)
    {
        GraphicsState state = g.Save();
        g.SetClip(new Rectangle(x, 0, s, s));
        g.TranslateTransform(x, 0);
        g.ScaleTransform(s / 32f, s / 32f);
        icon(g);
        g.Restore(state);
    }

    static void Node(Graphics g, float cx, float cy, float r)
    {
        using (var b = new SolidBrush(Orange)) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
        using (var p = new Pen(OrangeRing, 1.6f)) g.DrawEllipse(p, cx - r, cy - r, 2 * r, 2 * r);
    }

    // The Git commit sign: a line with a node in the middle.
    static void Commit(Graphics g)
    {
        using (var p = new Pen(Ink, 3.6f))
        {
            g.DrawLine(p, 1, 16, 9, 16);
            g.DrawLine(p, 23, 16, 31, 16);
        }
        Node(g, 16, 16, 7.5f);
    }

    // The commit sign above a note.
    static void CommitWithNote(Graphics g)
    {
        using (var p = new Pen(Ink, 3.4f))
        {
            g.DrawLine(p, 1, 9, 10, 9);
            g.DrawLine(p, 22, 9, 31, 9);
        }
        Node(g, 16, 9, 6.5f);
        using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, 5, 18, 22, 13);
        using (var p = new Pen(Ink, 2.4f))
        {
            g.DrawRectangle(p, 5, 18, 22, 13);
            g.DrawLine(p, 9, 22.5f, 23, 22.5f);
            g.DrawLine(p, 9, 27, 19, 27);
        }
    }

    // A time line: three versions, each with a small picture card.
    static void History(Graphics g)
    {
        using (var p = new Pen(Ink, 3f)) g.DrawLine(p, 7, 3, 7, 29);
        foreach (float y in new[] { 6f, 16f, 26f })
        {
            Node(g, 7, y, 3.8f);
            using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, 14, y - 3.5f, 15, 7);
            using (var p = new Pen(Ink, 2f)) g.DrawRectangle(p, 14, y - 3.5f, 15, 7);
        }
    }

    // A fork: one line that becomes two branches.
    static void Branches(Graphics g)
    {
        using (var p = new Pen(Ink, 3.4f))
        {
            g.DrawLine(p, 10, 27, 10, 6);
            g.DrawBezier(p, 10, 22, 10, 15, 23, 16, 23, 8);
        }
        Node(g, 10, 6, 4.6f);
        Node(g, 23, 8, 4.6f);
        Node(g, 10, 26, 4.6f);
    }

    // A gear with an orange center.
    static void Gear(Graphics g)
    {
        using (var path = new GraphicsPath())
        {
            const int teeth = 8;
            for (int i = 0; i < teeth * 2; i++)
            {
                double a0 = Math.PI * 2 * i / (teeth * 2), a1 = Math.PI * 2 * (i + 1) / (teeth * 2);
                float r = i % 2 == 0 ? 14f : 10.5f;
                path.AddLine(16 + r * (float)Math.Cos(a0), 16 + r * (float)Math.Sin(a0), 16 + r * (float)Math.Cos(a1), 16 + r * (float)Math.Sin(a1));
            }
            path.CloseFigure();
            using (var b = new SolidBrush(Ink)) g.FillPath(b, path);
        }
        using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, 9, 9, 14, 14);
        Node(g, 16, 16, 4.5f);
    }
}
