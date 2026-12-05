using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AGSTools
{
    /// <summary>Names a translation should keep, and the formal German address a "du" translation must not use.</summary>
    public static class NameWords
    {
        private static readonly Regex Word = new(@"\p{L}+");

        /// <summary>
        /// "Sie", "Ihnen", "Ihr"... after a lowercase word or a comma, so not at the start of a sentence where
        /// "Sie" may mean "she" or "they".
        /// </summary>
        public static readonly Regex FormalGerman = new(@"(?<=[\p{Ll},;:] )(?:Sie|Ihnen|Ihr|Ihre|Ihren|Ihrem|Ihrer|Ihres)\b");

        /// <summary>
        /// The words of character names that are names and not plain nouns: capitalized, at least three
        /// letters, and never written in lower case anywhere in the game ("Deacon" from "The Deacon" is
        /// one, "Officer" is not when the game also says "the officer"). Placeholder names like "cEgo" are left out.
        /// </summary>
        public static List<string> FromCharacters(IEnumerable<string> characterNames, IEnumerable<string> gameTexts)
        {
            var lowerWords = new HashSet<string>(StringComparer.Ordinal);
            foreach (string text in gameTexts)
                foreach (Match m in Word.Matches(text))
                    if (char.IsLower(m.Value[0]))
                        lowerWords.Add(m.Value);

            return characterNames
                .Where(n => !TextFilters.IsPlaceholderName(n))
                .SelectMany(n => Word.Matches(n).Select(m => m.Value))
                .Where(w => w.Length >= 3 && char.IsUpper(w[0]) && w.Skip(1).Any(char.IsLower)
                    && !lowerWords.Contains(char.ToLowerInvariant(w[0]) + w[1..]))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>The names that occur as whole words in <paramref name="text"/>.</summary>
        public static IEnumerable<string> In(IEnumerable<string> names, string text) =>
            names.Where(n => Regex.IsMatch(text, $@"(?<!\p{{L}}){Regex.Escape(n)}(?!\p{{L}})"));
    }
}
