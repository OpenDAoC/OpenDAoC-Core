using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS.ServerProperties;
using Newtonsoft.Json.Linq;

namespace DOL.GS.Services
{
    public sealed class DiscordPatchNotesResult
    {
        private DiscordPatchNotesResult(bool success, List<string> lines, string source, string message)
        {
            Success = success;
            Lines = lines ?? [];
            Source = source;
            Message = message;
        }

        public bool Success { get; }
        public List<string> Lines { get; }
        public string Source { get; }
        public string Message { get; }

        public static DiscordPatchNotesResult Loaded(List<string> lines, string source)
        {
            return new DiscordPatchNotesResult(true, lines, source, $"Patch notes loaded from {source}.");
        }

        public static DiscordPatchNotesResult Skipped(string message)
        {
            return new DiscordPatchNotesResult(false, [], null, message);
        }

        public static DiscordPatchNotesResult Failed(string message)
        {
            return new DiscordPatchNotesResult(false, [], null, message);
        }
    }

    public static class DiscordPatchNotesService
    {
        private const string DiscordApiBaseUrl = "https://discord.com/api/v10";
        private const string DefaultChannelName = "patch-notes";
        private const int MaxMessageLimit = 100;

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        private static readonly HttpClient httpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        public static bool HasMinimumConfiguration =>
            Properties.DISCORD_PATCH_NOTES_ENABLED &&
            !string.IsNullOrWhiteSpace(Properties.DISCORD_BOT_TOKEN) &&
            (!string.IsNullOrWhiteSpace(Properties.DISCORD_PATCH_NOTES_CHANNEL_ID) ||
             (!string.IsNullOrWhiteSpace(Properties.DISCORD_GUILD_ID) &&
              !string.IsNullOrWhiteSpace(GetConfiguredChannelName())));

        public static async Task<DiscordPatchNotesResult> FetchAsync(CancellationToken cancellationToken = default)
        {
            if (!Properties.DISCORD_PATCH_NOTES_ENABLED)
                return DiscordPatchNotesResult.Skipped("Discord patch notes are disabled.");

            if (string.IsNullOrWhiteSpace(Properties.DISCORD_BOT_TOKEN))
                return DiscordPatchNotesResult.Skipped("Discord bot token is not configured.");

            try
            {
                string channelId = await ResolvePatchNotesChannelIdAsync(cancellationToken);

                if (string.IsNullOrWhiteSpace(channelId))
                    return DiscordPatchNotesResult.Skipped("Discord patch notes channel is not configured or could not be found.");

                int limit = Math.Clamp(Properties.DISCORD_PATCH_NOTES_MESSAGE_LIMIT, 1, MaxMessageLimit);
                string messagesUrl = $"{DiscordApiBaseUrl}/channels/{channelId}/messages?limit={limit}";
                string responseBody = await SendDiscordGetAsync(messagesUrl, cancellationToken);
                List<string> patchNotes = FormatMessagesForPatchNotes(responseBody);

                if (patchNotes.Count == 0)
                    return DiscordPatchNotesResult.Failed($"No text was found in Discord patch notes channel {channelId}.");

                string source = $"Discord #{GetConfiguredChannelName()} ({channelId})";
                return DiscordPatchNotesResult.Loaded(patchNotes, source);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return DiscordPatchNotesResult.Failed("Discord patch notes refresh was cancelled.");
            }
            catch (Exception ex)
            {
                if (log.IsDebugEnabled)
                    log.Debug($"Cannot retrieve Discord patch notes: {ex.Message}");

                return DiscordPatchNotesResult.Failed($"Cannot retrieve Discord patch notes: {ex.Message}");
            }
        }

        public static List<string> FormatMessagesForPatchNotes(string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
                return [];

            JArray messages = JArray.Parse(responseBody);
            List<string> lines = [];

            foreach (JObject message in messages.OfType<JObject>().Reverse())
            {
                List<string> messageLines = FormatMessage(message).ToList();

                if (messageLines.Count == 0)
                    continue;

                if (lines.Count > 0)
                    lines.Add(string.Empty);

                lines.AddRange(messageLines);
            }

            return lines;
        }

        private static async Task<string> ResolvePatchNotesChannelIdAsync(CancellationToken cancellationToken)
        {
            string configuredChannelId = Properties.DISCORD_PATCH_NOTES_CHANNEL_ID?.Trim();

            if (!string.IsNullOrWhiteSpace(configuredChannelId))
                return configuredChannelId;

            string guildId = Properties.DISCORD_GUILD_ID?.Trim();

            if (string.IsNullOrWhiteSpace(guildId))
                return null;

            string channelName = GetConfiguredChannelName();

            if (string.IsNullOrWhiteSpace(channelName))
                return null;

            string channelsUrl = $"{DiscordApiBaseUrl}/guilds/{guildId}/channels";
            string responseBody = await SendDiscordGetAsync(channelsUrl, cancellationToken);
            JArray channels = JArray.Parse(responseBody);

            JObject channel = channels
                .OfType<JObject>()
                .FirstOrDefault(candidate => IsPatchNotesChannel(candidate, channelName));

            return channel?.Value<string>("id");
        }

        private static bool IsPatchNotesChannel(JObject channel, string channelName)
        {
            int type = channel.Value<int?>("type") ?? -1;
            string name = channel.Value<string>("name");

            return (type is 0 or 5) &&
                   string.Equals(name, channelName, StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<string> SendDiscordGetAsync(string url, CancellationToken cancellationToken)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bot", Properties.DISCORD_BOT_TOKEN);

            using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                string responseSummary = CompactForLog(responseBody);
                throw new InvalidOperationException($"Discord API returned {(int)response.StatusCode} {response.ReasonPhrase}: {responseSummary}");
            }

            return responseBody;
        }

        private static IEnumerable<string> FormatMessage(JObject message)
        {
            foreach (string line in SplitLines(message.Value<string>("content")))
                yield return line;

            foreach (JObject embed in (message["embeds"] as JArray ?? new JArray()).OfType<JObject>())
            {
                foreach (string line in FormatEmbed(embed))
                    yield return line;
            }

            foreach (JObject attachment in (message["attachments"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string url = attachment.Value<string>("url");
                string filename = attachment.Value<string>("filename");

                if (string.IsNullOrWhiteSpace(url))
                    continue;

                yield return string.IsNullOrWhiteSpace(filename) ? url.Trim() : $"{filename.Trim()}: {url.Trim()}";
            }
        }

        private static IEnumerable<string> FormatEmbed(JObject embed)
        {
            foreach (string line in SplitLines(embed.Value<string>("title")))
                yield return line;

            foreach (string line in SplitLines(embed.Value<string>("description")))
                yield return line;

            foreach (JObject field in (embed["fields"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string name = field.Value<string>("name");
                string value = field.Value<string>("value");

                if (!string.IsNullOrWhiteSpace(name))
                    yield return name.Trim();

                foreach (string line in SplitLines(value))
                    yield return line;
            }
        }

        private static IEnumerable<string> SplitLines(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                yield break;

            foreach (string line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string trimmed = line.TrimEnd();

                if (!string.IsNullOrWhiteSpace(trimmed))
                    yield return trimmed;
            }
        }

        private static string GetConfiguredChannelName()
        {
            return string.IsNullOrWhiteSpace(Properties.DISCORD_PATCH_NOTES_CHANNEL_NAME)
                ? DefaultChannelName
                : Properties.DISCORD_PATCH_NOTES_CHANNEL_NAME.Trim();
        }

        private static string CompactForLog(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string compact = value.Replace("\r", " ").Replace("\n", " ").Trim();
            return compact.Length <= 300 ? compact : compact[..300] + "...";
        }
    }
}
