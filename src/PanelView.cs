using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace NccamHoleCounter
{
    /// <summary>
    /// Colors (from the data-visualization reference palette):
    /// holes use the blue ordinal ramp, small holes light and large holes dark;
    /// the selected tool is orange (categorical slot 2) and everything else is dimmed.
    /// </summary>
    public static class Palette
    {
        public static readonly Color Surface = ColorTranslator.FromHtml("#ffffff");
        public static readonly Color Plane = ColorTranslator.FromHtml("#f9f9f9");
        public static readonly Color Ink = ColorTranslator.FromHtml("#191919");
        public static readonly Color Ink2 = ColorTranslator.FromHtml("#666666");
        public static readonly Color Grid = ColorTranslator.FromHtml("#e7e7e7");
        public static readonly Color Baseline = ColorTranslator.FromHtml("#c2c2c2");
        public static readonly Color Highlight = ColorTranslator.FromHtml("#f47230");
        public static readonly Color Band = ColorTranslator.FromHtml("#efefef");

        // blue ramp steps 250 .. 700 (ordinal: the lightest step still clears 2:1 on white)
        static readonly Color[] Ramp =
        {
            ColorTranslator.FromHtml("#84b9f3"), ColorTranslator.FromHtml("#6aabf1"), ColorTranslator.FromHtml("#519ced"),
            ColorTranslator.FromHtml("#338ced"), ColorTranslator.FromHtml("#257de0"), ColorTranslator.FromHtml("#2370cd"),
            ColorTranslator.FromHtml("#1b64be"), ColorTranslator.FromHtml("#1757ac"), ColorTranslator.FromHtml("#0f4a96"),
            ColorTranslator.FromHtml("#0e3d7e")
        };

        public static string Key(double d) { return d.ToString("0.000", CultureInfo.InvariantCulture); }

        /// <summary>Color for every hole size in the view, light (small) to dark (large).</summary>
        public static Dictionary<string, Color> ForDiameters(IEnumerable<double> diameters)
        {
            List<double> list = diameters.Select(d => Math.Round(d, 3)).Distinct().OrderBy(d => d).ToList();
            Dictionary<string, Color> map = new Dictionary<string, Color>();
            for (int i = 0; i < list.Count; i++)
            {
                int step = list.Count == 1 ? 4 : (int)Math.Round(i * (Ramp.Length - 1) / (double)(list.Count - 1));
                map[Key(list[i])] = Ramp[step];
            }
            return map;
        }
    }

    public class HoleRef
    {
        public ProgramResult Program;
        public Hit Hit;
    }

    public class PanelView : Control
    {
        List<ProgramResult> programs = new List<ProgramResult>();
        Dictionary<string, Color> colors = new Dictionary<string, Color>();
        RectangleF world;                 // mm
        double scale = 1;                 // pixels per mm
        double panX, panY;                // screen position of world (0,0)
        bool hasView;
        Point dragStart;
        bool dragging;
        double dragPanX, dragPanY;
        HoleRef hover;
        readonly ToolTip tip = new ToolTip();

        public ProgramResult HighlightProgram;
        public int HighlightTool = -1;
        public double HighlightDiameter = double.NaN;
        public bool ShowRout = true;

        public event EventHandler<HoleEventArgs> HoleClicked;
        public event EventHandler<PointerEventArgs> PointerMoved;

        public PanelView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Palette.Plane;
            tip.InitialDelay = 150;
            tip.ReshowDelay = 50;
        }

        public Dictionary<string, Color> Colors { get { return colors; } }

        public void SetPrograms(IEnumerable<ProgramResult> list)
        {
            programs = list.ToList();
            colors = Palette.ForDiameters(programs.SelectMany(p => p.ToolSummaries.Where(t => t.HasDiameter).Select(t => t.Diameter)));
            world = ComputeWorld(programs);
            hover = null;
            FitToWindow();
        }

        public void ClearHighlight()
        {
            HighlightProgram = null;
            HighlightTool = -1;
            HighlightDiameter = double.NaN;
            Invalidate();
        }

        public bool HasHighlight
        {
            get { return HighlightProgram != null || !double.IsNaN(HighlightDiameter); }
        }

        public static RectangleF ComputeWorld(List<ProgramResult> progs)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (ProgramResult p in progs)
            {
                foreach (Hit h in p.Hits)
                {
                    double r = p.GetDiameter(h.Tool) / 2;
                    x0 = Math.Min(x0, h.X - r); x1 = Math.Max(x1, h.X + r);
                    y0 = Math.Min(y0, h.Y - r); y1 = Math.Max(y1, h.Y + r);
                }
                foreach (RoutPath rp in p.RoutPaths)
                    foreach (PointD q in rp.Points)
                    {
                        x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X);
                        y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y);
                    }
            }
            if (x0 > x1) return new RectangleF(0, 0, 457, 610);
            const double margin = 8;
            return RectangleF.FromLTRB((float)(x0 - margin), (float)(y0 - margin), (float)(x1 + margin), (float)(y1 + margin));
        }

        public void FitToWindow()
        {
            Rectangle c = ClientRectangle;
            if (c.Width < 10 || c.Height < 10) { hasView = false; Invalidate(); return; }
            FitInto(c, world, out scale, out panX, out panY);
            hasView = true;
            Invalidate();
        }

        static void FitInto(RectangleF area, RectangleF w, out double s, out double px, out double py)
        {
            double pad = 12;
            double sx = (area.Width - 2 * pad) / Math.Max(w.Width, 1);
            double sy = (area.Height - 2 * pad) / Math.Max(w.Height, 1);
            s = Math.Max(0.01, Math.Min(sx, sy));
            double cx = w.Left + w.Width / 2.0, cy = w.Top + w.Height / 2.0;
            px = area.Left + area.Width / 2.0 - cx * s;
            py = area.Top + area.Height / 2.0 + cy * s;   // y up
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!hasView) FitToWindow();
        }

        // ------------------------------------------------------------------ painting

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Palette.Plane);
            if (!hasView) FitToWindow();
            if (programs.Count == 0 || programs.All(p => p.Hits.Count == 0 && p.RoutPaths.Count == 0))
            {
                using (Font f = new Font(Font.FontFamily, 10f))
                using (Brush b = new SolidBrush(Palette.Ink2))
                {
                    StringFormat sf = new StringFormat();
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    string msg = programs.Count == 0 ? "Open job files to see the panel" : "This program has no holes or rout paths to show";
                    g.DrawString(msg, f, b, ClientRectangle, sf);
                }
                return;
            }
            Render(g, scale, panX, panY, ClientRectangle, true);
        }

        /// <summary>Draws the panel. Used for the screen and for printing.</summary>
        public void Render(Graphics g, double s, double px, double py, RectangleF clip, bool screen)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Func<double, float> sx = v => (float)(px + v * s);
            Func<double, float> sy = v => (float)(py - v * s);

            // panel area
            RectangleF pr = RectangleF.FromLTRB(sx(world.Left), sy(world.Bottom), sx(world.Right), sy(world.Top));
            using (Brush surf = new SolidBrush(Palette.Surface)) g.FillRectangle(surf, pr);

            // grid every 50 mm (10 mm when zoomed in)
            double stepMm = s * 50 < 40 ? 100 : (s * 10 > 60 ? 10 : 50);
            using (Pen grid = new Pen(Palette.Grid, 1f))
            using (Font f = new Font("Segoe UI", 7.5f))
            using (Brush lab = new SolidBrush(Palette.Ink2))
            {
                double gx0 = Math.Ceiling(world.Left / stepMm) * stepMm;
                for (double gx = gx0; gx <= world.Right; gx += stepMm)
                {
                    g.DrawLine(grid, sx(gx), pr.Top, sx(gx), pr.Bottom);
                    g.DrawString(gx.ToString("0", CultureInfo.InvariantCulture), f, lab, sx(gx) + 2, pr.Bottom - f.GetHeight(g) - 1);
                }
                double gy0 = Math.Ceiling(world.Top / stepMm) * stepMm;
                for (double gy = gy0; gy <= world.Bottom; gy += stepMm)
                {
                    g.DrawLine(grid, pr.Left, sy(gy), pr.Right, sy(gy));
                    g.DrawString(gy.ToString("0", CultureInfo.InvariantCulture), f, lab, pr.Left + 2, sy(gy) - f.GetHeight(g));
                }
            }
            using (Pen border = new Pen(Palette.Baseline, 1f)) g.DrawRectangle(border, pr.X, pr.Y, pr.Width, pr.Height);

            bool hl = HasHighlight;

            // rout paths (context)
            if (ShowRout)
            {
                using (Pen rp = new Pen(hl ? Palette.Baseline : Palette.Ink2, 1f))
                {
                    foreach (ProgramResult p in programs)
                        foreach (RoutPath path in p.RoutPaths)
                        {
                            if (path.Points.Count < 2) continue;
                            PointF[] pts = new PointF[path.Points.Count];
                            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(sx(path.Points[i].X), sy(path.Points[i].Y));
                            g.DrawLines(rp, pts);
                        }
                }
            }

            // holes: dimmed / normal first, highlighted on top
            List<HoleRef> top = new List<HoleRef>();
            Dictionary<Color, SolidBrush> brushes = new Dictionary<Color, SolidBrush>();
            try
            {
                SolidBrush dim = new SolidBrush(Palette.Baseline);
                brushes[Palette.Baseline] = dim;
                float minR = screen ? 1.2f : 0.8f;
                foreach (ProgramResult p in programs)
                {
                    Dictionary<int, double> dia = new Dictionary<int, double>();
                    foreach (ToolSummary t in p.ToolSummaries) dia[t.Tool] = t.HasDiameter ? t.Diameter : 0;
                    foreach (Hit h in p.Hits)
                    {
                        double d;
                        dia.TryGetValue(h.Tool, out d);
                        float cx = sx(h.X), cy = sy(h.Y);
                        float r = Math.Max(minR, (float)(d / 2 * s));
                        if (cx + r < clip.Left || cx - r > clip.Right || cy + r < clip.Top || cy - r > clip.Bottom) continue;
                        if (hl && IsHighlighted(p, h, d))
                        {
                            HoleRef hr = new HoleRef();
                            hr.Program = p;
                            hr.Hit = h;
                            top.Add(hr);
                            continue;
                        }
                        Color c;
                        if (hl) c = Palette.Baseline;
                        else if (!colors.TryGetValue(Palette.Key(d), out c)) c = Palette.Ink2;
                        SolidBrush b;
                        if (!brushes.TryGetValue(c, out b)) { b = new SolidBrush(c); brushes[c] = b; }
                        g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
                    }
                }
                if (top.Count > 0)
                {
                    using (Brush hb = new SolidBrush(Palette.Highlight))
                    using (Pen ring = new Pen(Palette.Surface, screen ? 1.5f : 0.3f))
                    {
                        float minHr = screen ? 3f : 1.6f;
                        float ringFrom = screen ? 3.5f : 2.5f;
                        foreach (HoleRef hr in top)
                        {
                            double d = hr.Program.GetDiameter(hr.Hit.Tool);
                            float cx = sx(hr.Hit.X), cy = sy(hr.Hit.Y);
                            float r = Math.Max(minHr, (float)(d / 2 * s));
                            g.FillEllipse(hb, cx - r, cy - r, 2 * r, 2 * r);
                            if (r >= ringFrom) g.DrawEllipse(ring, cx - r, cy - r, 2 * r, 2 * r);
                        }
                    }
                }
            }
            finally
            {
                foreach (SolidBrush b in brushes.Values) b.Dispose();
            }

            // hovered hole
            if (screen && hover != null)
            {
                double d = hover.Program.GetDiameter(hover.Hit.Tool);
                float cx = sx(hover.Hit.X), cy = sy(hover.Hit.Y);
                float r = Math.Max(4f, (float)(d / 2 * s) + 2);
                using (Pen p = new Pen(Palette.Ink, 2f)) g.DrawEllipse(p, cx - r, cy - r, 2 * r, 2 * r);
            }

            // scale bar
            if (screen) DrawScaleBar(g, s);
        }

        void DrawScaleBar(Graphics g, double s)
        {
            double[] options = { 1, 2, 5, 10, 20, 50, 100, 200 };
            double len = options[options.Length - 1];
            foreach (double o in options) if (o * s >= 60) { len = o; break; }
            float px = (float)(len * s);
            float x1 = ClientSize.Width - 14, x0 = x1 - px, y = ClientSize.Height - 14;
            using (Pen p = new Pen(Palette.Ink2, 1.5f))
            using (Font f = new Font("Segoe UI", 8f))
            using (Brush b = new SolidBrush(Palette.Ink2))
            {
                g.DrawLine(p, x0, y, x1, y);
                g.DrawLine(p, x0, y - 4, x0, y + 1);
                g.DrawLine(p, x1, y - 4, x1, y + 1);
                string t = len.ToString("0", CultureInfo.InvariantCulture) + " mm";
                SizeF sz = g.MeasureString(t, f);
                g.DrawString(t, f, b, x1 - sz.Width, y - sz.Height - 3);
            }
        }

        bool IsHighlighted(ProgramResult p, Hit h, double d)
        {
            if (!double.IsNaN(HighlightDiameter)) return Math.Abs(d - HighlightDiameter) < 0.0005;
            if (HighlightProgram != p) return false;
            return HighlightTool < 0 || h.Tool == HighlightTool;
        }

        /// <summary>Draws the whole panel fitted into a rectangle (for printing).</summary>
        public void RenderFitted(Graphics g, RectangleF area)
        {
            double s, px, py;
            FitInto(area, world, out s, out px, out py);
            Render(g, s, px, py, area, false);
        }

        // ------------------------------------------------------------------ interaction

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            double f = e.Delta > 0 ? 1.25 : 1 / 1.25;
            double ns = Math.Max(0.05, Math.Min(400, scale * f));
            double wx = (e.X - panX) / scale, wy = (panY - e.Y) / scale;
            scale = ns;
            panX = e.X - wx * scale;
            panY = e.Y + wy * scale;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle)
            {
                dragging = true;
                dragStart = e.Location;
                dragPanX = panX;
                dragPanY = panY;
                Cursor = Cursors.SizeAll;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool click = dragging && Math.Abs(e.X - dragStart.X) < 4 && Math.Abs(e.Y - dragStart.Y) < 4;
            dragging = false;
            Cursor = Cursors.Default;
            if (click && e.Button == MouseButtons.Left && HoleClicked != null)
            {
                HoleRef h = FindHole(e.Location);
                HoleClicked(this, new HoleEventArgs(h));
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            FitToWindow();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                panX = dragPanX + (e.X - dragStart.X);
                panY = dragPanY + (e.Y - dragStart.Y);
                Invalidate();
                return;
            }
            if (programs.Count == 0) return;
            double wx = (e.X - panX) / scale, wy = (panY - e.Y) / scale;
            HoleRef h = FindHole(e.Location);
            if (!SameHole(h, hover))
            {
                hover = h;
                Invalidate();
                if (h == null) tip.Hide(this);
                else tip.Show(Describe(h), this, e.X + 16, e.Y + 16);
            }
            if (PointerMoved != null) PointerMoved(this, new PointerEventArgs(wx, wy, h));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            tip.Hide(this);
            if (hover != null) { hover = null; Invalidate(); }
        }

        static bool SameHole(HoleRef a, HoleRef b)
        {
            if (a == null || b == null) return a == b;
            return a.Hit == b.Hit;
        }

        public HoleRef FindHole(Point pt)
        {
            HoleRef best = null;
            double bestD = 7;   // pixels: the hit target is bigger than the mark
            bool hl = HasHighlight;
            foreach (ProgramResult p in programs)
                foreach (Hit h in p.Hits)
                {
                    double dx = panX + h.X * scale - pt.X;
                    double dy = panY - h.Y * scale - pt.Y;
                    if (Math.Abs(dx) > 60 || Math.Abs(dy) > 60) continue;
                    double r = p.GetDiameter(h.Tool) / 2 * scale;
                    double d = Math.Sqrt(dx * dx + dy * dy) - r;
                    if (hl && IsHighlighted(p, h, p.GetDiameter(h.Tool))) d -= 3;   // prefer highlighted holes
                    if (d < bestD)
                    {
                        bestD = d;
                        best = new HoleRef();
                        best.Program = p;
                        best.Hit = h;
                    }
                }
            return best;
        }

        public static string Describe(HoleRef h)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            double d = h.Program.GetDiameter(h.Hit.Tool);
            string kind;
            switch (h.Hit.Kind)
            {
                case HitKind.Text: kind = "Drilled text"; break;
                case HitKind.Stepped: kind = "Step and repeat"; break;
                default: kind = "Single hole"; break;
            }
            if (h.Hit.IsCheckHole) kind = "Tool-check hole";
            return "T" + h.Hit.Tool.ToString("00") + "   " + d.ToString("0.000", inv) + " mm\n" +
                   "X " + h.Hit.X.ToString("0.000", inv) + "   Y " + h.Hit.Y.ToString("0.000", inv) + "\n" +
                   kind + "   (" + h.Program.DisplayName + ", line " + h.Hit.Line + ")";
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }
    }

    public class HoleEventArgs : EventArgs
    {
        public HoleRef Hole;
        public HoleEventArgs(HoleRef h) { Hole = h; }
    }

    public class PointerEventArgs : EventArgs
    {
        public double X;
        public double Y;
        public HoleRef Hole;
        public PointerEventArgs(double x, double y, HoleRef h) { X = x; Y = y; Hole = h; }
    }

    /// <summary>Prints the panel picture with a legend of hole sizes.</summary>
    public class PicturePrinter : PrintDocument
    {
        readonly PanelView view;
        readonly Report report;
        readonly List<DiameterTotal> legend;

        public PicturePrinter(PanelView view, Report report)
        {
            this.view = view;
            this.report = report;
            legend = DiameterTotal.Build(report.Programs);
            DocumentName = "Panel picture " + report.Title;
        }

        protected override void OnPrintPage(PrintPageEventArgs e)
        {
            Graphics g = e.Graphics;
            RectangleF m = e.MarginBounds;
            using (Font title = new Font("Segoe UI", 13f, FontStyle.Bold))
            using (Font small = new Font("Segoe UI", 7.5f))
            using (Brush ink = new SolidBrush(Palette.Ink))
            using (Brush ink2 = new SolidBrush(Palette.Ink2))
            {
                float y = m.Top;
                g.DrawString("Panel picture  -  " + report.Title, title, ink, m.Left, y);
                y += title.GetHeight(g);
                g.DrawString(report.Subtitle + "   Printed " + DateTime.Now.ToString("dd-MM-yyyy HH:mm"), small, ink2, m.Left, y);
                y += small.GetHeight(g) + 6;

                // legend: hole sizes with their color, in columns at the bottom
                int cols = 4;
                float lh = small.GetHeight(g) + 2;
                int rows = (legend.Count + cols - 1) / cols;
                float legendH = rows * lh + 6;
                RectangleF pic = new RectangleF(m.Left, y, m.Width, m.Bottom - y - legendH);
                g.SetClip(pic);
                view.RenderFitted(g, pic);
                g.ResetClip();

                float ly = pic.Bottom + 6;
                float cw = m.Width / cols;
                for (int i = 0; i < legend.Count; i++)
                {
                    DiameterTotal d = legend[i];
                    float lx = m.Left + (i / rows) * cw;
                    float yy = ly + (i % rows) * lh;
                    Color c;
                    if (!view.Colors.TryGetValue(Palette.Key(d.Diameter), out c)) c = Palette.Ink2;
                    using (Brush b = new SolidBrush(c)) g.FillEllipse(b, lx, yy + 2, lh - 5, lh - 5);
                    g.DrawString((d.HasDiameter ? Report.Dia(d.Diameter) : "?") + " mm   " + d.Total + " hits", small, ink, lx + lh, yy);
                }
            }
            e.HasMorePages = false;
        }
    }
}
