using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using AGSFontEditor.Fonts;
using AGSFontEditor.Localization;
using AGSFontEditor.Rendering;
using AGSTools;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AGSFontEditor.ViewModels
{
    /// <summary>A sprite (Frame -1) or a background frame of a room.</summary>
    public readonly record struct ImageId(int Number, int Frame = -1)
    {
        public bool IsRoom => Frame >= 0;

        public static ImageId Sprite(int number) => new(number);
        public static ImageId Room(int room, int frame) => new(room, frame);

        public string Label => !IsRoom ? Loc.F("Sprite {0}", Number)
            : Frame == 0 ? Loc.F("Room {0}", Number) : Loc.F("Room {0} · background {1}", Number, Frame + 1);
    }

    /// <summary>One sprite or room background in the list, with a small preview made when it is first shown.</summary>
    public sealed partial class SpriteItemViewModel : ObservableObject
    {
        private readonly SpriteEditorViewModel _owner;
        private Bitmap? _thumbnail;

        internal SpriteItemViewModel(SpriteEditorViewModel owner, ImageId id, int width, int height)
        {
            _owner = owner;
            Id = id;
            Width = width;
            Height = height;
        }

        public ImageId Id { get; }
        public int Number => Id.Number;
        public bool IsRoom => Id.IsRoom;
        public int Width { get; private set; }
        public int Height { get; private set; }

        [ObservableProperty]
        private bool _isChanged;

        /// <summary>Where the game shows this sprite (GUI background, button, room object); empty if unknown.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasUses))]
        [NotifyPropertyChangedFor(nameof(UsesText))]
        private IReadOnlyList<string> _uses = Array.Empty<string>();

        public bool HasUses => Uses.Count > 0;

        /// <summary>The first uses, for the list; all of them in the tooltip.</summary>
        public string UsesText => Uses.Count <= 2 ? string.Join("\n", Uses) : string.Join("\n", Uses.Take(2)) + "\n" + Loc.F("and {0} more", Uses.Count - 2);
        public string UsesTip => string.Join("\n", Uses);

        /// <summary>The editable texts written into this image.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasTexts))]
        [NotifyPropertyChangedFor(nameof(TextsText))]
        private IReadOnlyList<TextLayer> _texts = Array.Empty<TextLayer>();

        public bool HasTexts => Texts.Count > 0;

        /// <summary>"Original → translation", one line per text.</summary>
        public string TextsText => string.Join("\n", Texts.Select(t => t.Summary));

        public string Label => IsRoom ? Loc.F("Room {0}", Number) : $"{Number}";
        public string SizeText => IsRoom ? Loc.F("background {0} · {1} × {2}", Id.Frame + 1, Width, Height) : $"{Width} × {Height}";

        public Bitmap? Thumbnail => _thumbnail ??= _owner.MakeThumbnail(Id);

        internal void Refresh(SpriteImage image)
        {
            Width = image.Width;
            Height = image.Height;
            _thumbnail = null;
            OnPropertyChanged(nameof(Thumbnail));
            OnPropertyChanged(nameof(SizeText));
        }
    }

    /// <summary>A game font to write text with.</summary>
    /// <param name="Key">"game:N" or "file:path", how text layers name their font.</param>
    public sealed record SpriteFontChoice(string Name, EditableFont Font, string Key)
    {
        public override string ToString() => Name;
    }

    /// <summary>
    /// Sprite (image) editor: browse a game's sprites, export them as PNG, replace them with edited PNGs or
    /// edit them here (fill an area, write text with a game font), and build a sprite patch for the game.
    /// </summary>
    public sealed partial class SpriteEditorViewModel : ObservableObject, IDisposable
    {
        private const int ThumbnailSize = 48;
        private const int MaxUndo = 30;

        private GameSprites? _sprites;
        private GameRooms? _rooms;
        private readonly List<SpriteItemViewModel> _all = new();
        private List<SpriteItemViewModel>? _allRooms;
        /// <summary>What the patch gets: the pixels of <see cref="_base"/> with the <see cref="_layers"/> drawn on them.</summary>
        private readonly Dictionary<ImageId, SpriteImage> _edited = new();
        /// <summary>Pixel changes (fill, PNG import), under the text layers; missing means the game's image.</summary>
        private readonly Dictionary<ImageId, SpriteImage> _base = new();
        private readonly Dictionary<ImageId, TextLayer[]> _layers = new();
        private readonly Dictionary<ImageId, Stack<EditState>> _undo = new();
        private TranslationOptions _encoding = new() { AnsiCodepage = 1252 };
        private SpritePlaces? _places;

        /// <summary>An image's state for undo: its pixel changes (null: none) and its texts.</summary>
        private sealed record EditState(SpriteImage? Base, TextLayer[] Layers);

        public ObservableCollection<SpriteItemViewModel> Items { get; } = new();

        /// <summary>The texts of the selected image.</summary>
        public ObservableCollection<TextLayer> Layers { get; } = new();

        /// <summary>Where the game shows the selected sprite, for the preview.</summary>
        public ObservableCollection<SpritePlace> PreviewPlaces { get; } = new();
        public ObservableCollection<SpriteFontChoice> Fonts { get; } = new();
        public IReadOnlyList<int> ZoomLevels { get; } = new[] { 1, 2, 3, 4, 6, 8 };
        public IReadOnlyList<string> AlignNames { get; } = new[] { Loc.T("Left"), Loc.T("Centered"), Loc.T("Right") };

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        [NotifyPropertyChangedFor(nameof(SelectedInfo))]
        [NotifyPropertyChangedFor(nameof(SelectedIsRoom))]
        [NotifyPropertyChangedFor(nameof(CanEdit))]
        private SpriteItemViewModel? _selectedItem;

        [ObservableProperty]
        private string _filterText = "";

        /// <summary>0: sprites, 1: room backgrounds, 2: all images with texts written in.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowRooms))]
        [NotifyPropertyChangedFor(nameof(ShowTexts))]
        [NotifyPropertyChangedFor(nameof(ShowSprites))]
        [NotifyPropertyChangedFor(nameof(ListHeader))]
        [NotifyPropertyChangedFor(nameof(FilterHint))]
        private int _listKind;

        public IReadOnlyList<string> ListKinds { get; } = new[] { Loc.T("Sprites"), Loc.T("Room backgrounds"), Loc.T("Texts in images") };
        public bool ShowRooms => ListKind == 1;
        public bool ShowTexts => ListKind == 2;
        public bool ShowSprites => ListKind == 0;
        public string ListHeader => ListKind switch { 1 => Loc.T("ROOM BACKGROUNDS"), 2 => Loc.T("TEXTS IN IMAGES"), _ => Loc.T("SPRITES") };
        public string FilterHint => ListKind switch
        {
            1 => Loc.T("Room, 10-20 or min. size 640x400"),
            2 => Loc.T("Number or a word of the texts"),
            _ => Loc.T("Number, 100-200, min. size 300x200 or a name like gMenu"),
        };

        /// <summary>Shows the sprite where the game shows it (on its GUI or in its room) instead of alone.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanEdit))]
        private bool _showInGame;

        [ObservableProperty]
        private SpritePlace? _selectedPlace;

        /// <summary>Where the sprite is in the game preview.</summary>
        [ObservableProperty]
        private PixelRect? _highlight;

        public bool CanShowInGame => PreviewPlaces.Count > 0;

        /// <summary>The tools work on the image alone, not on the game preview.</summary>
        public bool CanEdit => HasSelection && !ShowInGame;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasLayerSelection))]
        private TextLayer? _selectedLayer;

        public bool HasLayerSelection => SelectedLayer != null;
        public bool HasLayers => Layers.Count > 0;

        /// <summary>The words the image had where the text goes, for the overview.</summary>
        [ObservableProperty]
        private string _originalText = "";

        [ObservableProperty]
        private bool _onlyLarge = true;

        [ObservableProperty]
        private bool _onlyChanged;

        /// <summary>Only sprites the game shows on GUIs or as room objects: menus, notes and signs are there.</summary>
        [ObservableProperty]
        private bool _onlyUsed;

        [ObservableProperty]
        private Bitmap? _image;

        [ObservableProperty]
        private int _zoom = 2;

        [ObservableProperty]
        private bool _showOriginal;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SelectionText))]
        private PixelRect? _selection;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ColorBrush))]
        private string _colorText = "#FFFFFF";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(OutlineBrush))]
        private string _outlineText = "#000000";

        [ObservableProperty]
        private bool _useOutline;

        [ObservableProperty]
        private string _textToDraw = "";

        [ObservableProperty]
        private SpriteFontChoice? _selectedFont;

        [ObservableProperty]
        private int _alignIndex = 1;

        [ObservableProperty]
        private string _statusText = Loc.T("Open a game to see its sprites.");

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsIdle))]
        private bool _isBusy;

        [ObservableProperty]
        private string _countText = "";

        public bool IsIdle => !IsBusy;
        public bool HasGame => _sprites != null;
        public bool HasSelection => SelectedItem != null;
        public bool SelectedIsRoom => SelectedItem?.IsRoom == true;
        public bool HasChanges => _edited.Count > 0;

        /// <summary>True after a sprite patch was written, until the next change.</summary>
        public bool PatchIsCurrent { get; private set; }
        public string? GamePath => _sprites?.GamePath;

        public string SelectedInfo
        {
            get
            {
                if (SelectedItem is { IsRoom: true } room && _rooms != null)
                {
                    RoomImages images = _rooms.Room(room.Number);
                    RoomBackground bg = images.Backgrounds[room.Id.Frame];
                    string roomChanged = _edited.ContainsKey(room.Id) ? Loc.T(" — changed") : "";
                    return Loc.F("Room {0}, background {1} of {2}: {3} × {4}, {5}-bit", room.Number, room.Id.Frame + 1, images.Backgrounds.Count,
                        bg.Width, bg.Height, bg.BytesPerPixel * 8) + roomChanged;
                }
                if (SelectedItem is not { } item || _sprites?.File[item.Number] is not { } e)
                    return "";
                string alpha = _sprites.HasAlpha(item.Number) ? Loc.T(", alpha channel") : "";
                string changed = _edited.TryGetValue(item.Id, out var img)
                    ? Loc.F(" — changed ({0} × {1})", img.Width, img.Height) : "";
                return Loc.F("Sprite {0}: {1} × {2}, {3}-bit{4}", item.Number, e.Width, e.Height, e.BytesPerPixel * 8, alpha) + changed;
            }
        }

        public string SelectionText => Selection is { } s && s.Width > 0
            ? Loc.F("Selection: {0}, {1} – {2} × {3}", s.X, s.Y, s.Width, s.Height)
            : Loc.T("No selection: drag over the image to select an area.");

        public Avalonia.Media.IBrush ColorBrush => new Avalonia.Media.SolidColorBrush(ParseColor(ColorText) is uint c ? Avalonia.Media.Color.FromUInt32(c) : Avalonia.Media.Colors.Transparent);
        public Avalonia.Media.IBrush OutlineBrush => new Avalonia.Media.SolidColorBrush(ParseColor(OutlineText) is uint c ? Avalonia.Media.Color.FromUInt32(c) : Avalonia.Media.Colors.Transparent);

        // ── Loading ──

        public async Task LoadGameAsync(string gamePath)
        {
            IsBusy = true;
            StatusText = Loc.F("Loading sprites of {0}...", Path.GetFileName(gamePath));
            try
            {
                var (sprites, fonts) = await Task.Run(() =>
                {
                    GameSprites s = GameSprites.Open(gamePath);
                    var f = new List<SpriteFontChoice>();
                    try
                    {
                        foreach (GameFont font in GameFonts.Load(gamePath).Where(x => x.Error == null))
                        {
                            try { f.Add(new SpriteFontChoice(Loc.F("Font {0} ({1})", font.Number, font.FileName), EditableFont.Open(font), $"game:{font.Number}")); }
                            catch (Exception ex) when (ex is IOException or AgsFormatException or ArgumentException) { }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or AgsFormatException) { }
                    return (s, f);
                });
                Close();
                _sprites = sprites;
                GameData game = sprites.Game;
                _encoding = game.IsUnicode
                    ? new TranslationOptions { Encoding = "UTF-8" }
                    : new TranslationOptions { AnsiCodepage = game.TextCodepage > 0 ? game.TextCodepage : 1252 };
                foreach (SpriteFontChoice f in fonts)
                    Fonts.Add(f);
                SelectedFont = Fonts.FirstOrDefault();
                foreach (SpriteEntry e in sprites.File.Sprites)
                    _all.Add(new SpriteItemViewModel(this, ImageId.Sprite(e.Number), e.Width, e.Height));
                _rooms = GameRooms.Open(gamePath);
                if (ShowRooms)
                    await LoadRoomsAsync();
                ApplyFilter();
                OnPropertyChanged(nameof(HasGame));
                OnPropertyChanged(nameof(GamePath));
                StatusText = Loc.F("{0} sprites in {1}.", _all.Count, Path.GetFileName(gamePath));
                _ = FindUsesAsync(gamePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AgsFormatException)
            {
                StatusText = Loc.F("Could not load the sprites: {0}", ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void Close()
        {
            SelectedItem = null;
            Items.Clear();
            _all.Clear();
            _allRooms = null;
            _rooms = null;
            _places = null;
            _edited.Clear();
            _base.Clear();
            _layers.Clear();
            _undo.Clear();
            foreach (SpriteFontChoice f in Fonts)
                f.Font.Dispose();
            Fonts.Clear();
            _sprites?.Dispose();
            _sprites = null;
            PatchIsCurrent = false;
            OnPropertyChanged(nameof(HasChanges));
        }

        public void Dispose() => Close();

        /// <summary>True if <paramref name="folder"/> is the folder of the loaded game.</summary>
        public bool IsGameFolder(string folder) =>
            _sprites != null && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),
                Path.GetDirectoryName(Path.GetFullPath(_sprites.SourcePath)), StringComparison.OrdinalIgnoreCase);

        // ── List ──

        partial void OnFilterTextChanged(string value) => ApplyFilter();

        partial void OnListKindChanged(int value)
        {
            SelectedItem = null;
            ApplyFilter();
            if (value == 1 && _allRooms == null && _rooms != null)
                _ = LoadRoomsAsync().ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(ApplyFilter));
        }

        /// <summary>Reads the background list of all rooms (each room's first image is decoded to find it).</summary>
        private async Task LoadRoomsAsync()
        {
            if (_rooms is not { } rooms)
                return;
            IsBusy = true;
            StatusText = Loc.T("Reading the room backgrounds...");
            try
            {
                var notes = new List<string>();
                List<RoomBackground> backgrounds = await Task.Run(() => rooms.Backgrounds(notes));
                if (_rooms != rooms)
                    return;
                _allRooms = backgrounds.Select(b => new SpriteItemViewModel(this, ImageId.Room(b.Room, b.Frame), b.Width, b.Height)).ToList();
                foreach (SpriteItemViewModel item in _allRooms)
                {
                    item.IsChanged = _edited.ContainsKey(item.Id);
                    item.Texts = LayersOf(item.Id);
                }
                StatusText = Loc.F("{0} backgrounds in {1} rooms.", backgrounds.Count, rooms.Rooms.Count)
                    + (notes.Count > 0 ? " " + Loc.F("{0} rooms could not be read: {1}", notes.Count, notes[0]) : "")
                    + " " + Loc.T("Room backgrounds keep their size; walkable areas and hotspots stay as they are.");
            }
            finally
            {
                IsBusy = false;
            }
        }
        partial void OnOnlyLargeChanged(bool value) => ApplyFilter();
        partial void OnOnlyChangedChanged(bool value) => ApplyFilter();
        partial void OnOnlyUsedChanged(bool value) => ApplyFilter();

        /// <summary>
        /// Filter: a number or range ("120", "100-200"), a minimum size ("300x200") or a word of the uses ("gMenu",
        /// "room22"); in the text list a word of the texts.
        /// </summary>
        private void ApplyFilter()
        {
            SpriteItemViewModel? selected = SelectedItem;
            string f = (FilterText ?? "").Trim().ToLowerInvariant();
            Func<SpriteItemViewModel, bool> match = _ => true;
            string[] size = f.Split('x');
            string[] range = f.Split('-');
            if (size.Length == 2 && int.TryParse(size[0], out int minW) && int.TryParse(size[1], out int minH))
                match = i => i.Width >= minW && i.Height >= minH;
            else if (range.Length == 2 && int.TryParse(range[0], out int from) && int.TryParse(range[1], out int to))
                match = i => i.Number >= from && i.Number <= to;
            else if (int.TryParse(f, out int n))
                match = i => i.Number.ToString().StartsWith(n.ToString(), StringComparison.Ordinal);
            else if (f.Length > 0 && ShowTexts)
                match = i => i.Texts.Any(t => t.Text.Contains(f, StringComparison.OrdinalIgnoreCase) || t.Original.Contains(f, StringComparison.OrdinalIgnoreCase));
            else if (f.Length > 0 && ShowSprites)
                match = i => i.Uses.Any(u => u.Contains(f, StringComparison.OrdinalIgnoreCase));

            Items.Clear();
            List<SpriteItemViewModel> source = ListKind switch
            {
                1 => _allRooms ?? new List<SpriteItemViewModel>(),
                2 => _all.Concat(_allRooms ?? new List<SpriteItemViewModel>()).Where(i => i.HasTexts).ToList(),
                _ => _all,
            };
            foreach (SpriteItemViewModel item in source)
            {
                if (ShowSprites && OnlyLarge && item.Width * item.Height < 32 * 32 && !item.IsChanged)
                    continue;
                if (OnlyChanged && !item.IsChanged)
                    continue;
                if (ShowSprites && OnlyUsed && !item.HasUses)
                    continue;
                if (match(item))
                    Items.Add(item);
            }
            CountText = ListKind switch
            {
                1 => Loc.F("{0} of {1} backgrounds", Items.Count, source.Count),
                2 => Loc.F("Images: {0}, texts: {1}", Items.Count, Items.Sum(i => i.Texts.Count)),
                _ => Loc.F("{0} of {1} sprites", Items.Count, _all.Count),
            };
            if (selected != null && Items.Contains(selected))
                SelectedItem = selected;
        }

        /// <summary>Looks up where the game shows each sprite (reads all rooms, so in the background).</summary>
        private async Task FindUsesAsync(string gamePath)
        {
            GameSprites? sprites = _sprites;
            try
            {
                SpritePlaces places = await Task.Run(() => SpriteUses.FindPlaces(gamePath));
                if (_sprites != sprites)
                    return; // another game was loaded meanwhile
                _places = places;
                Dictionary<int, List<string>> uses = places.Uses;
                foreach (SpriteItemViewModel item in _all)
                    if (uses.TryGetValue(item.Number, out List<string>? list))
                        item.Uses = list;
                if (OnlyUsed || FilterText.Length > 0)
                    ApplyFilter();
                FillPreviewPlaces();
                StatusText = Loc.F("{0} sprites in {1}; {2} of them are shown on GUIs or as room objects.", _all.Count, Path.GetFileName(gamePath), uses.Count);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AgsFormatException)
            {
                // The list works without the uses
            }
        }

        internal Bitmap? MakeThumbnail(ImageId id)
        {
            try
            {
                SpriteImage image = Current(id);
                int scale = Math.Max(1, (int)Math.Ceiling(Math.Max(image.Width, image.Height) / (double)ThumbnailSize));
                var small = new SpriteImage(Math.Max(1, image.Width / scale), Math.Max(1, image.Height / scale));
                for (int y = 0; y < small.Height; y++)
                    for (int x = 0; x < small.Width; x++)
                        small[x, y] = image[x * scale, y * scale];
                return ToBitmap(small);
            }
            catch (Exception ex) when (ex is IOException or AgsFormatException)
            {
                return null;
            }
        }

        // ── Selected sprite ──

        partial void OnSelectedItemChanged(SpriteItemViewModel? value)
        {
            Selection = null;
            FillPreviewPlaces();
            ShowLayers();
            ShowImage();
        }

        partial void OnShowOriginalChanged(bool value) => ShowImage();

        partial void OnShowInGameChanged(bool value)
        {
            if (value)
                Selection = null;
            ShowImage();
        }

        partial void OnSelectedPlaceChanged(SpritePlace? value)
        {
            if (ShowInGame)
                ShowImage();
        }

        /// <summary>The edited image of a sprite or background, or the game's one.</summary>
        private SpriteImage Current(ImageId id) =>
            _edited.TryGetValue(id, out SpriteImage? image) ? image : Original(id);

        private SpriteImage Original(ImageId id) => id.IsRoom ? _rooms!.Read(id.Number, id.Frame) : _sprites!.Read(id.Number);

        /// <summary>The image under the texts.</summary>
        private SpriteImage BaseOf(ImageId id) => _base.TryGetValue(id, out SpriteImage? image) ? image : Original(id);

        private TextLayer[] LayersOf(ImageId id) => _layers.TryGetValue(id, out TextLayer[]? layers) ? layers : Array.Empty<TextLayer>();

        private bool IsUnchanged(ImageId id, SpriteImage image)
        {
            if (!id.IsRoom)
                return _sprites!.IsUnchanged(id.Number, image) && _sprites.File[id.Number] is { } e && e.Width == image.Width && e.Height == image.Height;
            RoomImages room = _rooms!.Room(id.Number);
            lock (room)
                return room.IsUnchanged(id.Frame, image);
        }

        private SpriteItemViewModel? ItemOf(ImageId id) =>
            (id.IsRoom ? _allRooms ?? new List<SpriteItemViewModel>() : _all).FirstOrDefault(i => i.Id == id);

        /// <summary>The pixels of <see cref="Image"/>, for tests.</summary>
        internal SpriteImage? Shown { get; private set; }

        private void ShowImage()
        {
            Highlight = null;
            Shown = null;
            if (SelectedItem is not { } item || _sprites == null)
            {
                Image = null;
                return;
            }
            try
            {
                if (ShowInGame && SelectedPlace is { } place && RenderPreview(item, place, out PixelArea? where) is { } scene)
                {
                    Image = ToBitmap(Shown = scene);
                    if (where is { } w)
                        Highlight = new PixelRect(w.X, w.Y, w.Width, w.Height);
                }
                else
                {
                    Image = ToBitmap(Shown = ShowOriginal ? Original(item.Id) : Current(item.Id));
                }
            }
            catch (Exception ex) when (ex is IOException or AgsFormatException)
            {
                Image = null;
                StatusText = Loc.F("{0} cannot be shown: {1}", item.Id.Label, ex.Message);
            }
            OnPropertyChanged(nameof(SelectedInfo));
        }

        // ── Game preview ──

        private void FillPreviewPlaces()
        {
            PreviewPlaces.Clear();
            if (SelectedItem is { IsRoom: false } item && _places != null && _places.Places.TryGetValue(item.Number, out List<SpritePlace>? places))
                foreach (SpritePlace p in places)
                    PreviewPlaces.Add(p);
            SelectedPlace = PreviewPlaces.FirstOrDefault();
            OnPropertyChanged(nameof(CanShowInGame));
            if (PreviewPlaces.Count == 0)
                ShowInGame = false;
        }

        /// <summary>
        /// Draws the GUI or room the sprite is shown on, with the edited images of all sprites on it (the selected
        /// one as the original with "Show original").
        /// </summary>
        private SpriteImage? RenderPreview(SpriteItemViewModel item, SpritePlace place, out PixelArea? where)
        {
            where = null;
            if (_places is not { } places)
                return null;
            SpriteImage? Sprite(int n)
            {
                try
                {
                    if (n == item.Number && ShowOriginal)
                        return Original(ImageId.Sprite(n));
                    return _sprites!.File[n] == null ? null : Current(ImageId.Sprite(n));
                }
                catch (Exception ex) when (ex is IOException or AgsFormatException)
                {
                    return null;
                }
            }
            if (place.Gui >= 0 && place.Gui < places.Game.Guis.Count)
                return GamePreview.RenderGui(places.Game, place.Gui, Sprite, place.Button, item.Number, out where);
            if (place.Room >= 0 && _rooms != null && places.RoomObjects.TryGetValue(place.Room, out var objects))
            {
                var withThis = objects.ToList();
                if (place.RoomObject >= 0 && place.RoomObject < withThis.Count)
                    withThis[place.RoomObject] = (item.Number, withThis[place.RoomObject].Place);
                return GamePreview.RenderRoom(Current(ImageId.Room(place.Room, 0)), withThis, Sprite, place.RoomObject, out where);
            }
            return null;
        }

        /// <summary>The selected part of the original image, every pixel <paramref name="scale"/> times as big.</summary>
        public WriteableBitmap? SelectionBitmap(int scale)
        {
            if (SelectedItem is not { } item || _sprites == null || Selection is not { Width: > 0 } sel)
                return null;
            SpriteImage image = Original(item.Id);
            var canvas = new PixelCanvas(sel.Width, sel.Height, 0xFF808080);
            for (int y = 0; y < sel.Height && sel.Y + y < image.Height; y++)
                for (int x = 0; x < sel.Width && sel.X + x < image.Width; x++)
                    canvas.FillRect(x, y, 1, 1, image[sel.X + x, sel.Y + y]);
            return canvas.ToBitmap(scale);
        }

        private static WriteableBitmap ToBitmap(SpriteImage image)
        {
            var bitmap = new WriteableBitmap(new PixelSize(image.Width, image.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using ILockedFramebuffer fb = bitmap.Lock();
            int[] row = new int[image.Width];
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                    row[x] = unchecked((int)image.Pixels[y * image.Width + x]);
                Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
            }
            return bitmap;
        }

        // ── Editing ──

        private void PushUndo(ImageId id)
        {
            if (!_undo.TryGetValue(id, out var stack))
                _undo[id] = stack = new Stack<EditState>();
            stack.Push(new EditState(_base.GetValueOrDefault(id), LayersOf(id)));
            if (stack.Count > MaxUndo)
            {
                var keep = stack.Take(MaxUndo).Reverse().ToList();
                stack.Clear();
                foreach (EditState s in keep)
                    stack.Push(s);
            }
        }

        /// <summary>Gives a copy of the pixels under the texts to change; null if nothing is selected.</summary>
        private SpriteImage? BeginEdit()
        {
            if (SelectedItem is not { } item || _sprites == null)
                return null;
            SpriteImage current = BaseOf(item.Id);
            PushUndo(item.Id);
            return new SpriteImage(current.Width, current.Height, (uint[])current.Pixels.Clone());
        }

        /// <summary>Takes changed pixels under the texts.</summary>
        private void CommitEdit(ImageId id, SpriteImage image) => SetState(id, image, LayersOf(id));

        /// <summary>Sets the pixels (null: the game's) and texts of an image and draws it again.</summary>
        private void SetState(ImageId id, SpriteImage? baseImage, TextLayer[] layers, bool show = true)
        {
            if (baseImage != null && IsUnchanged(id, baseImage))
                baseImage = null;
            if (baseImage != null)
                _base[id] = baseImage;
            else
                _base.Remove(id);
            if (layers.Length > 0)
                _layers[id] = layers;
            else
                _layers.Remove(id);

            var missingFonts = new List<string>();
            SpriteImage under = baseImage ?? Original(id);
            SpriteImage composed = layers.Length > 0 ? Compose(under, layers, null, missingFonts) : under;
            if (IsUnchanged(id, composed))
                _edited.Remove(id);
            else
                _edited[id] = composed;

            if (ItemOf(id) is { } item)
            {
                item.IsChanged = _edited.ContainsKey(id);
                item.Texts = layers;
                item.Refresh(composed);
            }
            PatchIsCurrent = false;
            OnPropertyChanged(nameof(HasChanges));
            if (missingFonts.Count > 0)
                StatusText = Loc.F("{0}: the font of some texts is not loaded ({1}); they are kept but not drawn.", id.Label, string.Join(", ", missingFonts));
            if (show && SelectedItem?.Id == id)
            {
                ShowOriginal = false;
                ShowLayers();
                ShowImage();
            }
        }

        private SpriteImage Compose(SpriteImage under, IReadOnlyList<TextLayer> layers, List<string>? missingGlyphs, List<string>? missingFonts) =>
            TextLayers.Compose(under, layers, key => Fonts.FirstOrDefault(f => f.Key == key)?.Font, _encoding, missingGlyphs, missingFonts);

        /// <summary>Fills the selection with the current color (e.g. to remove text before writing new text).</summary>
        [RelayCommand]
        public void FillSelection()
        {
            if (Selection is not { } sel || sel.Width <= 0 || ParseColor(ColorText) is not uint color)
            {
                StatusText = Selection == null ? Loc.T("Select an area first.") : Loc.T("The color is not valid (use #RRGGBB or #AARRGGBB).");
                return;
            }
            if (BeginEdit() is not { } image)
                return;
            for (int y = Math.Max(0, sel.Y); y < Math.Min(image.Height, sel.Bottom); y++)
                for (int x = Math.Max(0, sel.X); x < Math.Min(image.Width, sel.Right); x++)
                    image[x, y] = color;
            CommitEdit(SelectedItem!.Id, image);
            StatusText = Loc.F("Filled {0} × {1} pixels.", sel.Width, sel.Height);
        }

        /// <summary>
        /// Removes what is in the selection (usually the old words) by filling it from the pixels around it, so
        /// plain backgrounds and gradients carry on.
        /// </summary>
        [RelayCommand]
        public void FillFromSurroundings()
        {
            if (Selection is not { } sel || sel.Width <= 0)
            {
                StatusText = Loc.T("Select an area first.");
                return;
            }
            if (SelectedItem is not { } item || _sprites == null)
                return;
            SpriteImage under = BaseOf(item.Id);
            var image = new SpriteImage(under.Width, under.Height, (uint[])under.Pixels.Clone());
            if (!SpriteInpaint.Fill(image, new PixelArea(sel.X, sel.Y, sel.Width, sel.Height)))
            {
                StatusText = Loc.T("The selection has no pixels around it to fill from; select less than the whole image.");
                return;
            }
            PushUndo(item.Id);
            CommitEdit(item.Id, image);
            StatusText = Loc.F("Filled {0} × {1} pixels from the surroundings. For patterned backgrounds, select a narrow area around the words.", sel.Width, sel.Height);
        }

        /// <summary>A text layer from the fields: in the selection (or the whole image), with the font, color and alignment.</summary>
        private TextLayer? LayerFromFields(SpriteImage image)
        {
            if (SelectedFont is not { } font || string.IsNullOrEmpty(TextToDraw))
            {
                StatusText = SelectedFont == null ? Loc.T("The game has no font to write with.") : Loc.T("Enter a text first.");
                return null;
            }
            if (ParseColor(ColorText) is not uint color || (UseOutline && ParseColor(OutlineText) is null))
            {
                StatusText = Loc.T("The color is not valid (use #RRGGBB or #AARRGGBB).");
                return null;
            }
            PixelRect area = Selection is { Width: > 0 } s ? s : new PixelRect(0, 0, image.Width, image.Height);
            return new TextLayer(new PixelArea(area.X, area.Y, area.Width, area.Height), TextToDraw, OriginalText ?? "", font.Key,
                color, UseOutline ? ParseColor(OutlineText) : null, (TextAlign)AlignIndex);
        }

        private string WrittenStatus(ImageId id, string done)
        {
            var missing = new List<string>();
            Compose(BaseOf(id), LayersOf(id), missing, null);
            return missing.Count == 0 ? done : done + " " + Loc.T("The font has no glyph for: ") + string.Join(" ", missing);
        }

        /// <summary>Writes the text with the selected font into the selection (or the whole image) as a new text that stays editable.</summary>
        [RelayCommand]
        public void DrawText()
        {
            if (SelectedItem is not { } item || _sprites == null || LayerFromFields(BaseOf(item.Id)) is not { } layer)
                return;
            PushUndo(item.Id);
            SetState(item.Id, _base.GetValueOrDefault(item.Id), LayersOf(item.Id).Append(layer).ToArray());
            SelectedLayer = Layers.LastOrDefault();
            StatusText = WrittenStatus(item.Id, Loc.T("Text written; select it in the list to change it."));
        }

        /// <summary>Changes the selected text to what the fields and the selection say now.</summary>
        [RelayCommand]
        public void UpdateLayer()
        {
            if (SelectedItem is not { } item || SelectedLayer is not { } old)
            {
                StatusText = Loc.T("Select a text in the list first.");
                return;
            }
            TextLayer[] layers = LayersOf(item.Id);
            int index = Array.IndexOf(layers, old);
            if (index < 0 || LayerFromFields(BaseOf(item.Id)) is not { } layer)
                return;
            PushUndo(item.Id);
            layers = (TextLayer[])layers.Clone();
            layers[index] = layer;
            SetState(item.Id, _base.GetValueOrDefault(item.Id), layers);
            SelectedLayer = Layers.ElementAtOrDefault(index);
            StatusText = WrittenStatus(item.Id, Loc.T("Text changed."));
        }

        /// <summary>Removes the selected text; the pixels under it come back.</summary>
        [RelayCommand]
        public void DeleteLayer()
        {
            if (SelectedItem is not { } item || SelectedLayer is not { } old)
            {
                StatusText = Loc.T("Select a text in the list first.");
                return;
            }
            PushUndo(item.Id);
            SetState(item.Id, _base.GetValueOrDefault(item.Id), LayersOf(item.Id).Where(l => l != old).ToArray());
            StatusText = Loc.T("Text removed.");
        }

        private void ShowLayers()
        {
            TextLayer? selected = SelectedLayer;
            Layers.Clear();
            if (SelectedItem is { } item)
                foreach (TextLayer layer in LayersOf(item.Id))
                    Layers.Add(layer);
            SelectedLayer = selected != null && Layers.Contains(selected) ? selected : null;
            OnPropertyChanged(nameof(HasLayers));
        }

        /// <summary>Selecting a text puts its settings into the fields and selects its area, to change it.</summary>
        partial void OnSelectedLayerChanged(TextLayer? value) => LoadLayerFields();

        /// <summary>Puts the settings of the selected text into the fields again (also when it is clicked again).</summary>
        public void LoadLayerFields()
        {
            if (SelectedLayer is not { } value)
                return;
            TextToDraw = value.Text;
            OriginalText = value.Original;
            if (Fonts.FirstOrDefault(f => f.Key == value.FontKey) is { } font)
                SelectedFont = font;
            ColorText = value.Color >> 24 == 255 ? $"#{value.Color & 0xFFFFFF:X6}" : $"#{value.Color:X8}";
            UseOutline = value.Outline != null;
            if (value.Outline is uint o)
                OutlineText = o >> 24 == 255 ? $"#{o & 0xFFFFFF:X6}" : $"#{o:X8}";
            AlignIndex = (int)value.Align;
            if (!ShowInGame)
                Selection = new PixelRect(value.Area.X, value.Area.Y, value.Area.Width, value.Area.Height);
        }

        /// <summary>
        /// Called when the selection was moved on the image: if it was the area of the selected text, the text
        /// moves with it (one undo step).
        /// </summary>
        public void SelectionMoved(PixelRect before)
        {
            if (SelectedItem is not { } item || SelectedLayer is not { } layer || Selection is not { } now
                || layer.Area != new PixelArea(before.X, before.Y, before.Width, before.Height))
                return;
            TextLayer[] layers = LayersOf(item.Id);
            int index = Array.IndexOf(layers, layer);
            if (index < 0)
                return;
            PushUndo(item.Id);
            layers = (TextLayer[])layers.Clone();
            layers[index] = layer with { Area = new PixelArea(now.X, now.Y, layer.Area.Width, layer.Area.Height) };
            SetState(item.Id, _base.GetValueOrDefault(item.Id), layers);
            SelectedLayer = Layers.ElementAtOrDefault(index);
            StatusText = Loc.F("Text moved to {0}, {1}.", now.X, now.Y);
        }

        /// <summary>Adds font files (e.g. fonts with the characters of the translation) to write with.</summary>
        public void AddFontFiles(IEnumerable<string> paths)
        {
            var errors = new List<string>();
            SpriteFontChoice? last = null;
            foreach (string path in paths)
            {
                try
                {
                    last = AddFontFile(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AgsFormatException or ArgumentException)
                {
                    errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
                }
            }
            if (last != null)
                SelectedFont = last;
            if (errors.Count > 0)
                StatusText = Loc.T("Could not open: ") + string.Join("; ", errors);
        }

        /// <summary>
        /// Adds a font file, or reads it again if it is in the list (e.g. after letters were drawn in the font
        /// editor); the texts written with it are drawn anew.
        /// </summary>
        private SpriteFontChoice AddFontFile(string path)
        {
            string key = "file:" + Path.GetFullPath(path);
            GameFont font = GameFont.FromFile(path);
            var choice = new SpriteFontChoice(Loc.F("{0} (file)", Path.GetFileName(path)), EditableFont.Open(font), key);
            int index = Fonts.IndexOf(Fonts.FirstOrDefault(f => f.Key == key)!);
            if (index < 0)
            {
                Fonts.Add(choice);
                return choice;
            }
            SpriteFontChoice old = Fonts[index];
            bool wasSelected = SelectedFont == old;
            Fonts[index] = choice;
            old.Font.Dispose();
            if (wasSelected)
                SelectedFont = choice;
            foreach (var (id, layers) in _layers.ToList())
                if (layers.Any(l => l.FontKey == key))
                    SetState(id, _base.GetValueOrDefault(id), layers, show: SelectedItem?.Id == id);
            return choice;
        }

        /// <summary>
        /// Font from Image makes a shaded font that keeps the light and dark parts of the letters. Only the images
        /// get the text, so the game does not need to load shaded fonts.
        /// </summary>
        [ObservableProperty]
        private bool _cutShaded;

        /// <summary>The selected font if it is a WFN file the letters from the image can be added to.</summary>
        public string? FontFileToExtend =>
            SelectedFont is { Key: var key } && key.StartsWith("file:", StringComparison.Ordinal)
            && key.EndsWith(".wfn", StringComparison.OrdinalIgnoreCase) && File.Exists(key[5..]) ? key[5..] : null;

        /// <summary>
        /// Cuts the letters of the words in the "Original" field out of the selection of the game's image and puts
        /// them into a WFN font file: into the file at <paramref name="fontPath"/> if <paramref name="addToFile"/>
        /// (letters it has are replaced), else into a new font that is saved there. The font is then selected to write with; missing letters are drawn in the font editor.
        /// </summary>
        public bool FontFromSelection(string fontPath, bool addToFile) =>
            CutSelection(fontPath, addToFile) is { } cut && SaveCut(fontPath, addToFile, cut);

        /// <summary>
        /// Cuts the letters of the "Original" field out of the selection, shaded if the target font is
        /// (or, for a new font, if <see cref="CutShaded"/> is set). Null with a status text if nothing was found.
        /// </summary>
        public GlyphCutter.CutResult? CutSelection(string fontPath, bool addToFile)
        {
            if (SelectedItem is not { } item || _sprites == null)
                return null;
            if (Selection is not { Width: > 0 } sel)
            {
                StatusText = Loc.T("Select the words in the image first.");
                return null;
            }
            if (string.IsNullOrWhiteSpace(OriginalText))
            {
                StatusText = Loc.T("Enter the words of the selection in the \"Original\" field, letter by letter as in the image.");
                return null;
            }
            try
            {
                // Letters for an existing font get its kind; a new font is shaded if wanted
                bool shaded = addToFile && File.Exists(fontPath) ? WfnFont.Read(fontPath).IsShaded : CutShaded;
                var cut = GlyphCutter.Cut(Original(item.Id), new PixelArea(sel.X, sel.Y, sel.Width, sel.Height), OriginalText, shaded);
                if (cut == null || cut.Glyphs.Count == 0)
                {
                    StatusText = Loc.T("No letters found in the selection.");
                    return null;
                }
                return cut;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AgsFormatException)
            {
                StatusText = Loc.F("Could not read the font: {0}", ex.Message);
                return null;
            }
        }

        /// <summary>Stores cut letters in a new font file or adds them to an existing one, then selects that font.</summary>
        public bool SaveCut(string fontPath, bool addToFile, GlyphCutter.CutResult cut)
        {
            if (cut.Glyphs.Count == 0)
                return false;
            try
            {
                bool exists = addToFile && File.Exists(fontPath);
                WfnFont font = exists ? WfnFont.Read(fontPath) : new WfnFont();
                if (!exists && cut.Glyphs[0].Glyph.BitsPerPixel == 4)
                    font.SetBitsPerPixel(4);
                int? Code(string s) => FontCoverage.EngineCode(s, _encoding) is int c and >= 0 ? c : null;
                List<int> codes = GlyphCutter.AddTo(font, cut, Code);
                if (codes.Count == 0)
                {
                    StatusText = Loc.T("The letters cannot be stored in a WFN font with the game's encoding.");
                    return false;
                }
                string temp = fontPath + ".tmp";
                File.WriteAllBytes(temp, font.ToArray());
                File.Move(temp, fontPath, overwrite: true);
                SelectedFont = AddFontFile(fontPath);
                var missing = new List<string>();
                for (char ch = 'A'; ch <= 'z'; ch++)
                    if (char.IsLetter(ch) && Code(ch.ToString()) is int c && !font.HasGlyph(c))
                        missing.Add(ch.ToString());
                var distinct = cut.Glyphs.Select(g => g.Text).Distinct().ToList();
                string letters = string.Join(" ", distinct);
                string status = exists
                    ? Loc.F("{0}: {1} letters from the image added ({2}).", Path.GetFileName(fontPath), distinct.Count, letters)
                    : Loc.F("{0} created with {1} letters from the image ({2}).", Path.GetFileName(fontPath), distinct.Count, letters);
                if (cut.Split > 0)
                    status += " " + Loc.F("Letters that touched were split ({0}); check them in the font editor.", cut.Split);
                if (cut.NotFound > 0)
                    status += " " + Loc.F("{0} letters were not found; does the \"Original\" field match the selection?", cut.NotFound);
                if (missing.Count > 0)
                    status += " " + Loc.F("Still missing: {0}. Cut them from other images, or open the font with ✎ to derive them from similar letters or draw them.", string.Join("", missing));
                StatusText = status;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AgsFormatException)
            {
                StatusText = Loc.F("Could not save the font: {0}", ex.Message);
                return false;
            }
        }

        /// <summary>Called by the view with the pixel picked by Ctrl+click.</summary>
        public void PickColor(PixelPoint p)
        {
            if (SelectedItem is not { } item || _sprites == null)
                return;
            SpriteImage image = ShowOriginal ? Original(item.Id) : Current(item.Id);
            if (p.X >= image.Width || p.Y >= image.Height)
                return;
            uint c = image[p.X, p.Y];
            ColorText = c >> 24 == 255 ? $"#{c & 0xFFFFFF:X6}" : $"#{c:X8}";
            StatusText = Loc.F("Color {0} picked.", ColorText);
        }

        [RelayCommand]
        public void Undo()
        {
            if (SelectedItem is not { } item || !_undo.TryGetValue(item.Id, out var stack) || stack.Count == 0)
            {
                StatusText = Loc.T("Nothing to undo.");
                return;
            }
            EditState state = stack.Pop();
            SetState(item.Id, state.Base, state.Layers);
            StatusText = Loc.T("Undone.");
        }

        /// <summary>Drops all changes and texts of the selected image (can be undone).</summary>
        [RelayCommand]
        public void Revert()
        {
            if (SelectedItem is not { } item || _sprites == null || (!_edited.ContainsKey(item.Id) && !_layers.ContainsKey(item.Id) && !_base.ContainsKey(item.Id)))
                return;
            PushUndo(item.Id);
            SetState(item.Id, null, Array.Empty<TextLayer>());
            StatusText = Loc.F("{0} is the game's original again.", item.Id.Label);
        }

        internal static uint? ParseColor(string? text)
        {
            string t = (text ?? "").Trim().TrimStart('#');
            if (!uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint v))
                return null;
            return t.Length switch { 6 => 0xFF000000u | v, 8 => v, _ => null };
        }

        // ── Files ──

        /// <summary>Replaces the selected sprite or background with a PNG file (its texts are dropped).</summary>
        public void ImportPng(string path)
        {
            if (SelectedItem is { IsRoom: true } room)
            {
                try
                {
                    SpriteImage image = Png.Read(path);
                    if (image.Width != room.Width || image.Height != room.Height)
                    {
                        StatusText = Loc.F("{0} is {1} × {2}, but the room background must stay {3} × {4} (its walkable areas and hotspots have that size).",
                            Path.GetFileName(path), image.Width, image.Height, room.Width, room.Height);
                        return;
                    }
                    PushUndo(room.Id);
                    SetState(room.Id, image, Array.Empty<TextLayer>());
                    StatusText = Loc.F("{0} replaced with {1}.", room.Id.Label, Path.GetFileName(path));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or AgsFormatException)
                {
                    StatusText = Loc.F("Could not read {0}: {1}", Path.GetFileName(path), ex.Message);
                }
                return;
            }
            if (SelectedItem is not { } item || _sprites?.File[item.Number] is not { } e)
                return;
            try
            {
                SpriteImage image = Png.Read(path);
                PushUndo(item.Id);
                SetState(item.Id, image, Array.Empty<TextLayer>());
                StatusText = image.Width != e.Width || image.Height != e.Height
                    ? Loc.F("Sprite {0} replaced. Note: the size changes from {1} × {2} to {3} × {4}; the game may place or cut it differently.", item.Number, e.Width, e.Height, image.Width, image.Height)
                    : Loc.F("Sprite {0} replaced with {1}.", item.Number, Path.GetFileName(path));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                StatusText = Loc.F("Could not read {0}: {1}", Path.GetFileName(path), ex.Message);
            }
        }

        /// <summary>
        /// Takes all PNG files named after sprites (sprite00042.png) or room backgrounds (room005-bg1.png) that differ
        /// from the game's; also from the "sprites" and "rooms" subfolders a patch was written with. The editable
        /// texts of a patch (texts/texts.json) come back as texts on their images.
        /// </summary>
        public async Task ImportFolderAsync(string folder)
        {
            if (_sprites == null || _rooms == null)
                return;
            IsBusy = true;
            StatusText = Loc.T("Reading PNG files...");
            try
            {
                var notes = new List<string>();
                GameSprites sprites = _sprites;
                GameRooms rooms = _rooms;
                var (changed, changedRooms, texts, textBases) = await Task.Run(() =>
                {
                    var found = new Dictionary<ImageId, SpriteImage>();
                    var foundRooms = new Dictionary<ImageId, SpriteImage>();
                    foreach (string dir in new[] { folder, Path.Combine(folder, "sprites"), Path.Combine(folder, "rooms") }.Where(Directory.Exists))
                    {
                        foreach (var (number, image) in sprites.LoadChanged(dir, notes))
                            found[ImageId.Sprite(number)] = image;
                        foreach (var (room, frames) in rooms.LoadChanged(dir, notes))
                            foreach (var (frame, image) in frames)
                                foundRooms[ImageId.Room(room, frame)] = image;
                    }
                    List<TextLayers.Entry> entries = TextLayers.Load(folder, out var bases, notes);
                    return (found, foundRooms, entries, bases);
                });
                if ((changedRooms.Count > 0 || texts.Any(t => t.IsRoom)) && _allRooms == null)
                    await LoadRoomsAsync();
                foreach (var (id, image) in changed.Concat(changedRooms))
                {
                    _undo.Remove(id);
                    SetState(id, image, Array.Empty<TextLayer>(), show: false);
                }
                // Images with texts: the pixels under the texts and the texts, instead of the finished image
                var missingFonts = new List<string>();
                int textCount = 0;
                foreach (TextLayers.Entry entry in texts)
                {
                    ImageId id = entry.IsRoom ? ImageId.Room(entry.Number, entry.Frame) : ImageId.Sprite(entry.Number);
                    if (entry.IsRoom ? !_rooms.Rooms.Contains(entry.Number) || entry.Frame >= _rooms.Room(entry.Number).Backgrounds.Count : _sprites.File[entry.Number] == null)
                        continue;
                    foreach (string key in entry.Layers.Select(l => l.FontKey).Distinct())
                        if (Fonts.All(f => f.Key != key) && !TryLoadFont(key))
                            missingFonts.Add(key);
                    _undo.Remove(id);
                    SetState(id, textBases.GetValueOrDefault(entry), entry.Layers.ToArray(), show: false);
                    textCount += entry.Layers.Count;
                }
                if (changed.Count + changedRooms.Count + texts.Count > 0)
                    PatchIsCurrent = false;
                OnPropertyChanged(nameof(HasChanges));
                ApplyFilter();
                ShowLayers();
                ShowImage();
                StatusText = Loc.F("{0} changed sprites and {1} changed room backgrounds taken from the folder.", changed.Count, changedRooms.Count)
                    + (textCount > 0 ? " " + Loc.F("{0} editable texts.", textCount) : "")
                    + (missingFonts.Count > 0 ? " " + Loc.F("Fonts not found, their texts are not drawn: {0}.", string.Join(", ", missingFonts)) : "")
                    + (notes.Count > 0 ? " " + string.Join(" ", notes.Take(3)) + (notes.Count > 3 ? " ..." : "") : "");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                StatusText = Loc.F("Could not read the folder: {0}", ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Opens the font a text layer names, if it is a font file that still exists.</summary>
        private bool TryLoadFont(string key)
        {
            if (!key.StartsWith("file:", StringComparison.Ordinal) || !File.Exists(key[5..]))
                return false;
            try
            {
                AddFontFile(key[5..]);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AgsFormatException or ArgumentException)
            {
                return false;
            }
        }

        /// <summary>File name an image is exported under: sprite00042.png or room005-bg1.png.</summary>
        public static string PngName(ImageId id) => id.IsRoom ? GameRooms.PngName(id.Number, id.Frame) : GameSprites.PngName(id.Number);

        /// <summary>Saves sprites or backgrounds (as they are now, edited or not) as PNG files.</summary>
        /// <param name="fileName">File name for a single image; otherwise <see cref="PngName"/>.</param>
        public async Task ExportAsync(IReadOnlyList<ImageId> numbers, string folder, string? fileName = null)
        {
            IsBusy = true;
            try
            {
                int done = await Task.Run(() =>
                {
                    Directory.CreateDirectory(folder);
                    int n = 0;
                    foreach (ImageId number in numbers)
                    {
                        Png.Write(Path.Combine(folder, fileName != null && numbers.Count == 1 ? fileName : PngName(number)), Current(number));
                        n++;
                    }
                    return n;
                });
                StatusText = Loc.F("{0} images saved as PNG in {1}.", done, folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AgsFormatException)
            {
                StatusText = Loc.F("Export failed: {0}", ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        public IReadOnlyList<ImageId> VisibleNumbers => Items.Select(i => i.Id).ToList();
        public bool HasSpriteChanges => _edited.Keys.Any(k => !k.IsRoom);

        /// <summary>Names of the room files the patch will contain.</summary>
        public IReadOnlyList<string> ChangedRoomFiles =>
            _edited.Keys.Where(k => k.IsRoom).Select(k => k.Number).Distinct().Order().Select(n => _rooms!.Room(n).Name.ToLowerInvariant()).ToList();

        /// <summary>
        /// Writes the patch into <paramref name="folder"/>: acsprset.spr and sprindex.dat with all changed sprites,
        /// roomN.crm files with the changed backgrounds, and the changed images as PNG in the "sprites" and "rooms"
        /// subfolders, so the work can be opened again. Texts written in stay editable: texts/texts.json has them,
        /// with the images under them.
        /// </summary>
        public async Task BuildPatchAsync(string folder)
        {
            if (_sprites == null || _rooms == null || _edited.Count == 0)
            {
                StatusText = Loc.T("No changed images.");
                return;
            }
            IsBusy = true;
            var sprites = _edited.Where(e => !e.Key.IsRoom).ToDictionary(e => e.Key.Number, e => e.Value);
            var rooms = _edited.Where(e => e.Key.IsRoom).GroupBy(e => e.Key.Number)
                .ToDictionary(g => g.Key, g => g.ToDictionary(e => e.Key.Frame, e => e.Value));
            var progress = new Progress<double>(p => StatusText = Loc.F("Writing the sprite file... {0:0}%", p * 100));
            GameSprites gameSprites = _sprites;
            GameRooms gameRooms = _rooms;
            var textEntries = _layers.Select(l => new TextLayers.Entry(l.Key.Number, l.Key.Frame, l.Value)).ToList();
            var textBases = textEntries.ToDictionary(e => e, e => BaseOf(e.IsRoom ? ImageId.Room(e.Number, e.Frame) : ImageId.Sprite(e.Number)));
            bool hadTexts = File.Exists(Path.Combine(folder, TextLayers.FolderName, TextLayers.FileName));
            try
            {
                List<string> roomFiles = await Task.Run(() =>
                {
                    if (sprites.Count > 0)
                    {
                        gameSprites.WritePatch(sprites, folder, progress);
                        string pngFolder = Path.Combine(folder, "sprites");
                        Directory.CreateDirectory(pngFolder);
                        foreach (var (number, image) in sprites)
                            Png.Write(Path.Combine(pngFolder, GameSprites.PngName(number)), image);
                    }
                    var written = new List<string>();
                    if (rooms.Count > 0)
                    {
                        written = gameRooms.WritePatch(rooms, folder);
                        string pngFolder = Path.Combine(folder, "rooms");
                        Directory.CreateDirectory(pngFolder);
                        foreach (var (room, frames) in rooms)
                            foreach (var (frame, image) in frames)
                                Png.Write(Path.Combine(pngFolder, GameRooms.PngName(room, frame)), image);
                    }
                    // An older texts.json would bring back texts that were removed since
                    if (textEntries.Count > 0 || hadTexts)
                        TextLayers.Save(folder, textEntries, e => textBases[e]);
                    return written;
                });
                PatchIsCurrent = true;
                var parts = new List<string>();
                if (sprites.Count > 0)
                    parts.Add(Loc.F("sprite patch with {0} changed sprites ({1:0.0} MB)", sprites.Count,
                        new FileInfo(Path.Combine(folder, SpriteFile.FileName)).Length / 1048576.0));
                if (roomFiles.Count > 0)
                    parts.Add(Loc.F("{0} room files ({1})", roomFiles.Count, string.Join(", ", roomFiles.Take(5)) + (roomFiles.Count > 5 ? ", ..." : "")));
                StatusText = Loc.F("Written to {0}: {1}. Install it together with the translation.", folder, string.Join("; ", parts));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AgsFormatException or ArgumentException)
            {
                StatusText = Loc.F("Could not write the patch: {0}", ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
