namespace AGSTools.Tests;

public class GlyphDeriverTests
{
    // 11 rows: tall letters start at row 0, small ones at row 3, the baseline is row 7, descenders reach row 10
    private static readonly Dictionary<char, string[]> Font = new()
    {
        ['b'] = new[] { "#....", "#....", "#....", "###..", "#..#.", "#..#.", "#..#.", "###..", ".....", ".....", "....." },
        ['n'] = new[] { ".....", ".....", ".....", "#.#..", "##.#.", "#..#.", "#..#.", "#..#.", ".....", ".....", "....." },
        ['i'] = new[] { "...", "#..", "...", "#..", "#..", "#..", "#..", "#..", "...", "...", "..." },
        ['E'] = new[] { "####.", "#....", "#....", "###..", "#....", "#....", "#....", "####.", ".....", ".....", "....." },
        ['o'] = new[] { "....", "....", "....", ".##.", "#..#", "#..#", "#..#", ".##.", "....", "....", "...." },
    };

    private static WfnGlyph Glyph(string[] rows)
    {
        var g = new WfnGlyph(rows[0].Length, rows.Length);
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                g[x, y] = rows[y][x] == '#';
        return g;
    }

    private static string[] Rows(WfnGlyph g) =>
        Enumerable.Range(0, g.Height).Select(y => new string(Enumerable.Range(0, g.Width).Select(x => g[x, y] ? '#' : '.').ToArray())).ToArray();

    private static Dictionary<char, GlyphDeriver.Derived> Derive() =>
        GlyphDeriver.Missing(c => Font.TryGetValue(c, out var rows) ? Glyph(rows) : null).ToDictionary(d => d.Letter);

    [Fact]
    public void Mirrors_and_flips_b_into_d_p_and_q()
    {
        var built = Derive();

        Assert.Equal(new[] { "....#", "....#", "....#", "..###", ".#..#", ".#..#", ".#..#", "..###", ".....", ".....", "....." }
            .Select(r => r[1..] + "."), Rows(built['d'].Glyph));
        Assert.Equal('b', built['p'].From);
        Assert.Equal(new[] { ".....", ".....", ".....", "###..", "#..#.", "#..#.", "#..#.", "###..", "#....", "#....", "#...." }, Rows(built['p'].Glyph));
        Assert.True(built.ContainsKey('q'));
    }

    [Fact]
    public void Builds_u_m_and_h_from_n()
    {
        var built = Derive();

        Assert.Equal(new[] { "#..#.", "#..#.", "#..#.", "#.##.", ".#.#." }, Rows(built['u'].Glyph).Skip(3).Take(5));
        // The first stem with its arch, then the whole n: three stems
        Assert.Equal(new[] { "#.##.#..", "##.##.#.", "#..#..#.", "#..#..#.", "#..#..#." }, Rows(built['m'].Glyph).Skip(3).Take(5));
        Assert.Equal(new[] { "#....", "#....", "#....", "#.#..", "##.#." }, Rows(built['h'].Glyph).Take(5));
    }

    [Fact]
    public void Builds_l_from_the_stem_of_i_and_F_from_E()
    {
        var built = Derive();

        Assert.Equal(Enumerable.Repeat("#..", 8).Concat(Enumerable.Repeat("...", 3)), Rows(built['l'].Glyph));
        Assert.Equal(new[] { "####.", "#....", "#....", "###..", "#....", "#....", "#....", "#....", ".....", ".....", "....." }, Rows(built['F'].Glyph));
    }

    [Fact]
    public void Letters_the_font_has_are_not_built_again_and_without_small_letters_nothing_is_built()
    {
        Assert.DoesNotContain(Derive().Values, d => Font.ContainsKey(d.Letter));
        Assert.Empty(GlyphDeriver.Missing(c => c == 'E' ? Glyph(Font['E']) : null));
    }
}
