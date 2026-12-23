using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.Linq;
using System.Text;

namespace NccamHoleCounter
{
    public enum RowKind { ProgramHeader, Tool, RoutTool, ProgramTotal, SectionHeader, Diameter, GrandTotal }

    /// <summary>One line of the hole list (grid, print and CSV all use these).</summary>
    public class ReportRow
    {
        public RowKind Kind;
        public ProgramResult Program;
        public ToolSummary Tool;
        public RoutToolSummary Rout;
        public DiameterTotal Dia;
        public string Title = "";
        public string ToolText = "";
        public string DiaText = "";
        public string CountText = "";
        public string TotalText = "";
        public string TextHolesText = "";
        public string Remarks = "";
        public bool HasSwatch;
        public double SwatchDiameter;

        public bool IsBand { get { return Kind == RowKind.ProgramHeader || Kind == RowKind.SectionHeader; } }
        public bool IsTotal { get { return Kind == RowKind.ProgramTotal || Kind == RowKind.GrandTotal; } }
    }

    public class Report
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public string Title = "";
        public string Subtitle = "";
        public List<ReportRow> Rows = new List<ReportRow>();
        public List<ProgramResult> Programs = new List<ProgramResult>();
        public string JobName = "";

        public static string Dia(double d) { return d.ToString("0.000", Inv); }

        public static Report ForProgram(ProgramResult p)
        {
            Report r = new Report();
            r.Programs.Add(p);
            r.JobName = p.Name.Recognized ? p.Name.Job.ToUpperInvariant() : "";
            r.Title = p.DisplayName;
            r.Subtitle = p.Name.KindName + " program  -  TOTAL HITS " + p.TotalHits;
            AddProgram(r, p, false);
            return r;
        }

        public static Report ForJob(JobGroup g, JobOptions o)
        {
            Report r = new Report();
            r.JobName = g.Name;
            List<ProgramResult> progs = g.Selected(o);
            r.Programs.AddRange(progs);
            int total = progs.Sum(p => p.TotalHits);
            r.Title = "Job " + g.Name;
            string names = string.Join(", ", progs.Select(p => DiameterTotal.ProgramLabel(p)).ToArray());
            List<string> left = new List<string>();
            if (!o.IncludeDrill) left.Add("drill");
            if (!o.IncludeMill) left.Add("milling");
            if (!o.IncludeRegistration) left.Add("registration");
            if (!o.IncludeOther) left.Add("other");
            r.Subtitle = progs.Count + " program(s): " + names +
                         (o.NewestRevisionOnly ? "  (newest revisions)" : "  (all revisions)") +
                         (left.Count > 0 ? "  -  " + string.Join(", ", left.ToArray()) + " programs left out" : "") +
                         "  -  ALL HITS " + total;
            foreach (ProgramResult p in progs) AddProgram(r, p, true);

            List<DiameterTotal> dias = DiameterTotal.Build(progs);
            if (dias.Count > 0)
            {
                ReportRow h = new ReportRow();
                h.Kind = RowKind.SectionHeader;
                h.Title = "JOB TOTAL BY HOLE SIZE  (" + string.Join(" + ", progs.Where(p => p.TotalHits > 0).Select(p => DiameterTotal.ProgramLabel(p)).ToArray()) + ")";
                r.Rows.Add(h);
                foreach (DiameterTotal d in dias)
                {
                    ReportRow row = new ReportRow();
                    row.Kind = RowKind.Diameter;
                    row.Dia = d;
                    row.DiaText = d.HasDiameter ? Dia(d.Diameter) : "?";
                    row.CountText = d.CheckHoles > 0 ? (d.Total - d.CheckHoles) + " + " + d.CheckHoles : d.Total.ToString();
                    row.TotalText = d.Total.ToString();
                    row.TextHolesText = d.TextHoles > 0 ? d.TextHoles.ToString() : "";
                    row.Remarks = string.Join(", ", d.Sources.ToArray());
                    row.HasSwatch = d.HasDiameter;
                    row.SwatchDiameter = d.Diameter;
                    r.Rows.Add(row);
                }
                ReportRow gt = new ReportRow();
                gt.Kind = RowKind.GrandTotal;
                gt.ToolText = "ALL HITS";
                gt.TotalText = total.ToString();
                gt.CountText = "";
                r.Rows.Add(gt);
            }
            return r;
        }

        static void AddProgram(Report r, ProgramResult p, bool header)
        {
            if (header)
            {
                ReportRow h = new ReportRow();
                h.Kind = RowKind.ProgramHeader;
                h.Program = p;
                h.Title = p.DisplayName + "   (" + p.Name.KindName + ")   TOTAL HITS " + p.TotalHits;
                r.Rows.Add(h);
            }
            foreach (ToolSummary t in p.ToolSummaries)
            {
                ReportRow row = new ReportRow();
                row.Kind = RowKind.Tool;
                row.Program = p;
                row.Tool = t;
                row.ToolText = t.ToolText;
                row.DiaText = t.HasDiameter ? Dia(t.Diameter) : "?";
                row.CountText = t.CountText;
                row.TotalText = t.Total.ToString();
                row.TextHolesText = t.TextHoles > 0 ? t.TextHoles.ToString() : "";
                row.Remarks = t.Remarks;
                row.HasSwatch = t.HasDiameter;
                row.SwatchDiameter = t.Diameter;
                r.Rows.Add(row);
            }
            foreach (RoutToolSummary t in p.RoutTools)
            {
                ReportRow row = new ReportRow();
                row.Kind = RowKind.RoutTool;
                row.Program = p;
                row.Rout = t;
                row.ToolText = t.ToolText;
                row.DiaText = t.HasDiameter ? Dia(t.Diameter) : "?";
                row.Remarks = "Rout" + (t.HasComp ? ", CP" + t.Comp.ToString("00") + " = " + Dia(t.CompValue) : "") +
                              ", " + t.Paths + " cut(s), " + t.Length.ToString("0", Inv) + " mm";
                r.Rows.Add(row);
            }
            ReportRow tot = new ReportRow();
            tot.Kind = RowKind.ProgramTotal;
            tot.Program = p;
            tot.ToolText = "TOTAL HITS";
            tot.TotalText = p.TotalHits.ToString();
            int check = p.ToolSummaries.Sum(t => t.CheckHoles);
            int text = p.ToolSummaries.Sum(t => t.TextHoles);
            tot.CountText = check > 0 ? (p.TotalHits - check) + " + " + check : p.TotalHits.ToString();
            tot.TextHolesText = text > 0 ? text.ToString() : "";
            if (p.ToolSummaries.Count == 0) tot.Remarks = "No drilled holes in this program";
            r.Rows.Add(tot);
        }

        /// <summary>CSV for Excel; uses the PC's list separator and decimal sign.</summary>
        public string ToCsv()
        {
            CultureInfo cur = CultureInfo.CurrentCulture;
            string sep = cur.TextInfo.ListSeparator;
            if (string.IsNullOrEmpty(sep)) sep = ";";
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Join(sep, new[] { "Job", "Program", "Type", "Tool", "Diameter (mm)", "Holes", "Check holes", "Total hits", "Text holes", "Remarks" }));
            foreach (ReportRow row in Rows)
            {
                string prog = row.Program != null ? row.Program.DisplayName : "";
                string kind = row.Program != null ? row.Program.Name.KindName : "";
                switch (row.Kind)
                {
                    case RowKind.Tool:
                        AddCsv(sb, sep, JobName, prog, kind, row.ToolText, row.Tool.HasDiameter ? row.Tool.Diameter.ToString("0.000", cur) : "",
                            row.Tool.Holes.ToString(), row.Tool.CheckHoles.ToString(), row.Tool.Total.ToString(), row.Tool.TextHoles.ToString(), row.Remarks);
                        break;
                    case RowKind.RoutTool:
                        AddCsv(sb, sep, JobName, prog, kind, row.ToolText, row.Rout.HasDiameter ? row.Rout.Diameter.ToString("0.000", cur) : "",
                            "", "", "", "", row.Remarks);
                        break;
                    case RowKind.ProgramTotal:
                        AddCsv(sb, sep, JobName, prog, kind, "TOTAL HITS", "", "", "", row.TotalText, row.TextHolesText, "");
                        break;
                    case RowKind.Diameter:
                        AddCsv(sb, sep, JobName, "JOB TOTAL", "", "", row.Dia.HasDiameter ? row.Dia.Diameter.ToString("0.000", cur) : "",
                            (row.Dia.Total - row.Dia.CheckHoles).ToString(), row.Dia.CheckHoles.ToString(), row.Dia.Total.ToString(), row.Dia.TextHoles.ToString(), row.Remarks);
                        break;
                    case RowKind.GrandTotal:
                        AddCsv(sb, sep, JobName, "JOB TOTAL", "", "ALL HITS", "", "", "", row.TotalText, "", "");
                        break;
                }
            }
            return sb.ToString();
        }

        static void AddCsv(StringBuilder sb, string sep, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) sb.Append(sep);
                string c = cells[i] ?? "";
                if (c.Contains(sep) || c.Contains("\"") || c.Contains("\n"))
                    c = "\"" + c.Replace("\"", "\"\"") + "\"";
                sb.Append(c);
            }
            sb.AppendLine();
        }
    }

    /// <summary>Prints the hole list as a table, one block per program (like the result sheet).</summary>
    public class ReportPrinter : PrintDocument
    {
        readonly Report report;
        int nextRow;
        int page;

        static readonly Color Ink = ColorTranslator.FromHtml("#191919");
        static readonly Color Ink2 = ColorTranslator.FromHtml("#666666");
        static readonly Color Band = ColorTranslator.FromHtml("#efefef");
        static readonly Color Rule = ColorTranslator.FromHtml("#c2c2c2");

        public ReportPrinter(Report report)
        {
            this.report = report;
            DocumentName = "Hole list " + report.Title;
        }

        protected override void OnBeginPrint(PrintEventArgs e)
        {
            nextRow = 0;
            page = 0;
            base.OnBeginPrint(e);
        }

        protected override void OnPrintPage(PrintPageEventArgs e)
        {
            Graphics g = e.Graphics;
            page++;
            RectangleF m = e.MarginBounds;
            using (Font title = new Font("Segoe UI", 14f, FontStyle.Bold))
            using (Font small = new Font("Segoe UI", 8f))
            using (Font body = new Font("Segoe UI", 9f))
            using (Font bold = new Font("Segoe UI", 9f, FontStyle.Bold))
            using (Brush ink = new SolidBrush(Ink))
            using (Brush ink2 = new SolidBrush(Ink2))
            using (Brush band = new SolidBrush(Band))
            using (Pen rule = new Pen(Rule, 0.5f))
            {
                float y = m.Top;
                g.DrawString("Hole list  -  " + report.Title, title, ink, m.Left, y);
                y += title.GetHeight(g) + 2;
                g.DrawString(report.Subtitle, body, ink2, m.Left, y);
                y += body.GetHeight(g) + 2;
                g.DrawString("Printed " + DateTime.Now.ToString("dd-MM-yyyy HH:mm") + " by NCCAM Hole Counter. Count = holes + tool-check holes; Text = holes in the drilled job text (included in the count).", small, ink2, new RectangleF(m.Left, y, m.Width, 30));
                y += small.GetHeight(g) * 2 + 6;

                // columns
                float[] w = { 0.12f, 0.10f, 0.13f, 0.10f, 0.08f, 0.47f };
                string[] heads = { "Tool", "Dia (mm)", "Count", "Total", "Text", "Remarks" };
                float[] x = new float[w.Length + 1];
                x[0] = m.Left;
                for (int i = 0; i < w.Length; i++) x[i + 1] = x[i] + w[i] * m.Width;
                float rowH = body.GetHeight(g) + 4;

                Action drawHead = () =>
                {
                    for (int i = 0; i < heads.Length; i++)
                        g.DrawString(heads[i], bold, ink2, x[i] + 2, y);
                    y += rowH;
                    g.DrawLine(rule, m.Left, y - 2, m.Right, y - 2);
                };
                drawHead();

                StringFormat right = new StringFormat();
                right.Alignment = StringAlignment.Far;
                StringFormat clip = new StringFormat(StringFormatFlags.NoWrap);
                clip.Trimming = StringTrimming.EllipsisCharacter;

                while (nextRow < report.Rows.Count)
                {
                    ReportRow row = report.Rows[nextRow];
                    float need = row.IsBand ? rowH + 6 : rowH;
                    if (y + need > m.Bottom - rowH)
                    {
                        e.HasMorePages = true;
                        DrawFooter(g, m, small, ink2);
                        return;
                    }
                    if (row.IsBand)
                    {
                        y += 6;
                        g.FillRectangle(band, m.Left, y, m.Width, rowH);
                        g.DrawString(row.Title, bold, ink, new RectangleF(m.Left + 2, y + 1, m.Width - 4, rowH), clip);
                        y += rowH;
                        nextRow++;
                        continue;
                    }
                    Font f = row.IsTotal ? bold : body;
                    g.DrawString(row.ToolText, f, ink, new RectangleF(x[0] + 2, y + 1, x[1] - x[0] - 4 + (row.IsTotal ? x[2] - x[1] : 0), rowH), clip);
                    g.DrawString(row.DiaText, f, ink, new RectangleF(x[1], y + 1, x[2] - x[1] - 6, rowH), right);
                    g.DrawString(row.CountText, f, ink, new RectangleF(x[2], y + 1, x[3] - x[2] - 6, rowH), right);
                    g.DrawString(row.TotalText, f, ink, new RectangleF(x[3], y + 1, x[4] - x[3] - 6, rowH), right);
                    g.DrawString(row.TextHolesText, f, ink, new RectangleF(x[4], y + 1, x[5] - x[4] - 6, rowH), right);
                    g.DrawString(row.Remarks, small, ink2, new RectangleF(x[5] + 2, y + 2, x[6] - x[5] - 2, rowH), clip);
                    y += rowH;
                    g.DrawLine(rule, m.Left, y - 1, m.Right, y - 1);
                    nextRow++;
                }
                DrawFooter(g, m, small, ink2);
                e.HasMorePages = false;
            }
        }

        void DrawFooter(Graphics g, RectangleF m, Font f, Brush b)
        {
            StringFormat right = new StringFormat();
            right.Alignment = StringAlignment.Far;
            g.DrawString("Page " + page, f, b, new RectangleF(m.Left, m.Bottom + 4, m.Width, 20), right);
        }
    }
}
