using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NccamHoleCounter
{
    /// <summary>
    /// Reads an Excellon NC drill/rout program as written by NC-CAM 6 and counts every hit
    /// the drilling machine will make, exactly like NC-CAM's TOTAL HITS:
    ///  - step and repeat (M25 / M01 / M02 / M08, with M70 swap and M80 / M90 mirror) is expanded,
    ///  - drilled text (M97 / M98) is expanded with NC-CAM's dot-matrix font,
    ///  - rout moves (G00 - G03) are not hits; they are kept as paths for the panel picture.
    /// </summary>
    public class ExcellonParser
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const string Num = @"[-+]?(?:\d+\.?\d*|\.\d+)";
        static readonly Regex RxCoord = new Regex(@"^(?:X(?<x>" + Num + @"))?(?:Y(?<y>" + Num + @"))?(?<rest>.*)$");
        static readonly Regex RxMotion = new Regex(@"^(?:X(?<x>" + Num + @"))?(?:Y(?<y>" + Num + @"))?(?:A(?<a>" + Num + @"))?(?:I(?<i>" + Num + @"))?(?:J(?<j>" + Num + @"))?(?<rest>.*)$");
        static readonly Regex RxTool = new Regex(@"^T(?<n>\d+)(?<rest>(?:[A-Z][-+]?[\d.]*)*)$");
        static readonly Regex RxToolParamC = new Regex(@"C(?<c>[-+]?[\d.]+)");
        static readonly Regex RxM = new Regex(@"^M(?<n>\d+)(?<rest>.*)$");
        static readonly Regex RxG = new Regex(@"^G(?<n>\d+)(?<rest>.*)$");
        static readonly Regex RxRepeatPattern = new Regex(@"^(?:X(?<x>" + Num + @"))?(?:Y(?<y>" + Num + @"))?(?<m>(?:M\d+)*)$");
        static readonly Regex RxRepeatHole = new Regex(@"^R(?<n>\d+)(?:X(?<x>" + Num + @"))?(?:Y(?<y>" + Num + @"))?$");
        static readonly Regex RxCoordText = new Regex(@"^(?:X(?<x>" + Num + @"))?(?:Y(?<y>" + Num + @"))?(?<m>M9[78]),(?<text>.*)$");
        static readonly Regex RxComp = new Regex(@"^CP,(?<t>\d+),(?<v>[-+]?[\d.]+)");
        static readonly Regex RxDepth = new Regex(@"Z(?<z>" + Num + ")");

        readonly TextFont font;
        ProgramResult result;

        // number format
        bool metric = true;
        bool leadingZeros = true;
        int intDigits = 3;
        int decDigits = 3;

        // machine state
        bool absolute = true;
        double zeroX, zeroY;
        double x, y;                       // programmed position (mm, before G93 zero)
        int tool;
        int comp;
        int block;
        int lastBlockTool = int.MinValue;
        int section;
        double depth = double.NaN;
        bool routMode;
        bool plunged;
        RoutPath currentPath;
        HashSet<int> toolsHit = new HashSet<int>();
        Dictionary<int, double> toolDepth = new Dictionary<int, double>();

        // step and repeat
        bool recording;
        bool patternOpen;
        List<object> pattern = new List<object>();
        double repeatX, repeatY;
        int repeatCount;

        // drilled text waiting for its position block
        string pendingText;
        bool pendingVertical;
        int pendingLine;

        class PatternHit { public int Tool; public double X; public double Y; public HitKind Kind; }
        class PatternPath { public RoutPath Path; }
        class PatternText { public DrillText Text; }

        public ExcellonParser(TextFont font)
        {
            this.font = font;
        }

        public static ProgramResult ParseFile(string path, TextFont font)
        {
            ExcellonParser p = new ExcellonParser(font);
            return p.Parse(path);
        }

        public ProgramResult Parse(string path)
        {
            result = new ProgramResult();
            result.FilePath = path;
            result.FileName = Path.GetFileName(path);
            result.Name = ProgramName.Parse(result.FileName);
            try { result.Modified = File.GetLastWriteTime(path); } catch (Exception) { }

            byte[] bytes = File.ReadAllBytes(path);
            int probe = Math.Min(bytes.Length, 4096);
            for (int i = 0; i < probe; i++)
            {
                if (bytes[i] == 0)
                {
                    result.LooksLikeExcellon = false;
                    result.Warn(0, "This is not a text file, so it cannot be an NC program.");
                    return result;
                }
            }
            string text = Encoding.GetEncoding(1252).GetString(bytes);
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            ParseLines(lines);
            Finish();
            return result;
        }

        void ParseLines(string[] lines)
        {
            bool inHeader = false;
            bool ended = false;
            bool sawHeader = false;
            for (int i = 0; i < lines.Length; i++)
            {
                int ln = i + 1;
                string s = lines[i].Trim();
                if (s.Length == 0) continue;
                if (ended)
                {
                    result.TrailerLines.Add(s);
                    continue;
                }
                if (s == "M48")
                {
                    inHeader = true;
                    sawHeader = true;
                    continue;
                }
                if (inHeader)
                {
                    if (s == "%" || s == "M95")
                    {
                        inHeader = false;
                        continue;
                    }
                    ParseHeaderLine(s, ln);
                    continue;
                }
                if (s == "%") continue;
                if (s.StartsWith("/"))
                {
                    s = s.Substring(1).Trim();
                    if (s.Length == 0) continue;
                }
                if (s.StartsWith(";"))
                {
                    result.Info(ln, "Comment: " + s.Substring(1).Trim());
                    continue;
                }
                ended = ParseBodyLine(s, ln);
            }
            if (!sawHeader && result.ToolDefs.Count == 0 && result.Hits.Count == 0 && result.RoutPaths.Count == 0)
                result.LooksLikeExcellon = false;
            if (pendingText != null)
            {
                result.Warn(pendingLine, "Drilled text '" + pendingText + "' has no position; drilled at the current position.");
                PlaceText(x, y, pendingLine);
            }
            EndPath();
        }

        // ------------------------------------------------------------------ header

        void ParseHeaderLine(string s, int ln)
        {
            if (TryUnits(s)) return;
            Match t = RxTool.Match(s);
            if (t.Success)
            {
                DefineTool(t, s, ln);
                return;
            }
            Match c = RxComp.Match(s);
            if (c.Success)
            {
                int tn = int.Parse(c.Groups["t"].Value, Inv);
                double v = double.Parse(c.Groups["v"].Value, Inv);
                if (!metric) v *= 25.4;
                result.Comps[tn] = v;
                return;
            }
            // R,C (reset clocks), VER, FMAT, ICI, '/' and other settings do not affect the count
        }

        bool TryUnits(string s)
        {
            string u = s.ToUpperInvariant();
            if (!(u.StartsWith("METRIC") || u.StartsWith("INCH"))) return false;
            string[] parts = u.Split(',');
            metric = parts[0] == "METRIC";
            result.InchUnits = !metric;
            intDigits = metric ? 3 : 2;
            decDigits = metric ? 3 : 4;
            for (int i = 1; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p == "LZ") leadingZeros = true;
                else if (p == "TZ") leadingZeros = false;
                else if (Regex.IsMatch(p, @"^0+\.0+$"))
                {
                    intDigits = p.IndexOf('.');
                    decDigits = p.Length - intDigits - 1;
                }
            }
            return true;
        }

        void DefineTool(Match t, string s, int ln)
        {
            int n = int.Parse(t.Groups["n"].Value, Inv);
            ToolDef d;
            if (!result.Tools.TryGetValue(n, out d))
            {
                d = new ToolDef();
                d.Number = n;
                result.Tools[n] = d;
                result.ToolDefs.Add(d);
            }
            d.Definition = s;
            Match c = RxToolParamC.Match(t.Groups["rest"].Value);
            if (c.Success)
            {
                double dia;
                if (double.TryParse(c.Groups["c"].Value, NumberStyles.Float, Inv, out dia))
                {
                    if (!metric) dia *= 25.4;
                    d.Diameter = dia;
                    d.HasDiameter = true;
                }
            }
        }

        // ------------------------------------------------------------------ body

        /// <returns>true when the end of the program (M30 / M00) was reached</returns>
        bool ParseBodyLine(string s, int ln)
        {
            // A drilled text is placed at the coordinates in the block after M97 / M98.
            if (pendingText != null)
            {
                Match pc = RxCoord.Match(s);
                if (pc.Success && (pc.Groups["x"].Success || pc.Groups["y"].Success) && pc.Groups["rest"].Value.Length == 0)
                {
                    MoveTo(pc.Groups["x"], pc.Groups["y"]);
                    PlaceText(x, y, pendingLine);
                    return false;
                }
                result.Warn(pendingLine, "Drilled text '" + pendingText + "' is not followed by a position; drilled at the current position.");
                PlaceText(x, y, pendingLine);
            }

            if (s.StartsWith("M97,") || s.StartsWith("M98,"))
            {
                pendingText = s.Substring(4);
                pendingVertical = s.StartsWith("M98");
                pendingLine = ln;
                return false;
            }
            Match ct = RxCoordText.Match(s);
            if (ct.Success && (ct.Groups["x"].Success || ct.Groups["y"].Success))
            {
                MoveTo(ct.Groups["x"], ct.Groups["y"]);
                pendingText = ct.Groups["text"].Value;
                pendingVertical = ct.Groups["m"].Value == "M98";
                pendingLine = ln;
                PlaceText(x, y, ln);
                return false;
            }

            if (TryUnits(s)) return false;

            Match tm = RxTool.Match(s);
            if (tm.Success)
            {
                SelectTool(tm, s, ln);
                return false;
            }

            Match mm = RxM.Match(s);
            if (mm.Success)
                return DoMCode(int.Parse(mm.Groups["n"].Value, Inv), mm.Groups["rest"].Value, s, ln);

            Match gm = RxG.Match(s);
            if (gm.Success)
            {
                DoGCode(int.Parse(gm.Groups["n"].Value, Inv), gm.Groups["rest"].Value, s, ln);
                return false;
            }

            if (Regex.IsMatch(s, @"^[FS]\d+\.?\d*$")) return false;   // feed / speed

            Match rh = RxRepeatHole.Match(s);
            if (rh.Success)
            {
                RepeatHole(rh, ln);
                return false;
            }

            Match cm = RxCoord.Match(s);
            if (cm.Success && (cm.Groups["x"].Success || cm.Groups["y"].Success))
            {
                DoCoordinate(cm, s, ln);
                return false;
            }

            result.Warn(ln, "Unknown line ignored: " + s);
            return false;
        }

        void SelectTool(Match tm, string s, int ln)
        {
            string digits = tm.Groups["n"].Value;
            int n, c = 0;
            if (digits.Length == 4)
            {
                n = int.Parse(digits.Substring(0, 2), Inv);
                c = int.Parse(digits.Substring(2, 2), Inv);
            }
            else
            {
                n = int.Parse(digits, Inv);
            }
            if (RxToolParamC.IsMatch(tm.Groups["rest"].Value))
                DefineTool(tm, s, ln);
            EndPath();
            tool = n;
            comp = c;
            if (n != lastBlockTool)
            {
                block++;
                lastBlockTool = n;
            }
            if (n != 0 && !result.Tools.ContainsKey(n))
                result.Warn(ln, "Tool T" + n.ToString("00") + " is used but not defined in the header (no diameter).");
        }

        bool DoMCode(int code, string rest, string s, int ln)
        {
            switch (code)
            {
                case 0:
                case 30:
                    EndPath();
                    if (rest.Trim().Length > 0) result.TrailerLines.Add(rest.Trim());
                    return true;
                case 25:   // beginning of pattern
                    if (patternOpen && pattern.Count > 0)
                        result.Note(ln, "New pattern (M25) started before the previous one was ended with M08.");
                    pattern.Clear();
                    recording = true;
                    patternOpen = true;
                    repeatX = repeatY = 0;
                    repeatCount = 0;
                    return false;
                case 1:    // end of pattern
                    recording = false;
                    return false;
                case 2:    // repeat pattern offset
                    RepeatPattern(rest, s, ln);
                    return false;
                case 8:    // end of step and repeat
                    recording = false;
                    patternOpen = false;
                    pattern.Clear();
                    repeatX = repeatY = 0;
                    return false;
                case 6:    // optional stop
                case 9:    // stop for inspection
                    EndPath();
                    section++;
                    StopInfo st = new StopInfo();
                    st.Line = ln;
                    st.Code = "M" + code.ToString("00");
                    st.SectionAfter = section;
                    result.Stops.Add(st);
                    result.Info(ln, st.Code + (code == 6 ? " optional stop" : " stop for inspection"));
                    return false;
                case 15:   // plunge (rout)
                    plunged = true;
                    StartPath();
                    return false;
                case 16:
                case 17:   // retract
                    EndPath();
                    plunged = false;
                    return false;
                case 18:
                    {
                        Match z = RxDepth.Match(rest);
                        if (z.Success)
                        {
                            depth = ParseNumber(z.Groups["z"].Value);
                            result.Info(ln, "Depth set to " + depth.ToString("0.00", Inv) + " mm (" + s + ")");
                        }
                        return false;
                    }
                case 47:
                    result.Note(ln, "Operator message: " + rest.TrimStart(','));
                    return false;
                case 48:
                case 95:
                    return false;
                case 71:
                    metric = true;
                    return false;
                case 72:
                    metric = false;
                    result.InchUnits = true;
                    return false;
                case 83:   // machine flags (e.g. M83,FLG6FLG7)
                    return false;
                case 70:
                case 80:
                case 90:
                    result.Warn(ln, "Swap/mirror code outside a pattern repeat is not supported: " + s);
                    return false;
                case 99:
                    result.Warn(ln, "Stored patterns (M99) are not supported; holes in it are not counted: " + s);
                    return false;
                default:
                    result.Warn(ln, "Unknown M-code ignored: " + s);
                    return false;
            }
        }

        void DoGCode(int code, string rest, string s, int ln)
        {
            Match mv = RxMotion.Match(rest);
            bool hasXY = mv.Success && (mv.Groups["x"].Success || mv.Groups["y"].Success);
            switch (code)
            {
                case 0:    // rout mode, rapid move
                    routMode = true;
                    if (hasXY)
                    {
                        if (plunged && currentPath != null) EndPath();
                        MoveTo(mv.Groups["x"], mv.Groups["y"]);
                    }
                    break;
                case 1:    // linear rout move
                    routMode = true;
                    if (hasXY)
                    {
                        MoveTo(mv.Groups["x"], mv.Groups["y"]);
                        AddPathPoint(x, y);
                    }
                    break;
                case 2:
                case 3:    // circular rout moves
                    {
                        routMode = true;
                        double x0 = x, y0 = y;
                        if (hasXY) MoveTo(mv.Groups["x"], mv.Groups["y"]);
                        double? r = mv.Groups["a"].Success ? ParseNumber(mv.Groups["a"].Value) : (double?)null;
                        double? ci = mv.Groups["i"].Success ? ParseNumber(mv.Groups["i"].Value) : (double?)null;
                        double? cj = mv.Groups["j"].Success ? ParseNumber(mv.Groups["j"].Value) : (double?)null;
                        foreach (PointD p in Geometry.Arc(x0, y0, x, y, code == 2, r, ci, cj))
                            AddPathPoint(p.X, p.Y);
                        break;
                    }
                case 5:    // drill mode
                    routMode = false;
                    EndPath();
                    if (hasXY)
                    {
                        MoveTo(mv.Groups["x"], mv.Groups["y"]);
                        AddHit(x, y, HitKind.Single, ln);
                    }
                    break;
                case 32:
                case 33:
                    routMode = true;
                    result.Note(ln, "Routed circle (" + s + ") shown only approximately in the picture.");
                    break;
                case 40:
                case 41:
                case 42:   // cutter compensation
                case 4:    // dwell
                    break;
                case 90:
                    absolute = true;
                    break;
                case 91:
                    absolute = false;
                    break;
                case 93:   // zero set
                    if (mv.Groups["x"].Success) zeroX = ParseNumber(mv.Groups["x"].Value);
                    if (mv.Groups["y"].Success) zeroY = ParseNumber(mv.Groups["y"].Value);
                    break;
                case 82:
                case 83:
                case 84:
                    result.Warn(ln, "Canned hole pattern " + s + " is not supported; its holes are NOT counted.");
                    break;
                default:
                    result.Warn(ln, "Unknown G-code ignored: " + s);
                    break;
            }
        }

        void DoCoordinate(Match cm, string s, int ln)
        {
            MoveTo(cm.Groups["x"], cm.Groups["y"]);
            string rest = cm.Groups["rest"].Value;
            if (routMode)
            {
                if (plunged) AddPathPoint(x, y);
                if (rest.Length > 0) result.Warn(ln, "Unknown code after rout move ignored: " + s);
                return;
            }
            AddHit(x, y, HitKind.Single, ln);
            if (rest.Length == 0) return;
            if (rest.StartsWith("G85"))
            {
                result.Warn(ln, "Drilled slot (G85) counted as 1 hit; NC-CAM may expand it into more hits: " + s);
                return;
            }
            result.Warn(ln, "Unknown code after coordinates ignored: " + s);
        }

        void RepeatHole(Match rh, int ln)
        {
            int n = int.Parse(rh.Groups["n"].Value, Inv);
            double dx = rh.Groups["x"].Success ? ParseNumber(rh.Groups["x"].Value) : 0;
            double dy = rh.Groups["y"].Success ? ParseNumber(rh.Groups["y"].Value) : 0;
            for (int k = 0; k < n; k++)
            {
                x += dx;
                y += dy;
                AddHit(x, y, HitKind.Single, ln);
            }
        }

        // ------------------------------------------------------------------ step and repeat

        void RepeatPattern(string rest, string s, int ln)
        {
            Match m = RxRepeatPattern.Match(rest);
            if (!m.Success)
            {
                result.Warn(ln, "Pattern repeat not understood: " + s);
                return;
            }
            // M02 without an offset only resets the zero point; nothing is drilled.
            if (!m.Groups["x"].Success && !m.Groups["y"].Success) return;
            if (!patternOpen || pattern.Count == 0)
            {
                result.Warn(ln, "Pattern repeat without a pattern: " + s);
                return;
            }
            recording = false;
            repeatX += m.Groups["x"].Success ? ParseNumber(m.Groups["x"].Value) : 0;
            repeatY += m.Groups["y"].Success ? ParseNumber(m.Groups["y"].Value) : 0;
            repeatCount++;
            string codes = m.Groups["m"].Value;
            bool swap = codes.Contains("M70");
            bool mirrorX = codes.Contains("M80");
            bool mirrorY = codes.Contains("M90");

            foreach (object o in pattern)
            {
                PatternHit ph = o as PatternHit;
                if (ph != null)
                {
                    PointD p = Transform(ph.X, ph.Y, swap, mirrorX, mirrorY);
                    Hit h = new Hit();
                    h.Tool = ph.Tool;
                    h.X = p.X + zeroX;
                    h.Y = p.Y + zeroY;
                    h.Kind = ph.Kind;
                    h.Section = section;
                    h.Block = block;
                    h.Line = ln;
                    result.Hits.Add(h);
                    continue;
                }
                PatternPath pp = o as PatternPath;
                if (pp != null)
                {
                    RoutPath copy = new RoutPath();
                    copy.Tool = pp.Path.Tool;
                    copy.Comp = pp.Path.Comp;
                    copy.Line = ln;
                    foreach (PointD q in pp.Path.Points)
                    {
                        PointD t = Transform(q.X, q.Y, swap, mirrorX, mirrorY);
                        copy.Points.Add(new PointD(t.X + zeroX, t.Y + zeroY));
                    }
                    result.RoutPaths.Add(copy);
                    continue;
                }
                PatternText pt = o as PatternText;
                if (pt != null) pt.Text.Copies++;
            }
        }

        PointD Transform(double px, double py, bool swap, bool mirrorX, bool mirrorY)
        {
            if (mirrorX) px = -px;
            if (mirrorY) py = -py;
            if (swap)
            {
                double t = px;
                px = py;
                py = t;
            }
            return new PointD(px + repeatX, py + repeatY);
        }

        // ------------------------------------------------------------------ hits, text, paths

        void AddHit(double px, double py, HitKind kind, int ln)
        {
            if (tool == 0 && result.Tools.Count > 0)
                result.Warn(ln, "Hole drilled before any tool was selected.");
            Hit h = new Hit();
            h.Tool = tool;
            h.X = px + zeroX;
            h.Y = py + zeroY;
            h.Kind = (recording && kind == HitKind.Single) ? HitKind.Stepped : kind;
            h.Section = section;
            h.Block = block;
            h.Line = ln;
            result.Hits.Add(h);
            if (!toolDepth.ContainsKey(tool)) toolDepth[tool] = depth;
            if (recording)
            {
                PatternHit ph = new PatternHit();
                ph.Tool = tool;
                ph.X = px;
                ph.Y = py;
                ph.Kind = h.Kind;
                pattern.Add(ph);
            }
        }

        void PlaceText(double ax, double ay, int ln)
        {
            string text = pendingText;
            bool vertical = pendingVertical;
            pendingText = null;
            DrillText dt = new DrillText();
            dt.Text = text;
            dt.Tool = tool;
            dt.Vertical = vertical;
            dt.X = ax + zeroX;
            dt.Y = ay + zeroY;
            dt.Line = ln;
            StringBuilder unknown = new StringBuilder();
            StringBuilder unverified = new StringBuilder();
            List<PointD> pts = font.Layout(text, vertical, unknown, unverified);
            dt.HolesPerCopy = pts.Count;
            dt.UnknownChars = unknown.ToString();
            dt.UnverifiedChars = unverified.ToString();
            foreach (PointD p in pts)
                AddHit(ax + p.X, ay + p.Y, HitKind.Text, ln);
            result.Texts.Add(dt);
            if (recording)
            {
                PatternText pt = new PatternText();
                pt.Text = dt;
                pattern.Add(pt);
            }
            result.Info(ln, "Drilled text '" + text + "' with T" + tool.ToString("00") + ": " + pts.Count + " holes.");
            if (dt.UnknownChars.Length > 0)
                result.Warn(ln, "Drilled text '" + text + "': character(s) '" + dt.UnknownChars + "' are not in the text font; their holes are NOT counted.");
            if (dt.UnverifiedChars.Length > 0)
                result.Warn(ln, "Drilled text '" + text + "': the hole pattern of '" + dt.UnverifiedChars + "' is not verified against NC-CAM; the text hole count may be a few holes off.");
        }

        void StartPath()
        {
            EndPath();
            if (!routMode) return;
            currentPath = new RoutPath();
            currentPath.Tool = tool;
            currentPath.Comp = comp;
            currentPath.Points.Add(new PointD(x, y));
        }

        void AddPathPoint(double px, double py)
        {
            if (!plunged) return;
            if (currentPath == null)
            {
                currentPath = new RoutPath();
                currentPath.Tool = tool;
                currentPath.Comp = comp;
                currentPath.Points.Add(new PointD(x, y));
            }
            currentPath.Points.Add(new PointD(px, py));
        }

        void EndPath()
        {
            if (currentPath == null) return;
            RoutPath p = currentPath;
            currentPath = null;
            if (p.Points.Count < 2) return;
            RoutPath stored = new RoutPath();
            stored.Tool = p.Tool;
            stored.Comp = p.Comp;
            foreach (PointD q in p.Points) stored.Points.Add(new PointD(q.X + zeroX, q.Y + zeroY));
            result.RoutPaths.Add(stored);
            if (recording)
            {
                PatternPath pp = new PatternPath();
                pp.Path = p;
                pattern.Add(pp);
            }
        }

        // ------------------------------------------------------------------ numbers

        void MoveTo(Group gx, Group gy)
        {
            if (gx.Success)
            {
                double v = ParseNumber(gx.Value);
                x = absolute ? v : x + v;
            }
            if (gy.Success)
            {
                double v = ParseNumber(gy.Value);
                y = absolute ? v : y + v;
            }
        }

        double ParseNumber(string s)
        {
            double v;
            if (s.IndexOf('.') >= 0)
            {
                v = double.Parse(s, NumberStyles.Float, Inv);
            }
            else
            {
                bool neg = s.StartsWith("-");
                string digits = s.TrimStart('+', '-');
                if (digits.Length == 0) return 0;
                if (leadingZeros)
                {
                    // leading zeros kept, trailing zeros left out: digits line up from the left
                    string padded = digits.Length < intDigits + decDigits ? digits.PadRight(intDigits + decDigits, '0') : digits;
                    v = double.Parse(padded, Inv) / Math.Pow(10, padded.Length - intDigits);
                }
                else
                {
                    v = double.Parse(digits, Inv) / Math.Pow(10, decDigits);
                }
                if (neg) v = -v;
            }
            if (!metric) v *= 25.4;
            return v;
        }

        // ------------------------------------------------------------------ results

        void Finish()
        {
            if (!result.LooksLikeExcellon) return;
            CheckHoleDetector.Mark(result);
            BuildSummaries();
            foreach (string t in result.TrailerLines)
                result.Info(0, "After end of program: " + t);
        }

        void BuildSummaries()
        {
            List<int> order = new List<int>();
            foreach (ToolDef d in result.ToolDefs) order.Add(d.Number);
            foreach (Hit h in result.Hits)
                if (!order.Contains(h.Tool)) order.Add(h.Tool);
            order.Sort();

            Dictionary<int, ToolSummary> map = new Dictionary<int, ToolSummary>();
            foreach (Hit h in result.Hits)
            {
                ToolSummary ts;
                if (!map.TryGetValue(h.Tool, out ts))
                {
                    ts = new ToolSummary();
                    ts.Tool = h.Tool;
                    ToolDef d;
                    if (result.Tools.TryGetValue(h.Tool, out d) && d.HasDiameter)
                    {
                        ts.Diameter = d.Diameter;
                        ts.HasDiameter = true;
                    }
                    double dep;
                    if (toolDepth.TryGetValue(h.Tool, out dep)) ts.Depth = dep;
                    map[h.Tool] = ts;
                }
                ts.Total++;
                if (h.IsCheckHole) ts.CheckHoles++;
                if (h.Kind == HitKind.Text) ts.TextHoles++;
                while (ts.SectionCounts.Count <= h.Section) ts.SectionCounts.Add(0);
                ts.SectionCounts[h.Section]++;
            }

            foreach (int t in order)
            {
                ToolSummary ts;
                if (!map.TryGetValue(t, out ts)) continue;
                List<string> remarks = new List<string>();
                if (ts.TextHoles > 0)
                {
                    List<string> texts = new List<string>();
                    foreach (DrillText dt in result.Texts)
                        if (dt.Tool == t) texts.Add(dt.Text + (dt.Copies > 1 ? " x" + dt.Copies : ""));
                    remarks.Add("Text = " + ts.TextHoles + " (" + string.Join(", ", texts.ToArray()) + ")");
                }
                string split = SectionSplit(ts);
                if (split.Length > 0) remarks.Add("Stops: " + split);
                if (!double.IsNaN(ts.Depth)) remarks.Add("Depth " + ts.Depth.ToString("0.00", Inv) + " mm");
                if (!ts.HasDiameter) remarks.Add("No diameter in header");
                ts.Remarks = string.Join("; ", remarks.ToArray());
                result.ToolSummaries.Add(ts);
                result.TotalHits += ts.Total;
            }

            // rout tools
            Dictionary<string, RoutToolSummary> rmap = new Dictionary<string, RoutToolSummary>();
            foreach (RoutPath p in result.RoutPaths)
            {
                string key = p.Tool.ToString("00") + p.Comp.ToString("00");
                RoutToolSummary rs;
                if (!rmap.TryGetValue(key, out rs))
                {
                    rs = new RoutToolSummary();
                    rs.Tool = p.Tool;
                    rs.Comp = p.Comp;
                    ToolDef d;
                    if (result.Tools.TryGetValue(p.Tool, out d) && d.HasDiameter)
                    {
                        rs.Diameter = d.Diameter;
                        rs.HasDiameter = true;
                    }
                    double cv;
                    if (result.Comps.TryGetValue(p.Comp, out cv))
                    {
                        rs.CompValue = cv;
                        rs.HasComp = true;
                    }
                    rmap[key] = rs;
                }
                rs.Paths++;
                rs.Length += p.Length;
            }
            result.RoutTools = rmap.Values.OrderBy(r => r.Tool).ThenBy(r => r.Comp).ToList();

            HashSet<int> used = new HashSet<int>(result.Hits.Select(h => h.Tool));
            foreach (RoutPath p in result.RoutPaths) used.Add(p.Tool);
            foreach (ToolDef d in result.ToolDefs)
                if (!used.Contains(d.Number))
                    result.Info(0, "Tool T" + d.Number.ToString("00") + " is defined in the header but not used.");
        }

        string SectionSplit(ToolSummary ts)
        {
            List<int> nonZero = new List<int>();
            for (int i = 0; i < ts.SectionCounts.Count; i++)
                if (ts.SectionCounts[i] > 0) nonZero.Add(i);
            if (nonZero.Count < 2) return "";
            StringBuilder sb = new StringBuilder();
            for (int k = 0; k < nonZero.Count; k++)
            {
                int sec = nonZero[k];
                if (k > 0)
                {
                    // name the stop(s) between the previous section and this one
                    List<string> codes = new List<string>();
                    foreach (StopInfo st in result.Stops)
                        if (st.SectionAfter > nonZero[k - 1] && st.SectionAfter <= sec) codes.Add(st.Code);
                    sb.Append(" / " + string.Join("+", codes.ToArray()) + " / ");
                }
                sb.Append(ts.SectionCounts[sec]);
            }
            return sb.ToString();
        }
    }

    public static class Geometry
    {
        public static List<PointD> Arc(double x0, double y0, double x1, double y1, bool clockwise, double? radius, double? i, double? j)
        {
            List<PointD> pts = new List<PointD>();
            double cx, cy;
            if (i.HasValue || j.HasValue)
            {
                cx = x0 + (i.HasValue ? i.Value : 0);
                cy = y0 + (j.HasValue ? j.Value : 0);
            }
            else if (radius.HasValue && Math.Abs(radius.Value) > 1e-9)
            {
                double r = Math.Abs(radius.Value);
                double dx = x1 - x0, dy = y1 - y0;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d < 1e-9)
                {
                    pts.Add(new PointD(x1, y1));
                    return pts;
                }
                double h2 = r * r - d * d / 4;
                double h = h2 > 0 ? Math.Sqrt(h2) : 0;
                double ux = dx / d, uy = dy / d;
                double mx = (x0 + x1) / 2, my = (y0 + y1) / 2;
                double side = clockwise ? 1 : -1;
                if (radius.Value < 0) side = -side;   // negative radius = the long way round
                cx = mx + side * h * uy;
                cy = my - side * h * ux;
            }
            else
            {
                pts.Add(new PointD(x1, y1));
                return pts;
            }
            double rr = Math.Sqrt((x0 - cx) * (x0 - cx) + (y0 - cy) * (y0 - cy));
            double a0 = Math.Atan2(y0 - cy, x0 - cx);
            double a1 = Math.Atan2(y1 - cy, x1 - cx);
            if (clockwise)
            {
                while (a1 >= a0 - 1e-12) a1 -= 2 * Math.PI;
            }
            else
            {
                while (a1 <= a0 + 1e-12) a1 += 2 * Math.PI;
            }
            int steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(a1 - a0) / (Math.PI / 36)));
            for (int k = 1; k <= steps; k++)
            {
                double a = a0 + (a1 - a0) * k / steps;
                pts.Add(new PointD(cx + rr * Math.Cos(a), cy + rr * Math.Sin(a)));
            }
            pts[pts.Count - 1] = new PointD(x1, y1);
            return pts;
        }
    }

    /// <summary>
    /// Finds the tool-check holes (the "+ 1" on the result sheets): one hole per tool drilled
    /// last in the tool's block, in a column in the panel border stepping about 5 mm per tool.
    /// </summary>
    public static class CheckHoleDetector
    {
        public static void Mark(ProgramResult r)
        {
            // candidates: the trailing single (not stepped, not text) hits of every tool block
            List<Hit> candidates = new List<Hit>();
            Dictionary<int, List<Hit>> blocks = new Dictionary<int, List<Hit>>();
            List<int> blockOrder = new List<int>();
            foreach (Hit h in r.Hits)
            {
                List<Hit> list;
                if (!blocks.TryGetValue(h.Block, out list))
                {
                    list = new List<Hit>();
                    blocks[h.Block] = list;
                    blockOrder.Add(h.Block);
                }
                list.Add(h);
            }
            Dictionary<int, List<Hit>> trailing = new Dictionary<int, List<Hit>>();
            foreach (int b in blockOrder)
            {
                List<Hit> list = blocks[b];
                List<Hit> tail = new List<Hit>();
                for (int k = list.Count - 1; k >= 0 && list[k].Kind == HitKind.Single; k--)
                    tail.Add(list[k]);
                trailing[b] = tail;
                candidates.AddRange(tail);
            }
            if (candidates.Count == 0) return;

            // look at every column of candidates (same X within +/- 1 mm), split it into runs
            // (Y steps of at most 6.5 mm) and keep the run that holds the most different tools
            List<Hit> best = null;
            int bestTools = 0;
            HashSet<double> centres = new HashSet<double>(candidates.Select(h => Math.Round(h.X, 3)));
            foreach (double cx in centres)
            {
                List<Hit> col = candidates.Where(h => Math.Abs(h.X - cx) <= 1.0).ToList();
                List<Hit> byY = col.OrderBy(h => h.Y).ToList();
                List<Hit> run = new List<Hit>();
                for (int k = 0; k <= byY.Count; k++)
                {
                    if (k == byY.Count || (run.Count > 0 && byY[k].Y - run[run.Count - 1].Y > 6.5))
                    {
                        int tools = run.Select(h => h.Tool).Distinct().Count();
                        if (tools > bestTools || (tools == bestTools && best != null && run.Count > best.Count))
                        {
                            best = new List<Hit>(run);
                            bestTools = tools;
                        }
                        run.Clear();
                    }
                    if (k < byY.Count) run.Add(byY[k]);
                }
            }
            if (best != null && bestTools >= 2)
            {
                foreach (Hit h in best) h.IsCheckHole = true;
                return;
            }
            // Programs with a single drill tool (milling programs): the one hole drilled after the
            // step and repeat is the check hole.
            foreach (int b in blockOrder)
            {
                List<Hit> tail = trailing[b];
                bool hasStepped = blocks[b].Any(h => h.Kind == HitKind.Stepped);
                if (hasStepped && tail.Count == 1) tail[0].IsCheckHole = true;
            }
        }
    }
}
