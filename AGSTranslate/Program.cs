using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AGSTools;
using TranslationApi;

namespace AGSTranslate
{
    class Program
    {
        private const int ExitOk = 0;
        private const int ExitUsage = 1;
        private const int ExitError = 2;
        private const string Utf8Option = "--utf8";
        private const string EightBitOption = "--8bit";
        private const string ContextOption = "--context";

        /// <summary>Set by <c>--utf8</c> or <c>--8bit</c>: the encoding of the written TRS/TRA, regardless of the source's encoding.</summary>
        private static string? _forcedEncoding;

        /// <summary>Set by <c>--context</c>: extract and merge also write the context file next to the TRS.</summary>
        private static bool _writeContext;

        static int Main(string[] args)
        {
            bool utf8 = args.Any(a => a.Equals(Utf8Option, StringComparison.OrdinalIgnoreCase));
            bool eightBit = args.Any(a => a.Equals(EightBitOption, StringComparison.OrdinalIgnoreCase));
            if (utf8 && eightBit)
            {
                Console.Error.WriteLine($"Error: {Utf8Option} and {EightBitOption} cannot be combined.");
                return ExitUsage;
            }
            _forcedEncoding = utf8 ? "UTF-8" : eightBit ? "ASCII" : null;
            _writeContext = args.Any(a => a.Equals(ContextOption, StringComparison.OrdinalIgnoreCase));
            args = args.Where(a => !a.Equals(Utf8Option, StringComparison.OrdinalIgnoreCase)
                && !a.Equals(EightBitOption, StringComparison.OrdinalIgnoreCase)
                && !a.Equals(ContextOption, StringComparison.OrdinalIgnoreCase)).ToArray();
            try
            {
                string command = args.Length > 0 ? args[0].ToLowerInvariant() : "";
                return command switch
                {
                    "mcp" when args.Length == 1 => RunMcp(),
                    "info" when args.Length == 2 => Info(args[1]),
                    "extract" when args.Length is 2 or 3 => Extract(args[1], args.Length == 3 ? args[2] : Path.ChangeExtension(args[1], ".trs")),
                    "trs2tra" when args.Length == 4 => TrsToTra(args[1], args[2], args[3]),
                    "tra2trs" when args.Length is 3 or 4 => TraToTrs(args[1], args[2], args.Length == 4 ? args[3] : null),
                    "merge" when args.Length == 4 => Merge(args[1], args[2], args[3]),
                    "fonts" when args.Length is 2 or 3 => Fonts(args[1], args.Length == 3 ? args[2] : null),
                    "sprites" when args.Length >= 2 => Sprites(args[1], args.Skip(2).ToList()),
                    "spritepatch" when args.Length == 4 => SpritePatch(args[1], args[2], args[3]),
                    "rooms" when args.Length >= 2 => Rooms(args[1], args.Skip(2).ToList()),
                    "check" when args.Length >= 3 => Check(args[1], args[2], args.Skip(3).ToList()),
                    "install" when args.Length >= 3 => Install(args[1], args[2], args.Skip(3).ToList()),
                    "uninstall" when args.Length == 2 => Uninstall(args[1]),
                    "pack" when args.Length >= 4 => Pack(args[1], args[2], args[3], args.Skip(4).ToList()),
                    "translate" when args.Length >= 3 => Translate(args[1], args[2], args.Skip(3).ToList()),
                    _ when args.Length == 3 && File.Exists(args[0]) => LegacyConvert(args[0], args[1], args[2]),
                    _ => ShowHelp(),
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return ExitError;
            }
        }

        /// <summary>Runs as an MCP server on stdin/stdout; messages for people go to stderr.</summary>
        static int RunMcp()
        {
            var utf8 = new System.Text.UTF8Encoding(false);
            using var input = new StreamReader(Console.OpenStandardInput(), utf8);
            using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = false };
            // Library code must not write to stdout: that is the protocol channel
            Console.SetOut(Console.Error);
            Console.Error.WriteLine($"AGSTranslate MCP server ready ({McpServer.ServerName}).");
            new McpServer().Run(input, output);
            return ExitOk;
        }

        static int Info(string gameFile)
        {
            GameInfo info = RequireGameInfo(gameFile);
            Console.WriteLine($"Title:       {info.GameTitle}");
            Console.WriteLine($"Game ID:     {info.UniqueId}");
            Console.WriteLine($"AGS version: {info.Version}");
            if (info.Width > 0)
                Console.WriteLine($"Resolution:  {info.Width}x{info.Height}");
            Console.WriteLine($"Encoding:    {(info.IsUnicode ? "UTF-8" : $"8-bit, codepage {(info.TextCodepage > 0 ? info.TextCodepage : AgsTextEncoding.DefaultAnsiCodepage)}")}");
            if (!string.Equals(Path.GetFullPath(info.DataPath), Path.GetFullPath(gameFile), StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"Game data:   {info.DataPath}");
            return ExitOk;
        }

        static int Extract(string gameFile, string outFile)
        {
            Console.WriteLine($"Extracting texts from: {gameFile}");
            ExtractionResult result = TextExtractor.Extract(gameFile, null, new Progress<string>(Console.Error.WriteLine));
            TranslationDocument doc = result.ToTranslationDocument();
            ApplyEncodingOption(doc.Options);
            IReadOnlyList<string> writeWarnings = TrsFile.Write(outFile, doc);

            if (result.Game != null)
                Console.WriteLine($"Game: {result.Game.Title} (AGS {result.Game.EngineVersion}), {result.RoomCount} rooms");
            foreach (var group in result.Texts.GroupBy(t => t.Source))
                Console.WriteLine($"  {group.Key,-14} {group.Count(),6}");
            PrintWarnings(result.Warnings.Concat(writeWarnings).Concat(EncodingAdvice.Check(doc, result.Game?.EngineVersion, result.Game?.IsUnicode ?? false)));
            Console.WriteLine($"{result.Texts.Count} texts → {outFile}");
            WriteContext(result, outFile);
            return ExitOk;
        }

        static int TrsToTra(string gameFile, string trsFile, string traFile)
        {
            GameInfo info = RequireGameInfo(gameFile);
            Console.WriteLine($"Game: {info.GameTitle}  ID: {info.UniqueId}  AGS {info.Version}");

            TranslationDocument doc = TrsFile.Read(trsFile, AnsiCodepage(info));
            PrintWarnings(doc.ReadWarnings);
            ApplyGame(doc.Options, info);
            ApplyEncodingOption(doc.Options);
            int translated = doc.Entries.Count(p => !string.IsNullOrWhiteSpace(p.Value));
            Console.WriteLine($"Entries in TRS: {doc.Entries.Count} (translated: {translated})");

            PrintWarnings(TraFile.Write(traFile, doc).Concat(EncodingAdvice.Check(doc, info.Version, info.IsUnicode)).Concat(FontCoverage.CheckGame(doc, gameFile)));
            Console.WriteLine($"Done → {traFile} ({(doc.Options.IsUtf8 ? "UTF-8" : "8-bit")})");
            return ExitOk;
        }

        static int TraToTrs(string traFile, string trsFile, string? gameFile)
        {
            GameInfo? info = gameFile != null ? RequireGameInfo(gameFile) : null;
            TranslationDocument doc = TraFile.Read(traFile, info != null ? AnsiCodepage(info) : AgsTextEncoding.DefaultAnsiCodepage);
            Console.WriteLine($"Entries in TRA: {doc.Entries.Count}" + (doc.Options.GameName.Length > 0 ? $" (for \"{doc.Options.GameName}\")" : ""));
            ApplyEncodingOption(doc.Options);

            PrintWarnings(TrsFile.Write(trsFile, doc));
            Console.WriteLine($"Done → {trsFile}");
            return ExitOk;
        }

        static int Merge(string gameFile, string translationFile, string outFile)
        {
            ExtractionResult extraction = TextExtractor.Extract(gameFile, null, new Progress<string>(Console.Error.WriteLine));
            int codepage = extraction.Game is { IsUnicode: false, TextCodepage: > 0 } g ? g.TextCodepage : AgsTextEncoding.DefaultAnsiCodepage;
            TranslationDocument existing = Path.GetExtension(translationFile).Equals(".tra", StringComparison.OrdinalIgnoreCase)
                ? TraFile.Read(translationFile, codepage)
                : TrsFile.Read(translationFile, codepage);
            PrintWarnings(existing.ReadWarnings);

            MergeResult merge = TranslationMerger.Merge(extraction.ToTranslationDocument(), existing);
            ApplyEncodingOption(merge.Document.Options);
            PrintWarnings(extraction.Warnings.Concat(TrsFile.Write(outFile, merge.Document)));

            Console.WriteLine($"{extraction.Texts.Count} texts in the game");
            Console.WriteLine($"  unchanged:          {merge.ExactCount,6}");
            Console.WriteLine($"  similar (spaces/&N):{merge.SimilarCount,6}");
            Console.WriteLine($"  untranslated:       {merge.NewCount,6}");
            Console.WriteLine($"  obsolete (kept):    {merge.Obsolete.Count,6}");
            Console.WriteLine($"Done → {outFile}");
            WriteContext(extraction, outFile);
            return ExitOk;
        }

        /// <summary>With --context: writes who says each text and where it comes from next to the TRS.</summary>
        static void WriteContext(ExtractionResult extraction, string trsFile)
        {
            if (!_writeContext)
                return;
            var origins = TextContext.FromExtraction(extraction);
            string path = TextContext.PathFor(trsFile);
            TextContext.Write(path, origins);
            int spoken = origins.Values.Count(o => o.Speaker != null && o.Speaker != TextContext.Narration);
            Console.WriteLine($"Context → {path} ({spoken} texts with speaker)");
        }

        static int Fonts(string gameFile, string? outDir)
        {
            List<GameFont> fonts = GameFonts.Load(gameFile);
            if (fonts.Count == 0)
            {
                Console.Error.WriteLine("No fonts found.");
                return ExitError;
            }
            Console.WriteLine($"{"#",3}  {"File",-14} {"Kind",-4} {"Origin",-7} {"Size",4} {"Outline",-7} {"Chars",5}  Name");
            foreach (GameFont font in fonts)
            {
                string outline = font.Info?.Outline switch
                {
                    null => "",
                    FontInfo.NoOutline => "none",
                    FontInfo.AutoOutline => "auto",
                    int n => $"font {n}",
                };
                int chars = font.Wfn?.Glyphs.Count(g => g is { IsEmpty: false }) ?? font.Ttf?.CodePoints.Count ?? 0;
                string name = font.Error != null ? $"ERROR: {font.Error}" : font.Ttf?.Name ?? "";
                Console.WriteLine($"{font.Number,3}  {font.FileName,-14} {font.Kind.ToString().ToUpperInvariant(),-4} "
                    + $"{(font.Origin == FontOrigin.Package ? "package" : "folder"),-7} {font.Info?.Size.ToString() ?? "",4} {outline,-7} {chars,5}  {name}");
                foreach (string problem in font.Wfn?.Problems.Take(3) ?? Enumerable.Empty<string>())
                    Console.WriteLine($"{"",5}{problem}");
            }

            if (outDir == null)
                return ExitOk;
            // Packaged fonts copied into the game folder would override the game's own fonts
            string gameDir = Path.GetDirectoryName(Path.GetFullPath(gameFile)) ?? "";
            if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(outDir)), gameDir, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Error: choose an output folder other than the game folder.");
                return ExitError;
            }
            List<string> written = GameFonts.Export(fonts, outDir, overwrite: true);
            Console.WriteLine($"{written.Count} font files → {outDir}");
            return ExitOk;
        }

        /// <summary>Lists the sprites, or exports them as PNG files (all or a selection by number and size).</summary>
        static int Sprites(string gameFile, List<string> options)
        {
            string? outDir = null, numbers = null;
            int minWidth = 0, minHeight = 0;
            bool usedOnly = false;
            for (int i = 0; i < options.Count; i++)
            {
                switch (options[i])
                {
                    case "--numbers" when i + 1 < options.Count:
                        numbers = options[++i];
                        break;
                    case "--used":
                        usedOnly = true;
                        break;
                    case "--min" when i + 1 < options.Count:
                        string[] size = options[++i].ToLowerInvariant().Split('x');
                        if (size.Length != 2 || !int.TryParse(size[0], out minWidth) || !int.TryParse(size[1], out minHeight))
                            return ShowHelp();
                        break;
                    default:
                        if (outDir != null || options[i].StartsWith("--", StringComparison.Ordinal))
                            return ShowHelp();
                        outDir = options[i];
                        break;
                }
            }
            HashSet<int>? wanted = numbers == null ? null : ParseNumbers(numbers);
            if (numbers != null && wanted == null)
                return ShowHelp();

            using GameSprites sprites = GameSprites.Open(gameFile);
            var selected = sprites.File.Sprites
                .Where(e => (wanted == null || wanted.Contains(e.Number)) && e.Width >= minWidth && e.Height >= minHeight)
                .ToList();
            Dictionary<int, List<string>>? uses = null;
            if (usedOnly)
            {
                uses = SpriteUses.Find(gameFile);
                selected = selected.Where(e => uses.ContainsKey(e.Number)).ToList();
            }
            if (outDir == null)
            {
                Console.WriteLine($"{sprites.File.Sprites.Count()} sprites (numbers 0-{sprites.File.SlotCount - 1}), sprite file version {sprites.File.Version}");
                foreach (SpriteEntry e in selected)
                    Console.WriteLine($"{e.Number,6}  {e.Width,5}x{e.Height,-5} {e.BytesPerPixel * 8,2}-bit{(sprites.HasAlpha(e.Number) ? " alpha" : "")}"
                        + (uses != null && uses.TryGetValue(e.Number, out var u) ? "  " + string.Join("; ", u) : ""));
                return ExitOk;
            }
            string gameDir = Path.GetDirectoryName(Path.GetFullPath(gameFile)) ?? "";
            if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(outDir)), gameDir, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Error: choose an output folder other than the game folder.");
                return ExitError;
            }
            Directory.CreateDirectory(outDir);
            int failed = 0;
            foreach (SpriteEntry e in selected)
            {
                try
                {
                    Png.Write(Path.Combine(outDir, GameSprites.PngName(e.Number)), sprites.Read(e.Number));
                }
                catch (AgsFormatException ex)
                {
                    Console.Error.WriteLine($"Sprite {e.Number}: {ex.Message}");
                    failed++;
                }
            }
            Console.WriteLine($"{selected.Count - failed} sprites → {outDir}");
            return failed == 0 ? ExitOk : ExitError;
        }

        /// <summary>"1,5,10-20" → the numbers; null if the text is not such a list.</summary>
        internal static HashSet<int>? ParseNumbers(string text)
        {
            var result = new HashSet<int>();
            foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] range = part.Split('-');
                if (range.Length == 1 && int.TryParse(range[0], out int n))
                    result.Add(n);
                else if (range.Length == 2 && int.TryParse(range[0], out int a) && int.TryParse(range[1], out int b) && a <= b && b - a < 10_000_000)
                    for (int i = a; i <= b; i++)
                        result.Add(i);
                else
                    return null;
            }
            return result;
        }

        /// <summary>
        /// Builds acsprset.spr and sprindex.dat from the changed sprite PNGs in a folder, and roomN.crm files from
        /// the changed room backgrounds (roomNNN-bgN.png).
        /// </summary>
        static int SpritePatch(string gameFile, string pngFolder, string outDir)
        {
            using GameSprites sprites = GameSprites.Open(gameFile);
            GameRooms rooms = GameRooms.Open(gameFile);
            var notes = new List<string>();
            Dictionary<int, SpriteImage> changed = sprites.LoadChanged(pngFolder, notes);
            var changedRooms = rooms.LoadChanged(pngFolder, notes);
            foreach (string note in notes)
                Console.WriteLine(note);
            if (changed.Count == 0 && changedRooms.Count == 0)
            {
                Console.Error.WriteLine("No changed sprites or room backgrounds found; nothing written.");
                return ExitError;
            }
            if (changed.Count > 0)
            {
                sprites.WritePatch(changed, outDir);
                Console.WriteLine($"{changed.Count} changed sprites ({string.Join(", ", changed.Keys.Order().Take(20))}{(changed.Count > 20 ? ", ..." : "")})");
                Console.WriteLine($"Sprite patch → {Path.Combine(outDir, SpriteFile.FileName)}, {SpriteFile.IndexFileName}");
            }
            if (changedRooms.Count > 0)
            {
                List<string> files = rooms.WritePatch(changedRooms, outDir);
                Console.WriteLine($"{changedRooms.Sum(r => r.Value.Count)} changed room backgrounds → {string.Join(", ", files)} in {outDir}");
                Console.WriteLine("Room files contain the whole room (with its script); they only fit this version of the game.");
            }
            Console.WriteLine($"Install it with: AGSTranslate install <game> <file.tra> {outDir}");
            return ExitOk;
        }

        /// <summary>Lists the room backgrounds; with an output folder, exports them as roomNNN-bgN.png.</summary>
        static int Rooms(string gameFile, List<string> options)
        {
            string? outDir = null, numbers = null;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i] == "--numbers" && i + 1 < options.Count)
                    numbers = options[++i];
                else if (outDir == null && !options[i].StartsWith("--", StringComparison.Ordinal))
                    outDir = options[i];
                else
                    return ShowHelp();
            }
            HashSet<int>? wanted = numbers == null ? null : ParseNumbers(numbers);
            if (numbers != null && wanted == null)
                return ShowHelp();

            GameRooms rooms = GameRooms.Open(gameFile);
            var notes = new List<string>();
            var selected = rooms.Backgrounds(notes).Where(b => wanted == null || wanted.Contains(b.Room)).ToList();
            foreach (string note in notes)
                Console.Error.WriteLine(note);
            if (outDir == null)
            {
                Console.WriteLine($"{rooms.Rooms.Count} rooms");
                foreach (RoomBackground b in selected)
                    Console.WriteLine($"{b.Room,6}  bg{b.Frame + 1}  {b.Width,5}x{b.Height,-5} {b.BytesPerPixel * 8,2}-bit");
                return notes.Count == 0 ? ExitOk : ExitError;
            }
            string gameDir = Path.GetDirectoryName(Path.GetFullPath(gameFile)) ?? "";
            if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(outDir)), gameDir, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Error: choose an output folder other than the game folder.");
                return ExitError;
            }
            Directory.CreateDirectory(outDir);
            foreach (RoomBackground b in selected)
                Png.Write(Path.Combine(outDir, GameRooms.PngName(b.Room, b.Frame)), rooms.Read(b.Room, b.Frame));
            Console.WriteLine($"{selected.Count} room backgrounds → {outDir}");
            return notes.Count == 0 ? ExitOk : ExitError;
        }

        static int Check(string gameFile, string translationFile, List<string> options)
        {
            string? glossaryFile = null, spellLanguage = null, languageTool = null;
            for (int i = 0; i < options.Count; i++)
            {
                switch (options[i])
                {
                    case "--spell" when i + 1 < options.Count:
                        spellLanguage = options[++i];
                        break;
                    case "--languagetool" when i + 1 < options.Count:
                        languageTool = options[++i];
                        break;
                    default:
                        if (glossaryFile != null || options[i].StartsWith("--", StringComparison.Ordinal))
                            return ShowHelp();
                        glossaryFile = options[i];
                        break;
                }
            }
            SpellChecker? spelling = null;
            if (spellLanguage != null)
            {
                spelling = SpellChecker.ForLanguage(spellLanguage);
                if (spelling == null)
                {
                    Console.Error.WriteLine($"Error: no Hunspell dictionary for \"{spellLanguage}\". Installed: "
                        + $"{string.Join(", ", SpellChecker.FindDictionaries().Keys)}; own dictionaries go into {SpellChecker.UserFolder}");
                    return ExitError;
                }
                spelling.AddWordsFrom(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(translationFile)) ?? "", "words.txt"));
            }
            ExtractionResult extraction = TextExtractor.Extract(gameFile, null, new Progress<string>(Console.Error.WriteLine));
            int codepage = extraction.Game is { IsUnicode: false, TextCodepage: > 0 } g ? g.TextCodepage : AgsTextEncoding.DefaultAnsiCodepage;
            TranslationDocument doc = Path.GetExtension(translationFile).Equals(".tra", StringComparison.OrdinalIgnoreCase)
                ? TraFile.Read(translationFile, codepage)
                : TrsFile.Read(translationFile, codepage);
            PrintWarnings(doc.ReadWarnings);
            Glossary? glossary = glossaryFile != null ? Glossary.Read(glossaryFile) : null;
            List<GameFont> fonts = GameFonts.Load(gameFile);

            List<CheckIssue> issues = TranslationCheck.Run(doc, extraction, fonts, glossary, spelling);
            if (languageTool != null)
            {
                var client = new LanguageToolClient(languageTool);
                var keys = doc.Entries.Where(e => !string.IsNullOrWhiteSpace(e.Value)).Select(e => e.Key).ToList();
                string language = spellLanguage ?? "auto";
                Console.Error.WriteLine($"LanguageTool ({client.Name}): checking {keys.Count} entries...");
                try
                {
                    client.CheckAsync(keys.Select(k => doc.Entries[k]).ToList(), language, matches =>
                    {
                        foreach (GrammarMatch m in matches)
                            issues.Add(new CheckIssue(CheckSeverity.Info, "Grammar (LanguageTool)", keys[m.Index],
                                $"{m.Message} \"{doc.Entries[keys[m.Index]].Substring(m.Offset, m.Length)}\""
                                + (m.Replacements.Count > 0 ? $" → {string.Join(" / ", m.Replacements.Take(3))}" : "")));
                    }, new Progress<int>(done => Console.Error.WriteLine($"  {done}/{keys.Count}"))).GetAwaiter().GetResult();
                }
                catch (MachineTranslationException ex)
                {
                    Console.Error.WriteLine($"Error: {ex.Message}");
                }
            }
            foreach (var group in issues.GroupBy(i => i.Category).OrderBy(g => g.Min(i => i.Severity)))
            {
                Console.WriteLine();
                Console.WriteLine($"== {group.Key} ({group.Count()}) ==");
                foreach (CheckIssue issue in group)
                {
                    Console.WriteLine($"{issue.Severity.ToString().ToUpperInvariant()}: {Shorten(issue.Key)}");
                    Console.WriteLine($"    {issue.Message}");
                }
            }
            Console.WriteLine();
            Console.WriteLine($"{issues.Count(i => i.Severity == CheckSeverity.Error)} errors, "
                + $"{issues.Count(i => i.Severity == CheckSeverity.Warning)} warnings, "
                + $"{issues.Count(i => i.Severity == CheckSeverity.Info)} notes");
            return issues.Any(i => i.Severity == CheckSeverity.Error) ? ExitError : ExitOk;

            static string Shorten(string text) => text.Length > 90 ? text[..87] + "..." : text;
        }

        static int Install(string gameFile, string traFile, List<string> fontArgs)
        {
            bool force = fontArgs.Remove("--force");
            InstallResult result = TranslationInstaller.Install(gameFile, traFile, ExpandFonts(fontArgs), force);
            Console.WriteLine($"Installed \"{result.Language}\" into {result.GameFolder}");
            foreach (string f in result.Added)
                Console.WriteLine($"  added     {f}");
            foreach (string f in result.Replaced)
                Console.WriteLine($"  replaced  {f} (original backed up)");
            foreach (string c in result.ConfigFiles)
                Console.WriteLine($"  language  set in {c}");
            Console.WriteLine($"Backup: {result.BackupFolder}");
            Console.WriteLine("Undo with: AGSTranslate uninstall <game>");
            PrintWarnings(result.Warnings);
            return ExitOk;
        }

        static int Uninstall(string gameFile)
        {
            UninstallResult result = TranslationInstaller.Uninstall(gameFile);
            foreach (string f in result.Restored)
                Console.WriteLine($"  restored  {f}");
            foreach (string f in result.Removed)
                Console.WriteLine($"  removed   {f} (moved into the backup folder)");
            Console.WriteLine($"Undone: {result.BackupFolder}");
            PrintWarnings(result.Warnings);
            return ExitOk;
        }

        static int Pack(string gameFile, string traFile, string zipFile, List<string> fontArgs)
        {
            List<string> warnings = PlayerPackage.Create(gameFile, traFile, ExpandFonts(fontArgs), zipFile);
            PrintWarnings(warnings);
            Console.WriteLine($"Player package → {zipFile}");
            return ExitOk;
        }

        /// <summary>Machine-translates the empty entries of a TRS/TRA. API keys come from DEEPL_AUTH_KEY / ANTHROPIC_API_KEY.</summary>
        static int Translate(string inFile, string outFile, List<string> options)
        {
            string? Option(string name)
            {
                int i = options.FindIndex(o => o.Equals(name, StringComparison.OrdinalIgnoreCase));
                return i >= 0 && i + 1 < options.Count ? options[i + 1] : null;
            }

            TranslationDocument doc = Path.GetExtension(inFile).Equals(".tra", StringComparison.OrdinalIgnoreCase)
                ? TraFile.Read(inFile, AgsTextEncoding.DefaultAnsiCodepage)
                : TrsFile.Read(inFile, AgsTextEncoding.DefaultAnsiCodepage);
            PrintWarnings(doc.ReadWarnings);
            ApplyEncodingOption(doc.Options);
            string? glossaryFile = Option("--glossary");
            Dictionary<string, TextOrigin>? context = TextContext.Read(TextContext.PathFor(inFile));
            List<string> keys = doc.Entries.Where(e => string.IsNullOrEmpty(e.Value)).Select(e => e.Key).ToList();
            var mtOptions = new MachineTranslationOptions
            {
                SourceLanguage = Option("--from") is { } from && !from.Equals("auto", StringComparison.OrdinalIgnoreCase) ? from : options.Contains("--from") ? "" : "en",
                TargetLanguage = Option("--to") ?? "de",
                Formality = options.Contains("--informal") ? Formality.Informal : options.Contains("--formal") ? Formality.Formal : Formality.Default,
                GameTitle = doc.Options.GameName,
                Glossary = glossaryFile != null ? Glossary.Read(glossaryFile) : null,
                Names = CharacterNameWords(doc, context),
                // From the context file next to the TRS: a line the same character says twice gets one wording
                Speakers = context == null ? null : keys.Select(k => context.TryGetValue(k, out TextOrigin? o) ? o.Speaker : null).ToList(),
            };
            int done = 0;
            var broken = new List<(string Original, string Problem)>();
            // Ctrl+C, closing the terminal or a kill stop the run but keep what is translated
            using var stop = new CancellationTokenSource();
            void Stop(PosixSignalContext context)
            {
                context.Cancel = true;
                stop.Cancel();
            }
            using var onInterrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
            using var onTerminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
            using var onHangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, Stop);
            try
            {
                string service = Option("--service") ?? MachineTranslators.Google;
                bool openAi = service.Equals(MachineTranslators.OpenAi, StringComparison.OrdinalIgnoreCase);
                IMachineTranslator translator = MachineTranslators.Create(service, new ServiceSettings
                {
                    ClaudeModel = openAi ? null : Option("--model"),
                    OpenAiModel = openAi ? Option("--model") : null,
                    OpenAiUrl = Option("--url"),
                });
                Console.WriteLine($"Translating {keys.Count} empty entries with {translator.Name} ({(mtOptions.SourceLanguage.Length > 0 ? mtOptions.SourceLanguage : "auto")} → {mtOptions.TargetLanguage})");
                MachineTranslation.TranslateAsync(translator, keys, mtOptions, (i, text) =>
                {
                    doc.Entries[keys[i]] = text;
                    if (++done % 50 == 0)
                        Console.Error.WriteLine($"  {done}/{keys.Count}");
                    // Saved now and then, so even a crash or a hard kill loses little of a long run
                    if (done % 250 == 0)
                        TrsFile.Write(outFile, doc);
                }, stop.Token, (i, problem) => broken.Add((keys[i], problem))).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                Console.Error.WriteLine("Stopped.");
                if (done == 0)
                    return ExitError;
                Console.Error.WriteLine($"Writing the {done} entries translated so far.");
            }
            catch (Exception ex) when (ex is MachineTranslationException or System.Net.Http.HttpRequestException)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                if (done == 0)
                    return ExitError;
                Console.Error.WriteLine($"Writing the {done} entries translated so far.");
            }

            PrintWarnings(TrsFile.Write(outFile, doc));
            Console.WriteLine($"{done} entries translated → {outFile}");
            if (broken.Count > 0)
            {
                Console.Error.WriteLine($"Warning: {broken.Count} translations lost AGS markup even when asked again; fix them by hand:");
                foreach (var (original, problem) in broken)
                    Console.Error.WriteLine($"  {original}\n    → {problem}");
            }
            return done == keys.Count ? ExitOk : ExitError;
        }

        /// <summary>Names to keep, from the character names the context file next to the TRS lists.</summary>
        static IReadOnlyList<string> CharacterNameWords(TranslationDocument doc, Dictionary<string, TextOrigin>? context) =>
            context == null ? Array.Empty<string>()
                : NameWords.FromCharacters(
                    context.Where(c => c.Value.Source == nameof(TextSource.CharacterName)).Select(c => TextEscaping.ToRuntime(c.Key)),
                    doc.Entries.Keys);

        // Font arguments can be files or folders; a folder stands for all agsfntN.ttf/.wfn files and the sprite patch in it
        static List<string> ExpandFonts(IEnumerable<string> args) =>
            args.SelectMany<string, string>(a => Directory.Exists(a)
                ? Directory.EnumerateFiles(a).Where(f => GameFonts.FontNumber(f) >= 0 || GameSprites.IsPatchFile(f) || GameRooms.IsRoomFile(f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                : new[] { a }).ToList();

        /// <summary>Old form: AGSTranslate &lt;game&gt; &lt;file.csv|tsv|trs|po&gt; &lt;output.tra&gt;</summary>
        static int LegacyConvert(string gameFile, string inFile, string outFile)
        {
            GameInfo info = RequireGameInfo(gameFile);
            TranslationDocument doc = Path.GetExtension(inFile).ToLowerInvariant() switch
            {
                ".csv" or ".tsv" => new TranslationDocument { Entries = CSVFormat.OpenCSV(inFile) },
                ".po" => new TranslationDocument { Entries = POFormat.OpenPO(inFile) },
                ".trs" => TrsFile.Read(inFile, AnsiCodepage(info)),
                _ => throw new IOException($"Unsupported input file type '{Path.GetExtension(inFile)}' (expected .csv, .tsv, .po or .trs)."),
            };
            PrintWarnings(doc.ReadWarnings);
            ApplyGame(doc.Options, info);
            ApplyEncodingOption(doc.Options);
            Console.WriteLine($"{info.GameTitle}: Converting {inFile} to {outFile}");
            PrintWarnings(TraFile.Write(outFile, doc).Concat(EncodingAdvice.Check(doc, info.Version, info.IsUnicode)).Concat(FontCoverage.CheckGame(doc, gameFile)));
            return ExitOk;
        }

        static GameInfo RequireGameInfo(string gameFile) =>
            GameInfo.GetGameInfo(gameFile) ?? throw new IOException($"No AGS game data found in '{gameFile}'.");

        static int AnsiCodepage(GameInfo info) =>
            info.TextCodepage > 0 && !info.IsUnicode ? info.TextCodepage : AgsTextEncoding.DefaultAnsiCodepage;

        static void ApplyGame(TranslationOptions options, GameInfo info)
        {
            options.GameUid = info.UniqueId;
            options.GameName = info.GameTitle;
            options.AnsiCodepage = AnsiCodepage(info);
            if (info.IsUnicode)
                options.Encoding = "UTF-8";
        }

        static void ApplyEncodingOption(TranslationOptions options)
        {
            if (_forcedEncoding != null)
                options.Encoding = _forcedEncoding;
        }

        static void PrintWarnings(IEnumerable<string> warnings)
        {
            foreach (string warning in warnings)
                Console.Error.WriteLine($"Warning: {warning}");
        }

        static int ShowHelp()
        {
            Console.WriteLine("AGSTranslate - tools for Adventure Game Studio translations");
            Console.WriteLine();
            Console.WriteLine("Usage:");
            Console.WriteLine("  AGSTranslate info <game>                       Show game title, ID, version and text encoding");
            Console.WriteLine("  AGSTranslate extract <game> [out.trs]          Extract all translatable texts into a TRS file");
            Console.WriteLine("  AGSTranslate trs2tra <game> <in.trs> <out.tra> Compile a TRS file for the game");
            Console.WriteLine("  AGSTranslate tra2trs <in.tra> <out.trs> [game] Decompile a TRA file into a TRS file");
            Console.WriteLine("  AGSTranslate merge <game> <old.trs|tra> <out.trs>");
            Console.WriteLine("                                                 Update a translation to the game's current texts");
            Console.WriteLine("  AGSTranslate fonts <game> [outdir]             List the game fonts; with outdir, export the font files");
            Console.WriteLine("  AGSTranslate check <game> <in.trs|tra> [glossary.txt] [--spell de] [--languagetool url]");
            Console.WriteLine("                                                 Check placeholders, consistency, glossary and GUI text sizes;");
            Console.WriteLine("                                                 --spell: spelling with a Hunspell dictionary (words.txt next to");
            Console.WriteLine("                                                 the translation: own words), --languagetool: also grammar");
            Console.WriteLine("  AGSTranslate sprites <game> [outdir] [--numbers 1,5,10-20] [--min WxH] [--used]");
            Console.WriteLine("                                                 List the sprites (images); with outdir, export them as PNG files;");
            Console.WriteLine("                                                 --used: only those shown on GUIs or as room objects, with where");
            Console.WriteLine("  AGSTranslate rooms <game> [outdir] [--numbers 1,5,10-20]");
            Console.WriteLine("                                                 List the room backgrounds; with outdir, export them as roomNNN-bgN.png");
            Console.WriteLine("  AGSTranslate spritepatch <game> <png-folder> <outdir>");
            Console.WriteLine("                                                 Build acsprset.spr + sprindex.dat and roomN.crm from the changed PNG files");
            Console.WriteLine("  AGSTranslate install <game> <file.tra> [fonts...] [--force]");
            Console.WriteLine("                                                 Copy TRA, fonts, sprite patch and rooms into the game folder (with backup), select the language");
            Console.WriteLine("  AGSTranslate uninstall <game>                  Undo the last install");
            Console.WriteLine("  AGSTranslate pack <game> <file.tra> <out.zip> [fonts...]");
            Console.WriteLine("                                                 Create a zip for players with install scripts");
            Console.WriteLine("  (fonts: agsfntN.ttf/.wfn files, acsprset.spr + sprindex.dat, or folders containing them)");
            Console.WriteLine("  AGSTranslate translate <in.trs|tra> <out.trs> [--service google|deepl|claude|openai] [--from en] [--to de]");
            Console.WriteLine("                         [--informal|--formal] [--glossary file] [--model name] [--url api-address]");
            Console.WriteLine("                                                 Machine-translate the empty entries");
            Console.WriteLine("                                                 (keys: DEEPL_AUTH_KEY, ANTHROPIC_API_KEY, OPENAI_API_KEY;");
            Console.WriteLine("                                                 openai = any OpenAI-compatible API, e.g. --url http://localhost:11434/v1");
            Console.WriteLine("                                                 for Ollama; also OPENAI_BASE_URL, OPENAI_MODEL)");
            Console.WriteLine("  AGSTranslate mcp                               Run as MCP server on stdin/stdout for AI clients");
            Console.WriteLine("                                                 (Claude Code, Claude Desktop, ...); see docs/MCP.md");
            Console.WriteLine("  AGSTranslate <game> <in.csv|tsv|po|trs> <out.tra>");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  --utf8   Write the TRS/TRA as UTF-8 (extract, merge, tra2trs, trs2tra, conversion form).");
            Console.WriteLine("           Needed for characters outside the game's codepage, e.g. „ “ – … in a 1252 game.");
            Console.WriteLine("           AGS 3.6+ only; for games with 8-bit texts it works on Windows only.");
            Console.WriteLine("  --8bit   Write the TRS/TRA in the game's 8-bit codepage (works with every engine and OS).");
            Console.WriteLine("  --context  extract, merge: also write <out>.context.json with the speaker and origin of");
            Console.WriteLine("           every text, shown by the editor when context is enabled in its settings.");
            Console.WriteLine();
            Console.WriteLine("<game> can be the game exe, its .ags file or game28.dta.");
            return ExitUsage;
        }
    }
}
