using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AGSFontEditor.Controls;
using AGSFontEditor.Localization;
using AGSFontEditor.ViewModels;
using AGSTools;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace AGSFontEditor.Views
{
    /// <summary>
    /// Image editor for the sprites of a game (Tools → Image Editor in the translation editor): texts drawn into
    /// pictures, e.g. letters, maps or menus, can be replaced and installed as a sprite patch.
    /// </summary>
    public partial class SpriteEditorWindow : Window
    {
        private static FilePickerFileType[] GameFileTypes => new FilePickerFileType[]
        {
            new(Loc.T("AGS Game Files")) { Patterns = new[] { "*.ags", "*.exe", "*.bin", "*.dat", "game28.dta", "ac2game.dta" } },
            new(Loc.T("All Files")) { Patterns = new[] { "*" } },
        };

        private static FilePickerFileType[] PngFileTypes => new FilePickerFileType[]
        {
            new(Loc.T("PNG Images")) { Patterns = new[] { "*.png" } },
        };

        private bool _closeConfirmed;

        public SpriteEditorWindow()
        {
            InitializeComponent();
            DataContext = new SpriteEditorViewModel();

            this.FindControl<Button>("BtnOpenGame")!.Click += async (s, e) => await OpenGame();
            this.FindControl<Button>("BtnExportSelected")!.Click += async (s, e) => await ExportSelected();
            this.FindControl<Button>("BtnExportList")!.Click += async (s, e) => await ExportList();
            this.FindControl<Button>("BtnImport")!.Click += async (s, e) => await ImportPng();
            this.FindControl<Button>("BtnImportFolder")!.Click += async (s, e) => await ImportFolder();
            this.FindControl<Button>("BtnBuildPatch")!.Click += async (s, e) => await BuildPatch();
            var canvas = this.FindControl<SpriteCanvas>("Canvas")!;
            canvas.ColorPicked += (s, p) => ViewModel.PickColor(p);
            canvas.SelectionMoved += (s, before) => ViewModel.SelectionMoved(before);
            // A click on the text that is selected already loads its settings again
            this.FindControl<ListBox>("LayerList")!.Tapped += (s, e) => ViewModel.LoadLayerFields();
            this.FindControl<Button>("BtnAddFont")!.Click += async (s, e) =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = Loc.T("Open Font Files"),
                    AllowMultiple = true,
                    FileTypeFilter = new FilePickerFileType[] { new(Loc.T("AGS Fonts")) { Patterns = new[] { "*.ttf", "*.wfn" } } },
                });
                if (files.Count > 0)
                    ViewModel.AddFontFiles(files.Select(f => f.Path.LocalPath));
            };

            this.FindControl<Button>("BtnFontFromImage")!.Click += async (s, e) => await FontFromImage();
            this.FindControl<Button>("BtnEditFont")!.Click += (s, e) => EditFont();

            Closing += OnClosing;
            Closed += (s, e) => ViewModel.Dispose();
        }

        public SpriteEditorViewModel ViewModel => (SpriteEditorViewModel)DataContext!;

        /// <summary>Opens the window and loads the sprites of a game if given.</summary>
        public static SpriteEditorWindow Open(Window? owner, string? gamePath)
        {
            var window = new SpriteEditorWindow();
            if (owner != null)
                window.Show(owner);
            else
                window.Show();
            if (gamePath != null)
                _ = window.ViewModel.LoadGameAsync(gamePath);
            return window;
        }

        private async Task<bool> ConfirmDiscard()
        {
            if (!ViewModel.HasChanges || ViewModel.PatchIsCurrent)
                return true;
            return await Dialogs.YesNo(this, Loc.T("Some images have changes that are not in a patch yet. Discard them?"));
        }

        private async Task OpenGame()
        {
            if (!await ConfirmDiscard())
                return;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Loc.T("Select AGS Game File"),
                AllowMultiple = false,
                FileTypeFilter = GameFileTypes,
            });
            if (files.Count > 0)
                await ViewModel.LoadGameAsync(files[0].Path.LocalPath);
        }

        /// <summary>Cuts the letters of the selection into the selected WFN file or, if the user wants, a new one.</summary>
        private async Task FontFromImage()
        {
            string? path = ViewModel.FontFileToExtend;
            if (path != null && !await Dialogs.YesNo(this, Loc.F("Add the letters to {0}? Letters it has already are replaced. (No: create a new font file.)", Path.GetFileName(path))))
                path = null;
            if (path == null)
            {
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = Loc.T("Save the Font from the Image As"),
                    SuggestedFileName = "lettering.wfn",
                    DefaultExtension = "wfn",
                    ShowOverwritePrompt = true,
                    FileTypeChoices = new FilePickerFileType[] { new(Loc.T("WFN Fonts")) { Patterns = new[] { "*.wfn" } } },
                });
                if (file == null)
                    return;
                path = file.Path.LocalPath;
                if (ViewModel.IsGameFolder(Path.GetDirectoryName(path)!))
                {
                    await Dialogs.Message(this, Loc.T("Please choose a folder other than the game folder: files there change the game."));
                    return;
                }
                // A new font replaces whatever file had the name before
                await CutAndSave(path, addToFile: false);
                return;
            }
            await CutAndSave(path, addToFile: true);
        }

        /// <summary>Cuts the letters, lets the user check them and saves the ones kept.</summary>
        private async Task CutAndSave(string path, bool addToFile)
        {
            if (ViewModel.CutSelection(path, addToFile) is not { } cut)
                return;
            int scale = Math.Clamp(56 / Math.Max(1, cut.Height), 1, 6);
            var preview = new GlyphPreviewWindow(cut, ViewModel.SelectionBitmap(scale));
            if (await preview.ShowAsync(this) is { } kept)
                ViewModel.SaveCut(path, addToFile, kept);
            else
                ViewModel.StatusText = Loc.T("The font was not saved.");
        }

        /// <summary>Opens the selected font file in the font editor; when that closes, the font is read again.</summary>
        private void EditFont()
        {
            if (ViewModel.SelectedFont is not { Key: var key } || !key.StartsWith("file:", StringComparison.Ordinal))
            {
                ViewModel.StatusText = Loc.T("Choose a font file first (Font File... or Font from Image...); the game's own fonts are edited in the font editor.");
                return;
            }
            string path = key[5..];
            var editor = new FontEditorViewModel();
            editor.OpenFontFiles(new[] { path });
            var window = new FontEditorWindow(editor);
            window.Closed += (s, e) => { if (File.Exists(path)) ViewModel.AddFontFiles(new[] { path }); };
            window.Show(this);
        }

        private async Task<string?> PickFolder(string title)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
            if (folders.Count == 0)
                return null;
            string folder = folders[0].Path.LocalPath;
            if (ViewModel.IsGameFolder(folder))
            {
                await Dialogs.Message(this, Loc.T("Please choose a folder other than the game folder: files there change the game."));
                return null;
            }
            return folder;
        }

        private async Task ExportSelected()
        {
            if (ViewModel.SelectedItem is not { } item)
                return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.F("Save {0} As", item.Id.Label),
                SuggestedFileName = SpriteEditorViewModel.PngName(item.Id),
                DefaultExtension = "png",
                ShowOverwritePrompt = true,
                FileTypeChoices = PngFileTypes,
            });
            if (file == null)
                return;
            string path = file.Path.LocalPath;
            if (ViewModel.IsGameFolder(Path.GetDirectoryName(path)!))
            {
                await Dialogs.Message(this, Loc.T("Please choose a folder other than the game folder: files there change the game."));
                return;
            }
            await ViewModel.ExportAsync(new[] { item.Id }, Path.GetDirectoryName(path)!, Path.GetFileName(path));
        }

        private async Task ExportList()
        {
            var numbers = ViewModel.VisibleNumbers;
            if (numbers.Count == 0)
                return;
            if (numbers.Count > 500 && !await Dialogs.YesNo(this, Loc.F("Save {0} images as PNG files? Use the filter to choose fewer.", numbers.Count)))
                return;
            string? folder = await PickFolder(Loc.F("Save {0} Images To", numbers.Count));
            if (folder == null)
                return;
            int existing = numbers.Count(n => File.Exists(Path.Combine(folder, SpriteEditorViewModel.PngName(n))));
            if (existing > 0 && !await Dialogs.YesNo(this, Loc.F("{0} file(s) already exist in this folder. Overwrite them?", existing)))
                return;
            await ViewModel.ExportAsync(numbers, folder);
        }

        private async Task ImportPng()
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Loc.T("Replace with PNG"),
                AllowMultiple = false,
                FileTypeFilter = PngFileTypes,
            });
            if (files.Count > 0)
                ViewModel.ImportPng(files[0].Path.LocalPath);
        }

        private async Task ImportFolder()
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("Load PNG Folder"), AllowMultiple = false });
            if (folders.Count > 0)
                await ViewModel.ImportFolderAsync(folders[0].Path.LocalPath);
        }

        private async Task BuildPatch()
        {
            string? folder = await PickFolder(Loc.T("Write Patch To"));
            if (folder == null)
                return;
            if (ViewModel.HasSpriteChanges && (File.Exists(Path.Combine(folder, SpriteFile.FileName)) || File.Exists(Path.Combine(folder, SpriteFile.IndexFileName)))
                && !await Dialogs.YesNo(this, Loc.T("This folder already has a sprite patch. Replace it?")))
                return;
            if (ViewModel.ChangedRoomFiles.Where(f => File.Exists(Path.Combine(folder, f))).ToList() is { Count: > 0 } rooms
                && !await Dialogs.YesNo(this, Loc.F("This folder already has {0}. Replace?", string.Join(", ", rooms))))
                return;
            await ViewModel.BuildPatchAsync(folder);
        }

        private async void OnClosing(object? sender, WindowClosingEventArgs e)
        {
            if (_closeConfirmed || !ViewModel.HasChanges || ViewModel.PatchIsCurrent)
                return;
            e.Cancel = true;
            if (await ConfirmDiscard())
            {
                _closeConfirmed = true;
                Close();
            }
        }
    }
}
