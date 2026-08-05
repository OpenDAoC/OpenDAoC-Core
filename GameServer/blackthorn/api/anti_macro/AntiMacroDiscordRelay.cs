using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.ServerProperties;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    /// <summary>
    /// Relays the launcher anti-macro notification to a server-owned Discord webhook.
    ///
    /// The launcher is not a trusted application. This handler therefore does not
    /// forward arbitrary Discord requests: it authenticates the BT session, accepts
    /// only the three operations used by the launcher, rebuilds the embed from a
    /// small allow-list, and only permits edits of a message previously created for
    /// the same account.
    /// </summary>
    [APIRoute(APIMethod.POST, "/anti-macro/discord", "Relay an authenticated anti-macro alert to Discord")]
    public sealed class AntiMacroDiscordRelay : IAPIRouteHandler
    {
        private const string MacroUsername = "Macro-Detection";
        private const string MacroTitle = "Macro Detection";
        private const int MacroColor = 15158332;
        private const int MaxRequestCharacters = 32 * 1024;
        private const int MaxFieldCharacters = 1024;
        private const int MaxSmallFieldCharacters = 256;
        private const int MaxActivityCharacters = 1024;
        private const int MaxJsonDepth = 8;
        private const int MaxMessageIdCharacters = 32;
        private const int MaxInjectedEvents = 1_000_000;
        private const int MaxActiveAlerts = 10_000;
        private static readonly TimeSpan DiscordTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan RelayQueueWait = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan ActiveAlertLifetime = TimeSpan.FromHours(2);
        private static readonly HttpClient DiscordHttpClient = CreateHttpClient();
        private static readonly SemaphoreSlim RelayGate = new(1, 1);
        private static readonly object ActiveAlertsLock = new();
        private static readonly Dictionary<string, ActiveAlert> ActiveAlerts =
            new(StringComparer.OrdinalIgnoreCase);
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        // Keeps expired account/message bindings from accumulating when an account
        // never sends another anti-macro request after its alert expires.
        private static readonly Timer ActiveAlertCleanupTimer = new(
            static _ => CleanupExpiredAlerts(),
            null,
            TimeSpan.FromMinutes(10),
            TimeSpan.FromMinutes(10));

        public sealed record TestSendResult(bool Succeeded, string MessageId, string Error);

        /// <summary>
        /// Sends a clearly marked test message using the same server-owned webhook
        /// and Discord transport as launcher alerts. It intentionally does not add
        /// an active account binding, so a test cannot be edited by a later alert.
        /// </summary>
        public static async Task<TestSendResult> SendTestAlertAsync(
            string accountName,
            string characterName,
            string zoneName,
            string levelAndClass,
            CancellationToken cancellationToken = default)
        {
            if (!TryGetWebhookUri(out Uri webhookUri))
                return new TestSendResult(false, null, "anti-macro Discord relay is not configured");

            JObject payload = BuildManualTestPayload(accountName, characterName, zoneName, levelAndClass);
            bool relayGateEntered = false;
            try
            {
                if (!await RelayGate.WaitAsync(RelayQueueWait, cancellationToken))
                    return new TestSendResult(false, null, "Discord relay is busy; try again shortly");

                relayGateEntered = true;

                RelayResult result = await SendToDiscord(
                    "create",
                    webhookUri,
                    null,
                    payload,
                    cancellationToken);
                return new TestSendResult(true, result.MessageId, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new TestSendResult(false, null, "test canceled");
            }
            catch (OperationCanceledException)
            {
                Log.Warn("Anti-macro Discord test timed out.");
                return new TestSendResult(false, null, "Discord request timed out");
            }
            catch (DiscordRelayException ex)
            {
                Log.Warn($"Anti-macro Discord test failed: {ex.Message}");
                return new TestSendResult(false, null, "Discord relay failed");
            }
            finally
            {
                if (relayGateEntered)
                    RelayGate.Release();
            }
        }

        public async Task HandleRequest(HttpContext context, TaskCompletionSource taskCompletionSource)
        {
            string btToken = context.Request.Headers["BT"].ToString().Trim();
            BlackthornJwtClaims claims = null;
            if (string.IsNullOrEmpty(btToken)
                || !BlackthornWebSocket.TryGetCurrentTokenClaims(
                    btToken,
                    out claims)
                || claims == null
                || string.IsNullOrWhiteSpace(claims.AccountName))
            {
                await WriteError(context, StatusCodes.Status401Unauthorized, "authentication required");
                return;
            }

            if (!TryGetWebhookUri(out Uri webhookUri))
            {
                await WriteError(context, StatusCodes.Status503ServiceUnavailable, "anti-macro Discord relay is not configured");
                return;
            }

            string requestBody = await ReadRequestBody(context.Request);
            if (requestBody == null)
            {
                await WriteError(context, StatusCodes.Status413PayloadTooLarge, "request body is too large");
                return;
            }

            RelayRequest relayRequest;
            try
            {
                relayRequest = JsonConvert.DeserializeObject<RelayRequest>(
                    requestBody,
                    new JsonSerializerSettings
                    {
                        MaxDepth = MaxJsonDepth,
                        MissingMemberHandling = MissingMemberHandling.Ignore
                    });
            }
            catch (JsonException)
            {
                await WriteError(context, StatusCodes.Status400BadRequest, "invalid request");
                return;
            }

            if (relayRequest == null
                || !IsAllowedOperation(relayRequest.Operation)
                || relayRequest.Payload == null)
            {
                await WriteError(context, StatusCodes.Status400BadRequest, "invalid anti-macro request");
                return;
            }

            string operation = relayRequest.Operation.Trim().ToLowerInvariant();
            string messageId = relayRequest.MessageId?.Trim();
            if (!ValidateMessageId(operation, messageId))
            {
                await WriteError(context, StatusCodes.Status400BadRequest, "invalid message id");
                return;
            }

            if (!TryBuildSafePayload(
                    relayRequest.Payload,
                    claims.AccountName.Trim(),
                    out JObject safePayload,
                    out string validationError))
            {
                await WriteError(context, StatusCodes.Status400BadRequest, validationError);
                return;
            }

            bool relayGateEntered = false;
            try
            {
                if (!await RelayGate.WaitAsync(RelayQueueWait, context.RequestAborted))
                {
                    await WriteError(context, StatusCodes.Status503ServiceUnavailable, "Discord relay is busy");
                    return;
                }

                relayGateEntered = true;

                ActiveAlert activeAlert = GetActiveAlert(claims.AccountName);
                if (operation == "edit")
                {
                    if (activeAlert == null || !string.Equals(activeAlert.MessageId, messageId, StringComparison.Ordinal))
                    {
                        await WriteError(context, StatusCodes.Status409Conflict, "message does not belong to this account");
                        return;
                    }

                    safePayload["embeds"][0]["fields"] =
                        BuildFields(safePayload["embeds"][0]["fields"] as JArray, activeAlert.StartedAtUnixSeconds);
                }
                else
                {
                    long startedAtUnixSeconds = activeAlert?.StartedAtUnixSeconds
                        ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    safePayload["embeds"][0]["fields"] =
                        BuildFields(safePayload["embeds"][0]["fields"] as JArray, startedAtUnixSeconds);
                }

                RelayResult result = await SendToDiscord(
                    operation,
                    webhookUri,
                    messageId,
                    safePayload,
                    context.RequestAborted);

                if (operation == "create")
                {
                    StoreActiveAlert(
                        claims.AccountName,
                        new ActiveAlert(result.MessageId, ExtractStartedAt(safePayload)));
                    await context.Response.WriteAsJsonAsync(new { id = result.MessageId }, context.RequestAborted);
                }
                else if (operation == "edit")
                {
                    StoreActiveAlert(
                        claims.AccountName,
                        new ActiveAlert(messageId, ExtractStartedAt(safePayload)));
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                }
                else
                {
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                }
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // The launcher disconnected. There is no response to send and no
                // useful error to log in this expected cancellation case.
            }
            catch (DiscordRelayException ex)
            {
                if (ex.MessageId != null)
                    RemoveActiveAlertIfMessageMatches(claims.AccountName, ex.MessageId);

                Log.Warn($"Anti-macro Discord relay failed for account '{claims.AccountName}': {ex.Message}");
                await WriteError(context, StatusCodes.Status502BadGateway, "Discord relay failed");
            }
            finally
            {
                if (relayGateEntered)
                    RelayGate.Release();
            }
        }

        private static HttpClient CreateHttpClient()
        {
            return new HttpClient
            {
                Timeout = DiscordTimeout
            };
        }

        private static bool IsAllowedOperation(string operation)
        {
            return string.Equals(operation, "create", StringComparison.OrdinalIgnoreCase)
                || string.Equals(operation, "edit", StringComparison.OrdinalIgnoreCase)
                || string.Equals(operation, "send", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ValidateMessageId(string operation, string messageId)
        {
            if (operation == "edit")
            {
                if (string.IsNullOrEmpty(messageId)
                    || messageId.Length > MaxMessageIdCharacters)
                    return false;

                for (int i = 0; i < messageId.Length; i++)
                {
                    if (messageId[i] < '0' || messageId[i] > '9')
                        return false;
                }

                return true;
            }

            return string.IsNullOrEmpty(messageId);
        }

        private static bool TryGetWebhookUri(out Uri webhookUri)
        {
            webhookUri = null;
            string configuredUrl = Properties.ANTI_MACRO_DISCORD_WEBHOOK_URL?.Trim();
            if (string.IsNullOrEmpty(configuredUrl))
                return false;

            if (!Uri.TryCreate(configuredUrl, UriKind.Absolute, out Uri parsed)
                || parsed.Scheme != Uri.UriSchemeHttps
                || !string.Equals(parsed.Host, "discord.com", StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(parsed.Query)
                || !string.IsNullOrEmpty(parsed.Fragment))
                return false;

            string[] pathParts = parsed.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (pathParts.Length != 4
                || !string.Equals(pathParts[0], "api", StringComparison.Ordinal)
                || !string.Equals(pathParts[1], "webhooks", StringComparison.Ordinal)
                || string.IsNullOrEmpty(pathParts[2])
                || string.IsNullOrEmpty(pathParts[3]))
                return false;

            webhookUri = parsed;
            return true;
        }

        private static async Task<string> ReadRequestBody(HttpRequest request)
        {
            if (request.ContentLength.HasValue && request.ContentLength.Value > MaxRequestCharacters)
                return null;

            using var reader = new StreamReader(
                request.Body,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true,
                bufferSize: 4096,
                leaveOpen: true);
            var body = new StringBuilder(Math.Min(
                MaxRequestCharacters,
                request.ContentLength.HasValue && request.ContentLength.Value <= int.MaxValue
                    ? (int)request.ContentLength.Value
                    : 4096));
            char[] buffer = new char[4096];
            int totalCharacters = 0;
            int read;
            while ((read = await reader.ReadAsync(
                       buffer.AsMemory(),
                       request.HttpContext.RequestAborted)) > 0)
            {
                totalCharacters += read;
                if (totalCharacters > MaxRequestCharacters)
                    return null;

                body.Append(buffer, 0, read);
            }

            return body.ToString();
        }

        private static bool TryBuildSafePayload(
            JObject clientPayload,
            string accountName,
            out JObject safePayload,
            out string validationError)
        {
            safePayload = null;
            validationError = "invalid Discord payload";

            if (clientPayload.HasValues == false
                || clientPayload.Property("content") != null
                || clientPayload.Property("attachments") != null
                || clientPayload.Property("embeds")?.Value is not JArray embeds
                || embeds.Count != 1
                || embeds[0] is not JObject clientEmbed)
                return false;

            string description = ReadString(clientEmbed["description"], 256);
            string eventKind = ExtractEventKind(description);
            if (eventKind == null)
            {
                validationError = "invalid anti-macro event";
                return false;
            }

            if (clientEmbed["fields"] is not JArray clientFields || clientFields.Count > 32)
                return false;

            JObject fieldsByName = new();
            foreach (JToken token in clientFields)
            {
                if (token is not JObject field)
                    return false;

                string name = ReadString(field["name"], 128);
                if (string.IsNullOrEmpty(name) || fieldsByName.Property(name) != null)
                    continue;

                fieldsByName[name] = ReadString(field["value"], MaxFieldCharacters);
            }

            string process = ReadField(fieldsByName, "Process", "game1127.dll (PID unavailable)", 128);
            if (!IsSafeProcessValue(process))
                process = "game1127.dll (PID unavailable)";

            string injectedEvents = ReadField(fieldsByName, "Injected Events", "Unavailable", 32);
            if (!int.TryParse(injectedEvents, out int parsedEvents)
                || parsedEvents < 0
                || parsedEvents > MaxInjectedEvents)
                injectedEvents = "Unavailable";

            safePayload = new JObject
            {
                ["username"] = MacroUsername,
                ["allowed_mentions"] = new JObject { ["parse"] = new JArray() },
                ["embeds"] = new JArray
                {
                    new JObject
                    {
                        ["title"] = MacroTitle,
                        ["description"] = $"Injected {eventKind} input burst detected while **DAoC** was focused.",
                        ["color"] = MacroColor,
                        ["footer"] = new JObject { ["text"] = "Blackthorn • Anti-Macro Monitor" },
                        ["fields"] = BuildFields(
                            new JArray
                            {
                                Field("Account", SanitizeText(accountName, MaxSmallFieldCharacters), true),
                                Field("Character", ReadField(fieldsByName, "Character", "Unavailable", MaxSmallFieldCharacters), true),
                                Field("Process", process, true),
                                Field("Zone", ReadField(fieldsByName, "Zone", "Unavailable", MaxSmallFieldCharacters), true),
                                Field("Level / Class", ReadField(fieldsByName, "Level / Class", "Unavailable", MaxSmallFieldCharacters), true),
                                Field("Started", "", true),
                                Field("Capture Window", "30 seconds", true),
                                Field("Injected Events", injectedEvents, true),
                                Field("Observed Activity", ReadField(fieldsByName, "Observed Activity", "No detailed activity recorded.", MaxActivityCharacters), false)
                            },
                            DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    }
                }
            };

            return true;
        }

        private static JObject BuildManualTestPayload(
            string accountName,
            string characterName,
            string zoneName,
            string levelAndClass)
        {
            JObject payload = new()
            {
                ["username"] = MacroUsername,
                ["allowed_mentions"] = new JObject { ["parse"] = new JArray() },
                ["embeds"] = new JArray
                {
                    new JObject
                    {
                        ["title"] = "Macro Detection (TEST)",
                        ["description"] = "Manual test of the anti-macro Discord relay. No player input was flagged.",
                        ["color"] = MacroColor,
                        ["footer"] = new JObject { ["text"] = "Blackthorn • Anti-Macro Monitor • Test" },
                        ["fields"] = BuildFields(
                            new JArray
                            {
                                Field("Account", SanitizeText(accountName, MaxSmallFieldCharacters), true),
                                Field("Character", SanitizeText(characterName, MaxSmallFieldCharacters), true),
                                Field("Process", "server command", true),
                                Field("Zone", SanitizeText(zoneName, MaxSmallFieldCharacters), true),
                                Field("Level / Class", SanitizeText(levelAndClass, MaxSmallFieldCharacters), true),
                                Field("Started", "", true),
                                Field("Capture Window", "Manual test", true),
                                Field("Injected Events", "0", true),
                                Field("Observed Activity", "Manual administrator test of the server-owned Discord webhook relay.", false)
                            },
                            DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    }
                }
            };

            return payload;
        }

        private static JArray BuildFields(JArray fields, long startedAtUnixSeconds)
        {
            if (fields == null)
                return new JArray();

            foreach (JToken token in fields)
            {
                if (token is JObject field
                    && string.Equals((string)field["name"], "Started", StringComparison.Ordinal))
                {
                    field["value"] = $"<t:{startedAtUnixSeconds}:f>";
                }
            }

            return fields;
        }

        private static long ExtractStartedAt(JObject payload)
        {
            string started = (string)payload["embeds"]?[0]?["fields"]?
                .FirstOrDefault(token => string.Equals((string)token["name"], "Started", StringComparison.Ordinal))?["value"];
            if (started != null
                && started.StartsWith("<t:", StringComparison.Ordinal)
                && long.TryParse(started.Substring(3, started.IndexOf(':', 3) - 3), out long timestamp))
                return timestamp;

            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        private static string ExtractEventKind(string description)
        {
            const string prefix = "Injected ";
            const string suffix = " input burst detected while **DAoC** was focused.";
            if (description == null
                || !description.StartsWith(prefix, StringComparison.Ordinal)
                || !description.EndsWith(suffix, StringComparison.Ordinal))
                return null;

            string eventKind = description.Substring(prefix.Length, description.Length - prefix.Length - suffix.Length);
            return eventKind == "keyboard" || eventKind == "mouse" ? eventKind : null;
        }

        private static string ReadField(JObject fields, string name, string fallback, int maxCharacters)
        {
            string value = fields[name]?.Value<string>();
            return string.IsNullOrWhiteSpace(value)
                ? fallback
                : SanitizeText(value, maxCharacters);
        }

        private static string ReadString(JToken token, int maxCharacters)
        {
            if (token == null || token.Type != JTokenType.String)
                return string.Empty;

            return SanitizeText(token.Value<string>(), maxCharacters);
        }

        private static string SanitizeText(string value, int maxCharacters)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            var sanitized = new StringBuilder(Math.Min(value.Length, maxCharacters));
            foreach (char character in value)
            {
                if (sanitized.Length >= maxCharacters)
                    break;
                if (char.IsControl(character) && character != '\n' && character != '\r' && character != '\t')
                    continue;

                // Do not allow a client-controlled value to create a Discord mention
                // or escape the formatting used by the launcher activity field.
                if (character == '@')
                {
                    if (sanitized.Length + 2 > maxCharacters)
                        break;

                    sanitized.Append("@\u200B");
                }
                else if (character == '`')
                    sanitized.Append('\'');
                else
                    sanitized.Append(character);
            }

            return sanitized.ToString().Trim();
        }

        private static bool IsSafeProcessValue(string process)
        {
            const string prefix = "game1127.dll (PID ";
            return process.StartsWith(prefix, StringComparison.Ordinal)
                && process.EndsWith(')')
                && process.Length <= 128
                && IsAsciiDigits(process.Substring(prefix.Length, process.Length - prefix.Length - 1));
        }

        private static JObject Field(string name, string value, bool inline)
        {
            return new JObject
            {
                ["name"] = name,
                ["value"] = value,
                ["inline"] = inline
            };
        }

        private static async Task<RelayResult> SendToDiscord(
            string operation,
            Uri webhookUri,
            string messageId,
            JObject payload,
            CancellationToken cancellationToken)
        {
            Uri targetUri = BuildTargetUri(operation, webhookUri, messageId);
            using var request = new HttpRequestMessage(
                operation == "edit" ? HttpMethod.Patch : HttpMethod.Post,
                targetUri)
            {
                Content = new StringContent(payload.ToString(Formatting.None), Encoding.UTF8, "application/json")
            };

            using HttpResponseMessage response = await DiscordHttpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                string failedMessageId = operation == "edit" ? messageId : null;
                throw new DiscordRelayException(
                    $"Discord returned {(int)response.StatusCode} ({response.StatusCode})",
                    failedMessageId);
            }

            if (operation != "create")
                return new RelayResult(null);

            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            JObject createdMessage;
            try
            {
                createdMessage = JObject.Parse(responseBody);
            }
            catch (JsonException)
            {
                throw new DiscordRelayException("Discord returned an invalid create response", null);
            }

            string createdMessageId = createdMessage["id"]?.Value<string>();
            if (!IsValidMessageId(createdMessageId))
                throw new DiscordRelayException("Discord did not return a valid message id", null);

            return new RelayResult(createdMessageId);
        }

        private static Uri BuildTargetUri(string operation, Uri webhookUri, string messageId)
        {
            if (operation != "edit")
            {
                var builder = new UriBuilder(webhookUri)
                {
                    Query = operation == "create" ? "wait=true" : string.Empty
                };
                return builder.Uri;
            }

            return new Uri(webhookUri, webhookUri.AbsolutePath.TrimEnd('/') + "/messages/" + messageId);
        }

        private static bool IsValidMessageId(string messageId)
        {
            if (string.IsNullOrEmpty(messageId) || messageId.Length > MaxMessageIdCharacters)
                return false;

            for (int i = 0; i < messageId.Length; i++)
            {
                if (messageId[i] < '0' || messageId[i] > '9')
                    return false;
            }

            return true;
        }

        private static bool IsAsciiDigits(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;

            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                    return false;
            }

            return true;
        }

        private static ActiveAlert GetActiveAlert(string accountName)
        {
            lock (ActiveAlertsLock)
            {
                if (!ActiveAlerts.TryGetValue(accountName, out ActiveAlert alert))
                    return null;

                if (DateTimeOffset.UtcNow - alert.UpdatedAtUtc > ActiveAlertLifetime)
                {
                    ActiveAlerts.Remove(accountName);
                    return null;
                }

                return alert;
            }
        }

        private static void StoreActiveAlert(string accountName, ActiveAlert alert)
        {
            lock (ActiveAlertsLock)
            {
                if (!ActiveAlerts.ContainsKey(accountName) && ActiveAlerts.Count >= MaxActiveAlerts)
                    RemoveOldestAlert();

                ActiveAlerts[accountName] = alert with { UpdatedAtUtc = DateTimeOffset.UtcNow };
            }
        }

        private static void CleanupExpiredAlerts()
        {
            lock (ActiveAlertsLock)
            {
                DateTimeOffset expirationTime = DateTimeOffset.UtcNow - ActiveAlertLifetime;
                List<string> expiredAccounts = null;

                foreach (KeyValuePair<string, ActiveAlert> entry in ActiveAlerts)
                {
                    if (entry.Value.UpdatedAtUtc >= expirationTime)
                        continue;

                    expiredAccounts ??= new List<string>();
                    expiredAccounts.Add(entry.Key);
                }

                if (expiredAccounts == null)
                    return;

                foreach (string accountName in expiredAccounts)
                    ActiveAlerts.Remove(accountName);
            }
        }

        private static void RemoveOldestAlert()
        {
            string oldestAccount = null;
            DateTimeOffset oldestUpdatedAt = DateTimeOffset.MaxValue;

            foreach (KeyValuePair<string, ActiveAlert> entry in ActiveAlerts)
            {
                if (entry.Value.UpdatedAtUtc >= oldestUpdatedAt)
                    continue;

                oldestAccount = entry.Key;
                oldestUpdatedAt = entry.Value.UpdatedAtUtc;
            }

            if (oldestAccount != null)
                ActiveAlerts.Remove(oldestAccount);
        }

        private static void RemoveActiveAlertIfMessageMatches(string accountName, string messageId)
        {
            lock (ActiveAlertsLock)
            {
                if (ActiveAlerts.TryGetValue(accountName, out ActiveAlert alert)
                    && string.Equals(alert.MessageId, messageId, StringComparison.Ordinal))
                    ActiveAlerts.Remove(accountName);
            }
        }

        private static async Task WriteError(HttpContext context, int statusCode, string error)
        {
            if (context.Response.HasStarted)
                return;

            context.Response.StatusCode = statusCode;
            await context.Response.WriteAsJsonAsync(new { success = false, error }, context.RequestAborted);
        }

        private sealed class RelayRequest
        {
            [JsonProperty("operation")]
            public string Operation { get; set; }

            [JsonProperty("messageId")]
            public string MessageId { get; set; }

            [JsonProperty("payload")]
            public JObject Payload { get; set; }
        }

        private sealed record ActiveAlert(
            string MessageId,
            long StartedAtUnixSeconds,
            DateTimeOffset UpdatedAtUtc = default);

        private sealed record RelayResult(string MessageId);

        private sealed class DiscordRelayException : Exception
        {
            public DiscordRelayException(string message, string messageId)
                : base(message)
            {
                MessageId = messageId;
            }

            public string MessageId { get; }
        }
    }
}
