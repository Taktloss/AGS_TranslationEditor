using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AGSTools
{
    /// <summary>
    /// Where a game shows its sprites: as GUI backgrounds, button images and room objects. Words painted into
    /// pictures are mostly in such places (menus, notes, signs), so this narrows the search for text in images.
    /// Scripts can show other sprites at runtime; those are not found here.
    /// </summary>
    public static class SpriteUses
    {
        /// <summary>Uses per sprite number, e.g. "GUI gMenu: background", "GUI button btnQuit", "room22: object oNewGame".</summary>
        public static Dictionary<int, List<string>> Find(string gamePath, IProgress<string>? progress = null) =>
            FindPlaces(gamePath, progress).Uses;

        /// <summary>
        /// The uses and, for each, where the sprite is shown: on which GUI or in which room, at what position.
        /// The game data is returned too, for drawing the GUIs (<see cref="GamePreview"/>).
        /// </summary>
        public static SpritePlaces FindPlaces(string gamePath, IProgress<string>? progress = null)
        {
            GameFileSource source = GameFileSource.Open(gamePath);
            GameData game = GameDataReader.Read(source.ReadMainGameData());
            var result = new SpritePlaces(game);
            var uses = result.Uses;
            void Add(int sprite, string use, SpritePlace? place = null)
            {
                if (sprite <= 0)
                    return;
                if (!uses.TryGetValue(sprite, out List<string>? list))
                    uses[sprite] = list = new List<string>();
                if (!list.Contains(use))
                    list.Add(use);
                if (place != null)
                {
                    if (!result.Places.TryGetValue(sprite, out List<SpritePlace>? places))
                        result.Places[sprite] = places = new List<SpritePlace>();
                    places.Add(place);
                }
            }

            // Which GUI each button is on
            var buttonGui = new Dictionary<int, int>();
            for (int g = 0; g < game.Guis.Count; g++)
                foreach (var (type, index) in game.Guis[g].Controls)
                    if (type == GuiControlType.Button)
                        buttonGui.TryAdd(index, g);

            foreach (GuiImage image in game.GuiImages.Where(i => i.Role == GuiImageRole.Background))
            {
                string owner = image.Owner.Length > 0 ? image.Owner : "?";
                int gui = game.Guis.FindIndex(g => g.BackgroundSprite == image.Sprite && g.Name == image.Owner);
                Add(image.Sprite, $"GUI {owner}: background", gui >= 0 ? new SpritePlace($"GUI {owner}", Gui: gui) : null);
            }
            foreach (GuiImage image in game.GuiImages.Where(i => i.Role != GuiImageRole.Background))
            {
                string owner = image.Owner.Length > 0 ? image.Owner : "?";
                SpritePlace? place = image.Button >= 0 && buttonGui.TryGetValue(image.Button, out int gui)
                    ? new SpritePlace($"GUI {game.Guis[gui].Name}: {owner}", Gui: gui, Button: image.Button) : null;
                Add(image.Sprite, image.Role switch
                {
                    GuiImageRole.ButtonMouseOver => $"GUI button {owner} (mouse over)",
                    GuiImageRole.ButtonPushed => $"GUI button {owner} (pushed)",
                    _ => $"GUI button {owner}",
                }, place);
            }

            progress?.Report("Reading rooms...");
            foreach (var (name, read) in source.EnumerateRooms())
            {
                RoomData room;
                try
                {
                    room = RoomReader.Read(name, read(), game.TextEncoding);
                }
                catch (Exception ex) when (ex is IOException or AgsFormatException)
                {
                    continue;
                }
                string roomName = Path.GetFileNameWithoutExtension(name);
                int roomNumber = int.TryParse(roomName.AsSpan(4), out int n) && roomName.StartsWith("room", StringComparison.OrdinalIgnoreCase) ? n : -1;
                if (roomNumber >= 0)
                    result.RoomObjects[roomNumber] = room.ObjectSprites.Zip(room.ObjectPlaces, (sprite, place) => (sprite, place)).ToList();
                for (int i = 0; i < room.ObjectSprites.Count; i++)
                {
                    string objectName = i < room.ObjectNames.Count && room.ObjectNames[i].Length > 0 ? room.ObjectNames[i] : $"#{i}";
                    SpritePlace? place = roomNumber >= 0 && i < room.ObjectPlaces.Count
                        ? new SpritePlace($"{roomName}: {objectName}", Room: roomNumber, RoomObject: i) : null;
                    Add(room.ObjectSprites[i], $"{roomName}: object {objectName}", place);
                }
            }
            return result;
        }
    }

    /// <summary>Where a sprite is shown: on a GUI (as its background or on a button) or as an object of a room.</summary>
    /// <param name="Gui">Index into <see cref="GameData.Guis"/>, or -1.</param>
    /// <param name="Button">Index into <see cref="GameData.GuiButtons"/> for a button image, or -1.</param>
    /// <param name="Room">Room number for a room object, or -1.</param>
    /// <param name="RoomObject">Index of the object in the room.</param>
    public sealed record SpritePlace(string Label, int Gui = -1, int Button = -1, int Room = -1, int RoomObject = -1);

    /// <summary>Result of <see cref="SpriteUses.FindPlaces"/>.</summary>
    public sealed class SpritePlaces
    {
        internal SpritePlaces(GameData game) => Game = game;

        public GameData Game { get; }
        public Dictionary<int, List<string>> Uses { get; } = new();
        public Dictionary<int, List<SpritePlace>> Places { get; } = new();

        /// <summary>The objects of each room with their start sprite and place, in object order.</summary>
        public Dictionary<int, List<(int Sprite, RoomObjectPlace Place)>> RoomObjects { get; } = new();
    }
}
