using System;
using System.Collections.Generic;
using System.Linq;

namespace AGSTools
{
    /// <summary>
    /// Builds missing letters of a pixel font from similar ones it has: b, d, p and q are mirrored or flipped
    /// versions of each other, n turned around is u, m is n with one more arch, h is n with a tall stem, and so
    /// on. Meant as a start that is checked and touched up by hand.
    /// </summary>
    public static class GlyphDeriver
    {
        /// <summary>A letter built from another one.</summary>
        public sealed record Derived(char Letter, char From, WfnGlyph Glyph);

        private sealed record Metrics(int Baseline, int XTop, int AscenderTop);

        private delegate WfnGlyph? Rule(WfnGlyph source, Metrics m);

        private static readonly (char Letter, char From, Rule Make)[] Rules =
        {
            ('d', 'b', (g, m) => Mirror(g)), ('b', 'd', (g, m) => Mirror(g)),
            ('q', 'p', (g, m) => Mirror(g)), ('p', 'q', (g, m) => Mirror(g)),
            ('p', 'b', (g, m) => Flip(g, m.XTop, m.Baseline)), ('b', 'p', (g, m) => Flip(g, m.XTop, m.Baseline)),
            ('q', 'd', (g, m) => Flip(g, m.XTop, m.Baseline)), ('d', 'q', (g, m) => Flip(g, m.XTop, m.Baseline)),
            ('u', 'n', (g, m) => Turn(g, m)), ('n', 'u', (g, m) => Turn(g, m)),
            ('n', 'm', (g, m) => OneArchLess(g, m)), ('m', 'n', (g, m) => OneArchMore(g, m)),
            ('n', 'h', (g, m) => WithoutAscender(g, m)), ('h', 'n', (g, m) => WithAscender(g, m)),
            ('l', 'i', (g, m) => StemOnly(g, m)),
            ('W', 'M', (g, m) => Flip(g, Top(g) ?? 0, m.Baseline)), ('M', 'W', (g, m) => Flip(g, Top(g) ?? 0, m.Baseline)),
            ('F', 'E', (g, m) => WithoutBottomBar(g, m)),
        };

        /// <summary>The letters <paramref name="glyph"/> lacks (no glyph or one without ink) that can be built from others.</summary>
        /// <param name="glyph">The font's glyph of a character, or null if it has none.</param>
        public static List<Derived> Missing(Func<char, WfnGlyph?> glyph)
        {
            var known = new Dictionary<char, WfnGlyph>();
            foreach (char c in Rules.SelectMany(r => new[] { r.Letter, r.From }).Concat("acemnorsuvwxzbdhklEFT").Distinct())
                if (glyph(c) is { } g && GlyphComposer.HasInk(g))
                    known[c] = g;
            if (Measure(known) is not { } metrics)
                return new List<Derived>();

            var built = new List<Derived>();
            // A letter built in one round can be the source in the next (m → n → h)
            for (bool more = true; more;)
            {
                more = false;
                foreach (var (letter, from, make) in Rules)
                {
                    if (known.ContainsKey(letter) || !known.TryGetValue(from, out WfnGlyph? source) || make(source, metrics) is not { } result
                        || !GlyphComposer.HasInk(result))
                        continue;
                    known[letter] = result;
                    built.Add(new Derived(letter, from, result));
                    more = true;
                }
            }
            return built;
        }

        /// <summary>Baseline, top of the small letters and top of the tall ones, from the letters there are.</summary>
        private static Metrics? Measure(Dictionary<char, WfnGlyph> known)
        {
            int? Common(string letters, Func<WfnGlyph, int?> row)
            {
                var rows = letters.Where(known.ContainsKey).Select(c => row(known[c])).OfType<int>().ToList();
                return rows.Count == 0 ? null : rows.GroupBy(r => r).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
            }
            int? baseline = Common("abcdehiklmnorsuvwxzEFT", Bottom);
            int? xTop = Common("acemnorsuvwxz", Top);
            if (baseline is not int b || xTop is not int x || x >= b)
                return null;
            int ascender = Common("bdhkl", Top) ?? Common("EFT", Top) ?? Math.Max(0, x - (b - x + 1) / 2);
            return new Metrics(b, x, Math.Min(ascender, x));
        }

        private static int? Top(WfnGlyph g)
        {
            for (int y = 0; y < g.Height; y++)
                if (RowHasInk(g, y))
                    return y;
            return null;
        }

        private static int? Bottom(WfnGlyph g)
        {
            for (int y = g.Height - 1; y >= 0; y--)
                if (RowHasInk(g, y))
                    return y;
            return null;
        }

        private static bool RowHasInk(WfnGlyph g, int y) => Enumerable.Range(0, g.Width).Any(x => g.GetShade(x, y) != 0);

        private static bool ColumnHasInk(WfnGlyph g, int x, int fromRow = 0, int toRow = int.MaxValue) =>
            Enumerable.Range(fromRow, Math.Max(0, Math.Min(g.Height - 1, toRow) - fromRow + 1)).Any(y => g.GetShade(x, y) != 0);

        /// <summary>Columns up to the last one with ink; the rest is the spacing after the letter.</summary>
        private static int InkWidth(WfnGlyph g)
        {
            for (int x = g.Width - 1; x >= 0; x--)
                if (ColumnHasInk(g, x))
                    return x + 1;
            return 0;
        }

        /// <summary>Left and right turned around; the spacing stays on the right.</summary>
        private static WfnGlyph Mirror(WfnGlyph g)
        {
            int ink = InkWidth(g);
            var result = new WfnGlyph(g.Width, g.Height, null, g.BitsPerPixel);
            for (int y = 0; y < g.Height; y++)
                for (int x = 0; x < ink; x++)
                    result.SetShade(ink - 1 - x, y, g.GetShade(x, y));
            return result;
        }

        /// <summary>
        /// Upside down around the band from <paramref name="top"/> to <paramref name="bottom"/>: what is in the band
        /// stays in it, a stem above it goes below (b → p) and the other way round. The glyph grows if needed.
        /// </summary>
        private static WfnGlyph? Flip(WfnGlyph g, int top, int bottom)
        {
            int lowest = g.Height - 1;
            for (int y = 0; y < g.Height; y++)
                if (RowHasInk(g, y))
                    lowest = Math.Max(lowest, top + bottom - y);
            for (int y = 0; y < g.Height; y++)
                if (RowHasInk(g, y) && top + bottom - y < 0)
                    return null;
            var result = new WfnGlyph(g.Width, lowest + 1, null, g.BitsPerPixel);
            for (int y = 0; y < g.Height; y++)
                for (int x = 0; x < g.Width; x++)
                    if (g.GetShade(x, y) != 0)
                        result.SetShade(x, top + bottom - y, g.GetShade(x, y));
            return result;
        }

        /// <summary>Turned half around (n → u): upside down within the small letters and mirrored.</summary>
        private static WfnGlyph? Turn(WfnGlyph g, Metrics m) => Flip(g, m.XTop, m.Baseline) is { } flipped ? Mirror(flipped) : null;

        /// <summary>The stems of a letter: groups of columns with ink on the baseline row.</summary>
        private static List<(int Start, int End)> Stems(WfnGlyph g, int baseline)
        {
            var stems = new List<(int, int)>();
            int start = -1;
            for (int x = 0; x <= g.Width; x++)
            {
                bool ink = x < g.Width && baseline < g.Height && g.GetShade(x, baseline) != 0;
                if (ink && start < 0)
                    start = x;
                else if (!ink && start >= 0)
                {
                    stems.Add((start, x - 1));
                    start = -1;
                }
            }
            return stems;
        }

        /// <summary>The glyph's columns in the given ranges, side by side.</summary>
        private static WfnGlyph Columns(WfnGlyph g, params (int From, int To)[] ranges)
        {
            int width = ranges.Sum(r => Math.Max(0, r.To - r.From + 1));
            var result = new WfnGlyph(width, g.Height, null, g.BitsPerPixel);
            int at = 0;
            foreach (var (from, to) in ranges)
                for (int x = from; x <= to; x++, at++)
                    for (int y = 0; y < g.Height; y++)
                        result.SetShade(at, y, g.GetShade(x, y));
            return result;
        }

        /// <summary>m → n: the middle stem and the arch before it go.</summary>
        private static WfnGlyph? OneArchLess(WfnGlyph m, Metrics metrics)
        {
            var stems = Stems(m, metrics.Baseline);
            if (stems.Count != 3)
                return null;
            return Columns(m, (0, stems[1].Start - 1), (stems[2].Start, m.Width - 1));
        }

        /// <summary>n → m: the first stem and its arch, then the whole n again.</summary>
        private static WfnGlyph? OneArchMore(WfnGlyph n, Metrics metrics)
        {
            var stems = Stems(n, metrics.Baseline);
            if (stems.Count != 2)
                return null;
            return Columns(n, (0, stems[1].Start - 1), (stems[0].Start, n.Width - 1));
        }

        /// <summary>n → h: the first stem reaches up to the tall letters.</summary>
        private static WfnGlyph? WithAscender(WfnGlyph n, Metrics metrics)
        {
            var stems = Stems(n, metrics.Baseline);
            if (stems.Count != 2 || metrics.AscenderTop >= metrics.XTop)
                return null;
            WfnGlyph h = n.Clone();
            int shade = Enumerable.Range(stems[0].Start, stems[0].End - stems[0].Start + 1).Max(x => n.GetShade(x, metrics.Baseline));
            for (int x = stems[0].Start; x <= stems[0].End; x++)
                for (int y = metrics.AscenderTop; y < metrics.XTop + 1; y++)
                    if (h.GetShade(x, y) == 0)
                        h.SetShade(x, y, shade);
            return h;
        }

        /// <summary>h → n: everything above the small letters goes.</summary>
        private static WfnGlyph? WithoutAscender(WfnGlyph h, Metrics metrics)
        {
            WfnGlyph n = h.Clone();
            for (int y = 0; y < Math.Min(metrics.XTop, n.Height); y++)
                for (int x = 0; x < n.Width; x++)
                    n.SetShade(x, y, 0);
            return Stems(n, metrics.Baseline).Count == 2 ? n : null;
        }

        /// <summary>i → l: its stem from the top of the tall letters to the baseline, without the dot.</summary>
        private static WfnGlyph? StemOnly(WfnGlyph i, Metrics metrics)
        {
            // The stem on the i's own lowest row (an i may end a row above or below the others)
            if (Bottom(i) is not int bottom)
                return null;
            var stems = Stems(i, bottom);
            if (stems.Count != 1)
                return null;
            var l = new WfnGlyph(i.Width, Math.Max(i.Height, bottom + 1), null, i.BitsPerPixel);
            for (int x = stems[0].Start; x <= stems[0].End; x++)
            {
                int shade = i.GetShade(x, bottom);
                for (int y = metrics.AscenderTop; y <= bottom; y++)
                    l.SetShade(x, y, i.GetShade(x, y) != 0 && y >= metrics.XTop ? i.GetShade(x, y) : shade);
            }
            return l;
        }

        /// <summary>E → F: the bottom bar goes, the stem stays.</summary>
        private static WfnGlyph? WithoutBottomBar(WfnGlyph e, Metrics metrics)
        {
            if (Top(e) is not int top || top >= metrics.Baseline)
                return null;
            // The stem: the columns from the left that have ink in every row of the letter
            bool Full(int x) => Enumerable.Range(top, metrics.Baseline - top + 1).All(y => e.GetShade(x, y) != 0);
            int first = Enumerable.Range(0, e.Width).FirstOrDefault(Full, -1);
            if (first < 0)
                return null;
            int stemEnd = first;
            while (stemEnd + 1 < e.Width && Full(stemEnd + 1))
                stemEnd++;
            // The bar: rows from the baseline up that have ink right of the stem
            bool RightInk(int y) => Enumerable.Range(stemEnd + 1, Math.Max(0, e.Width - stemEnd - 1)).Any(x => e.GetShade(x, y) != 0);
            if (!RightInk(metrics.Baseline))
                return null;
            WfnGlyph f = e.Clone();
            for (int y = metrics.Baseline; y >= 0 && RightInk(y); y--)
                for (int x = stemEnd + 1; x < f.Width; x++)
                    f.SetShade(x, y, 0);
            return f;
        }
    }
}
