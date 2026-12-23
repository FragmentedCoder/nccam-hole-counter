using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace NccamHoleCounter
{
    public enum HitKind { Single, Stepped, Text }
    public enum ProgramKind { Drill, Mill, Registration, Other }
    public enum MessageLevel { Info, Note, Warning }

    public struct PointD
    {
        public double X;
        public double Y;
        public PointD(double x, double y) { X = x; Y = y; }
    }

    public class ToolDef
    {
        public int Number;
        public double Diameter;          // mm
        public bool HasDiameter;
        public string Definition;
    }

    public class Hit
    {
        public int Tool;
        public double X;
        public double Y;
        public HitKind Kind;
        public int Section;              // increases at every M06 / M09 stop
        public int Block;                // increases at every tool change
        public int Line;
        public bool IsCheckHole;
    }

    public class RoutPath
    {
        public int Tool;
        public int Comp;
        public int Line;
        public List<PointD> Points = new List<PointD>();

        public double Length
        {
            get
            {
                double len = 0;
                for (int i = 1; i < Points.Count; i++)
                {
                    double dx = Points[i].X - Points[i - 1].X;
                    double dy = Points[i].Y - Points[i - 1].Y;
                    len += Math.Sqrt(dx * dx + dy * dy);
                }
                return len;
            }
        }
    }

    public class DrillText
    {
        public string Text;
        public int Tool;
        public bool Vertical;
        public double X;
        public double Y;
        public int HolesPerCopy;
        public int Copies = 1;
        public int Line;
        public string UnknownChars = "";
        public string UnverifiedChars = "";
        public int TotalHoles { get { return HolesPerCopy * Copies; } }
    }

    public class ProgramMessage
    {
        public MessageLevel Level;
        public int Line;
        public string Text;
        public ProgramMessage(MessageLevel level, int line, string text)
        {
            Level = level; Line = line; Text = text;
        }
    }

    public class StopInfo
    {
        public int Line;
        public string Code;
        public int SectionAfter;
    }

    /// <summary>One row of the hole list: one drill tool of one program.</summary>
    public class ToolSummary
    {
        public int Tool;
        public double Diameter;
        public bool HasDiameter;
        public int Total;                // every hit, like NC-CAM's TOTAL HITS column
        public int CheckHoles;           // tool-check holes in the panel border (the "+ 1")
        public int TextHoles;            // holes in drilled text (the sheet's "Int.nr.")
        public List<int> SectionCounts = new List<int>();
        public double Depth = double.NaN;
        public string Remarks = "";

        public int Holes { get { return Total - CheckHoles; } }

        public string CountText
        {
            get { return CheckHoles > 0 ? Holes + " + " + CheckHoles : Total.ToString(); }
        }

        public string ToolText { get { return "T" + Tool.ToString("00"); } }
    }

    /// <summary>A rout (milling) tool used in a program.</summary>
    public class RoutToolSummary
    {
        public int Tool;
        public int Comp;
        public double Diameter;
        public bool HasDiameter;
        public double CompValue;
        public bool HasComp;
        public double Length;
        public int Paths;
        public string ToolText { get { return "T" + Tool.ToString("00") + Comp.ToString("00"); } }
    }

    /// <summary>Information decoded from a job file name such as 234x567-b1-615 or 123x456-f-a2.</summary>
    public class ProgramName
    {
        public string FileName;
        public string Job = "";
        public string TypeLetter = "";
        public string Layer = "";
        public string Revision = "";
        public int RevisionRank;          // 0 = original program, 1 = A1, 2 = A2 ...
        public bool Recognized;
        public ProgramKind Kind = ProgramKind.Other;

        static readonly Regex Rx = new Regex(@"^(?<job>.+?)-(?<type>[A-Za-z])(?<layer>\d*)-(?<rev>[A-Za-z]*\d+)$");

        public string JobKey { get { return Job.ToLowerInvariant(); } }
        public string ProgramKey { get { return (TypeLetter + Layer).ToUpperInvariant(); } }

        public string KindName
        {
            get
            {
                switch (Kind)
                {
                    case ProgramKind.Drill: return "Drill";
                    case ProgramKind.Mill: return "Mill";
                    case ProgramKind.Registration: return "Registration";
                    default: return "Program";
                }
            }
        }

        public static ProgramName Parse(string fileName)
        {
            ProgramName n = new ProgramName();
            n.FileName = fileName;
            string name = fileName;
            string ext = Path.GetExtension(fileName);
            if (ext.Length > 1 && !Regex.IsMatch(ext, @"^\.\d+$"))
                name = Path.GetFileNameWithoutExtension(fileName);
            Match m = Rx.Match(name);
            if (!m.Success)
            {
                n.Job = name;
                return n;
            }
            n.Recognized = true;
            n.Job = m.Groups["job"].Value;
            n.TypeLetter = m.Groups["type"].Value.ToUpperInvariant();
            n.Layer = m.Groups["layer"].Value;
            n.Revision = m.Groups["rev"].Value.ToUpperInvariant();
            switch (n.TypeLetter)
            {
                case "B": n.Kind = ProgramKind.Drill; break;          // boring
                case "F": n.Kind = ProgramKind.Mill; break;           // fræsning
                case "T": n.Kind = ProgramKind.Registration; break;   // reg / tooling
                default: n.Kind = ProgramKind.Other; break;
            }
            Match r = Regex.Match(n.Revision, @"^([A-Z]+)(\d+)$");
            if (r.Success)
            {
                int v;
                int.TryParse(r.Groups[2].Value, out v);
                n.RevisionRank = v;
            }
            return n;
        }
    }

    public class ProgramResult
    {
        public string FilePath;
        public string FileName;
        public ProgramName Name;
        public DateTime Modified;
        public bool LooksLikeExcellon = true;
        public bool InchUnits;
        public List<ToolDef> ToolDefs = new List<ToolDef>();
        public Dictionary<int, ToolDef> Tools = new Dictionary<int, ToolDef>();
        public Dictionary<int, double> Comps = new Dictionary<int, double>();
        public List<Hit> Hits = new List<Hit>();
        public List<RoutPath> RoutPaths = new List<RoutPath>();
        public List<DrillText> Texts = new List<DrillText>();
        public List<StopInfo> Stops = new List<StopInfo>();
        public List<ProgramMessage> Messages = new List<ProgramMessage>();
        public List<string> TrailerLines = new List<string>();
        public List<ToolSummary> ToolSummaries = new List<ToolSummary>();
        public List<RoutToolSummary> RoutTools = new List<RoutToolSummary>();
        public int TotalHits;

        public string DisplayName { get { return FileName.ToUpperInvariant(); } }

        public int WarningCount
        {
            get { return Messages.Count(m => m.Level == MessageLevel.Warning); }
        }

        public void Info(int line, string text) { Messages.Add(new ProgramMessage(MessageLevel.Info, line, text)); }
        public void Note(int line, string text) { Messages.Add(new ProgramMessage(MessageLevel.Note, line, text)); }
        public void Warn(int line, string text) { Messages.Add(new ProgramMessage(MessageLevel.Warning, line, text)); }

        public double GetDiameter(int tool)
        {
            ToolDef d;
            return Tools.TryGetValue(tool, out d) && d.HasDiameter ? d.Diameter : 0;
        }
    }
}
