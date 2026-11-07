using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS.Bots
{
    /// <summary>
    /// A bot's launcher session. HTTP and JSON run asynchronously; only Tick consumes results on
    /// the game loop. Each bot sends its own BT token through the real routes; the bot-side global
    /// transport budget provides backpressure while live bot tokens bypass the player API limiter.
    /// </summary>
    internal sealed class BotQuestClient : IDisposable
    {
        private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(10) };
        private static readonly SemaphoreSlim RequestsInFlight = new(8);
        // Keep thousands of bots from becoming waiting async state machines behind the eight
        // transport slots. Callers retry through their normal pacing when admission is full.
        private static readonly SemaphoreSlim RequestAdmission = new(128);
        private static readonly System.Text.Json.JsonSerializerOptions RecipeJsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);
        private static readonly System.Text.Json.JsonSerializerOptions QuestJsonOptions = CreateQuestJsonOptions();
        private static readonly System.Text.Json.JsonSerializerOptions CatalogJsonOptions = CreateCatalogJsonOptions();
        private static readonly BotQuestMarkerCache QuestMarkers = new();
        private static readonly Uri DefaultAddress = new("http://127.0.0.1:5000/");
        private readonly HttpClient _http;
        private readonly Uri _address;
        private readonly CancellationTokenSource _stop = new();
        private Task<Response> _pending;
        private RequestKind _kind;
        private string _token;
        private long _nextJournal;
        private long _nextCatalog;
        private long _retryAt;
        private bool _disposed;
        private bool _wasQuesting;
        private Task<ActionResponse> _action;

        private enum RequestKind { Journal, Catalog, Finish }

        internal sealed class Response
        {
            public bool Success { get; set; }
            public List<BTUIQuest> Quests { get; set; } = new();
            /// <summary>The journal is the same as at <see cref="QuestStateVersion"/>; no quests were sent.</summary>
            public bool Unchanged { get; set; }
            public long? QuestStateVersion { get; set; }
            /// <summary>The catalog's state token; with <see cref="Unchanged"/>, the catalog this bot holds is current.</summary>
            public string CatalogVersion { get; set; }
        }

        // The quest state version of the journal this bot holds, sent back so an unchanged journal
        // is not rebuilt, sent and read again on every poll.
        private long? _journalVersion;
        // The same for the catalog. Its state token leaves out time (daily rotations, timed quests), so
        // a full catalog is still fetched every ten minutes.
        private string _catalogVersion;
        private long _catalogFullAt;
        private const int CatalogFullRefreshMilliseconds = 600_000;

        internal sealed class ActionResponse
        {
            internal ActionResponse(JObject json) { Json = json; }
            internal ActionResponse(RecipeReply catalog) { Catalog = catalog; }
            internal JObject Json { get; }
            internal RecipeReply Catalog { get; }
            internal bool? Success => Catalog != null ? Catalog.success : Json.Value<bool?>("success");
        }

        public BotQuestClient() : this(SharedHttp, ReadAddress()) { }
        internal BotQuestClient(HttpClient http, Uri address) { _http = http; _address = address; }

        public IReadOnlyList<BTUIQuest> Journal { get; private set; } = Array.Empty<BTUIQuest>();
        public IReadOnlyList<BTUIQuest> Catalog { get; private set; } = Array.Empty<BTUIQuest>();
        public bool Ready { get; private set; }
        public int Requests { get; private set; }
        public int Failures { get; private set; }
        public double LastMilliseconds { get; private set; }
        public string Status { get; private set; } = "waiting for launcher API";
        internal bool Enabled => !_disposed && _address != null;
        /// <summary>The launcher API this client talks to; null when bot API calls are off.</summary>
        internal Uri Address => _address;

        private static Uri ReadAddress()
            => ResolveAddress(Environment.GetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL"),
                Environment.GetEnvironmentVariable("Kestrel__Endpoints__Http__Url"));

        internal static Uri ResolveAddress(string configured, string localEndpoint)
        {
            if (string.Equals(configured, "off", StringComparison.OrdinalIgnoreCase)) return null;
            if (string.IsNullOrWhiteSpace(configured)) configured = localEndpoint;
            return Uri.TryCreate(configured, UriKind.Absolute, out Uri address) && address.IsLoopback
                && (address.Scheme == "http" || address.Scheme == "https") ? address : DefaultAddress;
        }

        public void Tick(BotPlayer bot, long now, bool questing, bool allowPolling = true)
        {
            if (_disposed || _address == null || bot.ObjectState != GameObject.eObjectState.Active)
                return;

            if (_pending != null)
            {
                if (!_pending.IsCompleted) return;
                try
                {
                    Response response = _pending.GetAwaiter().GetResult();
                    if (!response.Success) throw new HttpRequestException("Quest API rejected the request");
                    if (_kind == RequestKind.Catalog)
                    {
                        if (!response.Unchanged)
                        {
                            Catalog = response.Quests ?? new();
                            _catalogFullAt = now;
                        }
                        _catalogVersion = response.CatalogVersion;
                        Ready = true;
                    }
                    else if (_kind == RequestKind.Journal)
                    {
                        if (!response.Unchanged)
                            Journal = response.Quests ?? new();
                        _journalVersion = response.QuestStateVersion;
                    }
                    Status = "ok";
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
                {
                    Failures++;
                    // Never report tokens, response bodies or request headers in bot diagnostics.
                    Status = "quest API unavailable or request rejected";
                    _retryAt = now + 60_000;
                }
                _pending = null;
            }

            if (_action is { IsCompleted: false }) return;
            _action = null;
            if (now < _retryAt || bot.Client?.Account == null) return;
            if (_token == null)
            {
                if (ApiHost.algorithm == null) return; // No API host in offline gameplay tests.
                _token = LoginRouteHandler.GetOrCreateAccessToken(bot.Client.Account, "autobot", "starting bot quest session");
                // Fake clients are not necessarily in the socket-client index. This is the normal
                // validated token cache, not a second authentication scheme or an auth bypass.
                BlackthornWebSocket.RegisterBotToken(_token, bot);
                _nextJournal = now + Util.Random(0, 10_000);
                _nextCatalog = _nextJournal;
            }
            if (!allowPolling) return;

            // Do not wait out the idle one-minute poll after accepting a new quest.
            if (questing && !_wasQuesting) _nextJournal = Math.Min(_nextJournal, now);
            _wasQuesting = questing;

            if (now >= _nextJournal)
            {
                _nextJournal = now + (questing ? 10_000 : 60_000) + Util.Random(0, 2000);
                Start(RequestKind.Journal, "quests/get", now);
            }
            else if (now >= _nextCatalog)
            {
                _nextCatalog = now + 60_000 + Util.Random(0, 10_000);
                Start(RequestKind.Catalog, "quests/catalog", now);
            }
        }

        public bool Finish(int questId, List<string> rewards, long now)
        {
            if (_disposed || _pending != null || _action is { IsCompleted: false } || _token == null || now < _retryAt) return false;
            return Start(RequestKind.Finish, "quests/finish", now,
                new { questId, newSystem = true, selectedOptionalRewards = rewards });
        }

        private bool Start(RequestKind kind, string path, long now, object body = null)
        {
            if (!RequestAdmission.Wait(0))
            {
                _retryAt = Math.Max(_retryAt, now + 1000);
                return false;
            }

            _kind = kind;
            Requests++;
            try
            {
                _pending = SendAsync(path, _token, body, _stop.Token, admitted: true,
                    knownVersion: kind switch
                    {
                        RequestKind.Journal => _journalVersion?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        RequestKind.Catalog when now - _catalogFullAt < CatalogFullRefreshMilliseconds => _catalogVersion,
                        _ => null
                    });
                return true;
            }
            catch
            {
                RequestAdmission.Release();
                throw;
            }
        }

        // Economy actions share the bot's authenticated launcher session, connection pool and
        // global concurrency budget. A mutation is never retried by the transport.
        internal bool TryAction(BotPlayer bot, string path, object body, out Task<ActionResponse> action)
        {
            action = null;
            if (_disposed || _address == null || _pending != null || _action is { IsCompleted: false }) return false;
            if (_token == null)
            {
                if (ApiHost.algorithm == null || bot.Client?.Account == null) return false;
                _token = LoginRouteHandler.GetOrCreateAccessToken(bot.Client.Account, "autobot", "starting bot player session");
            }
            if (!RequestAdmission.Wait(0)) return false;
            BlackthornWebSocket.RegisterBotToken(_token, bot);
            try
            {
                action = _action = SendJsonAsync(path, _token, body, _stop.Token, admitted: true);
                return true;
            }
            catch
            {
                RequestAdmission.Release();
                throw;
            }
        }

        internal Task<Response> SendAsync(string path, string token, object body, CancellationToken cancellation)
            => SendAsync(path, token, body, cancellation, admitted: false);

        private async Task<Response> SendAsync(string path, string token, object body, CancellationToken cancellation, bool admitted,
            string knownVersion = null)
            => await SendAndReadAsync<Response>(path, token, body, cancellation,
                path == "quests/catalog" ? ReadCatalogResponse : ReadQuestResponse, admitted, knownVersion).ConfigureAwait(false);

        internal void ReleaseAction(Task<ActionResponse> action)
        {
            if (action.IsCompleted && ReferenceEquals(_action, action)) _action = null;
        }

        internal Task<ActionResponse> SendJsonAsync(string path, string token, object body, CancellationToken cancellation)
            => SendJsonAsync(path, token, body, cancellation, admitted: false);

        private async Task<ActionResponse> SendJsonAsync(string path, string token, object body, CancellationToken cancellation, bool admitted)
            => await SendAndReadAsync(path, token, body, cancellation,
                reader => ReadActionResponse(path, reader), admitted).ConfigureAwait(false);

        private async Task<T> SendAndReadAsync<T>(string path, string token, object body, CancellationToken cancellation,
            Func<Stream, T> read, bool admitted = false, string knownVersion = null)
        {
            bool admittedHere = admitted;
            bool inFlight = false;
            if (!admittedHere)
            {
                if (!RequestAdmission.Wait(0))
                    throw new HttpRequestException("Bot request budget is busy");
                admittedHere = true;
            }

            long started = Stopwatch.GetTimestamp();
            try
            {
                await RequestsInFlight.WaitAsync(cancellation).ConfigureAwait(false);
                inFlight = true;
                using HttpRequestMessage request = new(body == null ? HttpMethod.Get : HttpMethod.Post, new Uri(_address, path));
                request.Headers.Add("BT", token);
                // Always ask for versioned replies on the journal and catalog; the first has no version to match.
                if (path == "quests/get")
                    request.Headers.Add(GetQuests.QuestVersionHeader, knownVersion ?? "");
                else if (path == "quests/catalog")
                    request.Headers.Add(GetQuests.CatalogVersionHeader, knownVersion ?? "");
                if (body != null) request.Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");
                using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                // Keep the response body streaming so the transport does not first retain
                // a second full response buffer before deserialization. Avoid the UTF-16
                // response copy and the quest response's large JToken tree.
                using Stream stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
                return read(stream);
            }
            finally
            {
                LastMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (inFlight) RequestsInFlight.Release();
                if (admittedHere) RequestAdmission.Release();
            }
        }

        internal static Response ReadQuestResponse(Stream stream)
            => ReadQuestResponse(stream, QuestJsonOptions);

        internal static Response ReadCatalogResponse(Stream stream)
            => ReadQuestResponse(stream, CatalogJsonOptions);

        private static Response ReadQuestResponse(Stream stream, System.Text.Json.JsonSerializerOptions options)
        {
            try
            {
                Response response = System.Text.Json.JsonSerializer.Deserialize<Response>(stream, options)
                    ?? throw new JsonSerializationException("Missing quest response");
                if (response.Quests != null)
                    foreach (BTUIQuest quest in response.Quests)
                        if (quest != null) quest.Markers = QuestMarkers.Share(quest.ID, quest.Markers);
                return response;
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new JsonSerializationException("Invalid quest response", ex);
            }
        }

        private static System.Text.Json.JsonSerializerOptions CreateQuestJsonOptions()
        {
            // The HTTP routes still return the real launcher response. A bot only retains the
            // fields used by BotQuesting; skip rich display data before allocating its objects.
            var resolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver();
            resolver.Modifiers.Add(static info =>
            {
                if (info.Type != typeof(BTUIQuest) && info.Type != typeof(BTUIMapMarker)) return;
                for (int i = info.Properties.Count - 1; i >= 0; i--)
                {
                    string name = info.Properties[i].Name;
                    bool keep = info.Type == typeof(BTUIQuest)
                        ? name is "id" or "activeStepIds" or "isFinished" or "isLocked" or "isTimeTrial"
                            or "recommendedLevel" or "minLevel" or "experienceReward" or "isAreaQuest" or "markers"
                        : name is "name" or "type" or "x" or "y" or "z" or "zoneId" or "objectId" or "questStepId";
                    if (!keep) info.Properties.RemoveAt(i);
                }
            });
            return new(System.Text.Json.JsonSerializerDefaults.Web) { TypeInfoResolver = resolver };
        }

        private static System.Text.Json.JsonSerializerOptions CreateCatalogJsonOptions()
        {
            var options = CreateQuestJsonOptions();
            options.Converters.Add(new BotCatalogMarkerReader());
            return options;
        }

        private sealed class JsonCharPool : IArrayPool<char>
        {
            internal static readonly JsonCharPool Shared = new();
            public char[] Rent(int minimumLength) => ArrayPool<char>.Shared.Rent(minimumLength);
            public void Return(char[] array) => ArrayPool<char>.Shared.Return(array);
        }

        internal static ActionResponse ReadActionResponse(string path, Stream stream)
        {
            if (path == "craft/recipes")
            {
                // Keep downloading the native API response for load testing, but do
                // not build JTokens for thousands of unused rich item-detail fields.
                RecipeReply reply;
                try
                {
                    // The native API emits UTF-8. Skipping rich fields at the byte
                    // level avoids allocating their unused strings and boxed numbers.
                    reply = System.Text.Json.JsonSerializer.Deserialize<RecipeReply>(stream, RecipeJsonOptions)
                        ?? throw new JsonSerializationException("Missing recipe response");
                }
                catch (System.Text.Json.JsonException ex)
                {
                    // Keep the transport's existing failure accounting/recovery contract.
                    throw new JsonSerializationException("Invalid recipe response", ex);
                }
                // Keep recipes typed through the game-loop handoff. Materializing a
                // JToken tree here and converting selected recipes back into objects
                // dominated the remaining recipe-response allocations.
                return new ActionResponse(reply);
            }
            // Big replies of which the bot reads a few fields: a server 10 GC trace (2026-11-07) had full JObject
            // trees of these (searchmarket ~68 KB at 6/s, the open craft order list ~66 KB) as 22% of all the
            // server's allocation, and _openOrders kept its tree alive for the whole workshop visit.
            if (path == "searchmarket")
                return new ActionResponse(ReadSlimReply(stream, "items", static offer => Pick(offer, "objectId")));
            if (path == "craft/order/list")
                return new ActionResponse(ReadSlimReply(stream, "players", static player =>
                {
                    JObject slim = Pick(player, "playerName");
                    if (player.TryGetProperty("orders", out System.Text.Json.JsonElement orders) && orders.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        JArray kept = new();
                        foreach (System.Text.Json.JsonElement order in orders.EnumerateArray())
                            kept.Add(order.ValueKind == System.Text.Json.JsonValueKind.Object ? Pick(order, "id", "itemIdNb", "itemStats") : Copy(order));
                        slim["orders"] = kept;
                    }
                    return slim;
                }));
            using StreamReader text = new(stream, Encoding.UTF8);
            using JsonTextReader reader = new(text) { ArrayPool = JsonCharPool.Shared };
            JObject result = JObject.Load(reader, new JsonLoadSettings { LineInfoHandling = LineInfoHandling.Ignore });
            while (reader.Read()) { } // Reject trailing JSON just as JObject.Parse does.
            return new ActionResponse(result);
        }

        /// <summary>
        /// The reply's top-level scalars (success, error, ...) and, of its <paramref name="arrayName"/> array, only
        /// what <paramref name="item"/> keeps of each object. The UTF-8 is parsed into pooled buffers, not a JToken tree.
        /// </summary>
        internal static JObject ReadSlimReply(Stream stream, string arrayName, Func<System.Text.Json.JsonElement, JToken> item)
        {
            try
            {
                using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(stream);
                System.Text.Json.JsonElement root = document.RootElement;
                if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
                    throw new JsonSerializationException("Expected a JSON object reply");
                JObject result = new();
                foreach (System.Text.Json.JsonProperty property in root.EnumerateObject())
                {
                    System.Text.Json.JsonValueKind kind = property.Value.ValueKind;
                    if (property.NameEquals(arrayName) && kind == System.Text.Json.JsonValueKind.Array)
                    {
                        JArray items = new();
                        foreach (System.Text.Json.JsonElement element in property.Value.EnumerateArray())
                            items.Add(element.ValueKind == System.Text.Json.JsonValueKind.Object ? item(element) : Copy(element));
                        result[property.Name] = items;
                    }
                    else if (kind is not (System.Text.Json.JsonValueKind.Object or System.Text.Json.JsonValueKind.Array))
                        result[property.Name] = Copy(property.Value);
                }
                return result;
            }
            catch (System.Text.Json.JsonException ex)
            {
                // Keep the transport's existing failure accounting/recovery contract.
                throw new JsonSerializationException("Invalid action response", ex);
            }
        }

        private static JObject Pick(System.Text.Json.JsonElement source, params string[] names)
        {
            JObject picked = new();
            foreach (string name in names)
                if (source.TryGetProperty(name, out System.Text.Json.JsonElement value))
                    picked[name] = Copy(value);
            return picked;
        }

        private static JToken Copy(System.Text.Json.JsonElement value) => value.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String => new JValue(value.GetString()),
            System.Text.Json.JsonValueKind.True => new JValue(true),
            System.Text.Json.JsonValueKind.False => new JValue(false),
            System.Text.Json.JsonValueKind.Null => JValue.CreateNull(),
            System.Text.Json.JsonValueKind.Number when value.TryGetInt64(out long whole) => new JValue(whole),
            System.Text.Json.JsonValueKind.Number => new JValue(value.GetDouble()),
            _ => JToken.Parse(value.GetRawText())
        };

        internal sealed class RecipeReply
        {
            public bool? success { get; set; }
            public RecipeList recipes { get; set; }
        }
        internal sealed class RecipeList { public List<BotCraftRecipe> recipes { get; set; } }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stop.Cancel();
            BlackthornWebSocket.UnregisterBotToken(_token);
            // Observe an in-flight failure even if this bot will never tick again.
            if (_pending != null) _ = _pending.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            if (_action != null) _ = _action.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            _pending = null;
            _action = null;
            Journal = Array.Empty<BTUIQuest>();
            Catalog = Array.Empty<BTUIQuest>();
            Ready = false;
            _stop.Dispose();
        }
    }
}
