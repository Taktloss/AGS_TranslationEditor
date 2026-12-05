using AGSTools;
using System.Net;
using System.Text;
using System.Text.Json;
using TranslationApi;

namespace AGSTools.Tests;

public class MachineTranslationTests
{
    /// <summary>Answers every request with a fixed response and remembers the requests.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string, (HttpStatusCode, string)> _respond;
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = new();

        public FakeHandler(Func<HttpRequestMessage, string, (HttpStatusCode, string)> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : "";
            Requests.Add((request, body));
            (HttpStatusCode status, string response) = _respond(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }

    /// <summary>Upper-cases texts, records batch sizes.</summary>
    private sealed class UpperTranslator : IMachineTranslator
    {
        public List<IReadOnlyList<string>> Batches { get; } = new();
        public List<IReadOnlyList<string?>?> Notes { get; } = new();
        public string Name => "Upper";
        public int MaxBatchSize => 2;

        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, MachineTranslationOptions options, CancellationToken cancellationToken = default)
        {
            Batches.Add(texts);
            Notes.Add(options.LineNotes);
            return Task.FromResult<IReadOnlyList<string>>(texts.Select(t => t.ToUpperInvariant()).ToList());
        }
    }

    /// <summary>Answers from a list of answers per text, one per request; records the requests.</summary>
    private sealed class ScriptedTranslator(Dictionary<string, Queue<string>> answers) : IMachineTranslator
    {
        public List<IReadOnlyList<string>> Batches { get; } = new();
        public string Name => "Scripted";
        public int MaxBatchSize => 10;

        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, MachineTranslationOptions options, CancellationToken cancellationToken = default)
        {
            Batches.Add(texts);
            return Task.FromResult<IReadOnlyList<string>>(texts.Select(t => answers[t].Count > 1 ? answers[t].Dequeue() : answers[t].Peek()).ToList());
        }
    }

    /// <summary>Drops the last line whenever it gets more than <c>maxLines</c>, like a model losing track.</summary>
    private sealed class ForgetfulTranslator(int maxLines) : IMachineTranslator
    {
        public List<int> BatchSizes { get; } = new();
        public string Name => "Forgetful";
        public int MaxBatchSize => 8;

        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, MachineTranslationOptions options, CancellationToken cancellationToken = default)
        {
            BatchSizes.Add(texts.Count);
            var result = texts.Select(t => "DE " + t).ToList();
            if (texts.Count > maxLines)
                result.RemoveAt(result.Count - 1);
            return Task.FromResult<IReadOnlyList<string>>(result);
        }
    }

    [Fact]
    public async Task A_batch_with_a_line_missing_is_asked_for_again_in_halves()
    {
        var texts = Enumerable.Range(1, 10).Select(i => $"Line {i}").ToList();
        var translator = new ForgetfulTranslator(maxLines: 2);
        var done = new Dictionary<int, string>();
        await MachineTranslation.TranslateAsync(translator, texts, new MachineTranslationOptions(), (i, t) => done[i] = t);

        Assert.Equal(texts.Select(t => "DE " + t), Enumerable.Range(0, 10).Select(i => done[i]));
        // 8 → 4 → 2 + 2, then the last 2 in one go
        Assert.Equal(new[] { 8, 4, 2, 2, 4, 2, 2, 2 }, translator.BatchSizes);
    }

    [Fact]
    public async Task A_single_line_that_still_does_not_fit_stops_the_run()
    {
        var translator = new ForgetfulTranslator(maxLines: 0);
        var ex = await Assert.ThrowsAsync<UnexpectedAnswerException>(() =>
            MachineTranslation.TranslateAsync(translator, new[] { "Hello", "Bye" }, new MachineTranslationOptions(), (i, t) => { }));
        Assert.Contains("0 translations for 1 texts", ex.Message);
    }

    [Theory]
    [InlineData("Open the door[and look.", "Öffne die Tür[und schau.", null)]
    [InlineData("Open the door[and look.", "Öffne die Tür und schau.", "line breaks \"[\": 1 in the original, 0 in the translation")]
    [InlineData("You have @SCORE@ of %d.", "Von %d hast du @SCORE@.", null)] // a token may move
    [InlineData("%s gives %d coins.", "%d Münzen gibt %s.", "placeholders %s %d in another order")]
    [InlineData("Score: %d", "Punkte: %s", "missing %d; added %s")]
    [InlineData("Say \\[hi]", "Sag [hi]", "line breaks \"[\": 0 in the original, 1 in the translation; missing \\[")]
    public void Broken_markup_is_named(string original, string translation, string? problem) =>
        Assert.Equal(problem, AgsMarkup.Problem(original, translation));

    [Fact]
    public async Task A_translation_that_broke_the_markup_is_asked_for_again_alone()
    {
        var translator = new ScriptedTranslator(new()
        {
            ["Open the door[and look."] = new(new[] { "Öffne die Tür und schau.", "Öffne die Tür[und schau." }),
            ["Score: %d"] = new(new[] { "Punkte: %s" }), // stays broken
            ["Quit"] = new(new[] { "Beenden" }),
        });
        string[] texts = { "&5 Open the door[and look.", "Score: %d", "Quit" };
        var results = new string[texts.Length];
        var problems = new List<(int, string)>();

        await MachineTranslation.TranslateAsync(translator, texts, new MachineTranslationOptions { TargetLanguage = "de" },
            (i, t) => results[i] = t, default, (i, p) => problems.Add((i, p)));

        Assert.Equal(new[] { "&5 Öffne die Tür[und schau.", "Punkte: %s", "Beenden" }, results);
        Assert.Equal(new[] { (1, "missing %d; added %s") }, problems);
        // One batch, then each broken text alone once
        Assert.Equal(new[] { 3, 1, 1 }, translator.Batches.Select(b => b.Count));
    }

    [Fact]
    public async Task A_line_in_Sie_although_du_was_asked_for_is_asked_for_again_alone()
    {
        var translator = new ScriptedTranslator(new()
        {
            ["Can you help me?"] = new(new[] { "Können Sie mir helfen?", "Kannst du mir helfen?" }),
            ["Where are you going?"] = new(new[] { "Wohin gehen Sie?" }), // stays formal: kept, nothing better
            ["They are here."] = new(new[] { "Sie sind hier." }), // "Sie" at the start may be "they"
        });
        string[] texts = { "Can you help me?", "Where are you going?", "They are here." };
        var results = new string[texts.Length];

        await MachineTranslation.TranslateAsync(translator, texts,
            new MachineTranslationOptions { TargetLanguage = "de", Formality = Formality.Informal }, (i, t) => results[i] = t);

        Assert.Equal(new[] { "Kannst du mir helfen?", "Wohin gehen Sie?", "Sie sind hier." }, results);
        Assert.Equal(new[] { 3, 1, 1 }, translator.Batches.Select(b => b.Count));
    }

    [Fact]
    public async Task A_line_the_same_speaker_says_again_gets_the_first_wording_unless_the_address_differs()
    {
        var translator = new ScriptedTranslator(new()
        {
            ["What do you mean?"] = new(new[] { "Was meinst du damit?", "Was soll das?", "Wie meinst du das?" }),
            ["What  do you mean?"] = new(new[] { "Was meinst du?" }),
            ["Can you help me?"] = new(new[] { "Kannst du mir helfen?", "Können Sie mir helfen?" }),
        });
        string[] texts = { "&1 What do you mean?", "&2 What  do you mean?", "&3 What do you mean?", "&4 Can you help me?", "&5 Can you help me?", "&6 What do you mean?" };
        string?[] speakers = { "Rosa", "Rosa", "Joey", "Rosa", "Rosa", null };
        var results = new string[texts.Length];

        await MachineTranslation.TranslateAsync(translator, texts,
            new MachineTranslationOptions { TargetLanguage = "de", Speakers = speakers }, (i, t) => results[i] = t);

        Assert.Equal(new[]
        {
            "&1 Was meinst du damit?",
            "&2 Was meinst du damit?", // same speaker (spaces aside): first wording
            "&3 Was soll das?", // another speaker may say it differently
            "&4 Kannst du mir helfen?",
            "&5 Können Sie mir helfen?", // spoken to someone else, formally
            "&6 Wie meinst du das?", // no speaker known
        }, results);
        // Every line is still translated in its batch, with its neighbours
        Assert.Equal(6, translator.Batches.Single().Count);
    }

    [Fact]
    public async Task Sie_is_fine_when_du_was_not_asked_for()
    {
        var translator = new ScriptedTranslator(new() { ["Can you help me?"] = new(new[] { "Können Sie mir helfen?" }) });
        var results = new string[1];
        await MachineTranslation.TranslateAsync(translator, new[] { "Can you help me?" },
            new MachineTranslationOptions { TargetLanguage = "de", Formality = Formality.Formal }, (i, t) => results[i] = t);

        Assert.Equal("Können Sie mir helfen?", results[0]);
        Assert.Single(translator.Batches);
    }

    [Fact]
    public void Name_words_are_the_capitalized_parts_of_character_names_the_game_never_writes_in_lower_case()
    {
        string[] characters = { "Rosangela Blackwell", "The Deacon", "Officer", "Bus driver", "cEgo", "Al" };
        string[] texts = { "The Deacon made them go away.", "Ask the officer.", "I missed the bus.", "Rosangela Blackwell?" };

        var names = NameWords.FromCharacters(characters, texts);

        // "The" and "Officer"/"Bus" are words the game also writes in lower case; "Al" is too short to tell
        Assert.Equal(new[] { "Rosangela", "Blackwell", "Deacon" }, names);
    }

    [Fact]
    public void The_prompt_names_only_the_names_in_the_batch_and_leaves_glossary_terms_to_the_glossary()
    {
        var options = new MachineTranslationOptions
        {
            TargetLanguage = "de",
            Names = new[] { "Deacon", "Rosa", "Lauren" },
            Glossary = Glossary.Parse(new[] { "Rosa = Rosa" }),
        };

        string system = TranslationPrompts.TranslateSystem(options, new[] { "The Deacon and Rosa.", "Deaconess" });

        Assert.Contains("keep them as they are", system);
        Assert.Contains(": Deacon.", system);
        Assert.DoesNotContain("Lauren", system);
        Assert.Contains("- Rosa = Rosa", system);
    }

    [Fact]
    public async Task Line_breaks_a_model_keeps_dropping_are_kept_by_translating_the_lines_alone()
    {
        var translator = new ScriptedTranslator(new()
        {
            ["I should open the door[and look inside."] = new(new[] { "Ich sollte die Tür öffnen und hineinsehen." }),
            ["I should open the door"] = new(new[] { "Ich sollte die Tür öffnen" }),
            ["and look inside."] = new(new[] { "und hineinsehen." }),
        });
        var results = new string[1];
        var problems = new List<(int, string)>();

        await MachineTranslation.TranslateAsync(translator, new[] { "I should open the door[and look inside." },
            new MachineTranslationOptions { TargetLanguage = "de" }, (i, t) => results[i] = t, default, (i, p) => problems.Add((i, p)));

        Assert.Equal("Ich sollte die Tür öffnen[und hineinsehen.", results[0]);
        Assert.Empty(problems);
        Assert.Equal(new[] { 1, 1, 1, 1 }, translator.Batches.Select(b => b.Count));

        // A model that puts the whole sentence into each line: kept as it was, reported
        var stubborn = new ScriptedTranslator(new()
        {
            ["Open it[and look."] = new(new[] { "Öffne sie und schau." }),
            ["Open it"] = new(new[] { "Öffne sie und schau." }),
            ["and look."] = new(new[] { "Öffne sie und schau." }),
        });
        await MachineTranslation.TranslateAsync(stubborn, new[] { "Open it[and look." },
            new MachineTranslationOptions { TargetLanguage = "de" }, (i, t) => results[i] = t, default, (i, p) => problems.Add((i, p)));
        Assert.Equal("Öffne sie und schau.", results[0]);
        Assert.Single(problems);
    }

    [Fact]
    public void Markup_survives_the_xml_round_trip()
    {
        const string text = "Score: %d of %s[Tom & Jerry <3 \\[sic] @OVERHOTSPOT@";
        string xml = AgsMarkup.ToXml(text);

        Assert.Equal("Score: <x>%d</x> of <x>%s</x><br/>Tom &amp; Jerry &lt;3 <x>\\[</x>sic] <x>@OVERHOTSPOT@</x>", xml);
        Assert.Equal(text, AgsMarkup.FromXml(xml));
        Assert.Equal("a[b", AgsMarkup.FromXml("a<br />b"));
    }

    [Fact]
    public async Task Voice_prefix_spaces_and_empty_texts_are_kept_and_texts_are_batched()
    {
        var translator = new UpperTranslator();
        string[] texts = { "&12 Hello there ", "  ", "menu", "&3 bye" };
        var results = new string[texts.Length];

        await MachineTranslation.TranslateAsync(translator, texts, new MachineTranslationOptions(), (i, t) => results[i] = t);

        Assert.Equal(new[] { "&12 HELLO THERE ", "  ", "MENU", "&3 BYE" }, results);
        Assert.Equal(new[] { 2, 1 }, translator.Batches.Select(b => b.Count));
        Assert.Equal(new[] { "Hello there", "menu" }, translator.Batches[0]);
    }

    [Fact]
    public async Task DeepL_sends_tagged_texts_to_the_free_host_and_restores_the_markup()
    {
        var handler = new FakeHandler((_, _) => (HttpStatusCode.OK,
            """{"translations":[{"detected_source_language":"EN","text":"Hallo<br/>Welt <x>%s</x>"}]}"""));
        var deepl = new DeepLTranslator("secret:fx", handler);

        var result = await deepl.TranslateAsync(new[] { "Hello[world %s" }, new MachineTranslationOptions { Formality = Formality.Informal });

        Assert.Equal(new[] { "Hallo[Welt %s" }, result);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal("https://api-free.deepl.com/v2/translate", request.RequestUri!.ToString());
        Assert.Equal("DeepL-Auth-Key secret:fx", request.Headers.GetValues("Authorization").Single());
        using JsonDocument json = JsonDocument.Parse(body);
        Assert.Equal("Hello<br/>world <x>%s</x>", json.RootElement.GetProperty("text")[0].GetString());
        Assert.Equal("DE", json.RootElement.GetProperty("target_lang").GetString());
        Assert.Equal("EN", json.RootElement.GetProperty("source_lang").GetString());
        Assert.Equal("prefer_less", json.RootElement.GetProperty("formality").GetString());
        Assert.Equal("xml", json.RootElement.GetProperty("tag_handling").GetString());
    }

    [Fact]
    public async Task DeepL_reports_a_used_up_quota()
    {
        var deepl = new DeepLTranslator("key", new FakeHandler((_, _) => ((HttpStatusCode)456, "{}")));
        var ex = await Assert.ThrowsAsync<MachineTranslationException>(() => deepl.TranslateAsync(new[] { "Hi" }, new MachineTranslationOptions()));
        Assert.Contains("quota", ex.Message);
        Assert.Equal("https://api.deepl.com/v2/translate", deepl.Endpoint);
    }

    [Fact]
    public async Task Google_translates_each_line_on_its_own()
    {
        var handler = new FakeHandler((request, _) =>
        {
            string q = WebUtility.UrlDecode(request.RequestUri!.Query.Split("&q=")[1]);
            return (HttpStatusCode.OK, JsonSerializer.Serialize(new object[] { new object[] { new object[] { "<" + q + ">", q } } }));
        });

        var result = await new GoogleTranslator(handler).TranslateAsync(new[] { "One[Two" }, new MachineTranslationOptions());

        Assert.Equal(new[] { "<One>[<Two>" }, result);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("sl=en&tl=de", handler.Requests[0].Request.RequestUri!.Query);
    }

    [Fact]
    public async Task Line_notes_follow_their_texts_into_the_batches()
    {
        var translator = new UpperTranslator();
        string[] texts = { "Hi", " ", "Open", "Bye" };
        var options = new MachineTranslationOptions { LineNotes = new[] { "said by Rosa · room1", "skipped", null, "said by Joey · room2" } };

        await MachineTranslation.TranslateAsync(translator, texts, options, (_, _) => { });

        Assert.Equal(new string?[] { "said by Rosa · room1", null }, translator.Notes[0]);
        Assert.Equal(new string?[] { "said by Joey · room2" }, translator.Notes[1]);
    }

    [Fact]
    public void Notes_go_into_the_message_and_prompt_only_when_there_are_some()
    {
        var withNotes = new MachineTranslationOptions { LineNotes = new[] { "said by Rosa · DialogLine · Dialog 19", null } };
        string message = ClaudeTranslator.BuildUserMessage(new[] { "Hi", "Open" }, withNotes);
        using (JsonDocument json = JsonDocument.Parse(message))
            Assert.Equal(new[] { "said by Rosa · DialogLine · Dialog 19", "" }, json.RootElement.GetProperty("notes").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("\"notes\"", ClaudeTranslator.BuildSystemPrompt(withNotes, new[] { "Hi", "Open" }));

        var none = new MachineTranslationOptions { LineNotes = new string?[] { null, "" } };
        Assert.DoesNotContain("notes", ClaudeTranslator.BuildUserMessage(new[] { "Hi", "Open" }, none));
        Assert.DoesNotContain("\"notes\"", ClaudeTranslator.BuildSystemPrompt(none, new[] { "Hi", "Open" }));
    }

    [Theory]
    [InlineData("DialogLine", "Dialog 19", "Rosa", "said by Rosa · DialogLine · Dialog 19")]
    [InlineData("Script", "GlobalScript.asc", "(Display)", "narration (Display) · Script · GlobalScript.asc")]
    [InlineData("Gui", "btnQuit", null, "Gui · btnQuit")]
    [InlineData("CharacterName", "", null, "CharacterName")]
    public void Origin_note_says_who_and_where(string source, string location, string? speaker, string expected) =>
        Assert.Equal(expected, new TextOrigin(source, location, speaker).Note());

    [Fact]
    public async Task Claude_gets_context_and_glossary_and_answers_with_structured_json()
    {
        var handler = new FakeHandler((_, _) => (HttpStatusCode.OK, JsonSerializer.Serialize(new
        {
            id = "msg_test",
            type = "message",
            role = "assistant",
            model = ClaudeTranslator.DefaultModel,
            content = new[] { new { type = "text", text = """{"translations":["Hallo, Rosa.","Tschüss[bis morgen"]}""" } },
            stop_reason = "end_turn",
            stop_sequence = (string?)null,
            usage = new { input_tokens = 10, output_tokens = 10 },
        })));
        var claude = new ClaudeTranslator("sk-test", handler: handler);
        var options = new MachineTranslationOptions
        {
            GameTitle = "Blackwell Legacy",
            Formality = Formality.Informal,
            Glossary = Glossary.Parse(new[] { "Rosa = Rosa", "Deacon = Deacon" }),
        };

        var result = await claude.TranslateAsync(new[] { "Hello, Rosa.", "Bye[see you" }, options);

        Assert.Equal(new[] { "Hallo, Rosa.", "Tschüss[bis morgen" }, result);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal("/v1/messages", request.RequestUri!.AbsolutePath);
        Assert.Contains("server-side-fallback-2026-07-01", request.Headers.GetValues("anthropic-beta").Single());
        using JsonDocument json = JsonDocument.Parse(body);
        JsonElement root = json.RootElement;
        Assert.Equal("claude-opus-5-5", root.GetProperty("model").GetString());
        Assert.Equal("default", root.GetProperty("fallbacks").GetString());
        Assert.Equal("medium", root.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("json_schema", root.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
        string system = root.GetProperty("system").GetString()!;
        Assert.Contains("\"Blackwell Legacy\"", system);
        Assert.Contains("into German", system);
        Assert.Contains("du/dich/dein", system);
        Assert.Contains("- Rosa = Rosa", system);
        Assert.DoesNotContain("Deacon", system); // only terms that occur in this batch
        Assert.Contains("Bye[see you", root.GetProperty("messages")[0].GetProperty("content").GetString());
    }

    [Fact]
    public void Claude_answer_with_the_wrong_number_of_lines_is_rejected()
    {
        Assert.Throws<UnexpectedAnswerException>(() => ClaudeTranslator.ParseResponse("""{"translations":["a"]}""", 2));
        Assert.Throws<UnexpectedAnswerException>(() => ClaudeTranslator.ParseResponse("not json", 1));
    }
}
