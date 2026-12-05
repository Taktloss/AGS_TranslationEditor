using System.Collections.Generic;

namespace AGSTools
{
    /// <summary>
    /// Reads GUI data (Common/gui/*.cpp). Control texts with their size and font are kept, and the sprites
    /// used as GUI backgrounds and button images.
    /// </summary>
    internal sealed class GuiReader
    {
        // kGuiVersion_* (Common/gui/guidefines.h)
        private const int V214 = 100;
        private const int V222 = 101;
        private const int V230 = 102;
        private const int Unkn104 = 104;
        private const int Unkn106 = 106;
        private const int Unkn107 = 107;
        private const int Unkn108 = 108;
        private const int Unkn109 = 109;
        private const int V272a = 111;
        private const int V272b = 112;
        private const int V272c = 113;
        private const int V272d = 114;
        private const int V340 = 118;
        private const int V350 = 119;

        private const int LegacyMaxObjsOnGui = 30;
        private const int ListBoxSvgIndexFlag = 0x04;

        private readonly AgsReader _r;
        private readonly int _version;
        private readonly List<GuiImage> _images;
        private readonly List<GuiLayout> _guis;
        private readonly List<GuiButtonLayout> _buttons;

        public GuiReader(AgsReader reader, int version, List<GuiImage>? images = null,
            List<GuiLayout>? guis = null, List<GuiButtonLayout>? buttons = null)
        {
            _r = reader;
            _version = version;
            _images = images ?? new List<GuiImage>();
            _guis = guis ?? new List<GuiLayout>();
            _buttons = buttons ?? new List<GuiButtonLayout>();
        }

        private void AddImage(int sprite, string owner, GuiImageRole role, int button = -1)
        {
            if (sprite > 0)
                _images.Add(new GuiImage(sprite, owner, role, button));
        }

        private bool Legacy => _version < V350;

        public void ReadGuiMain()
        {
            if (Legacy)
                _r.Skip(4); // text window flags

            string name;
            if (_version < V340)
            {
                name = _r.ReadFixedString(16);
                _r.Skip(20); // OnClick handler
            }
            else
            {
                name = _r.ReadPrefixedString();
                _r.ReadPrefixedString();
            }
            int x = _r.ReadInt32(), y = _r.ReadInt32(), width = _r.ReadInt32(), height = _r.ReadInt32();
            if (Legacy)
                _r.ReadInt32(); // focused control
            int controlCount = _r.ReadCount("GUI control", 100_000);
            _r.Skip(2 * 4); // popup style, popup y
            int backgroundColor = _r.ReadInt32();
            int backgroundSprite = _r.ReadInt32();
            AddImage(backgroundSprite, name, GuiImageRole.Background);
            _r.ReadInt32(); // foreground color
            if (Legacy)
                _r.Skip(5 * 4); // runtime mouse state
            _r.Skip(5 * 4); // flags, transparency, z-order, id, padding
            if (Legacy)
            {
                _r.Skip(5 * 4); // reserved
                _r.ReadInt32(); // visibility
            }
            if (_version < V340)
                _r.Skip(LegacyMaxObjsOnGui * 4); // unused pointers
            var controls = new List<(GuiControlType, int)>(controlCount);
            for (int i = 0; i < controlCount; i++)
            {
                int reference = _r.ReadInt32(); // type << 16 | index
                controls.Add(((GuiControlType)(reference >> 16), reference & 0xFFFF));
            }
            _guis.Add(new GuiLayout(name, x, y, width, height, backgroundColor, backgroundSprite, controls));
            if (_version < V340 && controlCount < LegacyMaxObjsOnGui)
                _r.Skip((LegacyMaxObjsOnGui - controlCount) * 4L);
        }

        public void ReadControls(List<GuiText> texts)
        {
            int buttons = _r.ReadCount("GUI button", 100_000);
            for (int i = 0; i < buttons; i++)
                ReadButton(texts);

            int labels = _r.ReadCount("GUI label", 100_000);
            for (int i = 0; i < labels; i++)
                ReadLabel(texts);

            int invWindows = _r.ReadCount("GUI inventory window", 100_000);
            for (int i = 0; i < invWindows; i++)
            {
                ReadControlBase();
                if (_version >= Unkn109)
                    _r.Skip((Legacy ? 4 : 3) * 4);
            }

            if (_version >= V214)
            {
                int sliders = _r.ReadCount("GUI slider", 100_000);
                for (int i = 0; i < sliders; i++)
                {
                    ReadControlBase();
                    _r.Skip(3 * 4); // min, max, value
                    if (Legacy)
                        _r.ReadInt32();
                    if (_version >= Unkn104)
                        _r.Skip(3 * 4);
                }
            }
            if (_version >= V222)
            {
                int textBoxes = _r.ReadCount("GUI text box", 100_000);
                for (int i = 0; i < textBoxes; i++)
                {
                    var control = ReadControlBase();
                    string text = Legacy ? _r.ReadFixedString(200) : _r.ReadPrefixedString();
                    int font = _r.ReadInt32();
                    _r.Skip(2 * 4); // color, flags
                    Add(texts, GuiTextKind.TextBox, control, text, font);
                }
            }
            if (_version >= V230)
            {
                int listBoxes = _r.ReadCount("GUI list box", 100_000);
                for (int i = 0; i < listBoxes; i++)
                    ReadListBox(texts);
            }
        }

        /// <summary>The text the AGS editor gives a new button.</summary>
        internal const string UnnamedButtonText = "New Button";

        private void ReadButton(List<GuiText> texts)
        {
            var control = ReadControlBase();
            int image = _r.ReadInt32();
            int index = _buttons.Count;
            _buttons.Add(new GuiButtonLayout(control.Name, control.X, control.Y, control.Width, control.Height, image));
            AddImage(image, control.Name, GuiImageRole.Button, index);
            AddImage(_r.ReadInt32(), control.Name, GuiImageRole.ButtonMouseOver, index);
            AddImage(_r.ReadInt32(), control.Name, GuiImageRole.ButtonPushed, index);
            if (Legacy)
                _r.Skip(3 * 4); // runtime state
            int font = _r.ReadInt32();
            _r.Skip(5 * 4); // text color, click actions and data
            string text = Legacy ? _r.ReadFixedString(50) : _r.ReadPrefixedString();
            if (_version >= V272a)
                _r.Skip((Legacy ? 2 : 1) * 4); // alignment (+ reserved)
            // The engine never draws the editor's default "New Button" on a button with an image
            // (GUIButton::_unnamed), so there is nothing to translate
            if (!(image > 0 && text == UnnamedButtonText))
                Add(texts, GuiTextKind.Button, control, text, font);
        }

        private void ReadLabel(List<GuiText> texts)
        {
            var control = ReadControlBase();
            string text = _version < V272c ? _r.ReadFixedString(200) : _r.ReadPrefixedString();
            int font = _r.ReadInt32();
            _r.Skip(2 * 4); // color, alignment
            Add(texts, GuiTextKind.Label, control, text, font);
        }

        private void ReadListBox(List<GuiText> texts)
        {
            var control = ReadControlBase();
            int itemCount = _r.ReadCount("list box item", 1_000_000);
            if (Legacy)
                _r.Skip(6 * 4); // runtime state
            int font = _r.ReadInt32();
            _r.Skip(2 * 4); // colors
            int flags = _r.ReadInt32();
            if (_version >= V272b)
                _r.Skip((Legacy ? 2 : 1) * 4);
            if (_version >= Unkn107)
                _r.ReadInt32(); // selected background color
            for (int i = 0; i < itemCount; i++)
                Add(texts, GuiTextKind.ListBoxItem, control, _r.ReadCString(), font);
            if (_version >= V272d && Legacy && (flags & ListBoxSvgIndexFlag) != 0)
                _r.Skip(itemCount * 2L);
        }

        /// <summary>Reads the common GUIObject fields and returns the control's script name, place and size.</summary>
        private (string Name, int X, int Y, int Width, int Height) ReadControlBase()
        {
            _r.ReadInt32(); // flags
            int x = _r.ReadInt32();
            int y = _r.ReadInt32();
            int width = _r.ReadInt32();
            int height = _r.ReadInt32();
            _r.ReadInt32(); // z-order
            if (Legacy)
                _r.ReadInt32(); // activated
            string name = _version >= Unkn106 ? _r.ReadCString() : "";
            if (_version >= Unkn108)
            {
                int handlers = _r.ReadCount("GUI event handler", 1000);
                for (int i = 0; i < handlers; i++)
                    _r.ReadCString();
            }
            return (name, x, y, width, height);
        }

        private static void Add(List<GuiText> texts, GuiTextKind kind, (string Name, int X, int Y, int Width, int Height) control, string text, int font)
        {
            if (!string.IsNullOrWhiteSpace(text))
                texts.Add(new GuiText(kind, control.Name, text, control.Width, control.Height, font));
        }
    }
}
