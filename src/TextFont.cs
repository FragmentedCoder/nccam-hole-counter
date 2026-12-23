using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace NccamHoleCounter
{
    /// <summary>One character of the drilled-text (M97/M98) dot-matrix font.</summary>
    public class Glyph
    {
        public char Character;
        public int Width;                       // columns
        public bool Verified;                   // true = confirmed against NC-CAM output
        public List<int[]> Holes = new List<int[]>();   // {column, row}; row 0 = bottom row
    }

    /// <summary>
    /// The 5 x 7 dot-matrix font NC-CAM uses to drill M97/M98 canned text.
    /// Glyphs were read from NC-CAM's own HPGL plots and verified against the
    /// "Int.nr." hole counts on the customer's result sheets.
    /// A file called TextFont.txt next to the program overrides the built-in font.
    /// </summary>
    public class TextFont
    {
        public double Pitch = 0.96;             // hole spacing in mm (measured from NC-CAM plots)
        public Dictionary<char, Glyph> Glyphs = new Dictionary<char, Glyph>();
        public string Source = "built-in";

        public const string FileName = "TextFont.txt";

        public const string DefaultDefinition =
@"# NC-CAM drilled text font (M97 / M98 canned text)
# -------------------------------------------------
# Each character is a dot matrix, 7 rows from top to bottom.
# '#' = a drilled hole, '.' = no hole. The width is the length of the rows.
# Characters are separated by one empty column.
# VERIFIED   = checked against NC-CAM plots and the result sheets.
# UNVERIFIED = best guess; correct it here if a result sheet disagrees.
# WIDTH 0    = character that drills nothing and takes no space (only the gap).
#
# To change the font: copy this text to a file called TextFont.txt in the
# same folder as the program, edit it, and restart the program.

PITCH 0.96

CHAR 0 VERIFIED
.##.
#..#
#..#
#..#
#..#
#..#
.##.

CHAR 1 VERIFIED
##.
.#.
.#.
.#.
.#.
.#.
###

CHAR 2 VERIFIED
.##.
#..#
...#
..#.
.#..
#...
####

CHAR 3 VERIFIED
.##.
#..#
...#
.##.
...#
#..#
.##.

CHAR 4 VERIFIED
....#
...##
..#.#
.#..#
#####
....#
....#

CHAR 5 VERIFIED
####
#...
###.
...#
...#
#..#
.##.

CHAR 6 VERIFIED
.##.
#..#
#...
###.
#..#
#..#
.##.

CHAR 7 VERIFIED
####
...#
...#
..#.
.#..
#...
#...

CHAR 8 VERIFIED
.##.
#..#
#..#
.##.
#..#
#..#
.##.

CHAR 9 VERIFIED
.##.
#..#
#..#
.###
...#
#..#
.##.

CHAR X VERIFIED
#...#
#...#
.#.#.
..#..
.#.#.
#...#
#...#

CHAR - VERIFIED
...
...
...
...
###
...
...

CHAR , VERIFIED WIDTH 0

CHAR * VERIFIED WIDTH 0

CHAR A UNVERIFIED
.##.
#..#
#..#
####
#..#
#..#
#..#

CHAR SPACE UNVERIFIED
...
...
...
...
...
...
...
";

        public static TextFont Load()
        {
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string path = Path.Combine(dir, FileName);
                if (File.Exists(path))
                {
                    TextFont f = Parse(File.ReadAllText(path, Encoding.UTF8));
                    f.Source = path;
                    return f;
                }
            }
            catch (Exception)
            {
                // fall back to the built-in font
            }
            return Parse(DefaultDefinition);
        }

        public static TextFont Parse(string definition)
        {
            TextFont font = new TextFont();
            Glyph current = null;
            List<string> rows = new List<string>();
            string[] lines = definition.Replace("\r", "").Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") && current == null && !IsRow(line))
                    continue;
                if (line.StartsWith("PITCH", StringComparison.OrdinalIgnoreCase))
                {
                    double p;
                    if (double.TryParse(line.Substring(5).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out p) && p > 0)
                        font.Pitch = p;
                    continue;
                }
                if (line.StartsWith("CHAR ", StringComparison.OrdinalIgnoreCase))
                {
                    Finish(font, current, rows);
                    rows = new List<string>();
                    string[] parts = line.Substring(5).Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 0) { current = null; continue; }
                    string name = parts[0];
                    char ch = name.Equals("SPACE", StringComparison.OrdinalIgnoreCase) ? ' ' : name[0];
                    current = new Glyph();
                    current.Character = ch;
                    current.Width = -1;
                    for (int i = 1; i < parts.Length; i++)
                    {
                        if (parts[i].Equals("VERIFIED", StringComparison.OrdinalIgnoreCase)) current.Verified = true;
                        if (parts[i].Equals("WIDTH", StringComparison.OrdinalIgnoreCase) && i + 1 < parts.Length)
                        {
                            int w;
                            if (int.TryParse(parts[i + 1], out w)) current.Width = w;
                        }
                    }
                    continue;
                }
                if (current != null && IsRow(line))
                    rows.Add(line);
            }
            Finish(font, current, rows);
            return font;
        }

        static bool IsRow(string line)
        {
            if (line.Length == 0) return false;
            foreach (char c in line)
                if (c != '#' && c != '.') return false;
            return true;
        }

        static void Finish(TextFont font, Glyph g, List<string> rows)
        {
            if (g == null) return;
            int width = 0;
            foreach (string r in rows) width = Math.Max(width, r.Length);
            if (g.Width < 0) g.Width = width;
            int n = rows.Count;
            for (int i = 0; i < n; i++)
            {
                int rowFromBottom = n - 1 - i;
                for (int c = 0; c < rows[i].Length; c++)
                    if (rows[i][c] == '#') g.Holes.Add(new int[] { c, rowFromBottom });
            }
            font.Glyphs[g.Character] = g;
        }

        /// <summary>
        /// Lays out a text and returns hole offsets (mm) from the anchor, which is the
        /// lower-left hole position of the first character.
        /// </summary>
        public List<PointD> Layout(string text, bool vertical, StringBuilder unknownChars, StringBuilder unverifiedChars)
        {
            List<PointD> pts = new List<PointD>();
            int cursor = 0;
            foreach (char raw in text)
            {
                char ch = char.ToUpperInvariant(raw);
                Glyph g;
                if (!Glyphs.TryGetValue(ch, out g))
                {
                    if (unknownChars != null && unknownChars.ToString().IndexOf(raw) < 0) unknownChars.Append(raw);
                    cursor += 5;
                    continue;
                }
                if (!g.Verified && g.Holes.Count > 0 && unverifiedChars != null && unverifiedChars.ToString().IndexOf(ch) < 0)
                    unverifiedChars.Append(ch);
                foreach (int[] h in g.Holes)
                {
                    double along = (cursor + h[0]) * Pitch;
                    double up = h[1] * Pitch;
                    if (vertical)
                        pts.Add(new PointD(-up, along));
                    else
                        pts.Add(new PointD(along, up));
                }
                cursor += g.Width + 1;
            }
            return pts;
        }
    }
}
