// The canvas of the history window: the tree of versions (lanes for branches), and a card with a picture
// for each file of each version. It is a scrolling panel with its own painting.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace SolidWorksGit
{
    public sealed class Card
    {
        public Row Row;
        public string Rel;
        public string Name;
        public char Status;        // version row: A, M, D, T. "Now" row: ' ', M, ?
        public FileChange Change;  // null in the "now" row
        public string FullPath;    // only in the "now" row
        public string Key;         // key of the picture in the memory cache
        public Thumb Thumb;
        public bool NoPicture;
        public Rectangle Bounds;
    }

    public sealed class Row
    {
        public bool IsNow;
        public CommitInfo Commit;
        public string Title;
        public string Detail;
        public List<Card> Cards = new List<Card>();
        public GraphRow Graph;
        public int Top;
        public int Height;
        public Rectangle Header;
    }

    public sealed class TimelineView : Panel
    {
        public List<Row> Rows = new List<Row>();
        public int Lanes = 1;
        public Card Hover;
        public Card Selected;
        public Row SelectedRow;
        public event Action<Card> CardOpen;
        public event Action<Card, Point> CardMenu;
        public event Action<Row, Point> RowMenu;
        public string EmptyText = "";

        Palette pal = Theme.Current;
        readonly float scale;
        readonly Font titleFont, textFont, badgeFont, labelFont;
        readonly ToolTip tip = new ToolTip();
        string tipText = "";

        public int ThumbPx { get; private set; }
        int pad, laneW, nodeR, headerH, cardW, cardH, gap, nameH;

        public TimelineView()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            AutoScroll = true;
            Tag = "keep";
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = Math.Max(1f, g.DpiX / 96f);
            titleFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            textFont = new Font("Segoe UI", 9f);
            badgeFont = new Font("Segoe UI", 7f, FontStyle.Bold);
            labelFont = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            tip.InitialDelay = 600;
            SetPictureSize(Settings.Current.PicturePixels);
            SetPalette(Theme.Current);
        }

        public float DpiScale { get { return scale; } }

        int S(float v) { return (int)Math.Round(v * scale); }

        public void SetPictureSize(int px)
        {
            pad = S(10);
            laneW = S(16);
            nodeR = S(6);
            headerH = S(42);
            ThumbPx = S(px);
            cardW = ThumbPx + S(8);
            nameH = S(20);
            cardH = S(4) + ThumbPx + S(2) + nameH + S(4);
            gap = S(10);
            LayoutRows();
            Invalidate();
        }

        public void SetPalette(Palette p)
        {
            pal = p;
            BackColor = p.Back;
            tip.BackColor = p.Panel;
            tip.ForeColor = p.Text;
            Invalidate();
        }

        public void SetRows(List<Row> rows, int lanes, bool keepScroll)
        {
            Point scroll = AutoScrollPosition;
            Rows = rows;
            Lanes = Math.Max(1, lanes);
            Hover = null;
            Selected = null;
            SelectedRow = null;
            LayoutRows();
            AutoScrollPosition = keepScroll ? new Point(-scroll.X, -scroll.Y) : new Point(0, 0);
            Invalidate();
        }

        int Gutter { get { return pad + Math.Min(Lanes, 12) * laneW + S(18); } }

        int LaneX(int lane) { return pad + Math.Min(lane, 11) * laneW + laneW / 2; }

        public void LayoutRows()
        {
            if (Rows == null) return;
            int width = Math.Max(ClientSize.Width, S(320));
            int left = Gutter;
            int avail = width - left - pad;
            int perLine = Math.Max(1, (avail + gap) / (cardW + gap));
            int y = S(6);
            foreach (Row r in Rows)
            {
                r.Top = y;
                r.Header = new Rectangle(left, y + pad, width - left - pad, headerH - S(4));
                int cy = y + pad + headerH;
                for (int i = 0; i < r.Cards.Count; i++)
                {
                    int col = i % perLine;
                    int line = i / perLine;
                    r.Cards[i].Bounds = new Rectangle(left + col * (cardW + gap), cy + line * (cardH + gap), cardW, cardH);
                }
                int lines = (r.Cards.Count + perLine - 1) / perLine;
                r.Height = pad + headerH + (lines > 0 ? lines * (cardH + gap) - gap + S(6) : 0) + pad;
                y += r.Height;
            }
            AutoScrollMinSize = new Size(0, y + S(6));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutRows();
            Invalidate();
        }

        int NodeY(Row r) { return r.Top + pad + S(9); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(pal.Back);
            if (Rows.Count == 0)
            {
                TextRenderer.DrawText(g, EmptyText, textFont, ClientRectangle, pal.GrayText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
            Rectangle clip = e.ClipRectangle;
            clip.Offset(-AutoScrollPosition.X, -AutoScrollPosition.Y);

            DrawGraph(g, clip);
            FindLineNames();
            foreach (Row r in Rows)
            {
                if (r.Top > clip.Bottom || r.Top + r.Height < clip.Top) continue;
                DrawRow(g, r);
            }
        }

        readonly Dictionary<int, string> lineNames = new Dictionary<int, string>();

        /// <summary>Each line of the tree starts at its newest version (the top). If that version has a branch label,
        /// the line has the name of that branch.</summary>
        void FindLineNames()
        {
            lineNames.Clear();
            foreach (Row r in Rows)
            {
                if (r.Graph == null || r.Commit == null || lineNames.ContainsKey(r.Graph.Color)) continue;
                RefLabel lab = r.Commit.Refs.FirstOrDefault(l => l.Kind == "current" || l.Kind == "branch");
                lineNames[r.Graph.Color] = lab != null ? lab.Name : null;
            }
        }

        void DrawGraph(Graphics g, Rectangle clip)
        {
            float w = Math.Max(1.5f, S(2));
            for (int i = 0; i + 1 < Rows.Count; i++)
            {
                Row a = Rows[i], b = Rows[i + 1];
                if (a.Graph == null) continue;
                int y1 = NodeY(a), y2 = NodeY(b);
                if (y2 < clip.Top || y1 > clip.Bottom) continue;
                foreach (GraphEdge edge in a.Graph.Down)
                {
                    int x1 = LaneX(edge.From), x2 = LaneX(edge.To);
                    using (var pen = new Pen(pal.Lane(edge.Color), w))
                    {
                        if (edge.Dashed) pen.DashStyle = DashStyle.Dash;
                        if (x1 == x2)
                        {
                            g.DrawLine(pen, x1, y1, x2, y2);
                        }
                        else if (edge.FromNode && !edge.ToNode)
                        {
                            // A new branch line: a curve at the top, then straight down.
                            int c = Math.Min(S(30), (y2 - y1) / 2);
                            g.DrawBezier(pen, x1, y1, x1, y1 + c * 0.6f, x2, y1 + c * 0.4f, x2, y1 + c);
                            g.DrawLine(pen, x2, y1 + c, x2, y2);
                        }
                        else if (!edge.FromNode && edge.ToNode)
                        {
                            // A line that ends at a node in another lane: straight, then a curve at the bottom.
                            int c = Math.Min(S(30), (y2 - y1) / 2);
                            g.DrawLine(pen, x1, y1, x1, y2 - c);
                            g.DrawBezier(pen, x1, y2 - c, x1, y2 - c * 0.4f, x2, y2 - c * 0.6f, x2, y2);
                        }
                        else
                        {
                            g.DrawBezier(pen, x1, y1, x1, (y1 + y2) / 2f, x2, (y1 + y2) / 2f, x2, y2);
                        }
                    }
                }
            }
        }

        void DrawRow(Graphics g, Row r)
        {
            int width = Math.Max(ClientSize.Width, S(320));
            int left = Gutter;
            using (var pen = new Pen(pal.Separator))
                g.DrawLine(pen, left, r.Top + r.Height - 1, width - pad, r.Top + r.Height - 1);

            if (r == SelectedRow)
            {
                using (var b = new SolidBrush(Color.FromArgb(pal.Dark ? 40 : 60, pal.Accent)))
                    g.FillRectangle(b, r.Header);
            }

            int lane = r.Graph != null ? r.Graph.Lane : 0;
            Color laneColor = RowColor(r);
            int nx = LaneX(lane), ny = NodeY(r);
            var node = new Rectangle(nx - nodeR, ny - nodeR, nodeR * 2, nodeR * 2);

            // The row has the color of its line in the tree: a thin line from the node to the row,
            // and a bar along the row (title and pictures). Thus you see which line holds which files.
            int barX = left - S(11);
            using (var p = new Pen(Color.FromArgb(170, laneColor), Math.Max(1f, S(1.5f))) { DashStyle = DashStyle.Dot })
                g.DrawLine(p, nx + nodeR + S(2), ny, barX, ny);
            using (var b = new SolidBrush(Color.FromArgb(r.IsNow ? 120 : 220, laneColor)))
            using (var path = Rounded(new Rectangle(barX, r.Top + pad, S(4), Math.Max(S(8), r.Height - pad * 2)), S(2)))
                g.FillPath(b, path);
            if (r.IsNow)
            {
                using (var b = new SolidBrush(pal.Back)) g.FillEllipse(b, node);
                using (var p = new Pen(laneColor, S(2))) g.DrawEllipse(p, node);
            }
            else
            {
                bool merge = r.Commit != null && r.Commit.Parents.Length > 1;
                using (var b = new SolidBrush(laneColor)) g.FillEllipse(b, node);
                using (var p = new Pen(pal.Back, S(2))) g.DrawEllipse(p, node);
                if (merge)
                {
                    var inner = Rectangle.Inflate(node, -S(3), -S(3));
                    using (var b = new SolidBrush(pal.Back)) g.FillEllipse(b, inner);
                }
            }

            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                        TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;
            int x = left;
            int titleTop = r.Top + pad;
            if (r.Commit != null)
            {
                string date = r.Commit.Time.ToString("yyyy-MM-dd  HH:mm");
                Size ds = TextRenderer.MeasureText(g, date, titleFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                TextRenderer.DrawText(g, date, titleFont, new Rectangle(x, titleTop, ds.Width + S(2), S(20)), pal.GrayText,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
                x += ds.Width + S(6);
                foreach (RefLabel lab in r.Commit.Refs)
                {
                    x = DrawLabel(g, lab, x, titleTop + S(2), laneColor) + S(4);
                }
            }
            var titleRect = new Rectangle(x, titleTop, Math.Max(S(40), width - x - pad), S(20));
            TextRenderer.DrawText(g, r.Title, titleFont, titleRect, pal.Text, flags);
            var detailRect = new Rectangle(left, r.Top + pad + S(20), width - left - pad, S(18));
            TextRenderer.DrawText(g, r.Detail, textFont, detailRect, pal.GrayText, flags);
            // A version without its own branch label: the name of the branch of its line, in the color of the line.
            string lineName;
            if (r.Commit != null && r.Graph != null && !r.Commit.Refs.Any(l => l.Kind == "current" || l.Kind == "branch") &&
                lineNames.TryGetValue(r.Graph.Color, out lineName) && lineName != null)
            {
                Size dsz = TextRenderer.MeasureText(g, r.Detail ?? "", textFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                var nameRect = new Rectangle(detailRect.X + dsz.Width + S(8), detailRect.Y, Math.Max(S(40), detailRect.Right - detailRect.X - dsz.Width - S(8)), detailRect.Height);
                TextRenderer.DrawText(g, "branch " + lineName, textFont, nameRect, laneColor, flags);
            }

            foreach (Card c in r.Cards) DrawCard(g, c);
        }

        Color RowColor(Row r) { return r != null && r.Graph != null ? pal.Lane(r.Graph.Color) : pal.Accent; }

        static Color TextOn(Color back)
        {
            return back.R * 0.299 + back.G * 0.587 + back.B * 0.114 > 150 ? Color.FromArgb(20, 20, 20) : Color.White;
        }

        int DrawLabel(Graphics g, RefLabel lab, int x, int y, Color laneColor)
        {
            string text = lab.Kind == "tag" ? "◆ " + lab.Name : lab.Kind == "current" ? "● " + lab.Name : lab.Name;
            Size sz = TextRenderer.MeasureText(g, text, labelFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            var rect = new Rectangle(x, y, sz.Width + S(10), S(16));
            Color back, fore;
            // A branch label has the color of its line in the tree.
            if (lab.Kind == "current" || lab.Kind == "branch") { back = laneColor; fore = TextOn(laneColor); }
            else if (lab.Kind == "tag") { back = pal.Dark ? Color.FromArgb(90, 76, 20) : Color.FromArgb(255, 236, 170); fore = pal.Dark ? Color.FromArgb(255, 225, 130) : Color.FromArgb(110, 80, 0); }
            else if (lab.Kind == "remote") { back = pal.Placeholder; fore = pal.GrayText; }
            else { back = pal.Dark ? Color.FromArgb(40, 70, 110) : Color.FromArgb(214, 230, 250); fore = pal.Dark ? Color.FromArgb(180, 215, 255) : Color.FromArgb(20, 70, 140); }
            using (var path = Rounded(rect, S(4)))
            using (var b = new SolidBrush(back))
                g.FillPath(b, path);
            if (lab.Kind == "current")
                using (var path = Rounded(rect, S(4)))
                using (var p = new Pen(pal.Text, Math.Max(1f, S(1.5f))))
                    g.DrawPath(p, path);
            TextRenderer.DrawText(g, text, labelFont, rect, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
            return rect.Right;
        }

        static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        void DrawCard(Graphics g, Card c)
        {
            Rectangle b = c.Bounds;
            bool hot = c == Hover || c == Selected;
            using (var fill = new SolidBrush(c == Selected ? pal.Selected : pal.Card)) g.FillRectangle(fill, b);
            using (var pen = new Pen(hot ? pal.Accent : pal.CardBorder, hot ? S(2) : 1))
                g.DrawRectangle(pen, b.X, b.Y, b.Width - 1, b.Height - 1);
            // A strip at the top of the picture: the color of the line in the tree that holds this file version.
            using (var strip = new SolidBrush(RowColor(c.Row)))
                g.FillRectangle(strip, b.X, b.Y, b.Width, S(3));

            var area = new Rectangle(b.X + S(4), b.Y + S(4), ThumbPx, ThumbPx);
            if (c.Thumb != null && c.Thumb.Image != null)
            {
                if (pal.Dark && !c.Thumb.IsIcon)
                {
                    // SOLIDWORKS previews have a light background: a light plate keeps them readable.
                    using (var plate = new SolidBrush(Color.FromArgb(236, 236, 238))) g.FillRectangle(plate, area);
                }
                Image img = c.Thumb.Image;
                int max = c.Thumb.IsIcon ? Math.Min(ThumbPx, S(64)) : ThumbPx;
                float k = Math.Min((float)max / img.Width, (float)max / img.Height);
                if (c.Thumb.IsIcon) k = Math.Min(k, 1f);
                int w = (int)(img.Width * k), h = (int)(img.Height * k);
                var dst = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
                if (c.Status == 'D')
                {
                    using (var attr = new ImageAttributes())
                    {
                        attr.SetColorMatrix(new ColorMatrix { Matrix33 = 0.35f });
                        g.DrawImage(img, dst, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attr);
                    }
                }
                else
                {
                    g.DrawImage(img, dst);
                }
            }
            else
            {
                using (var ph = new SolidBrush(pal.Placeholder)) g.FillRectangle(ph, area);
                TextRenderer.DrawText(g, c.NoPicture ? "No picture" : "...", textFont, area, pal.GrayText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
            }

            string badge;
            Color badgeColor;
            if (Badge(c, out badge, out badgeColor))
            {
                Size sz = TextRenderer.MeasureText(badge, badgeFont);
                var br = new Rectangle(area.X + S(2), area.Y + S(2), sz.Width + S(4), sz.Height + S(1));
                using (var fill = new SolidBrush(badgeColor)) g.FillRectangle(fill, br);
                TextRenderer.DrawText(g, badge, badgeFont, br, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
            }

            var nameRect = new Rectangle(b.X + S(4), area.Bottom + S(2), b.Width - S(8), nameH);
            TextRenderer.DrawText(g, c.Name, textFont, nameRect, pal.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
        }

        bool Badge(Card c, out string text, out Color color)
        {
            text = null;
            color = Color.Gray;
            if (c.Row.IsNow)
            {
                if (c.Status == 'M') { text = "NOT SAVED"; color = pal.Accent; }
                else if (c.Status == '?') { text = "NEW"; color = Color.FromArgb(46, 125, 50); }
            }
            else
            {
                if (c.Status == 'A') { text = "NEW"; color = Color.FromArgb(46, 125, 50); }
                else if (c.Status == 'M' || c.Status == 'T') { text = "CHANGED"; color = Color.FromArgb(25, 118, 210); }
                else if (c.Status == 'D') { text = "DELETED"; color = Color.FromArgb(120, 120, 120); }
            }
            return text != null;
        }

        Point ToContent(Point p)
        {
            return new Point(p.X - AutoScrollPosition.X, p.Y - AutoScrollPosition.Y);
        }

        public Card HitTest(Point client)
        {
            Point p = ToContent(client);
            foreach (Row r in Rows)
            {
                if (p.Y < r.Top || p.Y >= r.Top + r.Height) continue;
                foreach (Card c in r.Cards)
                {
                    if (c.Bounds.Contains(p)) return c;
                }
            }
            return null;
        }

        public Row RowAt(Point client)
        {
            Point p = ToContent(client);
            foreach (Row r in Rows)
            {
                if (p.Y >= r.Top && p.Y < r.Top + r.Height) return r;
            }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Card c = HitTest(e.Location);
            if (c == Hover) return;
            Hover = c;
            Cursor = c != null ? Cursors.Hand : Cursors.Default;
            string text = c == null ? "" : TipText(c);
            if (text != tipText)
            {
                tipText = text;
                tip.SetToolTip(this, text);
            }
            Invalidate();
        }

        static string TipText(Card c)
        {
            if (c.Row.IsNow) return c.Rel + "\nDouble-click to open this file.";
            if (c.Status == 'D') return c.Rel + "\nThis version deletes the file. Double-click to open the last version before the delete.";
            return c.Rel + "\nVersion " + c.Row.Commit.Short + ". Double-click to open it as a read-only copy.";
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (Hover != null)
            {
                Hover = null;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            Card c = HitTest(e.Location);
            Row r = c != null ? c.Row : RowAt(e.Location);
            Selected = c;
            SelectedRow = c == null ? r : null;
            Invalidate();
            if (e.Button != MouseButtons.Right) return;
            if (c != null && CardMenu != null) CardMenu(c, PointToScreen(e.Location));
            else if (c == null && r != null && RowMenu != null) RowMenu(r, PointToScreen(e.Location));
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            Card c = HitTest(e.Location);
            if (c != null && CardOpen != null) CardOpen(c);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                titleFont.Dispose();
                textFont.Dispose();
                badgeFont.Dispose();
                labelFont.Dispose();
                tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>Loads the pictures on a background STA thread, top row first.</summary>
    public sealed class ThumbLoader
    {
        readonly Control owner;
        readonly Action<Card, Thumb, int> ready;
        readonly object gate = new object();
        Queue<Card> queue = new Queue<Card>();
        GitRepo repo;
        Thread thread;
        bool stopped;
        int size, maxPx;
        public int Generation;
        public int Total;
        public int Done;
        public static readonly bool Debug = System.Environment.GetEnvironmentVariable("SOLIDWORKSGIT_DEBUG") == "1";

        public ThumbLoader(Control owner, Action<Card, Thumb, int> ready)
        {
            this.owner = owner;
            this.ready = ready;
        }

        /// <summary>size = the size that Windows makes. maxPx = the largest size that stays in memory.</summary>
        public void Load(GitRepo repo, List<Card> cards, int size, int maxPx)
        {
            lock (gate)
            {
                Generation++;
                queue = new Queue<Card>(cards);
                this.repo = repo;
                this.size = size;
                this.maxPx = maxPx;
                Total = cards.Count;
                Done = 0;
                Monitor.PulseAll(gate);
            }
            if (thread == null)
            {
                thread = new Thread(Work);
                thread.IsBackground = true;
                thread.Name = "SolidWorksGit pictures";
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
        }

        public void Stop()
        {
            lock (gate)
            {
                stopped = true;
                queue.Clear();
                Monitor.PulseAll(gate);
            }
        }

        static Bitmap Shrink(Bitmap img, int maxPx)
        {
            if (img.Width <= maxPx && img.Height <= maxPx) return img;
            float k = Math.Min((float)maxPx / img.Width, (float)maxPx / img.Height);
            var small = new Bitmap(Math.Max(1, (int)(img.Width * k)), Math.Max(1, (int)(img.Height * k)), PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(img, 0, 0, small.Width, small.Height);
            }
            img.Dispose();
            return small;
        }

        void Work()
        {
            try
            {
                while (true)
                {
                    Card card;
                    GitRepo r;
                    int gen, sz, mx;
                    lock (gate)
                    {
                        while (!stopped && queue.Count == 0) Monitor.Wait(gate);
                        if (stopped) return;
                        card = queue.Dequeue();
                        r = repo;
                        gen = Generation;
                        sz = size;
                        mx = maxPx;
                    }
                    Thumb t = null;
                    try
                    {
                        if (card.FullPath != null) t = ThumbCache.ForFile(card.FullPath, sz);
                        else if (card.Change != null) t = ThumbCache.ForBlob(r, card.Change.ShowSha, card.Name, sz);
                        if (t != null) t.Image = Shrink(t.Image, mx);
                    }
                    catch (Exception ex)
                    {
                        Paths.Log("Picture of " + card.Rel + ": " + ex.Message);
                    }
                    if (Debug) Paths.Log("loader: " + card.Rel + " picture " + (t != null));
                    try
                    {
                        Card c = card;
                        Thumb th = t;
                        int g = gen;
                        owner.BeginInvoke(new Action(() => ready(c, th, g)));
                    }
                    catch (Exception)
                    {
                        return;  // the window is closed
                    }
                }
            }
            catch (Exception ex)
            {
                Paths.Log("Picture loader failed: " + ex);
            }
        }
    }
}
