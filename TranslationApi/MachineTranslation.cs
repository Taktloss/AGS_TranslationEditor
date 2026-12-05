using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AGSTools;

namespace TranslationApi
{
    public enum Formality { Default, Informal, Formal }

    public sealed class MachineTranslationOptions
    {
        /// <summary>Language code like "en"; empty to let the service detect it.</summary>
        public string SourceLanguage { get; init; } = "en";
        public string TargetLanguage { get; init; } = "de";
        public Formality Formality { get; init; }
        /// <summary>Game title, as context for services that understand it.</summary>
        public string GameTitle { get; init; } = "";
        public Glossary? Glossary { get; init; }

        /// <summary>
        /// Optional note per text, at the same index: who says it and where it appears (e.g. "said by Rosa ·
        /// DialogLine · Dialog 19"). Language models use it for tone, gender and form of address.
        /// </summary>
        public IReadOnlyList<string?>? LineNotes { get; init; }

        /// <summary>A copy of these options with other line notes.</summary>
        public MachineTranslationOptions WithLineNotes(IReadOnlyList<string?>? notes) => new()
        {
            SourceLanguage = SourceLanguage,
            TargetLanguage = TargetLanguage,
            Formality = Formality,
            GameTitle = GameTitle,
            Glossary = Glossary,
            LineNotes = notes,
        };

        /// <summary>English name of a language code ("de" → "German"), or the code itself.</summary>
        public static string LanguageName(string code)
        {
            try
            {
                return code.Length == 0 ? "the source language" : CultureInfo.GetCultureInfo(code).EnglishName;
            }
            catch (CultureNotFoundException)
            {
                return code;
            }
        }
    }

    /// <summary>A machine translation service.</summary>
    public interface IMachineTranslator
    {
        string Name { get; }

        /// <summary>How many texts one request may contain.</summary>
        int MaxBatchSize { get; }

        /// <summary>
        /// Translates texts without voice prefix and without leading or trailing spaces.
        /// They may contain "[" line breaks and placeholders, which the result must keep.
        /// </summary>
        Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, MachineTranslationOptions options, CancellationToken cancellationToken = default);
    }

    /// <summary>Thrown when a service rejects a request (bad key, quota, refusal).</summary>
    public class MachineTranslationException : Exception
    {
        public MachineTranslationException(string message, Exception? inner = null) : base(message, inner) { }
    }

    public static class MachineTranslation
    {
        /// <summary>
        /// Translates TRS texts batch by batch. Voice prefixes and surrounding spaces are kept as in the original.
        /// <paramref name="onTranslated"/> gets (index, translation) as soon as a batch is done,
        /// so the finished part is kept when a later batch fails.
        /// A translation that broke the AGS markup ("[", "%s", "@TOKEN@") is asked for once more on its own;
        /// if it is still broken it is kept and <paramref name="onMarkupProblem"/> gets (index, what is wrong).
        /// </summary>
        public static async Task TranslateAsync(IMachineTranslator translator, IReadOnlyList<string> texts, MachineTranslationOptions options,
            Action<int, string> onTranslated, CancellationToken cancellationToken = default, Action<int, string>? onMarkupProblem = null)
        {
            var pending = new List<(int Index, string Prefix, string Lead, string Core, string Trail)>();
            for (int i = 0; i < texts.Count; i++)
            {
                (string prefix, string body) = AgsMarkup.SplitVoicePrefix(texts[i]);
                string core = body.Trim(' ');
                if (core.Length == 0)
                {
                    onTranslated(i, texts[i]);
                    continue;
                }
                string lead = body[..body.IndexOf(core, StringComparison.Ordinal)];
                pending.Add((i, prefix, lead, core, body[(lead.Length + core.Length)..]));
            }

            foreach (var batch in pending.Chunk(Math.Max(1, translator.MaxBatchSize)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The notes belong to all texts: hand on those of this batch
                MachineTranslationOptions batchOptions = options.LineNotes == null ? options
                    : options.WithLineNotes(batch.Select(p => p.Index < options.LineNotes.Count ? options.LineNotes[p.Index] : null).ToList());
                IReadOnlyList<string> result = await translator.TranslateAsync(batch.Select(p => p.Core).ToList(), batchOptions, cancellationToken).ConfigureAwait(false);
                if (result.Count != batch.Length)
                    throw new MachineTranslationException($"{translator.Name} returned {result.Count} translations for {batch.Length} texts.");
                for (int i = 0; i < batch.Length; i++)
                {
                    var p = batch[i];
                    string translated = result[i].Trim(' ');
                    if (AgsMarkup.Problem(p.Core, translated) != null)
                    {
                        // Small models often drop a "[" or mix up placeholders in a long batch; alone they do better
                        MachineTranslationOptions single = options.LineNotes == null ? options
                            : options.WithLineNotes(new[] { p.Index < options.LineNotes.Count ? options.LineNotes[p.Index] : null });
                        IReadOnlyList<string> again = await translator.TranslateAsync(new[] { p.Core }, single, cancellationToken).ConfigureAwait(false);
                        if (again.Count == 1 && AgsMarkup.Problem(p.Core, again[0].Trim(' ')) == null)
                            translated = again[0].Trim(' ');
                        else if (await ByLines(translator, p.Core, single, cancellationToken).ConfigureAwait(false) is string byLines)
                            translated = byLines;
                    }
                    onTranslated(p.Index, p.Prefix + p.Lead + translated + p.Trail);
                    if (AgsMarkup.Problem(p.Core, translated) is string problem)
                        onMarkupProblem?.Invoke(p.Index, problem);
                }
            }
        }

        /// <summary>
        /// The last way to keep "[" line breaks a model keeps dropping: the lines are translated as separate
        /// items and joined again. Null if the text has no line breaks or the result is still broken.
        /// </summary>
        private static async Task<string?> ByLines(IMachineTranslator translator, string text, MachineTranslationOptions options, CancellationToken cancellationToken)
        {
            string[] lines = AgsMarkup.SplitLines(text);
            var filled = lines.Select((l, i) => (Index: i, Text: l.Trim(' '))).Where(l => l.Text.Length > 0).ToList();
            if (lines.Length < 2 || filled.Count == 0)
                return null;
            // One request per line: given all lines at once, small models translate the whole sentence into each
            var joined = (string[])lines.Clone();
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (index, line) in filled)
            {
                IReadOnlyList<string> result = await translator.TranslateAsync(new[] { line }, options, cancellationToken).ConfigureAwait(false);
                string translated = result.Count == 1 ? result[0].Trim(' ') : "";
                // Different lines with the same translation: the model did not translate the line alone
                if (translated.Length == 0 || seen.TryGetValue(translated, out string? other) && other != line)
                    return null;
                seen[translated] = line;
                joined[index] = translated;
            }
            string candidate = string.Join("[", joined);
            return AgsMarkup.Problem(text, candidate) == null ? candidate : null;
        }
    }
}
