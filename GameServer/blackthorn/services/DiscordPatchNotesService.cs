using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS.ServerProperties;
using Newtonsoft.Json.Linq;

namespace DOL.GS.Services
{
    public sealed record DiscordPatchNoteChannel(string Id, string GuildId, string Name);

    public sealed class DiscordPatchNotesResult
    {
        private DiscordPatchNotesResult(
            bool success,
            List<string> lines,
            Dictionary<string, DiscordPatchNoteChannel> channelMentions,
            string source,
            string message)
        {
            Success = success;
            Lines = lines ?? [];
            ChannelMentions = channelMentions ?? new(StringComparer.Ordinal);
            Source = source;
            Message = message;
        }

        public bool Success { get; }
        public List<string> Lines { get; }
        public Dictionary<string, DiscordPatchNoteChannel> ChannelMentions { get; }
        public string Source { get; }
        public string Message { get; }

        public static DiscordPatchNotesResult Loaded(
            List<string> lines,
            Dictionary<string, DiscordPatchNoteChannel> channelMentions,
            string source)
        {
            return new DiscordPatchNotesResult(
                true,
                lines,
                channelMentions,
                source,
                $"Patch notes loaded from {source}.");
        }

        public static DiscordPatchNotesResult Skipped(string message)
        {
            return new DiscordPatchNotesResult(false, [], null, null, message);
        }

        public static DiscordPatchNotesResult Failed(string message)
        {
            return new DiscordPatchNotesResult(false, [], null, null, message);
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

        private static readonly Regex ChannelMentionPattern = new(
            @"<#(?<id>\d+)>",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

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
                Dictionary<string, DiscordPatchNoteChannel> channelMentions = new(StringComparer.Ordinal);
                List<string> patchNotes = FormatMessagesForPatchNotes(responseBody, channelMentions);

                try
                {
                    await ResolveChannelMentionsAsync(patchNotes, channelMentions, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // Channel names are supplementary. Keep the notes if Discord's
                    // channel-list request is unavailable; the client still formats
                    // the raw mention instead of showing the Discord token.
                    if (log.IsDebugEnabled)
                        log.Debug($"Cannot resolve Discord patch-note channel mentions: {ex.Message}");
                }

                if (patchNotes.Count == 0)
                    return DiscordPatchNotesResult.Failed($"No text was found in Discord patch notes channel {channelId}.");

                string source = $"Discord #{GetConfiguredChannelName()} ({channelId})";
                return DiscordPatchNotesResult.Loaded(patchNotes, channelMentions, source);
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

        public static List<string> FormatMessagesForPatchNotes(
            string responseBody,
            Dictionary<string, DiscordPatchNoteChannel> channelMentions = null)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
                return [];

            JArray messages = JArray.Parse(responseBody);
            List<string> lines = [];

            foreach (JObject message in messages.OfType<JObject>().Reverse())
            {
                CollectChannelMentions(message, channelMentions);
                List<string> messageLines = FormatMessage(message).ToList();

                if (messageLines.Count == 0)
                    continue;

                if (lines.Count > 0)
                    lines.Add(string.Empty);

                lines.AddRange(messageLines);
            }

            return lines;
        }

        private static void CollectChannelMentions(
            JObject message,
            Dictionary<string, DiscordPatchNoteChannel> channelMentions)
        {
            if (channelMentions == null)
                return;

            string messageGuildId = message.Value<string>("guild_id");

            foreach (JObject channel in (message["mention_channels"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string id = channel.Value<string>("id")?.Trim();
                string name = channel.Value<string>("name")?.Trim();

                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
                    continue;

                string guildId = channel.Value<string>("guild_id")?.Trim();
                if (string.IsNullOrWhiteSpace(guildId))
                    guildId = messageGuildId?.Trim();
                if (string.IsNullOrWhiteSpace(guildId))
                    guildId = Properties.DISCORD_GUILD_ID?.Trim();

                channelMentions[id] = new DiscordPatchNoteChannel(id, guildId, name);
            }
        }

        private static async Task ResolveChannelMentionsAsync(
            List<string> patchNotes,
            Dictionary<string, DiscordPatchNoteChannel> channelMentions,
            CancellationToken cancellationToken)
        {
            if (patchNotes == null || channelMentions == null)
                return;

            HashSet<string> unresolvedIds = new(StringComparer.Ordinal);
            foreach (string line in patchNotes)
            {
                foreach (Match match in ChannelMentionPattern.Matches(line))
                {
                    string id = match.Groups["id"].Value;
                    if (!channelMentions.TryGetValue(id, out DiscordPatchNoteChannel channel) ||
                        string.IsNullOrWhiteSpace(channel.GuildId))
                    {
                        unresolvedIds.Add(id);
                    }
                }
            }

            if (unresolvedIds.Count == 0)
                return;

            string guildId = Properties.DISCORD_GUILD_ID?.Trim();
            if (string.IsNullOrWhiteSpace(guildId))
            {
                foreach (string id in unresolvedIds)
                {
                    JObject channel = JObject.Parse(await SendDiscordGetAsync(
                        $"{DiscordApiBaseUrl}/channels/{id}",
                        cancellationToken));
                    AddResolvedChannel(channel, null, channelMentions);
                }

                return;
            }

            string channelsUrl = $"{DiscordApiBaseUrl}/guilds/{guildId}/channels";
            JArray channels = JArray.Parse(await SendDiscordGetAsync(channelsUrl, cancellationToken));

            foreach (JObject channel in channels.OfType<JObject>())
            {
                string id = channel.Value<string>("id")?.Trim();

                if (string.IsNullOrWhiteSpace(id) || !unresolvedIds.Contains(id))
                    continue;

                AddResolvedChannel(channel, guildId, channelMentions);
            }
        }

        private static void AddResolvedChannel(
            JObject channel,
            string fallbackGuildId,
            Dictionary<string, DiscordPatchNoteChannel> channelMentions)
        {
            string id = channel.Value<string>("id")?.Trim();
            string name = channel.Value<string>("name")?.Trim();
            string guildId = channel.Value<string>("guild_id")?.Trim();

            if (string.IsNullOrWhiteSpace(id) ||
                string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(guildId))
            {
                guildId = fallbackGuildId;
            }

            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                channelMentions[id] = new DiscordPatchNoteChannel(id, guildId, name);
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
