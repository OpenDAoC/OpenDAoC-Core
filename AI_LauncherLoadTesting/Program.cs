using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace AI_LauncherLoadTesting;

internal static class Program
{
    private static readonly string[] LauncherWindows = ["Chat", "Friends", "Map", "Inventory", "Quests", "Crafting", "Character", "Social"];

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task<int> Main(string[] args)
    {
        LoadTestOptions options = LoadTestOptions.Parse(args);
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };

        Console.WriteLine($"Blackthorn launcher load test starting: {options.Accounts} accounts -> {options.BaseUrl}");
        Console.WriteLine($"Traffic profile={options.TrafficProfile}, login concurrency={options.LoginConcurrency}, SignalR concurrency={options.ConnectConcurrency}, requested friend pairs={options.FriendPairs}");
        Console.WriteLine($"Sustained load: account/home every {options.AccountHomePollSeconds}s; SignalR hub bursts every {options.HubIntervalSeconds}s; account writes every {options.AccountWriteEveryIntervals} home interval(s); friend churn every {options.FriendChurnEveryIntervals} home interval(s); reconnect churn every {options.ConnectionChurnEveryIntervals} home interval(s).");

        using var http = new HttpClient(new SocketsHttpHandler
        {
            MaxConnectionsPerServer = Math.Max(options.ConnectConcurrency, options.LoginConcurrency) + 100,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All
        })
        {
            BaseAddress = options.BaseUrl,
            Timeout = TimeSpan.FromSeconds(options.HttpTimeoutSeconds)
        };
        if (!string.IsNullOrWhiteSpace(options.BtApiKey))
        {
            http.DefaultRequestHeaders.TryAddWithoutValidation("BTAPI_KEY", options.BtApiKey);
            http.DefaultRequestHeaders.TryAddWithoutValidation("X-Blackthorn-Load-Test", "true");
        }

        var metrics = new LoadTestMetrics();
        Stopwatch total = Stopwatch.StartNew();

        if (options.Provision)
        {
            await ProvisionAccounts(http, options, metrics, cts.Token);
        }

        List<LauncherClient> clients = await LoginAccounts(http, options, metrics, cts.Token);
        if (clients.Count == 0)
        {
            Console.WriteLine("No accounts logged in successfully. Stopping.");
            metrics.Print(total.Elapsed);
            return 2;
        }

        await ConnectSignalR(clients, options, metrics, cts.Token);
        await ExerciseHubMethods(clients, options, metrics, cts.Token);
        await ExerciseAccountApi(http, clients, options, metrics, cts.Token);
        await ExerciseFriendWorkflow(http, clients, options, metrics, cts.Token);

        Console.WriteLine($"Running sustained load with {clients.Count(c => c.Connection?.State == HubConnectionState.Connected)} SignalR connections for {options.HoldSeconds}s.");
        await RunSustainedLoad(http, clients, options, metrics, cts.Token);

        await Disconnect(clients, metrics);
        metrics.Print(total.Elapsed);
        return metrics.Failures == 0 ? 0 : 1;
    }

    private static async Task ProvisionAccounts(HttpClient http, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.BtApiKey))
        {
            Console.WriteLine("Skipping /internal/loadtestauth because --btapi-key was not supplied.");
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/loadtestauth");
        request.Content = JsonContent.Create(new
        {
            username = options.AccountPrefix,
            password = options.Password,
            accountsCount = options.Accounts
        }, options: JsonOptions);

        Stopwatch sw = Stopwatch.StartNew();
        using HttpResponseMessage response = await http.SendAsync(request, ct);
        string body = await response.Content.ReadAsStringAsync(ct);
        bool ok = response.IsSuccessStatusCode && IsSuccess(body);
        metrics.RecordHttp("/internal/loadtestauth", ok, sw.Elapsed);
        Console.WriteLine(ok
            ? $"Provisioned or verified {options.Accounts} load-test accounts."
            : $"Provisioning failed: HTTP {(int)response.StatusCode} {body}");
    }

    private static async Task<List<LauncherClient>> LoginAccounts(HttpClient http, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct)
    {
        var clients = new ConcurrentBag<LauncherClient>();
        await Parallel.ForEachAsync(
            Enumerable.Range(1, options.Accounts),
            new ParallelOptions { MaxDegreeOfParallelism = options.LoginConcurrency, CancellationToken = ct },
            async (index, token) =>
            {
                string accountName = $"{options.AccountPrefix}botv11{index}".ToLowerInvariant();
                LoginResult? login = await LoginWithRetries(http, accountName, options, metrics, token);
                if (login?.Success == true && !string.IsNullOrWhiteSpace(login.AccessToken))
                {
                    clients.Add(new LauncherClient(index, accountName, login.AccessToken));
                }
            });

        List<LauncherClient> ordered = clients.OrderBy(client => client.Index).ToList();
        Console.WriteLine($"Logged in {ordered.Count}/{options.Accounts} accounts.");
        return ordered;
    }

    private static async Task<LoginResult?> LoginWithRetries(HttpClient http, string accountName, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= options.LoginRetries; attempt++)
        {
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/login")
                {
                    Content = JsonContent.Create(new
                    {
                        username = accountName,
                        password = options.Password,
                        version = options.Version
                    }, options: JsonOptions)
                };
                using HttpResponseMessage response = await http.SendAsync(request, ct);

                string body = await response.Content.ReadAsStringAsync(ct);
                bool retryable = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
                LoginResult? login = Deserialize<LoginResult>(body);
                bool ok = response.IsSuccessStatusCode && login?.Success == true && !string.IsNullOrWhiteSpace(login.AccessToken);
                metrics.RecordHttp("/login", ok, sw.Elapsed);

                if (ok)
                {
                    return login;
                }

                if (!retryable || attempt == options.LoginRetries)
                {
                    metrics.RecordFailure($"/login failed for {accountName}: HTTP {(int)response.StatusCode} {Trim(body)}");
                    return null;
                }
            }
            catch (Exception ex) when (attempt < options.LoginRetries && !ct.IsCancellationRequested)
            {
                metrics.RecordHttp("/login", false, sw.Elapsed);
                if (options.Verbose)
                    Console.WriteLine($"/login retry for {accountName}: {ex.Message}");
            }

            await Task.Delay(ComputeBackoff(attempt, options.LoginRetryDelayMs), ct);
        }

        return null;
    }

    private static async Task ConnectSignalR(List<LauncherClient> clients, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct)
    {
        await Parallel.ForEachAsync(
            clients,
            new ParallelOptions { MaxDegreeOfParallelism = options.ConnectConcurrency, CancellationToken = ct },
            async (client, token) =>
            {
                await ConnectOneSignalR(client, options, metrics, token);
            });

        Console.WriteLine($"Connected {clients.Count(c => c.Connection?.State == HubConnectionState.Connected)}/{clients.Count} SignalR clients.");
    }

    private static async Task ConnectOneSignalR(LauncherClient client, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            HubConnection connection = new HubConnectionBuilder()
                .WithUrl(new Uri(options.BaseUrl, "/launcherhub"), httpOptions =>
                {
                    httpOptions.AccessTokenProvider = () => Task.FromResult<string?>(client.AccessToken);
                })
                .AddMessagePackProtocol()
                .WithAutomaticReconnect()
                .Build();

            RegisterHandlers(connection, client, metrics);
            await connection.StartAsync(ct);
            client.Connection = connection;
            metrics.RecordSignalRConnect(true, sw.Elapsed);
        }
        catch (Exception ex)
        {
            metrics.RecordSignalRConnect(false, sw.Elapsed);
            metrics.RecordFailure($"SignalR connect failed for {client.AccountName}: {ex.Message}");
        }
    }

    private static void RegisterHandlers(HubConnection connection, LauncherClient client, LoadTestMetrics metrics)
    {
        connection.Closed += ex =>
        {
            metrics.RecordSignalRClosed(ex == null);
            if (ex != null && client.VerboseDisconnect)
                Console.WriteLine($"SignalR closed for {client.AccountName}: {ex.Message}");
            return Task.CompletedTask;
        };

        connection.On<JsonObject>("ClientStateUpdated", _ => metrics.RecordHubCallback("ClientStateUpdated"));
        connection.On<JsonObject>("SpecSwapUpdated", _ => metrics.RecordHubCallback("SpecSwapUpdated"));
        connection.On("RefetchQuests", () => metrics.RecordHubCallback("RefetchQuests"));
        connection.On("AccountHomeUpdated", () => metrics.RecordHubCallback("AccountHomeUpdated"));
        connection.On("InventoryUpdated", () => metrics.RecordHubCallback("InventoryUpdated"));
        connection.On<JsonObject>("PartialInventoryUpdated", _ => metrics.RecordHubCallback("PartialInventoryUpdated"));
        connection.On<JsonObject>("AccountVaultUpdated", _ => metrics.RecordHubCallback("AccountVaultUpdated"));
        connection.On<JsonObject>("HouseVaultUpdated", _ => metrics.RecordHubCallback("HouseVaultUpdated"));
        connection.On<JsonObject>("HouseVaultSelected", _ => metrics.RecordHubCallback("HouseVaultSelected"));
        connection.On<JsonObject>("ConsignmentMerchantUpdated", _ => metrics.RecordHubCallback("ConsignmentMerchantUpdated"));
        connection.On<JsonObject>("ConsignmentMerchantSelected", _ => metrics.RecordHubCallback("ConsignmentMerchantSelected"));
        connection.On<JsonObject>("OpenWindowRequested", _ => metrics.RecordHubCallback("OpenWindowRequested"));
        connection.On<JsonObject>("CurrentCraftQueueUpdated", _ => metrics.RecordHubCallback("CurrentCraftQueueUpdated"));
        connection.On<JsonObject>("QuestProgressUpdated", _ => metrics.RecordHubCallback("QuestProgressUpdated"));
        connection.On<JsonObject>("ChatMessageReceived", _ => metrics.RecordHubCallback("ChatMessageReceived"));
        connection.On<JsonObject>("BTChatTabOverwritten", _ => metrics.RecordHubCallback("BTChatTabOverwritten"));
        connection.On<string>("ServerMessage", _ => metrics.RecordHubCallback("ServerMessage"));
    }

    private static async Task ExerciseHubMethods(List<LauncherClient> clients, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct, bool log = true)
    {
        IEnumerable<LauncherClient> connected = clients.Where(client => client.Connection?.State == HubConnectionState.Connected);
        await Parallel.ForEachAsync(
            connected,
            new ParallelOptions { MaxDegreeOfParallelism = options.ConnectConcurrency, CancellationToken = ct },
            async (client, token) =>
            {
                for (int i = 0; i < options.HubBurstsPerInterval; i++)
                {
                    string primaryWindow = LauncherWindows[(client.Index + i) % LauncherWindows.Length];
                    string secondaryWindow = LauncherWindows[(client.Index + i + 3) % LauncherWindows.Length];
                    await InvokeHub(client, "SetWindowOpen", new { windowName = primaryWindow, isOpen = true }, metrics, token);
                    await InvokeHub(client, "SetWindowOpen", new { windowName = secondaryWindow, isOpen = i % 3 != 0 }, metrics, token);
                    await InvokeHub(client, "SendChatMessage", new { channel = "LoadTest", message = $"load pulse {i} from {client.AccountName} at {DateTimeOffset.UtcNow:O}" }, metrics, token);
                    await InvokeHub(client, "SubmitDialogResponse", JsonSerializer.Serialize(new { loadTest = true, account = client.AccountName, sequence = i, window = primaryWindow }), metrics, token);
                }
            });

        if (log)
            Console.WriteLine("Exercised launcher hub methods on connected clients.");
    }

    private static async Task InvokeHub(LauncherClient client, string method, object arg, LoadTestMetrics metrics, CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            await client.Connection!.InvokeAsync(method, arg, ct);
            metrics.RecordHubInvoke(method, true, sw.Elapsed);
        }
        catch (Exception ex)
        {
            metrics.RecordHubInvoke(method, false, sw.Elapsed);
            metrics.RecordFailure($"{method} failed for {client.AccountName}: {ex.Message}");
        }
    }

    private static async Task ExerciseAccountApi(HttpClient http, List<LauncherClient> clients, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct, bool log = true)
    {
        await Parallel.ForEachAsync(
            clients,
            new ParallelOptions { MaxDegreeOfParallelism = options.AccountApiConcurrency, CancellationToken = ct },
            async (client, token) =>
            {
                await SendBtJson(http, client, HttpMethod.Post, "/account/display-name", new { displayName = $"AI Load {client.Index}" }, metrics, token);
                await SendBtJson(http, client, HttpMethod.Post, "/account/status", new { statusText = $"load test {client.Index}" }, metrics, token);
                await SendBtJson(http, client, HttpMethod.Post, "/account/privacy", new { privacyMode = client.Index % 2 == 0 }, metrics, token);
                await SendBtJson(http, client, HttpMethod.Post, "/account/character-page", new { page = client.Index % 2 == 0 ? 2 : 1 }, metrics, token);
                await SendBtJson(http, client, HttpMethod.Get, "/account/home", null, metrics, token);
            });

        if (log)
            Console.WriteLine("Exercised account home, profile, status, privacy, and character-page endpoints.");
    }

    private static async Task ExerciseFriendWorkflow(
        HttpClient http,
        List<LauncherClient> clients,
        LoadTestOptions options,
        LoadTestMetrics metrics,
        CancellationToken ct,
        int? friendPairs = null,
        int? friendRemovals = null,
        int? friendPairOffset = null,
        string phaseName = "Friend churn")
    {
        int removed = await RemoveExistingFriendships(http, clients, options, metrics, ct, friendRemovals ?? options.FriendRemovals);
        var pairs = BuildFriendPairs(clients, friendPairs ?? options.FriendPairs, friendPairOffset ?? options.FriendPairOffset);
        int pairCount = pairs.Count;

        int created = 0;
        await Parallel.ForEachAsync(
            pairs,
            new ParallelOptions { MaxDegreeOfParallelism = options.FriendConcurrency, CancellationToken = ct },
            async (pair, token) =>
            {
                bool existedBefore = await WaitUntilFriends(http, pair.Requester, pair.Target.AccountName, metrics, token, attempts: 1);
                bool friendshipEstablished = await EnsureFriendship(http, pair.Requester, pair.Target, options, metrics, token);
                if (!friendshipEstablished)
                {
                    metrics.RecordFailure($"Friendship was not established between {pair.Requester.AccountName} and {pair.Target.AccountName}.");
                    return;
                }

                if (!existedBefore)
                    Interlocked.Increment(ref created);

                FriendSummary? firstFriend = await GetFirstFriend(http, pair.Requester, metrics, token);
                if (firstFriend?.FriendId != null)
                {
                    await SendBtJson(http, pair.Requester, HttpMethod.Post, "/account/friends/favourite", new
                    {
                        friendId = firstFriend.FriendId,
                        isFavorite = true
                    }, metrics, token);
                }
            });

        Console.WriteLine($"{phaseName} complete: removed {removed} existing friendships, created {created}/{pairCount} requested pairs.");
    }

    private static List<(LauncherClient Requester, LauncherClient Target)> BuildFriendPairs(List<LauncherClient> clients, int requestedPairs, int offset)
    {
        int maxPairs = clients.Count * (clients.Count - 1) / 2;
        int pairCount = Math.Min(Math.Max(requestedPairs, 0), maxPairs);
        if (pairCount == 0)
            return new List<(LauncherClient Requester, LauncherClient Target)>();

        var allPairs = new List<(LauncherClient Requester, LauncherClient Target)>(maxPairs);
        for (int left = 0; left < clients.Count - 1; left++)
        {
            for (int right = left + 1; right < clients.Count; right++)
            {
                LauncherClient requester = (left + right + offset) % 2 == 0 ? clients[left] : clients[right];
                LauncherClient target = ReferenceEquals(requester, clients[left]) ? clients[right] : clients[left];
                allPairs.Add((requester, target));
            }
        }

        return allPairs
            .OrderBy(pair => GetStablePairRank(pair.Requester.AccountName, pair.Target.AccountName, offset))
            .Take(pairCount)
            .ToList();
    }

    private static int GetStablePairRank(string left, string right, int offset) =>
        HashCode.Combine(GetFriendPairKey(left, right).ToLowerInvariant(), offset);

    private static async Task<bool> EnsureFriendship(HttpClient http, LauncherClient requester, LauncherClient target, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct)
    {
        if (await WaitUntilFriends(http, requester, target.AccountName, metrics, ct, attempts: 1))
            return true;

        if (await AcceptPendingRequest(http, requester, target.AccountName, metrics, ct)
            && await WaitUntilFriends(http, requester, target.AccountName, metrics, ct, attempts: 4))
        {
            return true;
        }

        if (await AcceptPendingRequest(http, target, requester.AccountName, metrics, ct)
            && await WaitUntilFriends(http, requester, target.AccountName, metrics, ct, attempts: 4))
        {
            return true;
        }

        ApiResponse requestResponse = await SendBtJson(http, requester, HttpMethod.Post, "/account/friends/request", new
        {
            targetIdentifier = target.AccountName
        }, metrics, ct, recordBusinessFailure: false);

        if (requestResponse.Success)
        {
            await Task.Delay(options.FriendAcceptDelayMs, ct);
            if (await AcceptPendingRequest(http, target, requester.AccountName, metrics, ct))
                return await WaitUntilFriends(http, requester, target.AccountName, metrics, ct);
        }
        else if (IsAlreadyFriends(requestResponse.Body))
        {
            return await WaitUntilFriends(http, requester, target.AccountName, metrics, ct, attempts: 2);
        }
        else if (IsAlreadySent(requestResponse.Body))
        {
            if (await AcceptPendingRequest(http, target, requester.AccountName, metrics, ct))
                return await WaitUntilFriends(http, requester, target.AccountName, metrics, ct);
        }

        ApiResponse reciprocal = await SendBtJson(http, target, HttpMethod.Post, "/account/friends/request", new
        {
            targetIdentifier = requester.AccountName
        }, metrics, ct, recordBusinessFailure: false);
        metrics.RecordFallbackAccept(reciprocal.Success || IsAlreadyFriends(reciprocal.Body) || IsAlreadySent(reciprocal.Body));

        if (reciprocal.Success || IsAlreadyFriends(reciprocal.Body))
            return await WaitUntilFriends(http, requester, target.AccountName, metrics, ct);

        if (IsAlreadySent(reciprocal.Body) && await AcceptPendingRequest(http, requester, target.AccountName, metrics, ct))
            return await WaitUntilFriends(http, requester, target.AccountName, metrics, ct);

        metrics.RecordFailure($"/account/friends/request could not reconcile {requester.AccountName}<->{target.AccountName}: {Trim(requestResponse.Body ?? reciprocal.Body ?? string.Empty)}");
        return false;
    }

    private static async Task<bool> AcceptPendingRequest(HttpClient http, LauncherClient target, string requesterAccountName, LoadTestMetrics metrics, CancellationToken ct)
    {
        string? requestId = await GetPendingRequestId(http, target, requesterAccountName, metrics, ct);
        if (string.IsNullOrWhiteSpace(requestId))
            return false;

        ApiResponse acceptResponse = await SendBtJson(http, target, HttpMethod.Post, "/account/friends/respond", new
        {
            requestId,
            action = "accept"
        }, metrics, ct, recordBusinessFailure: false);

        return acceptResponse.Success || IsNoLongerPending(acceptResponse.Body);
    }

    private static async Task<int> RemoveExistingFriendships(HttpClient http, List<LauncherClient> clients, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct, int requestedRemovals)
    {
        if (requestedRemovals <= 0)
            return 0;

        var removals = new List<(LauncherClient Client, string TargetAccountName)>();
        var seenPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (LauncherClient client in clients)
        {
            foreach (FriendSummary friend in await GetFriends(http, client, metrics, ct))
            {
                if (string.IsNullOrWhiteSpace(friend.AccountName))
                    continue;

                string pairKey = GetFriendPairKey(client.AccountName, friend.AccountName);
                if (!seenPairs.Add(pairKey))
                    continue;

                removals.Add((client, friend.AccountName));
                if (removals.Count >= requestedRemovals)
                    break;
            }

            if (removals.Count >= requestedRemovals)
                break;
        }

        int removed = 0;
        await Parallel.ForEachAsync(
            removals,
            new ParallelOptions { MaxDegreeOfParallelism = options.FriendConcurrency, CancellationToken = ct },
            async (removal, token) =>
            {
                ApiResponse response = await SendBtJson(http, removal.Client, HttpMethod.Post, "/account/friends/remove", new
                {
                    targetIdentifier = removal.TargetAccountName
                }, metrics, token, recordBusinessFailure: false);

                if (response.Success || IsNotFriends(response.Body))
                    Interlocked.Increment(ref removed);
            });

        return removed;
    }

    private static string GetFriendPairKey(string left, string right)
    {
        return string.Compare(left, right, StringComparison.OrdinalIgnoreCase) <= 0
            ? $"{left}|{right}"
            : $"{right}|{left}";
    }

    private static async Task<bool> WaitUntilFriends(HttpClient http, LauncherClient client, string friendAccountName, LoadTestMetrics metrics, CancellationToken ct, int attempts = 10)
    {
        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            ApiResponse home = await SendBtJson(http, client, HttpMethod.Get, "/account/home", null, metrics, ct);
            if (home.Success && home.Body != null && HasFriend(home.Body, friendAccountName))
                return true;

            await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), ct);
        }

        return false;
    }

    private static bool HasFriend(string accountHomeBody, string friendAccountName)
    {
        JsonNode? root = JsonNode.Parse(accountHomeBody);
        JsonArray? friends = root?["accountHome"]?["friends"]?.AsArray();
        return friends?.Any(friend =>
            string.Equals(friend?["accountName"]?.GetValue<string>(), friendAccountName, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private static async Task<List<FriendSummary>> GetFriends(HttpClient http, LauncherClient client, LoadTestMetrics metrics, CancellationToken ct)
    {
        ApiResponse response = await SendBtJson(http, client, HttpMethod.Get, "/account/home", null, metrics, ct);
        if (!response.Success || response.Body == null)
            return new List<FriendSummary>();

        JsonNode? root = JsonNode.Parse(response.Body);
        JsonArray? friends = root?["accountHome"]?["friends"]?.AsArray();
        return friends?
            .Select(friend => friend.Deserialize<FriendSummary>(JsonOptions))
            .Where(friend => friend != null)
            .Cast<FriendSummary>()
            .ToList() ?? new List<FriendSummary>();
    }

    private static async Task<string?> GetPendingRequestId(HttpClient http, LauncherClient client, string requesterAccountName, LoadTestMetrics metrics, CancellationToken ct)
    {
        ApiResponse response = await SendBtJson(http, client, HttpMethod.Get, "/account/home", null, metrics, ct);
        if (!response.Success || response.Body == null)
            return null;

        JsonNode? root = JsonNode.Parse(response.Body);
        JsonArray? pending = root?["accountHome"]?["pendingFriendRequests"]?.AsArray();
        JsonNode? request = pending?
            .FirstOrDefault(node => string.Equals(node?["requesterAccountName"]?.GetValue<string>(), requesterAccountName, StringComparison.OrdinalIgnoreCase));

        return request?["requestId"]?.GetValue<string>();
    }

    private static async Task<FriendSummary?> GetFirstFriend(HttpClient http, LauncherClient client, LoadTestMetrics metrics, CancellationToken ct)
    {
        return (await GetFriends(http, client, metrics, ct)).FirstOrDefault();
    }

    private static bool IsAlreadyFriends(string? body) =>
        HasMessage(body, "already friends");

    private static bool IsAlreadySent(string? body) =>
        HasMessage(body, "already sent");

    private static bool IsNoLongerPending(string? body) =>
        HasMessage(body, "no longer pending");

    private static bool IsNotFriends(string? body) =>
        HasMessage(body, "not friends");

    private static bool HasMessage(string? body, string expected)
    {
        if (string.IsNullOrWhiteSpace(body))
            return false;

        try
        {
            JsonNode? root = JsonNode.Parse(body);
            string message = root?["message"]?.GetValue<string>()
                ?? root?["error"]?.GetValue<string>()
                ?? string.Empty;

            return message.Contains(expected, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return body.Contains(expected, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<ApiResponse> SendBtJson(HttpClient http, LauncherClient client, HttpMethod method, string path, object? body, LoadTestMetrics metrics, CancellationToken ct, bool recordBusinessFailure = true)
    {
        Stopwatch sw = Stopwatch.StartNew();
        using var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("BT", client.AccessToken);
        if (body != null)
            request.Content = JsonContent.Create(body, options: JsonOptions);

        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, ct);
            string responseBody = await response.Content.ReadAsStringAsync(ct);
            bool ok = response.IsSuccessStatusCode && IsSuccess(responseBody);
            metrics.RecordHttp(path, ok, sw.Elapsed);
            if (!ok && recordBusinessFailure)
                metrics.RecordFailure($"{path} failed for {client.AccountName}: HTTP {(int)response.StatusCode} {Trim(responseBody)}");
            return new ApiResponse(ok, responseBody);
        }
        catch (Exception ex)
        {
            metrics.RecordHttp(path, false, sw.Elapsed);
            metrics.RecordFailure($"{path} failed for {client.AccountName}: {ex.Message}");
            return new ApiResponse(false, null);
        }
    }

    private static async Task RunSustainedLoad(HttpClient http, List<LauncherClient> clients, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        int friendPairOffset = options.FriendPairOffset;
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        runCts.CancelAfter(TimeSpan.FromSeconds(options.HoldSeconds));

        List<Task> workers =
        [
            RunPeriodic("account/home poll", TimeSpan.FromSeconds(options.AccountHomePollSeconds), options.StartupJitterMs, async token =>
            {
                await PollAccountHome(http, clients, options, metrics, token);
            }, metrics, runCts.Token),
            RunPeriodic("SignalR hub bursts", TimeSpan.FromSeconds(options.HubIntervalSeconds), options.StartupJitterMs, async token =>
            {
                await ExerciseHubMethods(clients, options, metrics, token, log: false);
            }, metrics, runCts.Token),
            RunPeriodic("snapshot", TimeSpan.FromSeconds(options.SnapshotSeconds), 0, token =>
            {
                metrics.PrintSnapshot(sw.Elapsed, clients.Count(client => client.Connection?.State == HubConnectionState.Connected));
                return Task.CompletedTask;
            }, metrics, runCts.Token)
        ];

        if (options.AccountWriteEveryIntervals > 0)
        {
            workers.Add(RunPeriodic("account writes", TimeSpan.FromSeconds(options.AccountHomePollSeconds * options.AccountWriteEveryIntervals), options.StartupJitterMs, async token =>
            {
                await ExerciseAccountApi(http, clients, options, metrics, token, log: false);
            }, metrics, runCts.Token));
        }

        if (options.FriendChurnEveryIntervals > 0)
        {
            workers.Add(RunPeriodic("friend churn", TimeSpan.FromSeconds(options.AccountHomePollSeconds * options.FriendChurnEveryIntervals), options.StartupJitterMs, async token =>
            {
                int offset = Interlocked.Increment(ref friendPairOffset);
                await ExerciseFriendWorkflow(
                    http,
                    clients,
                    options,
                    metrics,
                    token,
                    friendPairs: options.FriendChurnPairs,
                    friendRemovals: options.FriendChurnRemovals,
                    friendPairOffset: offset,
                    phaseName: $"Sustained friend churn offset {offset}");
            }, metrics, runCts.Token));
        }

        if (options.ConnectionChurnEveryIntervals > 0)
        {
            workers.Add(RunPeriodic("connection churn", TimeSpan.FromSeconds(options.AccountHomePollSeconds * options.ConnectionChurnEveryIntervals), options.StartupJitterMs, async token =>
            {
                int interval = Math.Max(1, (int)(sw.Elapsed.TotalSeconds / Math.Max(1, options.AccountHomePollSeconds)));
                await ReconnectSomeClients(clients, options, metrics, token, interval);
            }, metrics, runCts.Token));
        }

        try
        {
            await Task.WhenAll(workers);
        }
        catch (OperationCanceledException) when (runCts.IsCancellationRequested)
        {
        }

        metrics.PrintSnapshot(sw.Elapsed, clients.Count(client => client.Connection?.State == HubConnectionState.Connected));
    }

    private static async Task RunPeriodic(string name, TimeSpan interval, int jitterMs, Func<CancellationToken, Task> action, LoadTestMetrics metrics, CancellationToken ct)
    {
        if (interval <= TimeSpan.Zero)
            interval = TimeSpan.FromSeconds(1);

        if (jitterMs > 0)
            await Task.Delay(Random.Shared.Next(0, jitterMs), ct);

        while (!ct.IsCancellationRequested)
        {
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                await action(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                metrics.RecordFailure($"{name} worker failed: {ex.Message}");
            }

            TimeSpan delay = interval - sw.Elapsed;
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, ct);
        }
    }

    private static async Task ReconnectSomeClients(List<LauncherClient> clients, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct, int interval)
    {
        List<LauncherClient> churnClients = clients
            .OrderBy(client => HashCode.Combine(client.AccountName, interval))
            .Take(Math.Min(options.ConnectionChurnCount, clients.Count))
            .ToList();

        await Parallel.ForEachAsync(
            churnClients,
            new ParallelOptions { MaxDegreeOfParallelism = options.ConnectConcurrency, CancellationToken = ct },
            async (client, token) =>
            {
                HubConnection? oldConnection = client.Connection;
                client.Connection = null;
                if (oldConnection != null)
                {
                    try
                    {
                        await oldConnection.DisposeAsync();
                        metrics.RecordDisconnect(true);
                    }
                    catch
                    {
                        metrics.RecordDisconnect(false);
                    }
                }

                await ConnectOneSignalR(client, options, metrics, token);
            });

        Console.WriteLine($"Reconnect churn interval {interval}: recycled {churnClients.Count} SignalR connection(s).");
    }

    private static async Task PollAccountHome(HttpClient http, List<LauncherClient> clients, LoadTestOptions options, LoadTestMetrics metrics, CancellationToken ct)
    {
        await Parallel.ForEachAsync(
            clients,
            new ParallelOptions { MaxDegreeOfParallelism = options.AccountApiConcurrency, CancellationToken = ct },
            async (client, token) =>
            {
                await SendBtJson(http, client, HttpMethod.Get, "/account/home", null, metrics, token);
            });
    }

    private static async Task Disconnect(List<LauncherClient> clients, LoadTestMetrics metrics)
    {
        foreach (LauncherClient client in clients)
        {
            if (client.Connection == null)
                continue;

            try
            {
                await client.Connection.DisposeAsync();
                metrics.RecordDisconnect(true);
            }
            catch
            {
                metrics.RecordDisconnect(false);
            }
        }
    }

    private static bool IsSuccess(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return false;

        try
        {
            JsonNode? root = JsonNode.Parse(body);
            JsonNode? success = root?["success"];
            return success == null || success.GetValue<bool>();
        }
        catch
        {
            return false;
        }
    }

    private static T? Deserialize<T>(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body, JsonOptions);
        }
        catch
        {
            return default;
        }
    }

    private static TimeSpan ComputeBackoff(int attempt, int baseDelayMs)
    {
        int delay = Math.Min(30_000, baseDelayMs * attempt);
        return TimeSpan.FromMilliseconds(delay);
    }

    private static string Trim(string value)
    {
        value = value.Replace(Environment.NewLine, " ");
        return value.Length <= 300 ? value : value[..300] + "...";
    }
}

internal sealed record LauncherClient(int Index, string AccountName, string AccessToken)
{
    public HubConnection? Connection { get; set; }
    public bool VerboseDisconnect { get; set; }
}

internal sealed record LoginResult(bool Success, string? Token, string? AccessToken)
{
    public string? AccessToken { get; init; } = AccessToken ?? Token;
}

internal sealed record ApiResponse(bool Success, string? Body);

internal sealed record FriendSummary(string? FriendId, string? AccountName);

internal sealed class LoadTestOptions
{
    public Uri BaseUrl { get; private init; } = new("http://127.0.0.1:5000");
    public int Accounts { get; private init; } = 1000;
    public string AccountPrefix { get; private init; } = "aiload";
    public string Password { get; private init; } = "loadtest";
    public string Version { get; private init; } = "9999.0.0";
    public string TrafficProfile { get; private init; } = "stress";
    public string? BtApiKey { get; private init; }
    public bool Provision { get; private init; } = true;
    public int LoginConcurrency { get; private init; } = 8;
    public int LoginRetries { get; private init; } = 4;
    public int LoginRetryDelayMs { get; private init; } = 2_500;
    public int ConnectConcurrency { get; private init; } = 100;
    public int AccountApiConcurrency { get; private init; } = 64;
    public int FriendConcurrency { get; private init; } = 32;
    public int FriendPairs { get; private init; } = 500;
    public int FriendRemovals { get; private init; } = 100;
    public int FriendAcceptDelayMs { get; private init; } = 250;
    public int HoldSeconds { get; private init; } = 300;
    public int AccountHomePollSeconds { get; private init; } = 5;
    public int HubIntervalSeconds { get; private init; } = 1;
    public int HubBurstsPerInterval { get; private init; } = 2;
    public int AccountWriteEveryIntervals { get; private init; } = 3;
    public int FriendChurnEveryIntervals { get; private init; } = 6;
    public int FriendChurnPairs { get; private init; } = 50;
    public int FriendChurnRemovals { get; private init; } = 25;
    public int FriendPairOffset { get; private init; }
    public int ConnectionChurnEveryIntervals { get; private init; } = 12;
    public int ConnectionChurnCount { get; private init; } = 25;
    public int SnapshotSeconds { get; private init; } = 5;
    public int StartupJitterMs { get; private init; } = 1_000;
    public int HttpTimeoutSeconds { get; private init; } = 60;
    public bool Verbose { get; private init; }

    public static LoadTestOptions Parse(string[] args)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
                continue;

            string key = arg[2..];
            string value = "true";
            int equalsIndex = key.IndexOf('=');
            if (equalsIndex >= 0)
            {
                value = key[(equalsIndex + 1)..];
                key = key[..equalsIndex];
            }
            else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                value = args[++i];
            }

            values[key] = value;
        }

        string trafficProfile = GetString(values, "traffic-profile", "stress").Trim().ToLowerInvariant();
        ProfileDefaults profile = ProfileDefaults.For(trafficProfile);

        return new LoadTestOptions
        {
            BaseUrl = GetUri(values, "base-url", new Uri("http://127.0.0.1:5000")),
            Accounts = GetInt(values, "accounts", 1000),
            AccountPrefix = GetString(values, "account-prefix", "aiload"),
            Password = GetString(values, "password", "loadtest"),
            Version = GetString(values, "version", "9999.0.0"),
            TrafficProfile = trafficProfile,
            BtApiKey = GetNullableString(values, "btapi-key"),
            Provision = GetBool(values, "provision", true),
            LoginConcurrency = GetInt(values, "login-concurrency", profile.LoginConcurrency),
            LoginRetries = GetInt(values, "login-retries", 4),
            LoginRetryDelayMs = GetInt(values, "login-retry-delay-ms", 2_500),
            ConnectConcurrency = GetInt(values, "connect-concurrency", profile.ConnectConcurrency),
            AccountApiConcurrency = GetInt(values, "account-api-concurrency", profile.AccountApiConcurrency),
            FriendConcurrency = GetInt(values, "friend-concurrency", profile.FriendConcurrency),
            FriendPairs = GetInt(values, "friend-pairs", profile.FriendPairs),
            FriendRemovals = GetInt(values, "friend-removals", profile.FriendRemovals),
            FriendAcceptDelayMs = GetInt(values, "friend-accept-delay-ms", 250),
            HoldSeconds = GetInt(values, "hold-seconds", 300),
            AccountHomePollSeconds = GetInt(values, "account-home-poll-seconds", profile.AccountHomePollSeconds),
            HubIntervalSeconds = GetInt(values, "hub-interval-seconds", profile.HubIntervalSeconds),
            HubBurstsPerInterval = GetInt(values, "hub-bursts-per-interval", profile.HubBurstsPerInterval),
            AccountWriteEveryIntervals = GetInt(values, "account-write-every-intervals", profile.AccountWriteEveryIntervals),
            FriendChurnEveryIntervals = GetInt(values, "friend-churn-every-intervals", profile.FriendChurnEveryIntervals),
            FriendChurnPairs = GetInt(values, "friend-churn-pairs", profile.FriendChurnPairs),
            FriendChurnRemovals = GetInt(values, "friend-churn-removals", profile.FriendChurnRemovals),
            FriendPairOffset = GetInt(values, "friend-pair-offset", 0),
            ConnectionChurnEveryIntervals = GetInt(values, "connection-churn-every-intervals", profile.ConnectionChurnEveryIntervals),
            ConnectionChurnCount = GetInt(values, "connection-churn-count", profile.ConnectionChurnCount),
            SnapshotSeconds = GetInt(values, "snapshot-seconds", 5),
            StartupJitterMs = GetInt(values, "startup-jitter-ms", 1_000),
            HttpTimeoutSeconds = GetInt(values, "http-timeout-seconds", 60),
            Verbose = GetBool(values, "verbose", false)
        };
    }

    private static string GetString(Dictionary<string, string> values, string key, string fallback) =>
        values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    private static string? GetNullableString(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static int GetInt(Dictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out string? value) && int.TryParse(value, out int parsed) ? parsed : fallback;

    private static bool GetBool(Dictionary<string, string> values, string key, bool fallback) =>
        values.TryGetValue(key, out string? value) && bool.TryParse(value, out bool parsed) ? parsed : fallback;

    private static Uri GetUri(Dictionary<string, string> values, string key, Uri fallback) =>
        values.TryGetValue(key, out string? value) && Uri.TryCreate(value, UriKind.Absolute, out Uri? parsed) ? parsed : fallback;
}

internal sealed record ProfileDefaults(
    int LoginConcurrency,
    int ConnectConcurrency,
    int AccountApiConcurrency,
    int FriendConcurrency,
    int FriendPairs,
    int FriendRemovals,
    int AccountHomePollSeconds,
    int HubIntervalSeconds,
    int HubBurstsPerInterval,
    int AccountWriteEveryIntervals,
    int FriendChurnEveryIntervals,
    int FriendChurnPairs,
    int FriendChurnRemovals,
    int ConnectionChurnEveryIntervals,
    int ConnectionChurnCount)
{
    public static ProfileDefaults For(string profile) => profile switch
    {
        "smoke" => new ProfileDefaults(4, 25, 16, 8, 50, 10, 10, 3, 1, 6, 12, 10, 5, 0, 0),
        "soak" => new ProfileDefaults(8, 100, 64, 32, 500, 100, 5, 2, 2, 6, 12, 50, 25, 24, 10),
        "stress" => new ProfileDefaults(16, 200, 128, 64, 2_000, 250, 3, 1, 4, 3, 6, 200, 75, 12, 50),
        _ => new ProfileDefaults(16, 200, 128, 64, 2_000, 250, 3, 1, 4, 3, 6, 200, 75, 12, 50)
    };
}

internal sealed class LoadTestMetrics
{
    private readonly ConcurrentDictionary<string, EndpointMetrics> _http = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, EndpointMetrics> _hubInvokes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, long> _callbacks = new(StringComparer.OrdinalIgnoreCase);
    private long _signalRConnectSuccess;
    private long _signalRConnectFailure;
    private long _signalRClosedClean;
    private long _signalRClosedError;
    private long _disconnectSuccess;
    private long _disconnectFailure;
    private long _fallbackAcceptSuccess;
    private long _fallbackAcceptFailure;
    private long _signalRMessagesSent;
    private long _signalRMessagesReceived;
    private long _failures;
    private readonly object _snapshotLock = new();
    private TimeSpan _lastSnapshotElapsed;
    private long _lastSnapshotHttpSuccess;
    private long _lastSnapshotHttpFailure;
    private long _lastSnapshotSignalRSent;
    private long _lastSnapshotSignalRReceived;

    public long Failures => Interlocked.Read(ref _failures);

    public void RecordHttp(string endpoint, bool success, TimeSpan duration) =>
        _http.GetOrAdd(endpoint, _ => new EndpointMetrics()).Record(success, duration);

    public void RecordHubInvoke(string method, bool success, TimeSpan duration)
    {
        _hubInvokes.GetOrAdd(method, _ => new EndpointMetrics()).Record(success, duration);
        if (success)
            Interlocked.Increment(ref _signalRMessagesSent);
    }

    public void RecordHubCallback(string method)
    {
        _callbacks.AddOrUpdate(method, 1, (_, count) => count + 1);
        Interlocked.Increment(ref _signalRMessagesReceived);
    }

    public void RecordSignalRConnect(bool success, TimeSpan _)
    {
        if (success)
            Interlocked.Increment(ref _signalRConnectSuccess);
        else
            Interlocked.Increment(ref _signalRConnectFailure);
    }

    public void RecordSignalRClosed(bool clean)
    {
        if (clean)
            Interlocked.Increment(ref _signalRClosedClean);
        else
            Interlocked.Increment(ref _signalRClosedError);
    }

    public void RecordDisconnect(bool success)
    {
        if (success)
            Interlocked.Increment(ref _disconnectSuccess);
        else
            Interlocked.Increment(ref _disconnectFailure);
    }

    public void RecordFallbackAccept(bool success)
    {
        if (success)
            Interlocked.Increment(ref _fallbackAcceptSuccess);
        else
            Interlocked.Increment(ref _fallbackAcceptFailure);
    }

    public void RecordFailure(string message)
    {
        long count = Interlocked.Increment(ref _failures);
        if (count <= 50)
            Console.WriteLine(message);
        else if (count == 51)
            Console.WriteLine("Further failure details suppressed.");
    }

    public void PrintSnapshot(TimeSpan elapsed, int connectedClients)
    {
        long httpSuccess = _http.Values.Sum(m => m.Success);
        long httpFailure = _http.Values.Sum(m => m.Failure);
        long signalRSent = Interlocked.Read(ref _signalRMessagesSent);
        long signalRReceived = Interlocked.Read(ref _signalRMessagesReceived);

        double seconds;
        long httpDelta;
        long sentDelta;
        long receivedDelta;
        lock (_snapshotLock)
        {
            seconds = Math.Max(0.001, (elapsed - _lastSnapshotElapsed).TotalSeconds);
            httpDelta = (httpSuccess + httpFailure) - (_lastSnapshotHttpSuccess + _lastSnapshotHttpFailure);
            sentDelta = signalRSent - _lastSnapshotSignalRSent;
            receivedDelta = signalRReceived - _lastSnapshotSignalRReceived;
            _lastSnapshotElapsed = elapsed;
            _lastSnapshotHttpSuccess = httpSuccess;
            _lastSnapshotHttpFailure = httpFailure;
            _lastSnapshotSignalRSent = signalRSent;
            _lastSnapshotSignalRReceived = signalRReceived;
        }

        Console.WriteLine($"[{elapsed:hh\\:mm\\:ss}] HTTP ok/fail={httpSuccess}/{httpFailure} ({httpDelta / seconds:0.0}/s), SignalR connected={connectedClients}, conn ok/fail={_signalRConnectSuccess}/{_signalRConnectFailure}, sent={signalRSent} ({sentDelta / seconds:0.0}/s), received={signalRReceived} ({receivedDelta / seconds:0.0}/s)");
    }

    public void Print(TimeSpan elapsed)
    {
        Console.WriteLine();
        Console.WriteLine($"Finished in {elapsed:hh\\:mm\\:ss}. Failures={Failures}");
        Console.WriteLine($"SignalR connects: ok={_signalRConnectSuccess}, failed={_signalRConnectFailure}, closed clean={_signalRClosedClean}, closed error={_signalRClosedError}, disposed ok={_disconnectSuccess}, disposed failed={_disconnectFailure}");
        Console.WriteLine($"SignalR messages: sent={Interlocked.Read(ref _signalRMessagesSent)}, received={Interlocked.Read(ref _signalRMessagesReceived)}");
        Console.WriteLine($"Friend reciprocal accept fallback: ok={_fallbackAcceptSuccess}, failed={_fallbackAcceptFailure}");
        PrintEndpointGroup("HTTP", _http);
        PrintEndpointGroup("Hub invokes", _hubInvokes);
        if (!_callbacks.IsEmpty)
        {
            Console.WriteLine("Hub callbacks:");
            foreach (var callback in _callbacks.OrderBy(pair => pair.Key))
                Console.WriteLine($"  {callback.Key}: {callback.Value}");
        }
    }

    private static void PrintEndpointGroup(string title, ConcurrentDictionary<string, EndpointMetrics> metrics)
    {
        Console.WriteLine(title + ":");
        foreach (var pair in metrics.OrderBy(pair => pair.Key))
        {
            EndpointMetrics metric = pair.Value;
            long count = metric.Success + metric.Failure;
            double avg = count == 0 ? 0 : metric.TotalMilliseconds / (double)count;
            Console.WriteLine($"  {pair.Key}: ok={metric.Success}, failed={metric.Failure}, avgMs={avg:0.0}, p95Ms={metric.PercentileMilliseconds(0.95)}, p99Ms={metric.PercentileMilliseconds(0.99)}, maxMs={metric.MaxMilliseconds}");
        }
    }
}

internal sealed class EndpointMetrics
{
    private static readonly int[] LatencyBucketUpperBounds = [10, 25, 50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 30_000, int.MaxValue];
    private long _success;
    private long _failure;
    private long _totalMilliseconds;
    private long _maxMilliseconds;
    private readonly long[] _latencyBuckets = new long[LatencyBucketUpperBounds.Length];

    public long Success => Interlocked.Read(ref _success);
    public long Failure => Interlocked.Read(ref _failure);
    public long TotalMilliseconds => Interlocked.Read(ref _totalMilliseconds);
    public long MaxMilliseconds => Interlocked.Read(ref _maxMilliseconds);

    public void Record(bool success, TimeSpan duration)
    {
        if (success)
            Interlocked.Increment(ref _success);
        else
            Interlocked.Increment(ref _failure);

        long elapsedMs = (long)duration.TotalMilliseconds;
        Interlocked.Add(ref _totalMilliseconds, elapsedMs);
        Interlocked.Increment(ref _latencyBuckets[GetLatencyBucketIndex(elapsedMs)]);
        long currentMax;
        do
        {
            currentMax = Interlocked.Read(ref _maxMilliseconds);
            if (elapsedMs <= currentMax)
                return;
        }
        while (Interlocked.CompareExchange(ref _maxMilliseconds, elapsedMs, currentMax) != currentMax);
    }

    public int PercentileMilliseconds(double percentile)
    {
        long total = Success + Failure;
        if (total <= 0)
            return 0;

        long target = Math.Max(1, (long)Math.Ceiling(total * percentile));
        long seen = 0;
        for (int i = 0; i < _latencyBuckets.Length; i++)
        {
            seen += Interlocked.Read(ref _latencyBuckets[i]);
            if (seen >= target)
                return LatencyBucketUpperBounds[i];
        }

        return LatencyBucketUpperBounds[^1];
    }

    private static int GetLatencyBucketIndex(long elapsedMs)
    {
        for (int i = 0; i < LatencyBucketUpperBounds.Length; i++)
        {
            if (elapsedMs <= LatencyBucketUpperBounds[i])
                return i;
        }

        return LatencyBucketUpperBounds.Length - 1;
    }
}
