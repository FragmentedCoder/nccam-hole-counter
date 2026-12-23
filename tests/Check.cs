using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NccamHoleCounter
{
    /// <summary>Console check: counts every job file and compares with the result sheets.</summary>
    public static class Check
    {
        public static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("usage: HoleCounterCheck <jobs folder> <expected.txt> [--all]");
                return 2;
            }
            string jobs = args[0];
            bool all = args.Contains("--all");
            TextFont font = TextFont.Parse(TextFont.DefaultDefinition);
            Dictionary<string, ProgramResult> results = new Dictionary<string, ProgramResult>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(jobs).OrderBy(p => p))
            {
                ProgramResult r = ExcellonParser.ParseFile(f, font);
                results[Path.GetFileName(f)] = r;
                if (all) Print(r);
            }

            int pass = 0, fail = 0;
            foreach (string raw in File.ReadAllLines(args[1]))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                ProgramResult r;
                if (!results.TryGetValue(p[0], out r))
                {
                    Console.WriteLine("MISSING FILE  " + line);
                    fail++;
                    continue;
                }
                if (p[1] == "TOTAL")
                {
                    int exp = int.Parse(p[2]);
                    Report(line, r.TotalHits == exp, "total " + r.TotalHits, ref pass, ref fail);
                    continue;
                }
                int tool = int.Parse(p[1].Substring(1));
                ToolSummary ts = r.ToolSummaries.FirstOrDefault(t => t.Tool == tool);
                int total = int.Parse(p[2]), check = int.Parse(p[3]), text = int.Parse(p[4]);
                if (ts == null)
                {
                    Report(line, false, "tool not found", ref pass, ref fail);
                    continue;
                }
                bool ok = ts.Total == total && ts.CheckHoles == check && ts.TextHoles == text;
                Report(line, ok, "got " + ts.Total + " check " + ts.CheckHoles + " text " + ts.TextHoles + "  [" + ts.CountText + "]", ref pass, ref fail);
            }
            Console.WriteLine();
            Console.WriteLine("PASSED " + pass + "   FAILED " + fail);
            return fail == 0 ? 0 : 1;
        }

        static void Report(string line, bool ok, string got, ref int pass, ref int fail)
        {
            if (ok) pass++; else fail++;
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + line.PadRight(36) + "  " + got);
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
