using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AGSFontEditor.Localization;
using AGSFontEditor.Rendering;
using AGSTools;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AGSFontEditor.Views
{
    /// <summary>
    /// Shows the letters cut from an image before they are saved: each one can be renamed (when the
    /// cutter assigned it to the wrong letter) or left out.
    /// </summary>
    public sealed class GlyphPreviewWindow : Window
    {
        private GlyphCutter.CutResult _cut;
        private readonly int _scale;
        private readonly List<(TextBox Text, CheckBox Use)> _rows = new();
        private readonly List<Image> _images = new();
        private readonly TextBlock _note;
        private readonly Button _save;
        private GlyphCutter.CutResult? _result;

        public GlyphPreviewWindow(GlyphCutter.CutResult cut, Bitmap? selection)
        {
            _cut = cut;
            Title = Loc.T("Check the Letters");
            Width = 860;
            Height = 660;
            MinWidth = 420;
            MinHeight = 300;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            this.Bind(BackgroundProperty, this.GetResourceObservable("Th.Bg"));

            _scale = Math.Clamp(56 / Math.Max(1, cut.Height), 1, 6);

            var panel = new DockPanel { Margin = new Thickness(20) };

            var top = new StackPanel { Spacing = 10 };
            top.Children.Add(new TextBlock
            {
                Text = Loc.T("These letters were cut from the selection. Correct a letter that got the wrong name, or untick one that is cut badly; it is not saved then. A letter that is there twice is ticked once: tick the better one."),
                TextWrapping = TextWrapping.Wrap,
            });
            if (Enumerable.Range(0, cut.Glyphs.Count).Any(cut.CanMoveBorder))
                top.Children.Add(new TextBlock
                {
                    Text = Loc.T("Letters with a colored frame touched in the image and were split by guessing. If the split is off, move it with ◂ ▸ between them."),
                    TextWrapping = TextWrapping.Wrap,
                });
            if (selection != null)
            {
                top.Children.Add(new ScrollViewer
                {
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = new Image { Source = selection, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left },
                });
            }
            DockPanel.SetDock(top, Dock.Top);
            panel.Children.Add(top);

            var bottom = new StackPanel { Spacing = 10, Margin = new Thickness(0, 12, 0, 0) };
            _note = new TextBlock { TextWrapping = TextWrapping.Wrap };
            _note.Bind(TextBlock.ForegroundProperty, _note.GetResourceObservable("Th.WarningText"));
            bottom.Children.Add(_note);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
            _save = new Button { Name = "BtnSaveLetters", Content = Loc.T("Save"), MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "primary" } };
            var cancel = new Button { Content = Loc.T("Cancel"), MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            _save.Click += (s, e) => { _result = Result(); Close(); };
            cancel.Click += (s, e) => Close();
            buttons.Children.Add(_save);
            buttons.Children.Add(cancel);
            bottom.Children.Add(buttons);
            DockPanel.SetDock(bottom, Dock.Bottom);
            panel.Children.Add(bottom);

            var letters = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            for (int i = 0; i < cut.Glyphs.Count; i++)
            {
                bool split = cut.CanMoveBorder(i) || cut.CanMoveBorder(i - 1);
                letters.Children.Add(Card(cut.Glyphs[i], split));
                if (cut.CanMoveBorder(i))
                    letters.Children.Add(BorderButtons(i));
            }
            panel.Children.Add(new ScrollViewer { Content = letters });

            Content = panel;
            Update();
        }

        private Bitmap Draw(WfnGlyph glyph)
        {
            var canvas = new PixelCanvas(glyph.Width + 2, glyph.Height + 2, TextPreview.Background);
            // A thin line under the letters shows where they stand
            canvas.FillRect(0, _cut.Baseline + 2, canvas.Width, 1, TextPreview.WrapMark);
            canvas.DrawGlyph(glyph, 1, 1, TextPreview.Ink);
            return canvas.ToBitmap(_scale);
        }

        /// <summary>◂ ▸ between two letters that were split: moves their border a pixel.</summary>
        private Control BorderButtons(int index)
        {
            Button Arrow(string text, int delta, string tip)
            {
                var b = new Button { Content = text, Padding = new Thickness(10, 4), FontSize = 14, MinWidth = 36, HorizontalContentAlignment = HorizontalAlignment.Center };
                ToolTip.SetTip(b, tip);
                b.Click += (s, e) => MoveBorder(index, delta);
                return b;
            }
            var stack = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 8) };
            stack.Children.Add(Arrow("◂", -1, Loc.T("Move the border between these letters one pixel to the left")));
            stack.Children.Add(Arrow("▸", 1, Loc.T("Move the border between these letters one pixel to the right")));
            return stack;
        }

        /// <summary>Cuts two neighbors again with their border moved; nothing happens if one would be empty.</summary>
        internal void MoveBorder(int index, int delta)
        {
            if (_cut.MoveBorder(index, delta) is not { } moved)
                return;
            _cut = moved;
            _images[index].Source = Draw(moved.Glyphs[index].Glyph);
            _images[index + 1].Source = Draw(moved.Glyphs[index + 1].Glyph);
        }

        private Control Card(GlyphCutter.CutGlyph g, bool split)
        {
            var text = new TextBox { Text = g.Text, MaxLength = 2, Width = 52, HorizontalContentAlignment = HorizontalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            // A letter that came before already is unticked: pick the better one
            bool first = !_rows.Any(r => r.Text.Text == g.Text);
            var use = new CheckBox { Content = Loc.T("Use"), IsChecked = first, HorizontalAlignment = HorizontalAlignment.Center };
            text.TextChanged += (s, e) => Update();
            use.IsCheckedChanged += (s, e) => Update();
            _rows.Add((text, use));

            var stack = new StackPanel { Spacing = 6 };
            var image = new Image { Source = Draw(g.Glyph), Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center, MinHeight = 24 };
            _images.Add(image);
            stack.Children.Add(image);
            stack.Children.Add(text);
            stack.Children.Add(use);
            var border = new Border
            {
                Child = stack,
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 8, 8),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(split ? 2 : 1),
                MinWidth = 72,
            };
            border.Bind(Border.BackgroundProperty, border.GetResourceObservable("Th.Panel"));
            border.Bind(Border.BorderBrushProperty, border.GetResourceObservable(split ? "Th.Accent" : "Th.Border"));
            return border;
        }

        private IEnumerable<(string Text, GlyphCutter.CutGlyph Glyph)> Used() =>
            _rows.Select((r, i) => (Text: r.Text.Text?.Trim() ?? "", Use: r.Use.IsChecked == true, Glyph: _cut.Glyphs[i]))
                 .Where(r => r.Use && r.Text.Length > 0)
                 .Select(r => (r.Text, r.Glyph));

        private void Update()
        {
            var used = Used().ToList();
            var twice = used.GroupBy(u => u.Text, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            var notes = new List<string>();
            if (twice.Count > 0)
                notes.Add(Loc.F("Used more than once: {0}. Only the first one is kept; untick the others.", string.Join(" ", twice)));
            if (_rows.Any(r => r.Use.IsChecked == true && string.IsNullOrWhiteSpace(r.Text.Text)))
                notes.Add(Loc.T("Letters with an empty field are left out."));
            _note.Text = string.Join(" ", notes);
            _note.IsVisible = notes.Count > 0;
            _save.IsEnabled = used.Count > 0;
        }

        /// <summary>The ticked letters with their (corrected) names.</summary>
        private GlyphCutter.CutResult Result() =>
            _cut with { Glyphs = Used().Select(u => u.Glyph with { Text = u.Text }).ToList() };

        /// <summary>Shows the dialog; the letters to save, or null if it was cancelled.</summary>
        public async Task<GlyphCutter.CutResult?> ShowAsync(Window owner)
        {
            await ShowDialog(owner);
            return _result;
        }

        /// <summary>For tests: the letter fields and their tick boxes in order.</summary>
        internal IReadOnlyList<(TextBox Text, CheckBox Use)> Rows => _rows;

        /// <summary>For tests: the warning under the letters.</summary>
        internal TextBlock Note => _note;

        /// <summary>For tests: what Save would return.</summary>
        internal GlyphCutter.CutResult PreviewResult() => Result();
    }
}
