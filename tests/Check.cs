using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace NccamHoleCounter
{
    /// <summary>
    /// Console check: counts every program in a folder and compares the results with a file of
    /// expected numbers. The line types are described in tests\sample-expected.txt.
    /// Exit code 0 = everything matches, 1 = something differs, 2 = wrong usage.
    /// </summary>
    public static class Check
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static int pass, fail;

        public static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("usage: HoleCounterCheck <jobs folder> <expected.txt> [--all]");
                return 2;
            }
            bool all = args.Contains("--all");
            TextFont font = TextFont.Parse(TextFont.DefaultDefinition);
            Dictionary<string, ProgramResult> results = new Dictionary<string, ProgramResult>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(args[0]).OrderBy(p => p))
            {
                ProgramResult r = ExcellonParser.ParseFile(f, font);
                results[Path.GetFileName(f)] = r;
                if (all) Print(r);
            }
            List<JobGroup> jobs = JobGroup.Group(results.Values.Where(r => r.LooksLikeExcellon));

            foreach (string raw in File.ReadAllLines(args[1]))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                try
                {
                    if (p[0] == "JOB" || p[0] == "SIZE") CheckJob(line, p, jobs);
                    else if (results.ContainsKey(p[0])) CheckProgram(line, p, results[p[0]]);
                    else Report(line, false, "file not found");
                }
                catch (Exception ex)
                {
                    Report(line, false, "cannot check this line: " + ex.Message);
                }
            }
            Console.WriteLine();
            Console.WriteLine("PASSED " + pass + "   FAILED " + fail);
            if (pass + fail == 0)
            {
                Console.WriteLine("There was nothing to check.");
                return 1;
            }
            return fail == 0 ? 0 : 1;
        }

        static void CheckProgram(string line, string[] p, ProgramResult r)
        {
            switch (p[1])
            {
                case "TOTAL":
                    Report(line, r.TotalHits == int.Parse(p[2]), "total " + r.TotalHits);
                    return;
                case "WARNINGS":
                    Report(line, r.WarningCount == int.Parse(p[2]), "warnings " + r.WarningCount);
                    return;
                case "SKIPPED":
                    Report(line, !r.LooksLikeExcellon, r.LooksLikeExcellon ? "read as an NC program" : "skipped");
                    return;
                case "HOLE":
                    {
                        int t = Tool(p[2]);
                        double x = Number(p[3]), y = Number(p[4]);
                        int n = r.Hits.Count(h => h.Tool == t && Math.Abs(h.X - x) < 0.001 && Math.Abs(h.Y - y) < 0.001);
                        Report(line, n == 1, n + " hole(s) there");
                        return;
                    }
                case "ROUT":
                    {
                        RoutToolSummary rt = r.RoutTools.FirstOrDefault(t => t.ToolText == p[2]);
                        if (rt == null) { Report(line, false, "rout tool not found"); return; }
                        Report(line, rt.Paths == int.Parse(p[3]) && Math.Abs(rt.Length - Number(p[4])) < 0.05,
                            rt.Paths + " cuts, " + rt.Length.ToString("0.00", Inv) + " mm");
                        return;
                    }
            }

            bool named = p[1] == "DIA" || p[1] == "DEPTH" || p[1] == "STOPS";
            int tool = Tool(named ? p[2] : p[1]);
            ToolSummary ts = r.ToolSummaries.FirstOrDefault(t => t.Tool == tool);
            if (ts == null)
            {
                Report(line, false, "tool not found");
                return;
            }
            switch (p[1])
            {
                case "DIA":
                    Report(line, ts.HasDiameter && Math.Abs(ts.Diameter - Number(p[3])) < 0.0005, ts.Diameter.ToString("0.000", Inv) + " mm");
                    return;
                case "DEPTH":
                    Report(line, Math.Abs(ts.Depth - Number(p[3])) < 0.0005, ts.Depth.ToString("0.000", Inv) + " mm");
                    return;
                case "STOPS":
                    string got = string.Join(",", ts.SectionCounts.Where(c => c > 0).Select(c => c.ToString()).ToArray());
                    Report(line, got == p[3], got);
                    return;
            }
            bool ok = ts.Total == int.Parse(p[2]) && ts.CheckHoles == int.Parse(p[3]) && ts.TextHoles == int.Parse(p[4]);
            Report(line, ok, "got " + ts.Total + " check " + ts.CheckHoles + " text " + ts.TextHoles + "  [" + ts.CountText + "]");
        }

        static void CheckJob(string line, string[] p, List<JobGroup> jobs)
        {
            JobGroup g = jobs.FirstOrDefault(j => j.Key == p[1].ToLowerInvariant());
            if (g == null)
            {
                Report(line, false, "job not found");
                return;
            }
            List<ProgramResult> selected = g.Selected(new JobOptions());
            if (p[0] == "JOB")
            {
                string got = string.Join(" ", selected.Select(r => DiameterTotal.ProgramLabel(r)).ToArray());
                Report(line, got == string.Join(" ", p.Skip(2).ToArray()), got);
                return;
            }
            double dia = Number(p[2]);
            DiameterTotal d = DiameterTotal.Build(selected).FirstOrDefault(t => Math.Abs(t.Diameter - dia) < 0.0005);
            Report(line, d != null && d.Total == int.Parse(p[3]), d == null ? "size not found" : "total " + d.Total);
        }

        static int Tool(string s) { return int.Parse(s.Substring(1)); }
        static double Number(string s) { return double.Parse(s, Inv); }

        static void Report(string line, bool ok, string got)
        {
            if (ok) pass++; else fail++;
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + line.PadRight(42) + "  " + got);
        }

        static void Print(ProgramResult r)
        {
            Console.WriteLine("=== " + r.FileName + "  (" + r.Name.KindName + ")  TOTAL HITS " + r.TotalHits);
            foreach (ToolSummary t in r.ToolSummaries)
                Console.WriteLine(string.Format("   {0}  {1,7:0.000}  {2,-12} total {3,6}  {4}", t.ToolText, t.Diameter, t.CountText, t.Total, t.Remarks));
            foreach (RoutToolSummary t in r.RoutTools)
                Console.WriteLine(string.Format("   {0}  {1,7:0.000}  rout  paths {2}  length {3:0} mm{4}", t.ToolText, t.Diameter, t.Paths, t.Length, t.HasComp ? "  CP" + t.Comp.ToString("00") + "=" + t.CompValue.ToString("0.000") : ""));
            foreach (ProgramMessage m in r.Messages.Where(m => m.Level != MessageLevel.Info))
                Console.WriteLine("   [" + m.Level + "] line " + m.Line + ": " + m.Text);
        }
    }
}
