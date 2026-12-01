using System;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AGSTools
{
    /// <summary>A newer release on GitHub.</summary>
    public sealed record UpdateInfo(Version Version, string Tag, string Url);

    /// <summary>
    /// Asks GitHub for the newest release of the editor. Only the public release list is read; nothing
    /// about the user or their files is sent. Set AGSTRANSLATE_NO_UPDATE_CHECK=1 to turn it off everywhere.
    /// </summary>
    public static class UpdateCheck
    {
        public const string ReleasesPage = "https://github.com/Taktloss/AGS_TranslationEditor/releases";
        private const string LatestApi = "https://api.github.com/repos/Taktloss/AGS_TranslationEditor/releases/latest";

        /// <summary>False when AGSTRANSLATE_NO_UPDATE_CHECK is set (e.g. for tests and packagers).</summary>
        public static bool Allowed => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AGSTRANSLATE_NO_UPDATE_CHECK"));

        /// <summary>Version of the running program; null for builds without a version (development builds).</summary>
        public static Version? CurrentVersion
        {
            get
            {
                Version? v = (Assembly.GetEntryAssembly() ?? typeof(UpdateCheck).Assembly).GetName().Version;
                return v == null || v.Major <= 1 ? null : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        /// <summary>"v2.17.0" or "2.17.0" as a version; null for anything else (e.g. pre-releases "2.18.0-beta").</summary>
        public static Version? ParseTag(string? tag)
        {
            string t = (tag ?? "").Trim().TrimStart('v', 'V');
            return Version.TryParse(t, out Version? v) && v.Build >= 0 && v.Revision < 0 ? v : null;
        }

        /// <summary>The newest release if it is newer than <paramref name="current"/>; null if not or if GitHub cannot be reached.</summary>
        public static async Task<UpdateInfo?> FindNewerAsync(Version current, HttpMessageHandler? handler = null, CancellationToken cancel = default)
        {
            using var http = handler != null ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
            http.Timeout = TimeSpan.FromSeconds(10);
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestApi);
            request.Headers.UserAgent.ParseAdd("AGS-TranslationEditor-UpdateCheck");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            try
            {
                using HttpResponseMessage response = await http.SendAsync(request, cancel).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return null;
                using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false));
                JsonElement root = json.RootElement;
                if (root.TryGetProperty("draft", out JsonElement draft) && draft.ValueKind == JsonValueKind.True
                    || root.TryGetProperty("prerelease", out JsonElement pre) && pre.ValueKind == JsonValueKind.True)
                    return null;
                string tag = root.TryGetProperty("tag_name", out JsonElement t) ? t.GetString() ?? "" : "";
                if (ParseTag(tag) is not { } latest || latest <= current)
                    return null;
                string url = root.TryGetProperty("html_url", out JsonElement u) && u.GetString() is { } s
                    && s.StartsWith(ReleasesPage + "/", StringComparison.Ordinal) ? s : ReleasesPage;
                return new UpdateInfo(latest, tag, url);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                return null;
            }
        }
    }
}
