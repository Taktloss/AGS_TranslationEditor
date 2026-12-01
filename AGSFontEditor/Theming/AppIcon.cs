using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;

namespace AGSFontEditor.Theming
{
    /// <summary>Gives every window of the program the program icon (title bar, task bar, window switcher).</summary>
    public static class AppIcon
    {
        private static WindowIcon? _icon;
        private static bool _registered;

        /// <summary>The icon, read once from the resources.</summary>
        public static WindowIcon Icon =>
            _icon ??= new WindowIcon(AssetLoader.Open(new Uri("avares://AGSFontEditor/Assets/app-icon.png")));

        /// <summary>Call once at start: windows that do not set an icon of their own get this one when they load.</summary>
        public static void Register()
        {
            if (_registered)
                return;
            _registered = true;
            Control.LoadedEvent.AddClassHandler<Window>((window, _) => window.Icon ??= Icon, RoutingStrategies.Direct);
        }
    }
}
