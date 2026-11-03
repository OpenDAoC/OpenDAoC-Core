using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.Bots;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;
using Newtonsoft.Json;

namespace DOL.GS.Services;

public readonly record struct EconomyRewardSource(string Id, string Name);

/// <summary>Server-owned exploit monitoring. No network, disk, DB, or player graph retention on ordinary gains.</summary>
public static class EconomyGuardService
{
    private static readonly Logger Log = LoggerManager.Create(typeof(EconomyGuardService));
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private static EconomyExploitDetector _detector;
    private static HashSet<string> _craftingMaterials = new(StringComparer.OrdinalIgnoreCase);
    private static EconomyAlertPipeline _alerts;
    private static Timer _timer;
    private static string _root;
    private static bool _autoShutdown;
    private static string _webhook;
    private static int _stopping, _sweeping, _shutdownRequested;

    internal static string StopFile(string root) => Path.Combine(root, "economy-guard", "STOP.json");

    // Always checked, even with monitoring disabled: a supervisor must not restart an incident.
    public static bool CanStart(string root)
    {
        try { File.GetAttributes(StopFile(root)); }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex)
        {
            Log.Fatal("Cannot check economy guard restart lock; refusing startup.", ex);
            return false;
        }
        Log.Fatal($"Economy guard restart lock exists at {StopFile(root)}. Investigate, preserve the evidence, fix the exploit, then archive this file before restarting.");
        return false;
    }

    public static bool Init()
    {
        _root = GameServer.Instance.Configuration.RootDirectory;
        if (!Properties.ECONOMY_GUARD_ENABLED)
        {
            Log.Warn("Economy exploit monitoring is disabled.");
            return true;
        }
        try
        {
            EconomyGuardOptions options = new()
            {
                MoneyWarningMinute = Properties.ECONOMY_GUARD_MONEY_WARNING_MINUTE,
                MoneyWarningHour = Properties.ECONOMY_GUARD_MONEY_WARNING_HOUR,
                MoneyCriticalMinute = Properties.ECONOMY_GUARD_MONEY_CRITICAL_MINUTE,
                GlobalMoneyCriticalMinute = Properties.ECONOMY_GUARD_GLOBAL_MONEY_CRITICAL_MINUTE,
                XpWarningMinute = Properties.ECONOMY_GUARD_XP_WARNING_MINUTE,
                XpWarningHour = Properties.ECONOMY_GUARD_XP_WARNING_HOUR,
                XpCriticalMinute = Properties.ECONOMY_GUARD_XP_CRITICAL_MINUTE
            };
            options.Validate();
            // Static recipe membership is loaded once, never queried on merchant/gameplay paths.
            _craftingMaterials = BuildCraftingMaterialIds(GameServer.Database.SelectAllObjects<DbCraftedXItem>());
            _autoShutdown = Properties.ECONOMY_GUARD_AUTO_SHUTDOWN;
            _webhook = Properties.ECONOMY_GUARD_DISCORD_WEBHOOK_URL?.Trim();
            if (!string.IsNullOrEmpty(_webhook) && !IsDiscordWebhook(_webhook))
                throw new ArgumentException("economy_guard_discord_webhook_url must be an HTTPS Discord webhook URL.");

            // Verify that a persistent restart lock can be written before arming shutdown.
            Directory.CreateDirectory(Path.GetDirectoryName(StopFile(_root)));
            string probe = Path.Combine(Path.GetDirectoryName(StopFile(_root)), "write-probe.tmp");
            using (var file = new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None)) file.Flush(true);
            File.Delete(probe);
            _alerts = new EconomyAlertPipeline(RecordAlert, NotifyAlert, BeginEmergencyStop,
                () => Log.Error("Economy alert worker failed. Check economy guard persistence/delivery failure counters; critical containment remains independent."));
            Volatile.Write(ref _detector, new(options));
            _timer = new Timer(_ => Sweep(), null, 60_000, 60_000);
            Log.Warn($"Economy guard enabled; automatic shutdown={_autoShutdown}; Discord delivery={DiscordRuntimeSettings.NotificationsEnabled && !string.IsNullOrEmpty(_webhook)}. Settings are captured until restart.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Economy guard initialization failed.", ex);
            return false;
        }
    }

    public static void RecordMoney(GamePlayer player, EMoneySource source, long amount, long before, long after, object sourceData = null)
    {
        EconomyExploitDetector detector = Volatile.Read(ref _detector);
        if (detector == null || amount <= 0 || source == EMoneySource.GMCommand || !IsPlayer(player)) return;
        // Incoming money cannot mint expense credit, even if a caller supplies the expense label.
        if (source == EMoneySource.CraftingMaterialPurchase) source = EMoneySource.Unknown;
        EconomyGainKind kind = EconomyExploitDetector.ClassifyMoney(source);
        // Unknown enum values collapse to Unknown so source counters remain bounded.
        int sourceId = Enum.IsDefined(source) ? (int)source : (int)EMoneySource.Unknown;
        EconomyGain gain = Gain(player, kind, sourceId, amount, 0, before, after);
        if (sourceData is EconomyRewardSource origin)
            gain = gain with { OriginId = origin.Id, OriginName = origin.Name };
        Publish(detector.Record(gain, Environment.TickCount64));
    }

    internal static HashSet<string> BuildCraftingMaterialIds(IEnumerable<DbCraftedXItem> ingredients)
    {
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        foreach (DbCraftedXItem ingredient in ingredients)
            if (ingredient.Count > 0 && !string.IsNullOrWhiteSpace(ingredient.IngredientId_nb))
                ids.Add(ingredient.IngredientId_nb);
        return ids;
    }

    // Called only after a successful gold payment. Failed/free purchases, non-gold
    // currencies, ordinary shopping and player-to-player payments create no credit.
    public static void RecordMerchantPurchase(GamePlayer player, DbItemTemplate item, long paid, long before, long after)
    {
        EconomyExploitDetector detector = Volatile.Read(ref _detector);
        if (detector == null || paid <= 0 || before < paid || after != before - paid || item == null || !IsPlayer(player) ||
            string.IsNullOrEmpty(item.Id_nb) || !_craftingMaterials.Contains(item.Id_nb)) return;
        EconomyGain expense = Gain(player, EconomyGainKind.CraftingExpense, (int)EMoneySource.CraftingMaterialPurchase,
            paid, 0, before, after) with { OriginId = item.Id_nb, OriginName = item.Name };
        Publish(detector.Record(expense, Environment.TickCount64));
    }

    public static void RecordExperience(GamePlayer player, eXPSource source, long amount, long before, long after, GameLiving origin = null)
    {
        EconomyExploitDetector detector = Volatile.Read(ref _detector);
        if (detector == null || amount <= 0 || source == eXPSource.GM || !IsPlayer(player)) return;
        long levelSpan = player.ExperienceForNextLevel - player.ExperienceForCurrentLevel;
        double fractions = levelSpan > 0 ? (double)amount / levelSpan : 0;
        int sourceId = Enum.IsDefined(source) ? (int)source : (int)eXPSource.Other;
        EconomyGain gain = Gain(player, EconomyGainKind.Experience, sourceId, amount, fractions, before, after);
        if (origin != null) gain = gain with { OriginId = origin.InternalID, OriginName = origin.Name };
        Publish(detector.Record(gain, Environment.TickCount64));
    }

    private static bool IsPlayer(GamePlayer player) => player?.Client?.Account?.PrivLevel == 1;
    internal static bool IsBotPlayer(GamePlayer player) => player is BotPlayer || player?.IsSimulatedPlayer == true;

    // XP peers are audit-only for everyone. Other ordinary bot warnings mute only
    // staff chat; their evidence/Discord and all critical/test delivery remain active.
    internal static bool ShouldSendStaffChat(EconomyAlert alert) =>
        alert.RequiresNotification && (!alert.Account.LastGain.IsBot || alert.Critical || alert.Test);

    private static EconomyGain Gain(GamePlayer player, EconomyGainKind kind, int source, long amount,
        double fractions, long before, long after) => new(player.Client.Account.Name,
            AuditLogService.GetPlayerId(player), player.Name, player.Level, (int)player.Realm,
            player.CurrentRegionID, player.X, player.Y, player.Z, kind, source, amount, fractions, before, after,
            DateTime.UtcNow, IsBot: IsBotPlayer(player));

    private static void Publish(EconomyAlert alert)
    {
        if (alert == null) return;
        _alerts.TryPublish(alert);
    }

    // Called only by the local evidence worker, never by a reward producer.
    private static void RecordAlert(EconomyAlert alert)
    {
        string message = $"Economy guard {(alert.Test ? "TEST" : alert.Critical ? "CRITICAL" : alert.AuditOnly ? "audit" : "warning")} incident={alert.IncidentId} account={alert.Account.Account} character={alert.Account.LastGain.Character}: {alert.Reason}; money/min={alert.Account.Minute.Money}, money/hour={alert.Account.Hour.Money} copper; XP/min={alert.Account.Minute.Xp:F3}, XP/hour={alert.Account.Hour.Xp:F3} levels; global money/min={alert.GlobalMoneyMinute} copper.";
        if (alert.RequiresNotification) Log.Error(message);
        else Log.Info(message);
        AuditLogService.Record(alert.Account.LastGain.CharacterId, alert.Account.LastGain.Character, "EconomyExploitAlert", alert);
    }

    private static void BeginEmergencyStop(EconomyAlert alert)
    {
        // Runs before enqueueing evidence; either queue can be full without delaying containment.
        if (_autoShutdown && Interlocked.CompareExchange(ref _shutdownRequested, 1, 0) == 0)
        {
            GameServer.Instance.Close();
            new Thread(() => EmergencyStop(alert)) { IsBackground = true, Name = "Economy emergency stop" }.Start();
        }
    }

    private static void Sweep()
    {
        if (Interlocked.CompareExchange(ref _sweeping, 1, 0) != 0) return;
        try
        {
            var detector = Volatile.Read(ref _detector);
            if (detector == null) return;
            var result = detector.Sweep(Environment.TickCount64);
            foreach (var summary in result.Summaries)
                AuditLogService.Record(summary.CharacterId, summary.Character, "EconomyGainSummary", summary);
            foreach (var alert in result.Alerts) Publish(alert);
            if (detector.UntrackedGains > 0 || _alerts.DroppedEvidence > 0 || _alerts.DroppedNotifications > 0 ||
                _alerts.PersistenceFailures > 0 || _alerts.NotificationFailures > 0)
                Log.Error($"Economy guard degraded: untracked account gains={detector.UntrackedGains}, dropped audit alerts={_alerts.DroppedEvidence}, dropped staff/Discord notifications={_alerts.DroppedNotifications}, persistence failures={_alerts.PersistenceFailures}, notification failures={_alerts.NotificationFailures}. Detection and emergency containment continue independently of delivery; critical restart locks preserve their incident evidence.");
        }
        catch (Exception ex) { Log.Error("Economy guard sweep failed.", ex); }
        finally { Volatile.Write(ref _sweeping, 0); }
    }

    private static async Task NotifyAlert(EconomyAlert alert)
    {
        if (!alert.RequiresNotification) return;
        if (ShouldSendStaffChat(alert))
        {
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
                if (player.Client?.Account?.PrivLevel > 1)
                    player.Out.SendMessage($"[Economy guard] {(alert.Test ? "TEST" : alert.Critical ? "CRITICAL" : "warning")} {alert.Account.LastGain.Character}: {alert.Reason}. Incident {alert.IncidentId}.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
        }
        // The emergency thread sends its own notification before stopping the process.
        if (!(alert.Critical && !alert.Test && _autoShutdown)) await SendDiscord(alert);
    }

    private static async Task SendDiscord(EconomyAlert alert)
    {
        if (!DiscordRuntimeSettings.NotificationsEnabled || string.IsNullOrEmpty(_webhook)) return;
        var last = alert.Account.LastGain;
        string json = JsonConvert.SerializeObject(new
        {
            username = "Blackthorn Economy Guard",
            allowed_mentions = new { parse = Array.Empty<string>() },
            embeds = new[] { new
            {
                title = alert.Test ? "Economy guard delivery test" : alert.Critical ? "CRITICAL economy anomaly" : "Economy anomaly",
                color = alert.Critical ? 15158332 : 16753920,
                description = $"Incident: {alert.IncidentId}\nUTC: {alert.Utc:O}\nAccount: {alert.Account.Account}\nCharacter: {last.Character} ({last.CharacterId}), level {last.Level}\nReason: {alert.Reason}\nGenerated copper: {alert.Account.Minute.Money}/minute; {alert.Account.Hour.Money}/hour\nXP level fractions: {alert.Account.Minute.Xp:F3}/minute; {alert.Account.Hour.Xp:F3}/hour\nGlobal generated copper/minute: {alert.GlobalMoneyMinute}\nLast gain: {last.Kind}, source {last.Source}, amount {last.Amount}; balance {last.BalanceBefore} -> {last.BalanceAfter}\nLocation: realm {last.Realm}, region {last.Region}, {last.X}/{last.Y}/{last.Z}\nAction: {(alert.Critical && !alert.Test && _autoShutdown ? "graceful shutdown; restart locked" : "staff investigation; no automatic punishment")}"
            } }
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, _webhook) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        using HttpResponseMessage response = await Http.SendAsync(request);
        // Never include a webhook URL (a secret) or remote response body in logs.
        if (!response.IsSuccessStatusCode) Log.Error($"Economy Discord alert {alert.IncidentId} failed: HTTP {(int)response.StatusCode}; see local audit evidence.");
    }

    internal static bool IsDiscordWebhook(string value) => Uri.TryCreate(value, UriKind.Absolute, out Uri uri) &&
        uri.Scheme == "https" && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) &&
        (uri.Host == "discord.com" || uri.Host == "discordapp.com") &&
        uri.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal) &&
        uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length == 4;

    private static void EmergencyStop(EconomyAlert alert)
        => ExecuteEmergencyStop(_root, alert, () => SendDiscord(alert), () => GameServer.Instance.Stop());

    internal static void ExecuteEmergencyStop(string root, EconomyAlert alert, Func<Task> notify, Action stop)
    {
        try
        {
            WriteStopFile(root, alert);
        }
        catch (Exception ex)
        {
            Log.Fatal("Unable to persist economy restart lock! Stop the process supervisor manually; emergency shutdown will still proceed.", ex);
        }
        try { notify().GetAwaiter().GetResult(); }
        catch (Exception) { Log.Error("Critical economy Discord delivery failed; continuing emergency shutdown."); }
        // Use the normal stop path to save legitimate progress and drain audit logs.
        Log.Fatal($"Economy emergency shutdown: {alert.IncidentId}. Restart requires staff investigation and removal of the restart lock.");
        try { stop(); }
        catch (Exception ex) { Log.Fatal("Economy emergency graceful stop failed; restart lock remains. Immediate operator intervention required.", ex); }
    }

    internal static void WriteStopFile(string root, EconomyAlert alert)
    {
        string path = StopFile(root);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        // CreateNew preserves the original incident if another shutdown races this one.
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        byte[] json = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(alert, Formatting.Indented));
        file.Write(json);
        file.Flush(true);
    }

    public static string Status => $"Economy guard: enabled={Volatile.Read(ref _detector) != null}, automatic shutdown={_autoShutdown}, " +
        $"accounts={_detector?.AccountCount ?? 0}, alerts={_alerts?.Raised ?? 0}, untracked gains={_detector?.UntrackedGains ?? 0}, " +
        $"dropped audit alerts={_alerts?.DroppedEvidence ?? 0}, dropped notifications={_alerts?.DroppedNotifications ?? 0}, " +
        $"persistence failures={_alerts?.PersistenceFailures ?? 0}, notification failures={_alerts?.NotificationFailures ?? 0}, shutdown requested={Volatile.Read(ref _shutdownRequested) != 0}, " +
        $"Discord configured={DiscordRuntimeSettings.NotificationsEnabled && !string.IsNullOrEmpty(_webhook)}. Settings require restart.";

    public static bool TestAlert(GamePlayer player)
    {
        if (_detector == null) return false;
        var gain = Gain(player, EconomyGainKind.GeneratedMoney, (int)EMoneySource.GMCommand, 0, 0, player.GetCurrentMoney(), player.GetCurrentMoney());
        Publish(new(Guid.NewGuid().ToString("N"), false, "Administrator delivery test; no rewards changed", DateTime.UtcNow,
            new(gain.Account, gain, default, default, [], []), 0, true));
        return true;
    }

    public static void Shutdown()
    {
        if (Interlocked.Exchange(ref _stopping, 1) != 0) return;
        _timer?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Sweep();
        Volatile.Write(ref _detector, null);
        _alerts?.CompleteAsync(TimeSpan.FromSeconds(4)).GetAwaiter().GetResult();
    }
}
