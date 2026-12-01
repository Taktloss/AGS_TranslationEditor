using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AGSFontEditor.Fonts;
using AGSTools;

namespace AGSFontEditor.Rendering
{
    /// <summary>
    /// A text written into an image that stays editable: it is drawn on top of the image's pixels each time,
    /// so the wording, font, color or place can be changed later.
    /// </summary>
    /// <param name="Area">Where the text goes; it is centered vertically in it and aligned horizontally.</param>
    /// <param name="Original">The words the image had there (for the overview), may be empty.</param>
    /// <param name="FontKey">"game:N" for font N of the game, "file:path" for a font file.</param>
    public sealed record TextLayer(PixelArea Area, string Text, string Original, string FontKey, uint Color, uint? Outline, TextAlign Align)
    {
        /// <summary>One line for lists: "Original → Text".</summary>
        public string Summary
        {
            get
            {
                static string Flat(string s) => s.Replace("\r\n", " ").Replace('\n', ' ').Trim();
                return Original.Trim().Length > 0 ? $"{Flat(Original)} → {Flat(Text)}" : Flat(Text);
            }
        }

        public override string ToString() => Summary;
    }

    /// <summary>Draws text layers and keeps them in the patch folder (texts/texts.json).</summary>
    public static class TextLayers
    {
        public const string FolderName = "texts";
        public const string FileName = "texts.json";

        /// <summary>
        /// The image with its layers drawn on a copy of <paramref name="baseImage"/>. Layers whose font is not
        /// there are skipped and named in <paramref name="missingFonts"/>.
        /// </summary>
        public static SpriteImage Compose(SpriteImage baseImage, IReadOnlyList<TextLayer> layers, Func<string, EditableFont?> font,
            TranslationOptions encoding, List<string>? missingGlyphs = null, List<string>? missingFonts = null)
        {
            var image = new SpriteImage(baseImage.Width, baseImage.Height, (uint[])baseImage.Pixels.Clone());
            foreach (TextLayer layer in layers)
            {
                if (layer.Text.Length == 0)
                    continue;
                if (font(layer.FontKey) is not { } f)
                {
                    if (missingFonts != null && !missingFonts.Contains(layer.FontKey))
                        missingFonts.Add(layer.FontKey);
                    continue;
                }
                var (_, textHeight) = SpriteText.Measure(f, layer.Text, encoding);
                int y = layer.Area.Y + Math.Max(0, (layer.Area.Height - textHeight) / 2);
                List<string> missing = SpriteText.Draw(image, f, layer.Text, layer.Area.X, y, layer.Area.Width, layer.Align,
                    layer.Color, layer.Outline, encoding);
                if (missingGlyphs != null)
                    foreach (string m in missing.Where(m => !missingGlyphs.Contains(m)))
                        missingGlyphs.Add(m);
            }
            return image;
        }

        /// <summary>A sprite (Frame -1) or room background with its layers, as stored in texts.json.</summary>
        public sealed record Entry(int Number, int Frame, IReadOnlyList<TextLayer> Layers)
        {
            public bool IsRoom => Frame >= 0;

            /// <summary>File name of the image under the layers (without them) in the texts folder.</summary>
            public string BaseName => IsRoom ? GameRooms.PngName(Number, Frame) : GameSprites.PngName(Number);
        }

        private sealed class FileDto
        {
            public int Version { get; set; } = 1;
            public List<EntryDto> Images { get; set; } = new();
        }

        private sealed class EntryDto
        {
            public int? Sprite { get; set; }
            public int? Room { get; set; }
            public int? Background { get; set; }
            public List<LayerDto> Texts { get; set; } = new();
        }

        private sealed class LayerDto
        {
            public int X { get; set; }
            public int Y { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public string Text { get; set; } = "";
            public string Original { get; set; } = "";
            public string Font { get; set; } = "";
            public string Color { get; set; } = "#FFFFFFFF";
            public string? Outline { get; set; }
            public string Align { get; set; } = "Center";
        }

        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        private static string Hex(uint c) => $"#{c:X8}";

        private static uint? ParseHex(string? s) =>
            s != null && s.StartsWith('#') && s.Length == 9 && uint.TryParse(s.AsSpan(1), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out uint v) ? v : null;

        /// <summary>
        /// Writes texts/texts.json with the layers and, for each image, the image under them as PNG, so the texts
        /// can be edited again after loading the folder.
        /// </summary>
        /// <param name="baseImage">The image under the layers of an entry.</param>
        public static void Save(string folder, IEnumerable<Entry> entries, Func<Entry, SpriteImage> baseImage)
        {
            string dir = Path.Combine(folder, FolderName);
            Directory.CreateDirectory(dir);
            var file = new FileDto();
            foreach (Entry e in entries.Where(e => e.Layers.Count > 0).OrderBy(e => e.IsRoom).ThenBy(e => e.Number).ThenBy(e => e.Frame))
            {
                Png.Write(Path.Combine(dir, e.BaseName), baseImage(e));
                file.Images.Add(new EntryDto
                {
                    Sprite = e.IsRoom ? null : e.Number,
                    Room = e.IsRoom ? e.Number : null,
                    Background = e.IsRoom ? e.Frame + 1 : null,
                    Texts = e.Layers.Select(l => new LayerDto
                    {
                        X = l.Area.X, Y = l.Area.Y, Width = l.Area.Width, Height = l.Area.Height,
                        Text = l.Text, Original = l.Original, Font = l.FontKey,
                        Color = Hex(l.Color), Outline = l.Outline is uint o ? Hex(o) : null, Align = l.Align.ToString(),
                    }).ToList(),
                });
            }
            string path = Path.Combine(dir, FileName);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(file, Options));
            File.Move(temp, path, overwrite: true);
        }

        /// <summary>Reads texts/texts.json of a patch folder (or texts.json in the folder itself); empty if there is none.</summary>
        /// <param name="baseImages">Gets the PNG under the layers of each entry, if the folder has it.</param>
        public static List<Entry> Load(string folder, out Dictionary<Entry, SpriteImage> baseImages, List<string>? notes = null)
        {
            baseImages = new Dictionary<Entry, SpriteImage>();
            string dir = Path.Combine(folder, FolderName);
            string path = Path.Combine(dir, FileName);
            if (!File.Exists(path))
            {
                dir = folder;
                path = Path.Combine(folder, FileName);
                if (!File.Exists(path))
                    return new List<Entry>();
            }
            FileDto? file;
            try
            {
                file = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(path), Options);
            }
            catch (JsonException ex)
            {
                notes?.Add($"{FileName}: {ex.Message}");
                return new List<Entry>();
            }
            var result = new List<Entry>();
            foreach (EntryDto e in file?.Images ?? new List<EntryDto>())
            {
                int number = e.Sprite ?? e.Room ?? -1;
                if (number < 0)
                    continue;
                int frame = e.Room != null ? Math.Max(0, (e.Background ?? 1) - 1) : -1;
                var layers = e.Texts.Select(l => new TextLayer(
                    new PixelArea(l.X, l.Y, Math.Max(1, l.Width), Math.Max(1, l.Height)), l.Text ?? "", l.Original ?? "", l.Font ?? "",
                    ParseHex(l.Color) ?? 0xFFFFFFFF, ParseHex(l.Outline),
                    Enum.TryParse(l.Align, true, out TextAlign a) ? a : TextAlign.Center)).ToList();
                var entry = new Entry(number, frame, layers);
                result.Add(entry);
                string png = Path.Combine(dir, entry.BaseName);
                if (File.Exists(png))
                {
                    try
                    {
                        baseImages[entry] = Png.Read(png);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException)
                    {
                        notes?.Add($"{entry.BaseName}: {ex.Message}");
                    }
                }
            }
            return result;
        }
    }
}
