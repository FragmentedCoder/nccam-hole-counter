using System;
using System.Collections.Generic;
using System.Linq;

namespace NccamHoleCounter
{
    /// <summary>Which programs of a job go into the job report and the job total.</summary>
    public class JobOptions
    {
        public bool NewestRevisionOnly = true;
        public bool IncludeDrill = true;
        public bool IncludeMill = true;
        public bool IncludeRegistration = true;
        public bool IncludeOther = true;

        public bool Includes(ProgramKind k)
        {
            switch (k)
            {
                case ProgramKind.Drill: return IncludeDrill;
                case ProgramKind.Mill: return IncludeMill;
                case ProgramKind.Registration: return IncludeRegistration;
                default: return IncludeOther;
            }
        }
    }

    /// <summary>All program files that belong to one job, e.g. 123x456 (b, f, f1, f2, f3; revisions 601, A1, A2).</summary>
    public class JobGroup
    {
        public string Key;
        public string Name;
        public List<ProgramResult> Programs = new List<ProgramResult>();

        /// <summary>Programs in report order: drill, registration, other, mill; then by layer.</summary>
        public List<ProgramResult> Ordered()
        {
            return Programs
                .OrderBy(p => KindOrder(p.Name.Kind))
                .ThenBy(p => p.Name.Layer.Length == 0 ? 0 : 1)
                .ThenBy(p => LayerNumber(p.Name.Layer))
                .ThenBy(p => p.Name.RevisionRank)
                .ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public bool IsNewest(ProgramResult p)
        {
            foreach (ProgramResult q in Programs)
                if (q != p && q.Name.ProgramKey == p.Name.ProgramKey && Newer(q, p)) return false;
            return true;
        }

        static bool Newer(ProgramResult a, ProgramResult b)
        {
            if (a.Name.RevisionRank != b.Name.RevisionRank) return a.Name.RevisionRank > b.Name.RevisionRank;
            return a.Modified > b.Modified;
        }

        public List<ProgramResult> Selected(JobOptions o)
        {
            return Ordered().Where(p => o.Includes(p.Name.Kind) && (!o.NewestRevisionOnly || IsNewest(p))).ToList();
        }

        static int KindOrder(ProgramKind k)
        {
            switch (k)
            {
                case ProgramKind.Drill: return 0;
                case ProgramKind.Registration: return 1;
                case ProgramKind.Other: return 2;
                default: return 3;
            }
        }

        static int LayerNumber(string s)
        {
            int n;
            return int.TryParse(s, out n) ? n : 0;
        }

        public static List<JobGroup> Group(IEnumerable<ProgramResult> programs)
        {
            Dictionary<string, JobGroup> map = new Dictionary<string, JobGroup>();
            List<JobGroup> list = new List<JobGroup>();
            foreach (ProgramResult p in programs)
            {
                string key = p.Name.Recognized ? p.Name.JobKey : "(other files)";
                JobGroup g;
                if (!map.TryGetValue(key, out g))
                {
                    g = new JobGroup();
                    g.Key = key;
                    g.Name = p.Name.Recognized ? p.Name.Job.ToUpperInvariant() : "Other files";
                    map[key] = g;
                    list.Add(g);
                }
                g.Programs.Add(p);
            }
            return list.OrderBy(g => g.Key == "(other files)" ? 1 : 0).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>One row of the "job total by hole size" table.</summary>
    public class DiameterTotal
    {
        public double Diameter;
        public bool HasDiameter;
        public int Total;
        public int CheckHoles;
        public int TextHoles;
        public List<string> Sources = new List<string>();

        public static List<DiameterTotal> Build(IEnumerable<ProgramResult> programs)
        {
            Dictionary<string, DiameterTotal> map = new Dictionary<string, DiameterTotal>();
            foreach (ProgramResult p in programs)
            {
                foreach (ToolSummary t in p.ToolSummaries)
                {
                    string key = t.HasDiameter ? t.Diameter.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "?";
                    DiameterTotal d;
                    if (!map.TryGetValue(key, out d))
                    {
                        d = new DiameterTotal();
                        d.Diameter = t.Diameter;
                        d.HasDiameter = t.HasDiameter;
                        map[key] = d;
                    }
                    d.Total += t.Total;
                    d.CheckHoles += t.CheckHoles;
                    d.TextHoles += t.TextHoles;
                    d.Sources.Add(ProgramLabel(p) + " " + t.ToolText);
                }
            }
            return map.Values.OrderBy(d => d.HasDiameter ? 0 : 1).ThenBy(d => d.Diameter).ToList();
        }

        public static string ProgramLabel(ProgramResult p)
        {
            if (!p.Name.Recognized) return p.FileName;
            return (p.Name.TypeLetter + p.Name.Layer + "-" + p.Name.Revision).ToUpperInvariant();
        }
    }
}
