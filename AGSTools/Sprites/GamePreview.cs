using System;
using System.Collections.Generic;
using System.Linq;

namespace AGSTools
{
    /// <summary>A rectangle in image pixels.</summary>
    public readonly record struct PixelArea(int X, int Y, int Width, int Height);

    /// <summary>
    /// Draws a sprite the way the game shows it: on its GUI (background color, background image and the button
    /// images) or as an object on its room background. A preview only: labels, button texts, scaling and
    /// script changes at runtime are not drawn.
    /// </summary>
    public static class GamePreview
    {
        /// <summary>
        /// Draws GUI <paramref name="guiIndex"/> at its size. The button <paramref name="button"/> (if not -1)
        /// shows <paramref name="buttonSprite"/> instead of its normal image, e.g. its mouse-over image.
        /// </summary>
        /// <param name="sprite">Image of a sprite number as the editor has it now (edited or not); null if missing.</param>
        /// <param name="highlight">Where the previewed sprite is.</param>
        public static SpriteImage RenderGui(GameData game, int guiIndex, Func<int, SpriteImage?> sprite,
            int button, int buttonSprite, out PixelArea? highlight)
        {
            GuiLayout gui = game.Guis[guiIndex];
            var image = new SpriteImage(Math.Max(1, gui.Width), Math.Max(1, gui.Height));
            uint background = ColorOf(game, gui.BackgroundColor);
            Array.Fill(image.Pixels, background);
            highlight = null;
            if (gui.BackgroundSprite > 0 && sprite(gui.BackgroundSprite) is { } bg)
            {
                Draw(image, bg, 0, 0, null);
                if (button < 0)
                    highlight = new PixelArea(0, 0, Math.Min(bg.Width, image.Width), Math.Min(bg.Height, image.Height));
            }
            foreach (var (type, index) in gui.Controls)
            {
                if (type != GuiControlType.Button || index < 0 || index >= game.GuiButtons.Count)
                    continue;
                GuiButtonLayout b = game.GuiButtons[index];
                int number = index == button ? buttonSprite : b.Image;
                if (number <= 0 || sprite(number) is not { } picture)
                    continue;
                var clip = new PixelArea(b.X, b.Y, b.Width, b.Height);
                Draw(image, picture, b.X, b.Y, clip);
                if (index == button)
                    highlight = new PixelArea(b.X, b.Y, Math.Min(picture.Width, b.Width), Math.Min(picture.Height, b.Height));
            }
            return image;
        }

        /// <summary>
        /// Draws the room background with its objects at their start places, sorted by their bottom edge like the
        /// engine does without baselines. Object <paramref name="objectIndex"/> is drawn even if it starts hidden.
        /// </summary>
        public static SpriteImage RenderRoom(SpriteImage background, IReadOnlyList<(int Sprite, RoomObjectPlace Place)> objects,
            Func<int, SpriteImage?> sprite, int objectIndex, out PixelArea? highlight)
        {
            var image = new SpriteImage(background.Width, background.Height, (uint[])background.Pixels.Clone());
            highlight = null;
            var order = Enumerable.Range(0, objects.Count)
                .Where(i => objects[i].Place.Visible || i == objectIndex)
                .OrderBy(i => objects[i].Place.Y);
            foreach (int i in order)
            {
                var (number, place) = objects[i];
                if (number <= 0 || sprite(number) is not { } picture)
                    continue;
                int top = place.Y - picture.Height;
                Draw(image, picture, place.X, top, null);
                if (i == objectIndex)
                    highlight = new PixelArea(place.X, top, picture.Width, picture.Height);
            }
            return image;
        }

        /// <summary>
        /// RGB of an AGS color number: 0 is transparent, 1-31 (and all colors of 8-bit games) are palette
        /// entries, higher numbers are 16-bit RGB 5:6:5 values.
        /// </summary>
        public static uint ColorOf(GameData game, int color)
        {
            if (color <= 0)
                return 0;
            if (color < 32 || (game.ColorDepth == 1 && color < 256))
            {
                byte[] p = game.DefaultPalette;
                int i = (color & 0xFF) * 4;
                if (i + 2 >= p.Length)
                    return 0xFF000000;
                static uint Six(byte v) => (uint)((v & 63) << 2 | (v & 63) >> 4);
                return 0xFF000000 | Six(p[i]) << 16 | Six(p[i + 1]) << 8 | Six(p[i + 2]);
            }
            uint r = (uint)(color >> 11) & 31, g = (uint)(color >> 5) & 63, b = (uint)color & 31;
            return 0xFF000000 | (r << 3 | r >> 2) << 16 | (g << 2 | g >> 4) << 8 | (b << 3 | b >> 2);
        }

        /// <summary>Draws <paramref name="picture"/> with its alpha over <paramref name="target"/>, cut to <paramref name="clip"/>.</summary>
        private static void Draw(SpriteImage target, SpriteImage picture, int x, int y, PixelArea? clip)
        {
            int left = Math.Max(0, x), top = Math.Max(0, y);
            int right = Math.Min(target.Width, x + picture.Width), bottom = Math.Min(target.Height, y + picture.Height);
            if (clip is { } c)
            {
                left = Math.Max(left, c.X);
                top = Math.Max(top, c.Y);
                right = Math.Min(right, c.X + c.Width);
                bottom = Math.Min(bottom, c.Y + c.Height);
            }
            for (int py = top; py < bottom; py++)
                for (int px = left; px < right; px++)
                    target[px, py] = Blend(target[px, py], picture[px - x, py - y]);
        }

        internal static uint Blend(uint under, uint over)
        {
            uint a = over >> 24;
            if (a == 255)
                return over;
            if (a == 0)
                return under;
            uint ua = under >> 24;
            uint outA = a + ua * (255 - a) / 255;
            if (outA == 0)
                return 0;
            uint Channel(int shift)
            {
                uint o = (over >> shift) & 0xFF, u = (under >> shift) & 0xFF;
                return (o * a + u * ua * (255 - a) / 255) / outA;
            }
            return outA << 24 | Channel(16) << 16 | Channel(8) << 8 | Channel(0);
        }
    }
}
