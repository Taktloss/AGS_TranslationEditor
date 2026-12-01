using System;
using System.Collections.Generic;
using System.Text;

namespace AGSTools
{
    /// <summary>Game data format versions (kGameVersion_* in Common/ac/game_version.h).</summary>
    internal static class GameDataVersion
    {
        public const int V230 = 12;
        public const int V250 = 18;
        public const int V251 = 19;
        public const int V254 = 21;
        public const int V255 = 22;
        public const int V256 = 24;
        public const int V260 = 25;
        public const int V261 = 26;
        public const int V270 = 31;
        public const int V272 = 32;
        public const int V301 = 36;
        public const int V310 = 37;
        public const int V320 = 41;
        public const int V330 = 43;
        public const int V341 = 48;
        public const int V341_2 = 49;
        public const int V350 = 50;
        public const int V351 = 3050100;
        public const int V360 = 3060000;
        public const int V362_07 = 3060207;
        public const int V362_12 = 3060212;
        public const int V363 = 3060300;
        public const int Current = 3060316;
    }

    /// <summary>A dialog topic with its option texts.</summary>
    public sealed record DialogInfo(string ScriptName, IReadOnlyList<string> Options);

    /// <summary>Kind of a GUI control that carries text.</summary>
    public enum GuiTextKind { Button, Label, ListBoxItem, TextBox }

    /// <summary>A text on a GUI control, with the control's size in game pixels and its font number.</summary>
    public sealed record GuiText(GuiTextKind Kind, string ControlName, string Text, int Width = 0, int Height = 0, int Font = -1);

    /// <summary>What a sprite is on a GUI.</summary>
    public enum GuiImageRole { Background, Button, ButtonMouseOver, ButtonPushed }

    /// <summary>
    /// A sprite shown on a GUI: its background or a button image. Menus often have their words painted
    /// into such images, so these are the first place to look for text in pictures.
    /// </summary>
    /// <param name="Owner">Script name of the GUI (background) or the button.</param>
    /// <param name="Button">For button images: index into <see cref="GameData.GuiButtons"/>; otherwise -1.</param>
    public sealed record GuiImage(int Sprite, string Owner, GuiImageRole Role, int Button = -1);

    /// <summary>Kind of a GUI control as stored in a GUI's control list (GUIControlType in Common/gui/guidefines.h).</summary>
    public enum GuiControlType { None = 0, Button = 1, Label = 2, InvWindow = 3, Slider = 4, TextBox = 5, ListBox = 6 }

    /// <summary>Where a GUI is on the screen and how it looks without its controls, for a preview of its images.</summary>
    /// <param name="BackgroundColor">AGS color number; 0 is transparent.</param>
    /// <param name="Controls">The GUI's controls: type and index into the game-wide list of that type.</param>
    public sealed record GuiLayout(string Name, int X, int Y, int Width, int Height, int BackgroundColor, int BackgroundSprite,
        IReadOnlyList<(GuiControlType Type, int Index)> Controls);

    /// <summary>A GUI button's place on its GUI and its normal image.</summary>
    public sealed record GuiButtonLayout(string Name, int X, int Y, int Width, int Height, int Image);

    /// <summary>Settings of a game font (FontInfo in Common/ac/gamestructdefines.h).</summary>
    /// <param name="Size">Point size for TTF fonts (or a scaling multiplier, see <see cref="SizeIsMultiplier"/>).</param>
    /// <param name="Outline">-1 none, -10 automatic, otherwise the number of the outline font.</param>
    public sealed record FontInfo(int Number, int Size, int Outline, int YOffset, int LineSpacing, int Flags)
    {
        public const int NoOutline = -1;
        public const int AutoOutline = -10;

        public bool SizeIsMultiplier => (Flags & 0x01) != 0;
    }

    /// <summary>
    /// The parts of an AGS game's main data (game28.dta / ac2game.dta) that matter for translation.
    /// </summary>
    public sealed class GameData
    {
        /// <summary>Game data format version (kGameVersion_*).</summary>
        public int DataVersion { get; internal set; }

        /// <summary>Editor version the game was compiled with, e.g. "3.6.1.35".</summary>
        public string EngineVersion { get; internal set; } = "";

        /// <summary>Game name as the engine compares it with a translation's GameName.</summary>
        public string Title { get; internal set; } = "";

        /// <summary>Unique game id as the engine compares it with a translation's GameID.</summary>
        public int UniqueId { get; internal set; }

        public string Guid { get; internal set; } = "";

        /// <summary>Name of the game's folder for saves and the per-user acsetup.cfg (may be empty).</summary>
        public string SaveFolder { get; internal set; } = "";

        /// <summary>Codepage of game texts (65001 = UTF-8, 0 = default 8-bit codepage).</summary>
        public int TextCodepage { get; internal set; }

        public bool IsUnicode => TextCodepage == AgsTextEncoding.Utf8Codepage;

        /// <summary>Encoding to decode texts with (UTF-8 or the game's 8-bit codepage).</summary>
        public Encoding TextEncoding => AgsTextEncoding.ForCodepage(TextCodepage);

        public List<string> CharacterNames { get; } = new();
        /// <summary>Script names of the characters (cEgo), in the same order as <see cref="CharacterNames"/>.</summary>
        public List<string> CharacterScriptNames { get; } = new();
        public List<string> InventoryNames { get; } = new();
        public List<string> GlobalMessages { get; } = new();
        public List<DialogInfo> Dialogs { get; } = new();

        /// <summary>Dialog lines of pre-3.1.1 games, which kept them outside of scripts.</summary>
        public List<string> OldDialogLines { get; } = new();

        public List<GuiText> GuiTexts { get; } = new();

        /// <summary>Sprites used as GUI backgrounds and button images.</summary>
        public List<GuiImage> GuiImages { get; } = new();

        /// <summary>All GUIs with position and background, in GUI order.</summary>
        public List<GuiLayout> Guis { get; } = new();

        /// <summary>All GUI buttons in game-wide order (what <see cref="GuiLayout.Controls"/> refers to).</summary>
        public List<GuiButtonLayout> GuiButtons { get; } = new();
        public List<string> ParserWords { get; } = new();

        /// <summary>Game information map (v3.6.3+: description, developer, genre, ...).</summary>
        public Dictionary<string, string> GameInfo { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Settings of the game fonts, indexed by font number.</summary>
        public List<FontInfo> Fonts { get; } = new();

        /// <summary>Color depth of the game in bytes per pixel (1 = 8-bit palette game).</summary>
        public int ColorDepth { get; internal set; }

        /// <summary>Game resolution in pixels (the size scripts and GUIs use); 0 if unknown.</summary>
        public int Width { get; internal set; }
        public int Height { get; internal set; }

        /// <summary>The game's option values (OPT_* settings of the editor's General Settings).</summary>
        public IReadOnlyList<int> Options { get; internal set; } = System.Array.Empty<int>();

        /// <summary>The game palette: 256 entries of r, g, b, filler with 6-bit components (0-63).</summary>
        public byte[] DefaultPalette { get; internal set; } = new byte[256 * 4];

        /// <summary>Flags per sprite number (see <see cref="SpriteFile.FlagAlphaChannel"/>).</summary>
        public byte[] SpriteFlags { get; internal set; } = Array.Empty<byte>();

        internal List<CompiledScript> Scripts { get; } = new();

        /// <summary>
        /// Null if all data was read; otherwise a description of the section where reading stopped.
        /// Everything read before that point is still available.
        /// </summary>
        public string? Error { get; internal set; }

        public bool IsComplete => Error == null;
    }
}
