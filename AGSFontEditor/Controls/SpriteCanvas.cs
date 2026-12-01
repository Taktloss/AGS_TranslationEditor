using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AGSFontEditor.Controls
{
    /// <summary>
    /// Shows a sprite zoomed by whole pixels on a checkerboard (for transparency). Dragging with the left
    /// button selects a rectangle; dragging inside the selection (or the arrow keys, with Shift by 10) moves
    /// it, Shift+drag always starts a new one; Ctrl+click picks the color of a pixel.
    /// </summary>
    public class SpriteCanvas : Control
    {
        public static readonly StyledProperty<Bitmap?> SourceProperty =
            AvaloniaProperty.Register<SpriteCanvas, Bitmap?>(nameof(Source));

        public static readonly StyledProperty<int> ZoomProperty =
            AvaloniaProperty.Register<SpriteCanvas, int>(nameof(Zoom), 1);

        public static readonly StyledProperty<PixelRect?> SelectionProperty =
            AvaloniaProperty.Register<SpriteCanvas, PixelRect?>(nameof(Selection), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

        /// <summary>A rectangle to point out (where the sprite is in a game preview); not editable.</summary>
        public static readonly StyledProperty<PixelRect?> HighlightProperty =
            AvaloniaProperty.Register<SpriteCanvas, PixelRect?>(nameof(Highlight));

        private static readonly IBrush Light = new SolidColorBrush(Color.Parse("#5A5A5A"));
        private static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#444444"));
        private static readonly IPen SelectionPen = new Pen(Brushes.White, 1, new DashStyle(new double[] { 4, 4 }, 0));
        private static readonly IPen SelectionShadow = new Pen(Brushes.Black, 1);
        private static readonly IPen HighlightPen = new Pen(new SolidColorBrush(Color.Parse("#FFB000")), 2);
        private static readonly IPen BorderPen = new Pen(new SolidColorBrush(Color.Parse("#007ACC")), 1);

        private PixelPoint? _dragStart;
        /// <summary>While moving the selection: where the pointer was pressed and the selection then.</summary>
        private (PixelPoint Pointer, PixelRect Selection)? _moveStart;
        private Cursor? _moveCursor;

        static SpriteCanvas()
        {
            FocusableProperty.OverrideDefaultValue<SpriteCanvas>(true);
            AffectsRender<SpriteCanvas>(SourceProperty, ZoomProperty, SelectionProperty, HighlightProperty);
            AffectsMeasure<SpriteCanvas>(SourceProperty, ZoomProperty);
        }

        public Bitmap? Source
        {
            get => GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        public int Zoom
        {
            get => GetValue(ZoomProperty);
            set => SetValue(ZoomProperty, value);
        }

        /// <summary>The selected rectangle in sprite pixels; null for none.</summary>
        public PixelRect? Selection
        {
            get => GetValue(SelectionProperty);
            set => SetValue(SelectionProperty, value);
        }

        public PixelRect? Highlight
        {
            get => GetValue(HighlightProperty);
            set => SetValue(HighlightProperty, value);
        }

        /// <summary>Raised by Ctrl+click with the pixel position.</summary>
        public event EventHandler<PixelPoint>? ColorPicked;

        /// <summary>Raised when the selection was moved (by dragging or the arrow keys), with where it was before.</summary>
        public event EventHandler<PixelRect>? SelectionMoved;

        private int Scale => Math.Max(1, Zoom);

        protected override Size MeasureOverride(Size availableSize) =>
            Source == null ? default : new Size(Source.PixelSize.Width * Scale, Source.PixelSize.Height * Scale);

        public override void Render(DrawingContext context)
        {
            if (Source is not { } source)
                return;
            int w = source.PixelSize.Width * Scale, h = source.PixelSize.Height * Scale;
            const int Cell = 8;
            context.FillRectangle(Light, new Rect(0, 0, w, h));
            for (int y = 0; y < h; y += Cell)
                for (int x = (y / Cell % 2) * Cell; x < w; x += Cell * 2)
                    context.FillRectangle(Dark, new Rect(x, y, Math.Min(Cell, w - x), Math.Min(Cell, h - y)));
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                context.DrawImage(source, new Rect(0, 0, source.PixelSize.Width, source.PixelSize.Height), new Rect(0, 0, w, h));
            context.DrawRectangle(BorderPen, new Rect(-0.5, -0.5, w + 1, h + 1));
            if (Highlight is { } hl && hl.Width > 0 && hl.Height > 0)
            {
                context.DrawRectangle(SelectionShadow, new Rect(hl.X * Scale - 2.5, hl.Y * Scale - 2.5, hl.Width * Scale + 5, hl.Height * Scale + 5));
                context.DrawRectangle(HighlightPen, new Rect(hl.X * Scale - 1, hl.Y * Scale - 1, hl.Width * Scale + 2, hl.Height * Scale + 2));
            }
            if (Selection is { } sel && sel.Width > 0 && sel.Height > 0)
            {
                var r = new Rect(sel.X * Scale + 0.5, sel.Y * Scale + 0.5, sel.Width * Scale - 1, sel.Height * Scale - 1);
                context.DrawRectangle(SelectionShadow, r);
                context.DrawRectangle(SelectionPen, r);
            }
        }

        private PixelPoint? PixelAt(Point p)
        {
            if (Source is not { } source)
                return null;
            int x = Math.Clamp((int)Math.Floor(p.X / Scale), 0, source.PixelSize.Width - 1);
            int y = Math.Clamp((int)Math.Floor(p.Y / Scale), 0, source.PixelSize.Height - 1);
            return new PixelPoint(x, y);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            PointerPoint point = e.GetCurrentPoint(this);
            if (PixelAt(point.Position) is not { } pixel)
                return;
            if (point.Properties.IsRightButtonPressed)
            {
                Selection = null;
                return;
            }
            if (!point.Properties.IsLeftButtonPressed)
                return;
            Focus();
            if ((e.KeyModifiers & KeyModifiers.Control) != 0)
            {
                ColorPicked?.Invoke(this, pixel);
                return;
            }
            if (Selection is { } sel && (e.KeyModifiers & KeyModifiers.Shift) == 0 && sel.Contains(pixel))
            {
                _moveStart = (pixel, sel);
                e.Pointer.Capture(this);
                return;
            }
            _dragStart = pixel;
            Selection = new PixelRect(pixel.X, pixel.Y, 1, 1);
            e.Pointer.Capture(this);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            PixelPoint? at = PixelAt(e.GetPosition(this));
            Cursor = _moveStart != null || (_dragStart == null && at is { } p && Selection is { } s && s.Contains(p))
                ? _moveCursor ??= new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
            if (_moveStart is { } move && at is { } to)
            {
                Selection = MovedBy(move.Selection, to.X - move.Pointer.X, to.Y - move.Pointer.Y);
                return;
            }
            if (_dragStart is not { } start || at is not { } pixel)
                return;
            int x0 = Math.Min(start.X, pixel.X), y0 = Math.Min(start.Y, pixel.Y);
            Selection = new PixelRect(x0, y0, Math.Abs(pixel.X - start.X) + 1, Math.Abs(pixel.Y - start.Y) + 1);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _dragStart = null;
            if (_moveStart is { } move)
            {
                _moveStart = null;
                if (Selection is { } now && now != move.Selection)
                    SelectionMoved?.Invoke(this, move.Selection);
            }
            e.Pointer.Capture(null);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Selection is not { } sel)
                return;
            int step = (e.KeyModifiers & KeyModifiers.Shift) != 0 ? 10 : 1;
            (int dx, int dy) = e.Key switch
            {
                Key.Left => (-step, 0),
                Key.Right => (step, 0),
                Key.Up => (0, -step),
                Key.Down => (0, step),
                _ => (0, 0),
            };
            if (dx == 0 && dy == 0)
                return;
            PixelRect moved = MovedBy(sel, dx, dy);
            e.Handled = true;
            if (moved == sel)
                return;
            Selection = moved;
            SelectionMoved?.Invoke(this, sel);
        }

        /// <summary>The rectangle moved, kept inside the image.</summary>
        private PixelRect MovedBy(PixelRect r, int dx, int dy)
        {
            if (Source is not { } source)
                return r;
            int x = Math.Clamp(r.X + dx, 0, Math.Max(0, source.PixelSize.Width - r.Width));
            int y = Math.Clamp(r.Y + dy, 0, Math.Max(0, source.PixelSize.Height - r.Height));
            return new PixelRect(x, y, r.Width, r.Height);
        }
    }
}
