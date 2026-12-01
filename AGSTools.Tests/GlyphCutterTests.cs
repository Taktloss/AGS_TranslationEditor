namespace AGSTools.Tests;

public class GlyphCutterTests
{
    private const uint Back = 0xFF203040, Ink = 0xFFFFE080, Soft = 0xFF4A5050;

    // 7 rows; letters stand on row 5, row 6 is for descenders
    private static readonly Dictionary<char, string[]> Letters = new()
    {
        ['N'] = new[] { "#..#", "##.#", "#.##", "#..#", "#..#", "#..#", "...." },
        ['e'] = new[] { "...", "...", ".#.", "###", "#..", ".##", "..." },
        ['w'] = new[] { ".....", ".....", "#...#", "#...#", "#.#.#", ".#.#.", "....." },
        ['G'] = new[] { ".##.", "#...", "#...", "#.##", "#..#", ".##.", "...." },
        ['a'] = new[] { "...", "...", "##.", "..#", "###", "###", "..." },
        ['m'] = new[] { ".....", ".....", "####.", "#.#.#", "#.#.#", "#.#.#", "....." },
        ['g'] = new[] { "...", "...", ".##", "#.#", ".##", "..#", "##." },
    };

    /// <summary>Writes the text with the letters above, 1 pixel apart and 4 between words, at (x, y).</summary>
    private static SpriteImage Write(string text, int x = 3, int y = 2, int letterGap = 1)
    {
        var image = new SpriteImage(60, 12);
        Array.Fill(image.Pixels, Back);
        foreach (char ch in text)
        {
            if (ch == ' ')
            {
                x += 3;
                continue;
            }
            string[] rows = Letters[ch];
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++)
                    if (rows[r][c] == '#')
                        image[x + c, y + r] = Ink;
            x += rows[0].Length + letterGap;
        }
        return image;
    }

    private static string[] Rows(WfnGlyph g) =>
        Enumerable.Range(0, g.Height).Select(y => new string(Enumerable.Range(0, g.Width).Select(x => g[x, y] ? '#' : '.').ToArray())).ToArray();

    private static int? Latin(string s) => s.Length == 1 && s[0] < 256 ? s[0] : null;

    [Fact]
    public void Cuts_each_letter_once_with_spacing_space_and_baseline()
    {
        SpriteImage image = Write("New Game");
        image[1, 1] = Soft; // a faint pixel of anti-aliasing or noise is background

        var cut = GlyphCutter.Cut(image, new PixelArea(0, 0, 60, 12), "New Game")!;

        Assert.Equal(new[] { "N", "e", "w", "G", "a", "m" }, cut.Glyphs.Select(g => g.Text));
        Assert.Equal((0, 0), (cut.Split, cut.NotFound));
        Assert.Equal(3, cut.Space);
        // From the top of N/G (row 0) to the bottom of the letters (row 5): the empty descender row is not ink
        Assert.Equal(6, cut.Height);
        Assert.Equal(5, cut.Baseline);
        foreach (var g in cut.Glyphs)
        {
            string[] expected = Letters[g.Text[0]].Take(6).Select(r => r + ".").ToArray();
            Assert.Equal(expected, Rows(g.Glyph));
        }
    }

    [Fact]
    public void Letters_joined_by_a_stray_pixel_are_split()
    {
        SpriteImage image = Write("Ne");
        image[3 + 4, 2 + 4] = Ink; // fills the gap between N and e in one row

        var cut = GlyphCutter.Cut(image, new PixelArea(0, 0, 60, 12), "Ne")!;

        Assert.Equal(1, cut.Split);
        Assert.Equal(Letters['N'].Take(6).Select(r => r + "."), Rows(cut.Glyphs[0].Glyph));
        Assert.Equal(Letters['e'].Take(6).Select(r => r + "."), Rows(cut.Glyphs[1].Glyph));
    }

    [Fact]
    public void Letters_from_a_second_image_line_up_on_the_baseline()
    {
        var font = new WfnFont();
        GlyphCutter.AddTo(font, GlyphCutter.Cut(Write("ma"), new PixelArea(0, 0, 60, 12), "ma")!, Latin);
        // "ma" alone: 4 rows high (2..5 of the drawing), standing on row 3
        Assert.Equal(4, font.GetGlyph('m')!.Height);

        var codes = GlyphCutter.AddTo(font, GlyphCutter.Cut(Write("Ng"), new PixelArea(0, 0, 60, 12), "Ng")!, Latin);

        Assert.Equal(new[] { (int)'N', 'g' }, codes);
        // N is taller: m and a moved down 2 rows so all stand on row 5 again
        Assert.Equal(GlyphCutter.Baseline(font, Latin), 5);
        Assert.Equal(Letters['m'].Take(6).Select(r => r + "."), Rows(font.GetGlyph('m')!));
        Assert.Equal(Letters['g'].Select(r => r + "."), Rows(font.GetGlyph('g')!));
    }

    [Fact]
    public void An_area_without_letters_gives_nothing()
    {
        Assert.Null(GlyphCutter.Cut(Write(""), new PixelArea(0, 0, 60, 12), "New"));
        Assert.Null(GlyphCutter.Cut(Write("Ne"), new PixelArea(0, 0, 60, 12), "  "));
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task The_image_editor_builds_a_font_from_the_selected_words_and_adds_to_it()
    {
        using var root = new TempDir();
        string game = Directory.CreateDirectory(root.File("game")).FullName;
        string data = Path.Combine(game, "game28.dta");
        File.WriteAllBytes(data, new GameDataBuilder { SpriteFlags = new byte[5] }.Build());
        File.WriteAllBytes(Path.Combine(game, SpriteFile.FileName), SpriteTests.SpriteFileBytes());
        // Sprite 0 becomes a menu button with "New Game" on it
        string patch = Directory.CreateDirectory(root.File("patch")).FullName;
        using (GameSprites sprites = GameSprites.Open(data))
            sprites.WritePatch(new Dictionary<int, SpriteImage> { [0] = Write("New Game") }, patch);
        File.Copy(Path.Combine(patch, SpriteFile.FileName), Path.Combine(game, SpriteFile.FileName), overwrite: true);

        using var vm = new AGSFontEditor.ViewModels.SpriteEditorViewModel { OnlyLarge = false };
        await vm.LoadGameAsync(data);
        vm.SelectedItem = vm.Items.First(i => i.Number == 0);
        string font = root.File("lettering.wfn");

        vm.Selection = new Avalonia.PixelRect(0, 0, 60, 12);
        Assert.False(vm.FontFromSelection(font, addToFile: false)); // the words are not typed in yet
        vm.OriginalText = "New Game";
        Assert.True(vm.FontFromSelection(font, addToFile: false), vm.StatusText);

        WfnFont saved = WfnFont.Read(font);
        Assert.All("NewGam ", c => Assert.True(saved.HasGlyph(c), c.ToString()));
        Assert.Equal("file:" + Path.GetFullPath(font), vm.SelectedFont!.Key);
        Assert.Equal(font, vm.FontFileToExtend);
        Assert.Contains("Still missing", vm.StatusText);

        // A second cut from the same picture goes into the same file; the other letters stay
        vm.Selection = new Avalonia.PixelRect(0, 0, 20, 12);
        vm.OriginalText = "Ne";
        Assert.True(vm.FontFromSelection(font, addToFile: true), vm.StatusText);
        Assert.True(WfnFont.Read(font).HasGlyph('m'));
        Assert.Single(vm.Fonts, f => f.Key == "file:" + Path.GetFullPath(font));
    }
}
