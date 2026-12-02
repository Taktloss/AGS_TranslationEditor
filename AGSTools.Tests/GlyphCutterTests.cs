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
    private static SpriteImage Write(string text, int x = 3, int y = 2, int letterGap = 1, Func<int, int, uint>? background = null)
    {
        var image = new SpriteImage(60, 12);
        Array.Fill(image.Pixels, Back);
        if (background != null)
            for (int by = 0; by < 12; by++)
                for (int bx = 0; bx < 60; bx++)
                    image[bx, by] = background(bx, by);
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
    public void Cuts_each_letter_with_spacing_space_and_baseline()
    {
        SpriteImage image = Write("New Game");
        image[1, 1] = Soft; // a faint pixel of anti-aliasing or noise is background

        var cut = GlyphCutter.Cut(image, new PixelArea(0, 0, 60, 12), "New Game")!;

        Assert.Equal(new[] { "N", "e", "w", "G", "a", "m", "e" }, cut.Glyphs.Select(g => g.Text));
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

        // The guessed border can be moved a pixel and back; separate letters have none to move
        Assert.True(cut.CanMoveBorder(0));
        Assert.False(cut.CanMoveBorder(1));
        var right = cut.MoveBorder(0, 1)!;
        Assert.Equal(cut.Glyphs[0].Glyph.Width + 1, right.Glyphs[0].Glyph.Width);
        Assert.Equal(cut.Glyphs[1].Glyph.Width - 1, right.Glyphs[1].Glyph.Width);
        Assert.Equal("e", right.Glyphs[1].Text);
        var back = right.MoveBorder(0, -1)!;
        Assert.Equal(Rows(cut.Glyphs[0].Glyph), Rows(back.Glyphs[0].Glyph));
        Assert.Equal(Rows(cut.Glyphs[1].Glyph), Rows(back.Glyphs[1].Glyph));
        Assert.Null(cut.MoveBorder(0, -50)); // N would be gone
        var separate = GlyphCutter.Cut(Write("Ne"), new PixelArea(0, 0, 60, 12), "Ne")!;
        Assert.False(separate.CanMoveBorder(0));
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
    public void Letters_on_a_strong_gradient_are_cut_cleanly()
    {
        // Black on the left to a bright red on the right, about as far from black as the letters are
        static uint Gradient(int x, int y) => 0xFF000000 | (uint)(x * 4) << 16 | (uint)(x * 2) << 8 | (uint)x;
        SpriteImage image = Write("New Game", background: Gradient);

        var cut = GlyphCutter.Cut(image, new PixelArea(0, 0, 60, 12), "New Game")!;

        Assert.Equal((0, 0), (cut.Split, cut.NotFound));
        foreach (var g in cut.Glyphs)
            Assert.Equal(Letters[g.Text[0]].Take(6).Select(r => r + "."), Rows(g.Glyph));
    }

    [Fact]
    public void A_letter_reaching_the_edge_of_the_selection_does_not_become_background()
    {
        SpriteImage image = Write("New Game", y: 0);

        // The selection starts at the top row of N and G
        var cut = GlyphCutter.Cut(image, new PixelArea(0, 0, 60, 12), "New Game")!;

        Assert.Equal(Letters['G'].Take(6).Select(r => r + "."), Rows(cut.Glyphs.Single(g => g.Text == "G").Glyph));
    }

    [Fact]
    public void Shaded_letters_keep_lighter_and_darker_pixels()
    {
        SpriteImage image = Write("N");
        for (int x = 0; x < 60; x++)
        {
            if (image[x, 2] == Ink)
                image[x, 2] = 0xFFFFFFC0; // light top row
            if (image[x, 7] == Ink)
                image[x, 7] = 0xFFC09040; // dark bottom row
        }

        var glyph = GlyphCutter.Cut(image, new PixelArea(0, 0, 60, 12), "N", shaded: true)!.Glyphs[0].Glyph;

        Assert.Equal(4, glyph.BitsPerPixel);
        Assert.Equal(15, glyph.GetShade(0, 0));
        Assert.Equal(8, glyph.GetShade(0, 2));
        Assert.Equal(1, glyph.GetShade(0, 5));
        Assert.Equal(0, glyph.GetShade(1, 2));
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

        // A shaded font keeps the shades; letters added later get them too
        string shaded = root.File("shaded.wfn");
        vm.CutShaded = true;
        Assert.True(vm.FontFromSelection(shaded, addToFile: false), vm.StatusText);
        vm.CutShaded = false;
        vm.OriginalText = "Ne";
        Assert.True(vm.FontFromSelection(shaded, addToFile: true), vm.StatusText);
        WfnFont read = WfnFont.Read(shaded);
        Assert.True(read.IsShaded);
        Assert.Equal(4, read.GetGlyph('N')!.BitsPerPixel);

        // The check window: a wrongly named letter is renamed, a badly cut one left out
        vm.Selection = new Avalonia.PixelRect(0, 0, 60, 12);
        vm.OriginalText = "New Game";
        var cut = vm.CutSelection(root.File("checked.wfn"), addToFile: false)!;
        var window = new AGSFontEditor.Views.GlyphPreviewWindow(cut, vm.SelectionBitmap(2));
        Assert.Equal(cut.Glyphs.Count, window.Rows.Count);
        Assert.Equal("e", window.Rows[6].Text.Text);
        Assert.False(window.Rows[6].Use.IsChecked); // the second e waits to be picked
        Assert.False(window.Note.IsVisible);
        window.Rows[6].Use.IsChecked = true;
        Assert.Contains("more than once", window.Note.Text);
        Assert.True(window.Note.IsVisible);
        window.Rows[1].Use.IsChecked = false;  // the first e
        Assert.False(window.Note.IsVisible);
        window.Rows[2].Use.IsChecked = false;  // w
        window.Rows[3].Text.Text = "Q";        // G
        var kept = window.PreviewResult();
        Assert.Equal("NQame", string.Concat(kept.Glyphs.Select(g => g.Text)));
        Assert.True(vm.SaveCut(root.File("checked.wfn"), addToFile: false, kept), vm.StatusText);
        WfnFont checkedFont = WfnFont.Read(root.File("checked.wfn"));
        Assert.True(checkedFont.HasGlyph('Q'));
        Assert.False(checkedFont.HasGlyph('w'));
        Assert.False(checkedFont.HasGlyph('G'));
    }
}
