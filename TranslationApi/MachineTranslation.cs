using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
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

        /// <summary>
        /// Names of characters that stay as they are (see <see cref="NameWords.FromCharacters"/>); language
        /// models get those that occur in a batch.
        /// </summary>
        public IReadOnlyList<string> Names { get; init; } = Array.Empty<string>();

        /// <summary>
        /// Optional speaker per text, at the same index. A text the same speaker says more than once gets the
        /// translation of its first occurrence, so a repeated line does not come out in two wordings.
        /// Texts without a speaker are translated on their own.
        /// </summary>
        public IReadOnlyList<string?>? Speakers { get; init; }

        /// <summary>A copy of these options with other line notes.</summary>
        public MachineTranslationOptions WithLineNotes(IReadOnlyList<string?>? notes) => new()
        {
            SourceLanguage = SourceLanguage,
            TargetLanguage = TargetLanguage,
            Formality = Formality,
            GameTitle = GameTitle,
            Glossary = Glossary,
            LineNotes = notes,
            Names = Names,
            Speakers = Speakers,
        };

        /// <summary>Whether a translation uses the formal German address although "du" was asked for.</summary>
        internal bool IgnoresInformal(string translation) =>
            Formality == Formality.Informal && TargetLanguage.StartsWith("de", StringComparison.OrdinalIgnoreCase)
            && NameWords.FormalGerman.IsMatch(translation);

        /// <summary>Whether two translations of the same text speak to someone the same way ("du" or "Sie" in German).</summary>
        internal bool SameAddress(string a, string b) =>
            !TargetLanguage.StartsWith("de", StringComparison.OrdinalIgnoreCase)
            || NameWords.FormalGerman.IsMatch(a) == NameWords.FormalGerman.IsMatch(b);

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

    /// <summary>
    /// The service answered, but the answer does not fit the request: lines missing or merged, not the
    /// expected format, or cut off. Asking again with fewer lines usually works.
    /// </summary>
    public sealed class UnexpectedAnswerException : MachineTranslationException
    {
        public UnexpectedAnswerException(string message, Exception? inner = null) : base(message, inner) { }
    }

    public static class MachineTranslation
    {
        /// <summary>
        /// Translates TRS texts batch by batch. Voice prefixes and surrounding spaces are kept as in the original.
        /// <paramref name="onTranslated"/> gets (index, translation) as soon as a batch is done,
        /// so the finished part is kept when a later batch fails.
        /// A translation that broke the AGS markup ("[", "%s", "@TOKEN@") is asked for once more on its own;
        /// if it is still broken it is kept and <paramref name="onMarkupProblem"/> gets (index, what is wrong).
        /// A batch whose answer does not fit (a line missing, cut off) is asked for again in halves.
        /// A German translation that says "Sie" although "du" was asked for is asked for again alone too.
        /// A text the same speaker (<see cref="MachineTranslationOptions.Speakers"/>) says again is still translated
        /// in its own context, then given the wording of the first occurrence, unless the two differ in the
        /// form of address ("Sie" or "du"), which depends on who is spoken to.
        /// </summary>
        public static async Task TranslateAsync(IMachineTranslator translator, IReadOnlyList<string> texts, MachineTranslationOptions options,
            Action<int, string> onTranslated, CancellationToken cancellationToken = default, Action<int, string>? onMarkupProblem = null)
        {
            var pending = new List<Pending>();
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
                pending.Add(new Pending(i, prefix, lead, core, body[(lead.Length + core.Length)..]));
            }

            Action<int, string> report = onTranslated;
            if (options.Speakers != null)
            {
                var byIndex = pending.ToDictionary(p => p.Index);
                var first = new Dictionary<(string Core, string Speaker), string>();
                report = (index, text) =>
                {
                    Pending p = byIndex[index];
                    string? speaker = index < options.Speakers.Count ? options.Speakers[index] : null;
                    if (speaker != null)
                    {
                        string core = text[(p.Prefix.Length + p.Lead.Length)..^p.Trail.Length];
                        if (AgsMarkup.Problem(p.Core, core) == null)
                        {
                            // "Hi.  I'm..." and "Hi. I'm..." are the same line
                            var key = (Regex.Replace(p.Core, @"\s+", " "), speaker);
                            if (!first.TryGetValue(key, out string? earlier))
                                first[key] = core;
                            else if (options.SameAddress(earlier, core))
                                text = p.Prefix + p.Lead + earlier + p.Trail;
                        }
                    }
                    onTranslated(index, text);
                };
            }

            foreach (var batch in pending.Chunk(Math.Max(1, translator.MaxBatchSize)))
                await TranslateBatchAsync(translator, batch, options, report, onMarkupProblem, cancellationToken).ConfigureAwait(false);
        }

        private readonly record struct Pending(int Index, string Prefix, string Lead, string Core, string Trail);

        private static MachineTranslationOptions NotesFor(MachineTranslationOptions options, IEnumerable<Pending> texts) =>
            options.LineNotes == null ? options
                : options.WithLineNotes(texts.Select(p => p.Index < options.LineNotes.Count ? options.LineNotes[p.Index] : null).ToList());

        private static async Task TranslateBatchAsync(IMachineTranslator translator, Pending[] batch, MachineTranslationOptions options,
            Action<int, string> onTranslated, Action<int, string>? onMarkupProblem, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<string> result;
            try
            {
                result = await translator.TranslateAsync(batch.Select(p => p.Core).ToList(), NotesFor(options, batch), cancellationToken).ConfigureAwait(false);
                if (result.Count != batch.Length)
                    throw new UnexpectedAnswerException($"{translator.Name} returned {result.Count} translations for {batch.Length} texts.");
            }
            catch (UnexpectedAnswerException) when (batch.Length > 1)
            {
                // Models sometimes skip or merge a line in a long batch; in halves they usually manage
                int half = batch.Length / 2;
                await TranslateBatchAsync(translator, batch[..half], options, onTranslated, onMarkupProblem, cancellationToken).ConfigureAwait(false);
                await TranslateBatchAsync(translator, batch[half..], options, onTranslated, onMarkupProblem, cancellationToken).ConfigureAwait(false);
                return;
            }
            for (int i = 0; i < batch.Length; i++)
            {
                var p = batch[i];
                string translated = result[i].Trim(' ');
                if (AgsMarkup.Problem(p.Core, translated) == null && options.IgnoresInformal(translated))
                {
                    // In a long batch small models slip into "Sie"; alone they mostly keep to "du"
                    string? again = await TranslateOneAsync(translator, p.Core, NotesFor(options, new[] { p }), cancellationToken).ConfigureAwait(false);
                    if (again != null && AgsMarkup.Problem(p.Core, again) == null && !options.IgnoresInformal(again))
                        translated = again;
                }
                if (AgsMarkup.Problem(p.Core, translated) != null)
                {
                    // Small models often drop a "[" or mix up placeholders in a long batch; alone they do better
                    MachineTranslationOptions single = NotesFor(options, new[] { p });
                    string? again = await TranslateOneAsync(translator, p.Core, single, cancellationToken).ConfigureAwait(false);
                    if (again != null && AgsMarkup.Problem(p.Core, again) == null)
                        translated = again;
                    else if (await ByLines(translator, p.Core, single, cancellationToken).ConfigureAwait(false) is string byLines)
                        translated = byLines;
                }
                onTranslated(p.Index, p.Prefix + p.Lead + translated + p.Trail);
                if (AgsMarkup.Problem(p.Core, translated) is string problem)
                    onMarkupProblem?.Invoke(p.Index, problem);
            }
        }

        /// <summary>One text asked for again; null if the answer does not fit (the first translation is kept then).</summary>
        private static async Task<string?> TranslateOneAsync(IMachineTranslator translator, string text, MachineTranslationOptions options, CancellationToken cancellationToken)
        {
            try
            {
                IReadOnlyList<string> result = await translator.TranslateAsync(new[] { text }, options, cancellationToken).ConfigureAwait(false);
                return result.Count == 1 ? result[0].Trim(' ') : null;
            }
            catch (UnexpectedAnswerException)
            {
                return null;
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
                string translated = await TranslateOneAsync(translator, line, options, cancellationToken).ConfigureAwait(false) ?? "";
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
