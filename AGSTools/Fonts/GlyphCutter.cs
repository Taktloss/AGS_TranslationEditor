using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AGSTools
{
    /// <summary>
    /// Cuts the letters of a known text (e.g. "New Game" on a menu button) out of an image, as the start of a
    /// WFN font that looks like the lettering. Letters the image does not have are drawn by hand later.
    /// </summary>
    public static class GlyphCutter
    {
        /// <summary>One letter cut from the image.</summary>
        /// <param name="Text">The letter (one text element, e.g. "e" or "ä").</param>
        /// <param name="Glyph">Its pixels from the top of the line, with the letter spacing on the right.</param>
        public sealed record CutGlyph(string Text, WfnGlyph Glyph);

        /// <param name="Glyphs">The letters in text order; a letter that appears twice is there twice.</param>
        /// <param name="Space">Width of the gap between words, if the text has more than one word.</param>
        /// <param name="Baseline">Row (from the top of the line) on which letters without descenders stand.</param>
        /// <param name="Split">Letters that touched their neighbor and were split (worth a look).</param>
        /// <param name="NotFound">Letters of the text there were too few shapes in the image for.</param>
        public sealed record CutResult(IReadOnlyList<CutGlyph> Glyphs, int? Space, int Height, int Baseline, int Split, int NotFound)
        {
            internal CutSource? Source { get; init; }

            /// <summary>The image columns (within the area) each glyph was cut from.</summary>
            internal IReadOnlyList<(int Start, int End)> Columns { get; init; } = Array.Empty<(int, int)>();

            /// <summary>Indexes of the letters that were split from the next one.</summary>
            internal IReadOnlySet<int> SplitAfter { get; init; } = new HashSet<int>();

            /// <summary>
            /// True if letter <paramref name="index"/> and the next one were one shape in the image and split by
            /// guessing; their border can then be moved with <see cref="MoveBorder"/>.
            /// </summary>
            public bool CanMoveBorder(int index) =>
                Source != null && index >= 0 && index + 1 < Columns.Count && index + 1 < Glyphs.Count
                && SplitAfter.Contains(index);

            /// <summary>
            /// Moves the border between letter <paramref name="index"/> and the next by <paramref name="delta"/>
            /// columns (negative: to the left) and cuts both again; null if a letter would be left empty.
            /// </summary>
            public CutResult? MoveBorder(int index, int delta)
            {
                if (!CanMoveBorder(index) || Source is not { } src)
                    return null;
                var (s1, e1) = Columns[index];
                var (s2, e2) = Columns[index + 1];
                e1 += delta;
                s2 += delta;
                if (e1 < s1 || s2 > e2)
                    return null;
                var columns = Columns.ToList();
                columns[index] = (s1, e1);
                columns[index + 1] = (s2, e2);
                var glyphs = Glyphs.ToList();
                glyphs[index] = glyphs[index] with { Glyph = src.Build(s1, e1) };
                glyphs[index + 1] = glyphs[index + 1] with { Glyph = src.Build(s2, e2) };
                return this with { Glyphs = glyphs, Columns = columns };
            }
        }

        /// <summary>The ink of the cut area, kept so letters can be cut again with other borders.</summary>
        internal sealed class CutSource(bool[,] ink, int[,] shades, int top, int height, int spacing, bool shaded)
        {
            public WfnGlyph Build(int start, int end) => Build(start, end, out _);

            /// <param name="bottom">The lowest row with ink, -1 if none.</param>
            public WfnGlyph Build(int start, int end, out int bottom)
            {
                bottom = -1;
                var glyph = new WfnGlyph(end - start + 1 + spacing, height, null, shaded ? 4 : 1);
                for (int y = 0; y < height; y++)
                    for (int x = start; x <= end; x++)
                        if (ink[x, top + y])
                        {
                            glyph.SetShade(x - start, y, shaded ? shades[x, top + y] : 1);
                            bottom = Math.Max(bottom, y);
                        }
                return glyph;
            }
        }

        private const string Descenders = "gjpqyQ,;";

        /// <summary>
        /// Finds the letters of <paramref name="text"/> (one line; spaces separate words) in <paramref name="area"/>
        /// of <paramref name="image"/>. The background behind each pixel comes from the area's border (so
        /// gradients work); pixels that stand out clearly from it belong to letters.
        /// </summary>
        /// <param name="shaded">Keep the shading of the letters (a 4-bit glyph per letter, see <see cref="WfnFont.IsShaded"/>).</param>
        /// <returns>Null if the area holds no letters at all.</returns>
        public static CutResult? Cut(SpriteImage image, PixelArea area, string text, bool shaded = false)
        {
            int x0 = Math.Clamp(area.X, 0, image.Width), y0 = Math.Clamp(area.Y, 0, image.Height);
            int x1 = Math.Clamp(area.X + area.Width, 0, image.Width), y1 = Math.Clamp(area.Y + area.Height, 0, image.Height);
            if (x1 <= x0 || y1 <= y0)
                return null;
            var (ink, shades) = InkMask(image, x0, y0, x1, y1);
            int w = x1 - x0, h = y1 - y0;

            var letters = new List<string>();
            var spaceBefore = new List<bool>();
            bool sawSpace = false;
            TextElementEnumerator e = StringInfo.GetTextElementEnumerator(text.Replace("[", " "));
            while (e.MoveNext())
            {
                string s = e.GetTextElement();
                if (string.IsNullOrWhiteSpace(s))
                {
                    sawSpace = letters.Count > 0;
                    continue;
                }
                letters.Add(s);
                spaceBefore.Add(sawSpace);
                sawSpace = false;
            }
            if (letters.Count == 0)
                return null;

            // Columns with ink, grouped into runs separated by empty columns
            var runs = new List<(int Start, int End)>();
            for (int x = 0; x < w; x++)
            {
                bool any = false;
                for (int y = 0; y < h && !any; y++)
                    any = ink[x, y];
                if (!any)
                    continue;
                if (runs.Count > 0 && runs[^1].End == x - 1)
                    runs[^1] = (runs[^1].Start, x);
                else
                    runs.Add((x, x));
            }
            if (runs.Count == 0)
                return null;

            int splits;
            HashSet<int> splitAfter;
            (runs, splits, splitAfter) = Assign(runs, letters, ink, h);

            // Rows of the line: from the highest to the lowest ink
            int top = h, bottom = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (ink[x, y])
                    {
                        top = Math.Min(top, y);
                        bottom = Math.Max(bottom, y);
                    }
            int height = bottom - top + 1;

            // Spacing: the usual gap between letters of a word; the space: the gap between words minus that
            var letterGaps = new List<int>();
            var wordGaps = new List<int>();
            for (int i = 1; i < Math.Min(runs.Count, letters.Count); i++)
                (spaceBefore[i] ? wordGaps : letterGaps).Add(runs[i].Start - runs[i - 1].End - 1);
            int spacing = letterGaps.Count > 0 ? Math.Max(1, Median(letterGaps)) : Math.Max(1, height / 8);
            int? space = wordGaps.Count > 0 ? Math.Max(1, Median(wordGaps) - spacing) : null;

            var source = new CutSource(ink, shades, top, height, spacing, shaded);
            var glyphs = new List<CutGlyph>();
            var bottoms = new List<int>();
            int count = Math.Min(runs.Count, letters.Count);
            for (int i = 0; i < count; i++)
            {
                var (start, end) = runs[i];
                WfnGlyph glyph = source.Build(start, end, out int glyphBottom);
                if (!Descenders.Contains(letters[i]) && glyphBottom >= 0)
                    bottoms.Add(glyphBottom);
                glyphs.Add(new CutGlyph(letters[i], glyph));
            }
            int baseline = bottoms.Count > 0 ? Mode(bottoms) : height - 1;
            return new CutResult(glyphs, space, height, baseline, splits, Math.Max(0, letters.Count - runs.Count))
            {
                Source = source,
                Columns = runs.Take(count).ToList(),
                SplitAfter = splitAfter,
            };
        }

        /// <summary>Rough width of a letter compared to an average one, to tell which pieces hold which letters.</summary>
        private static double Weight(string letter) => letter switch
        {
            "i" or "l" or "j" or "!" or "." or "," or ";" or ":" or "'" or "|" or "I" or "1" => 0.4,
            "t" or "f" or "r" => 0.7,
            "m" or "w" or "M" or "W" => 1.5,
            _ => 1.0,
        };

        /// <summary>
        /// Gives every letter its columns: pieces of ink that belong to one letter (the strokes of a quote, a
        /// broken O) are joined, a piece holding letters that touch is split. Which pieces go together is chosen
        /// so the widths fit the letters best, so a touching "Lo" is split and not the wide "m" next to it.
        /// </summary>
        /// <returns>One column range per letter (fewer if the letters cannot all be placed) and how many splits.</returns>
        private static (List<(int Start, int End)> Runs, int Splits, HashSet<int> SplitAfter) Assign(List<(int Start, int End)> runs, List<string> letters, bool[,] ink, int h)
        {
            const int MaxJoin = 4, MaxSplit = 12;
            int n = runs.Count, m = letters.Count;
            double[] weights = letters.Select(Weight).ToArray();
            double unit = runs.Sum(r => r.End - r.Start + 1) / weights.Sum(); // ink columns per average letter
            double penalty = unit * unit * 0.1;
            double Cost(int width, double weight) => (width - unit * weight) * (width - unit * weight);

            // best[i, j]: cheapest way to give the first i pieces to the first j letters
            var best = new double[n + 1, m + 1];
            var step = new (int Pieces, int Letters)[n + 1, m + 1];
            for (int i = 0; i <= n; i++)
                for (int j = 0; j <= m; j++)
                    best[i, j] = double.PositiveInfinity;
            best[0, 0] = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < m; j++)
                {
                    if (double.IsPositiveInfinity(best[i, j]))
                        continue;
                    // One piece holds 1..MaxSplit letters
                    double weight = 0;
                    for (int k = 1; k <= MaxSplit && j + k <= m; k++)
                    {
                        weight += weights[j + k - 1];
                        double c = best[i, j] + Cost(runs[i].End - runs[i].Start + 1, weight) + (k - 1) * penalty * 4;
                        if (c < best[i + 1, j + k])
                        {
                            best[i + 1, j + k] = c;
                            step[i + 1, j + k] = (1, k);
                        }
                    }
                    // 2..MaxJoin pieces make one letter
                    for (int p = 2; p <= MaxJoin && i + p <= n; p++)
                    {
                        double c = best[i, j] + Cost(runs[i + p - 1].End - runs[i].Start + 1, weights[j]) + (p - 1) * penalty;
                        if (c < best[i + p, j + 1])
                        {
                            best[i + p, j + 1] = c;
                            step[i + p, j + 1] = (p, 1);
                        }
                    }
                }
            if (double.IsPositiveInfinity(best[n, m]))
                return (runs.Take(m).ToList(), 0, new HashSet<int>()); // more pieces than letters can explain: keep the first ones

            var groups = new List<(int Pieces, int Letters)>();
            for (int i = n, j = m; i > 0;)
            {
                var s = step[i, j];
                groups.Add(s);
                i -= s.Pieces;
                j -= s.Letters;
            }
            groups.Reverse();

            var result = new List<(int Start, int End)>();
            var splitAfter = new HashSet<int>();
            int piece = 0, letter = 0, splits = 0;
            foreach (var (pieces, count) in groups)
            {
                int start = runs[piece].Start, end = runs[piece + pieces - 1].End;
                if (count == 1)
                    result.Add((start, end));
                else
                {
                    // Split where the ink is thinnest near where the widths say the letters meet
                    double total = Enumerable.Range(letter, count).Sum(k => weights[k]), done = 0;
                    int from = start;
                    for (int k = 0; k < count - 1; k++)
                    {
                        done += weights[letter + k];
                        int target = start + (int)Math.Round((end - start + 1) * done / total);
                        // The widths are a good guess, so look only next to it: further away the thin middle of an o
                        // or the arch of an n would look like a joint. Ink in two places (top and bottom of a
                        // round letter) counts as more than a joint, which is ink in one place.
                        int radius = Math.Max(1, (int)(unit / 5)), cut = target, least = int.MaxValue;
                        for (int x = Math.Max(from + 1, target - radius); x <= Math.Min(end - 1, target + radius); x++)
                        {
                            int inkCount = 0, blobs = 0;
                            for (int y = 0; y < h; y++)
                                if (ink[x, y])
                                {
                                    inkCount++;
                                    if (y == 0 || !ink[x, y - 1])
                                        blobs++;
                                }
                            int score = (inkCount + 2 * Math.Max(0, blobs - 1)) * 1000 + Math.Abs(x - target);
                            if (score < least)
                            {
                                least = score;
                                cut = x;
                            }
                        }
                        cut = Math.Clamp(cut, from + 1, end);
                        int inkAtCut = least / 1000;
                        // A thin joint (a pixel or two) belongs to neither letter
                        result.Add((from, cut - 1));
                        splitAfter.Add(result.Count - 1);
                        from = inkAtCut <= 2 && cut < end ? cut + 1 : cut;
                        splits++;
                    }
                    result.Add((from, end));
                }
                piece += pieces;
                letter += count;
            }
            return (result, splits, splitAfter);
        }

        /// <summary>
        /// Puts the cut letters into <paramref name="font"/> (replacing letters it has), lined up on the
        /// font's baseline so letters cut from different images fit together. Returns the codes set.
        /// </summary>
        /// <param name="code">The font's character code of a letter, or null if the font cannot hold it.</param>
        public static List<int> AddTo(WfnFont font, CutResult cut, Func<string, int?> code)
        {
            int offset = 0;
            if (Baseline(font, code) is int fontBaseline)
            {
                offset = fontBaseline - cut.Baseline;
                if (offset < 0)
                {
                    // The new letters reach higher: move every glyph of the font down
                    for (int c = 0; c < font.Glyphs.Count; c++)
                        if (font.Glyphs[c] is { IsEmpty: false } g)
                            font.SetGlyph(c, Shift(g, -offset));
                    offset = 0;
                }
            }
            var set = new List<int>();
            foreach (CutGlyph g in cut.Glyphs)
            {
                // A letter that is in the words more than once is taken from where it comes first
                if (code(g.Text) is not int c || set.Contains(c))
                    continue;
                font.SetGlyph(c, Shift(g.Glyph, offset));
                set.Add(c);
            }
            if (cut.Space is int space && code(" ") is int sp && !font.HasGlyph(sp))
            {
                font.SetGlyph(sp, new WfnGlyph(space, Math.Max(1, font.Height)));
                set.Add(sp);
            }
            return set;
        }

        /// <summary>The row most letters of the font stand on, or null if it has no letters to tell.</summary>
        public static int? Baseline(WfnFont font, Func<string, int?> code)
        {
            var bottoms = new List<int>();
            for (char ch = '!'; ch <= '~'; ch++)
            {
                if (Descenders.Contains(ch) || code(ch.ToString()) is not int c || font.GetGlyph(c) is not { IsEmpty: false } g)
                    continue;
                for (int y = g.Height - 1; y >= 0; y--)
                    if (Enumerable.Range(0, g.Width).Any(x => g.GetShade(x, y) != 0))
                    {
                        bottoms.Add(y);
                        break;
                    }
            }
            return bottoms.Count > 0 ? Mode(bottoms) : null;
        }

        private static WfnGlyph Shift(WfnGlyph glyph, int down)
        {
            if (down == 0)
                return glyph;
            var moved = new WfnGlyph(glyph.Width, glyph.Height + down, null, glyph.BitsPerPixel);
            for (int y = 0; y < glyph.Height; y++)
                for (int x = 0; x < glyph.Width; x++)
                    moved.SetShade(x, y + down, glyph.GetShade(x, y));
            return moved;
        }

        /// <summary>
        /// Which pixels of the area are letter, not background, and their shade (1-15, 8 the usual letter color,
        /// lower darker, higher lighter) for shaded fonts.
        /// </summary>
        private static (bool[,] Mask, int[,] Shade) InkMask(SpriteImage image, int x0, int y0, int x1, int y1)
        {
            int w = x1 - x0, h = y1 - y0;
            var mask = new bool[w, h];
            var shade = new int[w, h];

            // The border, once around: top left to right, right top to bottom, bottom right to left, left bottom to top
            var ring = new List<(int X, int Y)>();
            for (int x = 0; x < w; x++) ring.Add((x, 0));
            for (int y = 1; y < h; y++) ring.Add((w - 1, y));
            for (int x = w - 2; x >= 0 && h > 1; x--) ring.Add((x, h - 1));
            for (int y = h - 2; y > 0 && w > 1; y--) ring.Add((0, y));

            int transparent = ring.Count(p => image[x0 + p.X, y0 + p.Y] >> 24 < 128);
            if (transparent * 2 >= ring.Count)
            {
                // Transparent background: everything visible is letter
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        mask[x, y] = image[x0 + x, y0 + y] >> 24 >= 128;
                Shades(image, x0, y0, mask, shade);
                return (mask, shade);
            }

            // Border pixels that differ from the border around them are letters reaching the edge: they get the
            // middle color of their neighbors on the border, so the background is not taken from a letter
            var clean = new uint[ring.Count];
            const int Reach = 4;
            for (int i = 0; i < ring.Count; i++)
            {
                var near = new List<uint>();
                for (int k = -Reach; k <= Reach; k++)
                {
                    var (bx, by) = ring[((i + k) % ring.Count + ring.Count) % ring.Count];
                    near.Add(Opaque(image[x0 + bx, y0 + by]));
                }
                uint middle = MedianColor(near);
                uint own = Opaque(image[x0 + ring[i].X, y0 + ring[i].Y]);
                clean[i] = Distance(own, middle) > 96 ? middle : own;
            }
            var edge = new Dictionary<(int, int), uint>();
            for (int i = 0; i < ring.Count; i++)
                edge[ring[i]] = clean[i];

            // The background behind each pixel: the cleaned border pixels of its row and column, the nearer ones
            // counting more, so gradients and vignettes are followed
            var distance = new int[w, h];
            var histogram = new int[766];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    uint c = image[x0 + x, y0 + y];
                    int d = 0;
                    if (c >> 24 >= 128)
                    {
                        double r = 0, g = 0, b = 0, sum = 0;
                        void Add(uint e, int far)
                        {
                            double weight = 1.0 / Math.Max(1, far);
                            r += weight * ((e >> 16) & 0xFF);
                            g += weight * ((e >> 8) & 0xFF);
                            b += weight * (e & 0xFF);
                            sum += weight;
                        }
                        Add(edge[(0, y)] , x + 1);
                        Add(edge[(w - 1, y)], w - x);
                        Add(edge[(x, 0)], y + 1);
                        Add(edge[(x, h - 1)], h - y);
                        uint background = 0xFF000000 | (uint)Math.Round(r / sum) << 16 | (uint)Math.Round(g / sum) << 8 | (uint)Math.Round(b / sum);
                        d = Distance(c, background);
                    }
                    distance[x, y] = d;
                    histogram[d]++;
                }
            // The cut between background and letters is the threshold that separates the two groups best
            // (Otsu), so shaded and anti-aliased strokes stay whole
            int threshold = Otsu(histogram, w * h);
            if (threshold < 0)
                return (mask, shade);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    mask[x, y] = distance[x, y] > threshold;
            Shades(image, x0, y0, mask, shade);
            return (mask, shade);
        }

        /// <summary>Shades of the letter pixels by brightness: the middle brightness is shade 8, the darkest 1, the lightest 15.</summary>
        private static void Shades(SpriteImage image, int x0, int y0, bool[,] mask, int[,] shade)
        {
            var light = new List<int>();
            for (int y = 0; y < mask.GetLength(1); y++)
                for (int x = 0; x < mask.GetLength(0); x++)
                    if (mask[x, y])
                        light.Add(Luminance(image[x0 + x, y0 + y]));
            if (light.Count == 0)
                return;
            light.Sort();
            int min = light[0], mid = light[light.Count / 2], max = light[^1];
            for (int y = 0; y < mask.GetLength(1); y++)
                for (int x = 0; x < mask.GetLength(0); x++)
                {
                    if (!mask[x, y])
                        continue;
                    int l = Luminance(image[x0 + x, y0 + y]);
                    double s = l <= mid
                        ? 1 + 7.0 * (l - min) / Math.Max(1, mid - min)
                        : 8 + 7.0 * (l - mid) / Math.Max(1, max - mid);
                    shade[x, y] = Math.Clamp((int)Math.Round(s), 1, 15);
                }
        }

        private static int Luminance(uint c) => (int)(((c >> 16) & 0xFF) * 299 + ((c >> 8) & 0xFF) * 587 + (c & 0xFF) * 114) / 1000;

        private static uint Opaque(uint c) => c >> 24 < 128 ? 0xFF000000 : c | 0xFF000000;

        /// <summary>The color with the per-channel middle values.</summary>
        private static uint MedianColor(List<uint> colors)
        {
            uint Channel(int shift)
            {
                var v = colors.Select(c => (c >> shift) & 0xFF).OrderBy(x => x).ToList();
                return v[v.Count / 2];
            }
            return 0xFF000000 | Channel(16) << 16 | Channel(8) << 8 | Channel(0);
        }

        /// <summary>The value that splits the histogram into the two most distinct groups; -1 if all values are 0.</summary>
        private static int Otsu(int[] histogram, int total)
        {
            double sum = 0;
            for (int i = 0; i < histogram.Length; i++)
                sum += (double)i * histogram[i];
            if (sum == 0)
                return -1;
            double sumBelow = 0, best = -1;
            int below = 0, threshold = 0;
            for (int t = 0; t < histogram.Length; t++)
            {
                below += histogram[t];
                if (below == 0)
                    continue;
                int above = total - below;
                if (above == 0)
                    break;
                sumBelow += (double)t * histogram[t];
                double meanBelow = sumBelow / below, meanAbove = (sum - sumBelow) / above;
                double between = (double)below * above * (meanBelow - meanAbove) * (meanBelow - meanAbove);
                if (between > best)
                {
                    best = between;
                    threshold = t;
                }
            }
            return threshold;
        }

        private static int Distance(uint a, uint b)
        {
            int dr = (int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF);
            int dg = (int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF);
            int db = (int)(a & 0xFF) - (int)(b & 0xFF);
            return Math.Abs(dr) + Math.Abs(dg) + Math.Abs(db);
        }

        private static int Median(List<int> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }

        private static int Mode(List<int> values) =>
            values.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
    }
}
