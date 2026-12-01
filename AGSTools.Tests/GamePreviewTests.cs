namespace AGSTools.Tests;

public class SpriteInpaintTests
{
    private static SpriteImage Gradient(int w, int h)
    {
        var image = new SpriteImage(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                image[x, y] = 0xFF000000 | (uint)(x * 10) << 16 | 0x40u << 8 | 0x80u;
        return image;
    }

    [Fact]
    public void Text_on_a_gradient_is_replaced_by_the_gradient()
    {
        SpriteImage image = Gradient(20, 10);
        for (int x = 6; x < 14; x++)
            image[x, 5] = 0xFFFFFFFF; // "text"

        Assert.True(SpriteInpaint.Fill(image, new PixelArea(5, 3, 10, 4)));

        for (int y = 3; y < 7; y++)
            for (int x = 5; x < 15; x++)
            {
                uint red = (image[x, y] >> 16) & 0xFF;
                Assert.InRange((int)red, x * 10 - 6, x * 10 + 6);
                Assert.Equal(0x40u, (image[x, y] >> 8) & 0xFF);
                Assert.Equal(0xFFu, image[x, y] >> 24);
            }
        Assert.Equal(0xFF000000 | 40u << 16 | 0x4080u, image[4, 5]); // outside stays
    }

    [Fact]
    public void Transparent_surroundings_stay_transparent_and_a_full_image_cannot_be_filled()
    {
        var image = new SpriteImage(8, 8);
        image[4, 4] = 0xFFFF0000;
        Assert.True(SpriteInpaint.Fill(image, new PixelArea(2, 2, 4, 4)));
        Assert.Equal(0u, image[4, 4]);

        Assert.False(SpriteInpaint.Fill(image, new PixelArea(0, 0, 8, 8)));
    }
}

public class GamePreviewTests
{
    private static SpriteImage Solid(int w, int h, uint color)
    {
        var image = new SpriteImage(w, h);
        Array.Fill(image.Pixels, color);
        return image;
    }

    [Fact]
    public void A_room_object_stands_on_its_bottom_edge()
    {
        SpriteImage background = Solid(40, 30, 0xFF000000);
        var objects = new List<(int, RoomObjectPlace)> { (7, new RoomObjectPlace(10, 20, Visible: false)) };

        SpriteImage scene = GamePreview.RenderRoom(background, objects, n => Solid(5, 4, 0xFFFF0000), 0, out PixelArea? where);

        Assert.Equal(new PixelArea(10, 16, 5, 4), where);
        Assert.Equal(0xFFFF0000, scene[10, 16]);
        Assert.Equal(0xFFFF0000, scene[14, 19]);
        Assert.Equal(0xFF000000, scene[10, 20]);
        Assert.Equal(0xFF000000, background[10, 16]); // the background itself is not changed
    }

    [Fact]
    public void Colors_are_palette_entries_or_rgb565()
    {
        var game = new GameData { ColorDepth = 4 };
        game.DefaultPalette[15 * 4] = 63;
        game.DefaultPalette[15 * 4 + 1] = 63;
        game.DefaultPalette[15 * 4 + 2] = 63;

        Assert.Equal(0u, GamePreview.ColorOf(game, 0));
        Assert.Equal(0xFFFFFFFF, GamePreview.ColorOf(game, 15));
        Assert.Equal(0xFFFF0000, GamePreview.ColorOf(game, 0xF800));
        Assert.Equal(0xFF00FF00, GamePreview.ColorOf(game, 0x07E0));
    }

    [Fact]
    public void A_half_transparent_pixel_is_mixed_with_what_is_under_it()
    {
        uint mixed = GamePreview.Blend(0xFF0000FF, 0x80FF0000);
        Assert.Equal(0xFFu, mixed >> 24);
        Assert.InRange((int)((mixed >> 16) & 0xFF), 126, 130);
        Assert.InRange((int)(mixed & 0xFF), 125, 129);
    }
}

/// <summary>Texts written into images stay editable, also after the patch is loaded again.</summary>
public class SpriteTextLayerTests
{
    private const uint Blue = 0xFF0000FF, Green = 0xFF00FF00;

    private sealed class Setup : IDisposable
    {
        private readonly TempDir _root = new();

        public Setup()
        {
            string game = Directory.CreateDirectory(_root.File("game")).FullName;
            DataFile = Path.Combine(game, "game28.dta");
            File.WriteAllBytes(DataFile, new GameDataBuilder { SpriteFlags = new byte[5] }.Build());
            File.WriteAllBytes(Path.Combine(game, SpriteFile.FileName), SpriteTests.SpriteFileBytes());
            Patch = _root.File("patch");
            Font = _root.File("letters.wfn");
            var font = new WfnFont();
            font.SetGlyph('A', new WfnGlyph(1, 1, new byte[] { 0x80 }));
            font.Write(Font);
        }

        public string DataFile { get; }
        public string Patch { get; }
        public string Font { get; }

        public async Task<AGSFontEditor.ViewModels.SpriteEditorViewModel> Open()
        {
            var vm = new AGSFontEditor.ViewModels.SpriteEditorViewModel { OnlyLarge = false };
            await vm.LoadGameAsync(DataFile);
            vm.SelectedItem = vm.Items.First(i => i.Number == 0);
            return vm;
        }

        public void Dispose() => _root.Dispose();
    }

    /// <summary>How many pixels of the shown image have the color.</summary>
    private static int Count(AGSFontEditor.ViewModels.SpriteEditorViewModel vm, uint color) =>
        vm.Shown!.Pixels.Count(p => p == color);

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task A_text_stays_editable_through_fill_undo_and_the_patch_folder()
    {
        using var s = new Setup();
        var vm = await s.Open();
        vm.AddFontFiles(new[] { s.Font });
        vm.ColorText = "#00FF00";
        vm.TextToDraw = "A";
        vm.OriginalText = "Z";
        vm.AlignIndex = 0;
        vm.Selection = new Avalonia.PixelRect(1, 0, 2, 1);

        vm.DrawText();
        Assert.Single(vm.Layers);
        Assert.Equal("Z → A", vm.SelectedItem!.TextsText);
        Assert.Equal(2, Count(vm, Green)); // the sprite has one green pixel already

        // Filling changes the pixels under the text; the text stays on top
        vm.ColorText = "#0000FF";
        vm.Selection = new Avalonia.PixelRect(0, 0, 3, 2);
        vm.FillSelection();
        Assert.Equal(1, Count(vm, Green));
        Assert.Equal(5, Count(vm, Blue));

        // The text can be changed: here moved to the left
        vm.SelectedLayer = null;
        vm.SelectedLayer = vm.Layers[0];
        Assert.Equal("#00FF00", vm.ColorText);
        vm.Selection = new Avalonia.PixelRect(0, 1, 1, 1);
        vm.UpdateLayer();
        Assert.Single(vm.Layers);
        Assert.Equal(new PixelArea(0, 1, 1, 1), vm.Layers[0].Area);

        // Dragging the selection on the image moves the selected text with it; undo moves it back
        vm.Selection = new Avalonia.PixelRect(2, 0, 1, 1);
        vm.SelectionMoved(new Avalonia.PixelRect(0, 1, 1, 1));
        Assert.Equal(new PixelArea(2, 0, 1, 1), vm.Layers[0].Area);
        Assert.Equal(Green, vm.Shown![2, 0]);
        vm.Undo();
        Assert.Equal(new PixelArea(0, 1, 1, 1), vm.Layers[0].Area);
        // A selection that is not the text's area moves nothing
        vm.SelectedLayer = vm.Layers[0];
        vm.Selection = new Avalonia.PixelRect(1, 1, 1, 1);
        vm.SelectionMoved(new Avalonia.PixelRect(1, 0, 1, 1));
        Assert.Equal(new PixelArea(0, 1, 1, 1), vm.Layers[0].Area);

        vm.ListKind = 2;
        Assert.Single(vm.Items);

        await vm.BuildPatchAsync(s.Patch);
        Assert.True(File.Exists(Path.Combine(s.Patch, "texts", "texts.json")));
        Assert.True(File.Exists(Path.Combine(s.Patch, "texts", "sprite00000.png")));

        // A new window: the folder brings back the text (and its font file) on the filled sprite
        var again = await s.Open();
        await again.ImportFolderAsync(s.Patch);
        again.SelectedItem = again.Items.First(i => i.Number == 0);
        Assert.Single(again.Layers);
        Assert.Equal("Z", again.Layers[0].Original);
        Assert.Contains(again.Fonts, f => f.Key == "file:" + Path.GetFullPath(s.Font));
        Assert.Equal(1, Count(again, Green));
        Assert.Equal(5, Count(again, Blue));

        // Removing the text shows the blue under it; undo brings it back
        again.SelectedLayer = again.Layers[0];
        again.DeleteLayer();
        Assert.Empty(again.Layers);
        Assert.Equal(6, Count(again, Blue));
        again.Undo();
        Assert.Single(again.Layers);

        // Back to the original drops pixels and texts
        again.Revert();
        Assert.Empty(again.Layers);
        Assert.False(again.HasChanges);
    }
}
