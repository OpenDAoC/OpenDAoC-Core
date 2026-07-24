using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS.Services;
using DOL.GS.PacketHandler;
using Newtonsoft.Json;
using static DOL.GS.GameObject;

namespace DOL.GS
{
    public static class GroupLootRollService
    {
        public const int MinimumUtility = 60;
        public const int DecisionSeconds = 60;
        public const int CooldownSeconds = 60;
        public const int RollsPerCooldownWindow = 2;
        public const int PityBonusPerPoint = 10;

        private static readonly object Sync = new();
        private static readonly object RollQuotaSync = new();
        private static readonly Dictionary<string, LootRollSession> Sessions = new();
        private static readonly Dictionary<string, string> WorldItemSessionIds = new();

        public static bool TryStartTestRoll(GamePlayer source, WorldInventoryItem worldItem, IEnumerable<GamePlayer> eligiblePlayers, string sourceName)
        {
            return TryStartRoll(source, worldItem, eligiblePlayers, sourceName);
        }

        /// <summary>
        /// Starts a loot roll for an eligible world drop. Returns false when the item or
        /// participant list does not meet the loot-roll requirements.
        /// </summary>
        public static bool TryStartRoll(GamePlayer source, WorldInventoryItem worldItem, IEnumerable<GamePlayer> eligiblePlayers, string sourceName)
        {
            if (source == null || worldItem?.Item == null || worldItem.IsPlayerDiscarded || GetUtility(worldItem.Item) < MinimumUtility)
                return false;

            List<BTPlayer> players = new();
            HashSet<string> seenCharacterIds = new(StringComparer.OrdinalIgnoreCase);
            if (eligiblePlayers != null)
            {
                foreach (GamePlayer eligiblePlayer in eligiblePlayers)
                {
                    if (eligiblePlayer is not BTPlayer player ||
                        player.ObjectState is not eObjectState.Active ||
                        player.Client?.Account == null)
                    {
                        continue;
                    }

                    string characterId = GetCharacterId(player);
                    if (seenCharacterIds.Add(characterId))
                    {
                        players.Add(player);
                    }
                }
            }

            if (players.Count <= 1)
                return false;

            string worldItemId = GetWorldItemId(worldItem);
            lock (Sync)
            {
                if (WorldItemSessionIds.ContainsKey(worldItemId))
                    return true;
            }

            LootRollSession session = new(Guid.NewGuid().ToString("N"), worldItemId, worldItem, sourceName, players);
            lock (Sync)
            {
                Sessions[session.RollId] = session;
                WorldItemSessionIds[worldItemId] = session.RollId;
            }

            BroadcastOpen(session);
            SendGroupMessage(players, $"Loot roll started for {worldItem.Item.GetName(1, true)}. You have {DecisionSeconds} seconds to roll. Use /lootroll roll or /lootroll close if the BTUI window is unavailable.");
            _ = ResolveAfterDelay(session.RollId);
            return true;
        }

        public static bool TrySubmitChoice(BTPlayer player, string rollId, string choice, out string error, out LootRollPlayerState state)
        {
            error = null;
            state = null;

            if (player == null || string.IsNullOrWhiteSpace(rollId))
            {
                error = "Invalid loot roll request";
                return false;
            }

            LootRollSession session;
            lock (Sync)
            {
                if (!Sessions.TryGetValue(rollId, out session))
                {
                    error = "Loot roll not found";
                    return false;
                }
            }

            lock (session.Sync)
            {
                if (session.Resolved || DateTime.UtcNow >= session.EndsAtUtc)
                {
                    error = "Loot roll has already ended";
                    return false;
                }

                if (!session.Players.TryGetValue(GetCharacterId(player), out LootRollParticipant participant))
                {
                    error = "You are not eligible for this loot roll";
                    return false;
                }

                if (participant.Choice != LootRollChoice.Pending)
                {
                    error = "You have already chosen for this loot roll";
                    return false;
                }

                if (string.Equals(choice, "Close", StringComparison.OrdinalIgnoreCase))
                {
                    participant.Choice = LootRollChoice.Closed;
                    state = BuildPlayerState(session, participant);
                }
                else if (string.Equals(choice, "Roll", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime now = DateTime.UtcNow;
                    if (!TryConsumeRollQuota(player, now, out DateTime cooldownUntil))
                    {
                        error = $"You can roll again in {Math.Ceiling((cooldownUntil - now).TotalSeconds)} seconds";
                        state = BuildPlayerState(session, participant);
                        return false;
                    }

                    participant.Choice = LootRollChoice.Roll;
                    participant.CooldownUntilUtc = cooldownUntil;
                    state = BuildPlayerState(session, participant);
                }
                else
                {
                    error = "Choose Roll or Close";
                    return false;
                }
            }

            BroadcastUpdate(session);
            return true;
        }

        public static List<LootRollPlayerState> GetActiveRollsForPlayer(BTPlayer player)
        {
            if (player == null)
                return new List<LootRollPlayerState>();

            string characterId = GetCharacterId(player);
            lock (Sync)
            {
                List<LootRollPlayerState> activeRolls = new();
                foreach (LootRollSession session in Sessions.Values)
                {
                    if (session.Resolved || !session.Players.ContainsKey(characterId))
                    {
                        continue;
                    }

                    lock (session.Sync)
                    {
                        activeRolls.Add(BuildPlayerState(session, session.Players[characterId]));
                    }
                }

                return activeRolls;
            }
        }

        public static void SetPityBonus(BTPlayer player, int pityBonus)
        {
            SetPityBonus(player, "Admin Test Loot Roll 75", pityBonus);
        }

        public static void SetPityBonus(BTPlayer player, string itemNameOrKey, int pityBonus)
        {
            if (player == null || string.IsNullOrWhiteSpace(itemNameOrKey))
                return;

            PersistPityBonus(player, BuildItemPityKey(itemNameOrKey), pityBonus);
        }

        public static void ResetCooldown(BTPlayer player)
        {
            if (player?.DBCharacter == null)
                return;

            lock (RollQuotaSync)
            {
                player.DBCharacter.BTLootRollCooldownUntil = DateTime.MinValue;
                player.DBCharacter.BTLootRollWindowStartedUtc = DateTime.MinValue;
                player.DBCharacter.BTLootRollWindowRollCount = 0;
                GameServer.Database.SaveObject(player.DBCharacter);
            }
        }

        private static async Task ResolveAfterDelay(string rollId)
        {
            await Task.Delay(TimeSpan.FromSeconds(DecisionSeconds));
            Resolve(rollId);
        }

        private static void Resolve(string rollId)
        {
            LootRollSession session;
            lock (Sync)
            {
                if (!Sessions.TryGetValue(rollId, out session))
                    return;
            }

            List<LootRollParticipant> rollers;
            lock (session.Sync)
            {
                if (session.Resolved)
                    return;

                session.Resolved = true;
                rollers = new();
                foreach (LootRollParticipant participant in session.Players.Values)
                {
                    if (participant.Choice == LootRollChoice.Roll)
                    {
                        rollers.Add(participant);
                    }
                }
            }

            if (rollers.Count == 0)
            {
                session.ResultText = $"No one rolled for {session.ItemName}.";
                BroadcastUpdate(session);
                SendGroupMessageToParticipants(session.Players.Values, session.ResultText);
                RecordLootRollOutcome(session, delivered: false);
                Cleanup(session, removeWorldItem: false);
                return;
            }

            List<LootRollRound> rounds = new();
            List<LootRollParticipant> tied = rollers;
            LootRollParticipant winner = null;

            while (winner == null)
            {
                LootRollRound round = new() { Round = rounds.Count + 1 };
                int best = int.MinValue;
                foreach (LootRollParticipant participant in tied)
                {
                    int raw = Util.Random(1, 1000);
                    int bonus = participant.PityBonus * PityBonusPerPoint;
                    int total = raw + bonus;
                    round.Results.Add(new LootRollResult
                    {
                        CharacterId = participant.CharacterId,
                        Name = participant.Name,
                        RawRoll = raw,
                        PityBonus = participant.PityBonus,
                        Bonus = bonus,
                        Total = total,
                    });
                    best = Math.Max(best, total);
                }

                tied = new List<LootRollParticipant>();
                foreach (LootRollResult result in round.Results)
                {
                    if (result.Total == best && session.Players.TryGetValue(result.CharacterId, out LootRollParticipant participant))
                    {
                        tied.Add(participant);
                    }
                }

                rounds.Add(round);
                if (tied.Count == 1)
                    winner = tied[0];
            }

            foreach (LootRollParticipant participant in rollers)
            {
                if (participant == winner)
                {
                    PersistPityBonus(participant.Player, session.ItemPityKey, 0);
                    participant.PityBonus = 0;
                }
                else
                {
                    participant.PityBonus += 1;
                    PersistPityBonus(participant.Player, session.ItemPityKey, participant.PityBonus);
                }
            }

            bool delivered = GiveItemToWinner(winner.Player, session.WorldItem?.Item);
            if (delivered)
            {
                session.WorldItem?.RemoveFromWorld();
                InventoryLogging.LogInventoryAction("(loot roll)", winner.Player, eInventoryActionType.Loot, session.WorldItem.Item.Template, session.WorldItem.Item.IsStackable ? session.WorldItem.Item.Count : 1);
                if (!string.IsNullOrEmpty(session.WorldItem.Item.Creator) && !session.WorldItem.Item.IsCrafted)
                    winner.Player.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(session.WorldItem.Item));
            }

            session.WinnerName = winner.Name;
            session.Rounds = rounds;
            session.ResultText = delivered
                ? $"{winner.Name} won {session.ItemName}."
                : $"{winner.Name} won {session.ItemName}, but their backpack was full. The item remains on the ground.";

            BroadcastUpdate(session);
            SendResultMessages(session);
            RecordLootRollOutcome(session, delivered);
            Cleanup(session, removeWorldItem: delivered);
        }

        private static bool GiveItemToWinner(BTPlayer winner, DbInventoryItem item)
        {
            if (winner == null || item == null)
                return false;

            if (item.IsStackable)
                return winner.Inventory.AddTemplate(item, item.Count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

            return winner.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item);
        }

        private static void BroadcastOpen(LootRollSession session)
        {
            foreach (LootRollParticipant participant in session.Players.Values)
                participant.Player.WebSocket?.OpenWindow("LootRoll", BuildWindowState(session, participant));
        }

        private static void BroadcastUpdate(LootRollSession session)
        {
            foreach (LootRollParticipant participant in session.Players.Values)
                SendUpdate(participant.Player, BuildWindowState(session, participant));
        }

        private static void SendUpdate(BTPlayer player, LootRollWindowState state)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrWhiteSpace(token))
                return;

            string message = JsonConvert.SerializeObject(new
            {
                Type = BTWebSocketMessageType.LootRollUpdate,
                Data = state
            });
            _ = BlackthornWebSocket.SendToLauncherAsync(token, message);
        }

        private static LootRollWindowState BuildWindowState(LootRollSession session, LootRollParticipant participant)
        {
            return new LootRollWindowState
            {
                rolls = GetActiveRollsForPlayer(participant.Player),
            };
        }

        private static LootRollPlayerState BuildPlayerState(LootRollSession session, LootRollParticipant participant)
        {
            return new LootRollPlayerState
            {
                rollId = session.RollId,
                item = new DOL.GS.API.AppInventoryItem(session.WorldItem.Item),
                itemName = session.ItemName,
                sourceName = session.SourceName,
                endsAtUtc = session.EndsAtUtc,
                serverNowUtc = DateTime.UtcNow,
                cooldownUntilUtc = GetCooldownUntil(participant.Player),
                pityBonus = participant.PityBonus,
                choice = participant.Choice.ToString(),
                resolved = session.Resolved,
                winnerName = session.WinnerName,
                resultText = session.ResultText,
                rounds = session.Rounds,
            };
        }

        private static void Cleanup(LootRollSession session, bool removeWorldItem)
        {
            lock (Sync)
            {
                Sessions.Remove(session.RollId);
                WorldItemSessionIds.Remove(session.WorldItemId);
            }
        }

        private static void SendResultMessages(LootRollSession session)
        {
            List<string> lines = new() { session.ResultText };
            foreach (LootRollRound round in session.Rounds)
            {
                string prefix = round.Round == 1 ? "Rolls" : $"Tie reroll {round.Round - 1}";
                lines.Add($"{prefix}: {FormatRollResults(round.Results)}");
            }

            foreach (string line in lines)
                SendGroupMessageToParticipants(session.Players.Values, line);
        }

        private static string FormatRollResults(List<LootRollResult> results)
        {
            if (results == null || results.Count == 0)
            {
                return string.Empty;
            }

            StringBuilder builder = new();
            for (int i = 0; i < results.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                LootRollResult result = results[i];
                builder.Append(result.Name);
                builder.Append(' ');
                builder.Append(result.Total);
                builder.Append(" (");
                builder.Append(result.RawRoll);
                builder.Append('+');
                builder.Append(result.Bonus);
                builder.Append(')');
            }

            return builder.ToString();
        }

        private static void RecordLootRollOutcome(LootRollSession session, bool delivered)
        {
            if (session == null)
                return;

            List<object> participants = new();
            foreach (LootRollParticipant participant in session.Players.Values)
            {
                participants.Add(new
                {
                    participant.CharacterId,
                    participant.Name,
                    choice = participant.Choice.ToString(),
                    participant.PityBonus
                });
            }

            var details = new
            {
                rollId = session.RollId,
                worldItemId = session.WorldItemId,
                sourceName = session.SourceName,
                itemName = session.ItemName,
                item = AuditLogService.SnapshotItem(session.WorldItem?.Item),
                delivered,
                winnerName = session.WinnerName,
                resultText = session.ResultText,
                participants,
                rounds = session.Rounds
            };

            HashSet<BTPlayer> seenPlayers = new();
            foreach (LootRollParticipant participant in session.Players.Values)
            {
                BTPlayer player = participant.Player;
                if (player != null && seenPlayers.Add(player))
                {
                    AuditLogService.Record(player, AuditLogService.LootRollResolved, details);
                }
            }
        }

        private static void SendGroupMessage(IEnumerable<BTPlayer> players, string message)
        {
            HashSet<BTPlayer> seenPlayers = new();
            foreach (BTPlayer player in players)
            {
                if (player?.Out != null && seenPlayers.Add(player))
                {
                    player.Out.SendMessage(message, eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private static void SendGroupMessageToParticipants(IEnumerable<LootRollParticipant> participants, string message)
        {
            HashSet<BTPlayer> seenPlayers = new();
            foreach (LootRollParticipant participant in participants)
            {
                BTPlayer player = participant.Player;
                if (player?.Out != null && seenPlayers.Add(player))
                {
                    player.Out.SendMessage(message, eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private static double GetUtility(DbInventoryItem item)
        {
            if (item == null)
                return 0;

            if (item.Utility > 0)
                return item.Utility;

            return new GameInventoryItem(item).GetTotalUtility();
        }

        private static DateTime GetCooldownUntil(BTPlayer player)
        {
            if (player?.DBCharacter == null)
                return DateTime.MinValue;

            DateTime windowStarted = NormalizeUtc(player.DBCharacter.BTLootRollWindowStartedUtc);
            int rollCount = Math.Max(0, player.DBCharacter.BTLootRollWindowRollCount);
            if (windowStarted == DateTime.MinValue || rollCount < RollsPerCooldownWindow)
                return DateTime.MinValue;

            DateTime cooldownUntil = windowStarted.AddSeconds(CooldownSeconds);
            return cooldownUntil > DateTime.UtcNow ? cooldownUntil : DateTime.MinValue;
        }

        private static Dictionary<string, int> LoadPityBonuses(IEnumerable<BTPlayer> players, string itemPityKey)
        {
            List<string> characterIds = new();
            HashSet<string> seenCharacterIds = new(StringComparer.OrdinalIgnoreCase);
            if (players != null)
            {
                foreach (BTPlayer player in players)
                {
                    string characterId = GetCharacterId(player);
                    if (!string.IsNullOrWhiteSpace(characterId) && seenCharacterIds.Add(characterId))
                    {
                        characterIds.Add(characterId);
                    }
                }
            }

            if (characterIds.Count == 0 || string.IsNullOrWhiteSpace(itemPityKey))
                return new Dictionary<string, int>();

            IList<DbCharacterXLootRollPity> pities = GameServer.Database.SelectObjects<DbCharacterXLootRollPity>(
                DB.Column("ItemPityKey").IsEqualTo(itemPityKey)
                    .And(DB.Column("CharacterID").IsIn(characterIds)));

            Dictionary<string, int> pityBonuses = new(StringComparer.OrdinalIgnoreCase);
            foreach (DbCharacterXLootRollPity pity in pities)
            {
                if (pity != null && !string.IsNullOrWhiteSpace(pity.CharacterID) && !pityBonuses.ContainsKey(pity.CharacterID))
                {
                    pityBonuses[pity.CharacterID] = Math.Max(0, pity.PityBonus);
                }
            }

            return pityBonuses;
        }

        private static void PersistPityBonus(BTPlayer player, string itemPityKey, int pityBonus)
        {
            if (player?.DBCharacter == null || string.IsNullOrWhiteSpace(itemPityKey))
                return;

            string characterId = GetCharacterId(player);
            DbCharacterXLootRollPity pity = GameServer.Database.SelectObject<DbCharacterXLootRollPity>(
                DB.Column("CharacterID").IsEqualTo(characterId)
                    .And(DB.Column("ItemPityKey").IsEqualTo(itemPityKey)));

            if (pity == null)
            {
                pity = new DbCharacterXLootRollPity
                {
                    CharacterID = characterId,
                    ItemPityKey = itemPityKey,
                };
                GameServer.Database.AddObject(pity);
            }

            pity.PityBonus = Math.Max(0, pityBonus);
            pity.LastUpdatedUtc = DateTime.UtcNow;
            GameServer.Database.SaveObject(pity);
        }

        private static bool TryConsumeRollQuota(BTPlayer player, DateTime nowUtc, out DateTime cooldownUntilUtc)
        {
            cooldownUntilUtc = DateTime.MinValue;
            if (player?.DBCharacter == null)
                return true;

            lock (RollQuotaSync)
            {
                DateTime windowStarted = NormalizeUtc(player.DBCharacter.BTLootRollWindowStartedUtc);
                int rollCount = Math.Max(0, player.DBCharacter.BTLootRollWindowRollCount);
                DateTime windowExpires = windowStarted == DateTime.MinValue
                    ? DateTime.MinValue
                    : windowStarted.AddSeconds(CooldownSeconds);

                if (windowStarted == DateTime.MinValue || windowExpires <= nowUtc)
                {
                    windowStarted = nowUtc;
                    rollCount = 0;
                    windowExpires = nowUtc.AddSeconds(CooldownSeconds);
                }

                if (rollCount >= RollsPerCooldownWindow)
                {
                    cooldownUntilUtc = windowExpires;
                    player.DBCharacter.BTLootRollCooldownUntil = cooldownUntilUtc;
                    GameServer.Database.SaveObject(player.DBCharacter);
                    return false;
                }

                rollCount++;
                cooldownUntilUtc = rollCount >= RollsPerCooldownWindow ? windowExpires : DateTime.MinValue;
                player.DBCharacter.BTLootRollWindowStartedUtc = windowStarted;
                player.DBCharacter.BTLootRollWindowRollCount = rollCount;
                player.DBCharacter.BTLootRollCooldownUntil = cooldownUntilUtc;
                GameServer.Database.SaveObject(player.DBCharacter);
                return true;
            }
        }

        private static DateTime NormalizeUtc(DateTime value)
        {
            if (value == DateTime.MinValue)
                return DateTime.MinValue;

            return value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }

        private static string GetWorldItemId(WorldInventoryItem item)
        {
            return item.InternalID ?? item.Item?.ObjectId ?? item.Item?.Id_nb ?? Guid.NewGuid().ToString("N");
        }

        private static string GetItemPityKey(DbInventoryItem item)
        {
            string name = item?.Name;
            if (!string.IsNullOrWhiteSpace(name))
                return BuildItemPityKey(name);

            string id = item?.Id_nb;
            if (!string.IsNullOrWhiteSpace(id))
                return BuildItemPityKey(id);

            return string.Empty;
        }

        private static string BuildItemPityKey(string itemNameOrKey)
        {
            return itemNameOrKey.Trim().ToLowerInvariant();
        }

        private static string GetCharacterId(BTPlayer player)
        {
            return player?.DBCharacter?.ObjectId ?? player?.Name ?? string.Empty;
        }

        private sealed class LootRollSession
        {
            public readonly object Sync = new();

            public LootRollSession(string rollId, string worldItemId, WorldInventoryItem worldItem, string sourceName, List<BTPlayer> players)
            {
                RollId = rollId;
                WorldItemId = worldItemId;
                WorldItem = worldItem;
                SourceName = sourceName;
                EndsAtUtc = DateTime.UtcNow.AddSeconds(DecisionSeconds);
                ItemName = worldItem.Item.GetName(1, true);
                ItemPityKey = GetItemPityKey(worldItem.Item);
                Dictionary<string, int> pityBonuses = LoadPityBonuses(players, ItemPityKey);
                Players = new Dictionary<string, LootRollParticipant>(StringComparer.OrdinalIgnoreCase);
                foreach (BTPlayer player in players)
                {
                    string characterId = GetCharacterId(player);
                    if (!string.IsNullOrWhiteSpace(characterId) && !Players.ContainsKey(characterId))
                    {
                        Players[characterId] = new LootRollParticipant(player, pityBonuses);
                    }
                }
            }

            public string RollId { get; }
            public string WorldItemId { get; }
            public string ItemPityKey { get; }
            public WorldInventoryItem WorldItem { get; }
            public string SourceName { get; }
            public string ItemName { get; }
            public DateTime EndsAtUtc { get; }
            public Dictionary<string, LootRollParticipant> Players { get; }
            public bool Resolved { get; set; }
            public string WinnerName { get; set; }
            public string ResultText { get; set; }
            public List<LootRollRound> Rounds { get; set; } = new();
        }

        private sealed class LootRollParticipant
        {
            public LootRollParticipant(BTPlayer player, Dictionary<string, int> pityBonuses)
            {
                Player = player;
                CharacterId = GetCharacterId(player);
                Name = player.Name;
                PityBonus = pityBonuses.TryGetValue(CharacterId, out int pityBonus) ? Math.Max(0, pityBonus) : 0;
                CooldownUntilUtc = GetCooldownUntil(player);
            }

            public BTPlayer Player { get; }
            public string CharacterId { get; }
            public string Name { get; }
            public int PityBonus { get; set; }
            public DateTime CooldownUntilUtc { get; set; }
            public LootRollChoice Choice { get; set; } = LootRollChoice.Pending;
        }

        private enum LootRollChoice
        {
            Pending,
            Roll,
            Closed
        }
    }

    public sealed class LootRollWindowState
    {
        public List<LootRollPlayerState> rolls { get; set; } = new();
    }

    public sealed class LootRollPlayerState
    {
        public string rollId { get; set; }
        public DOL.GS.API.AppInventoryItem item { get; set; }
        public string itemName { get; set; }
        public string sourceName { get; set; }
        public DateTime endsAtUtc { get; set; }
        public DateTime serverNowUtc { get; set; }
        public DateTime cooldownUntilUtc { get; set; }
        public int pityBonus { get; set; }
        public string choice { get; set; }
        public bool resolved { get; set; }
        public string winnerName { get; set; }
        public string resultText { get; set; }
        public List<LootRollRound> rounds { get; set; } = new();
    }

    public sealed class LootRollRound
    {
        public int Round { get; set; }
        public List<LootRollResult> Results { get; set; } = new();
    }

    public sealed class LootRollResult
    {
        public string CharacterId { get; set; }
        public string Name { get; set; }
        public int RawRoll { get; set; }
        public int PityBonus { get; set; }
        public int Bonus { get; set; }
        public int Total { get; set; }
    }
}
