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

        // The roll timer can be set per group/battlegroup but never below DecisionSeconds (the default/minimum)
        // and never above how long the item would survive on the ground (WORLD_ITEM_DECAY_TIME).
        public static int MaxDecisionSeconds => Math.Max(DecisionSeconds, (int) (ServerProperties.Properties.WORLD_ITEM_DECAY_TIME / 1000));

        public static int ClampDecisionSeconds(int seconds) => Math.Clamp(seconds, DecisionSeconds, MaxDecisionSeconds);

        private static readonly object Sync = new();
        private static readonly object RollQuotaSync = new();
        private static readonly Dictionary<string, LootRollSession> Sessions = new();
        private static readonly Dictionary<string, string> WorldItemSessionIds = new();

        public static bool TryStartTestRoll(GamePlayer source, WorldInventoryItem worldItem, IEnumerable<GamePlayer> eligiblePlayers, string sourceName)
        {
            return TryStartGroupRoll(worldItem, eligiblePlayers, sourceName, GetEffectiveMode(source), GetEffectiveTimerSeconds(source));
        }

        /// <summary>
        /// Production entry point for the mob loot-drop path. A group/battlegroup set to NeedGreed rolls for
        /// every non-trash drop it earns, whatever was killed. Otherwise a Raid roll is started only for mobs
        /// that qualify (<paramref name="raidRollPlayers"/> non-null), among everyone who earned the drop.
        /// Returns false when no roll was started, leaving the item to normal auto-pickup.
        /// </summary>
        public static bool TryStartDropRoll(WorldInventoryItem worldItem, SortedSet<IGameStaticItemOwner.ItemOwnerTotalDamagePair> itemOwners, string sourceName, IEnumerable<GamePlayer> raidRollPlayers)
        {
            if (worldItem?.Item == null || itemOwners == null)
                return false;

            bool hasOwner = TryResolveRollOwner(itemOwners, out LootRollMode mode, out IEnumerable<GamePlayer> owningPlayers, out int timerSeconds);

            // NeedGreed groups roll on every non-trash drop they earn, regardless of the mob.
            if (hasOwner && mode == LootRollMode.NeedGreed)
                return TryStartGroupRoll(worldItem, owningPlayers, sourceName, LootRollMode.NeedGreed, timerSeconds);

            // Raid rolls only happen for qualifying mobs, and include everyone who earned the drop.
            if (raidRollPlayers == null)
                return false;

            return TryStartGroupRoll(worldItem, raidRollPlayers, sourceName, LootRollMode.Raid, timerSeconds);
        }

        // The highest-priority owner of the drop decides the mode and timer, mirroring how the item would
        // otherwise be distributed. Battlegroups always outrank their member groups, so this naturally
        // enforces "battlegroup mode wins over group mode".
        private static bool TryResolveRollOwner(SortedSet<IGameStaticItemOwner.ItemOwnerTotalDamagePair> itemOwners, out LootRollMode mode, out IEnumerable<GamePlayer> owningPlayers, out int timerSeconds)
        {
            mode = LootRollMode.Raid;
            owningPlayers = null;
            timerSeconds = DecisionSeconds;

            foreach (IGameStaticItemOwner.ItemOwnerTotalDamagePair pair in itemOwners)
            {
                switch (pair.Owner)
                {
                    case BattleGroup battleGroup:
                        mode = battleGroup.LootRollMode;
                        owningPlayers = GetEligibleBattleGroupPlayers(battleGroup);
                        timerSeconds = ClampDecisionSeconds(battleGroup.LootRollTimerSeconds);
                        return true;
                    case Group group:
                        mode = group.LootRollMode;
                        owningPlayers = group.GetPlayersInTheGroup();
                        timerSeconds = ClampDecisionSeconds(group.LootRollTimerSeconds);
                        return true;
                    default:
                        // A solo player outdamaged every group.
                        return false;
                }
            }

            return false;
        }

        private static List<GamePlayer> GetEligibleBattleGroupPlayers(BattleGroup battleGroup)
        {
            List<GamePlayer> players = new();
            foreach (GamePlayer member in battleGroup.Members.Keys)
            {
                if (member is { ObjectState: eObjectState.Active })
                    players.Add(member);
            }

            return players;
        }

        private static bool TryStartGroupRoll(WorldInventoryItem worldItem, IEnumerable<GamePlayer> eligiblePlayers, string sourceName, LootRollMode mode, int timerSeconds)
        {
            if (worldItem?.Item == null || worldItem.IsPlayerDiscarded)
                return false;

            // Salvage/material "trashloot" is never rolled for; it falls through to normal autosplit/ground.
            if (TrashlootLootGen.IsTrashloot(worldItem.Item))
                return false;

            // Raid rolls keep the minimum-utility gate. NeedGreed rolls for any non-trash drop regardless of utility.
            if (mode == LootRollMode.Raid && GetUtility(worldItem.Item) < MinimumUtility)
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

            int decisionSeconds = ClampDecisionSeconds(timerSeconds);
            LootRollSession session = new(Guid.NewGuid().ToString("N"), worldItemId, worldItem, sourceName, players, mode, decisionSeconds);
            lock (Sync)
            {
                Sessions[session.RollId] = session;
                WorldItemSessionIds[worldItemId] = session.RollId;
            }

            // Make sure the contested item is visible on the ground to every participant while the roll is open.
            // AddOwner de-duplicates and AddToWorld is a no-op if it's already in the world, so this is safe
            // regardless of whether the caller already placed the item.
            foreach (BTPlayer participant in players)
                worldItem.AddOwner(participant);

            if (worldItem.ObjectState is not eObjectState.Active)
                worldItem.AddToWorld();

            BroadcastOpen(session);
            string howToRoll = mode == LootRollMode.NeedGreed
                ? "Use /lootroll need #, /lootroll greed #, or /lootroll pass # if the BTUI window is unavailable."
                : "Use /lootroll roll # or /lootroll pass # if the BTUI window is unavailable.";
            SendGroupMessage(players, $"Loot roll started for {worldItem.Item.GetName(1, true)}. You have {decisionSeconds} seconds to decide. {howToRoll}");
            _ = ResolveAfterDelay(session.RollId, decisionSeconds);
            return true;
        }

        public static LootRollMode GetEffectiveMode(GamePlayer player)
        {
            if (player == null)
                return LootRollMode.Raid;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return battleGroup.LootRollMode;

            if (player.Group != null)
                return player.Group.LootRollMode;

            return LootRollMode.Raid;
        }

        public static int GetEffectiveTimerSeconds(GamePlayer player)
        {
            if (player == null)
                return DecisionSeconds;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return ClampDecisionSeconds(battleGroup.LootRollTimerSeconds);

            if (player.Group != null)
                return ClampDecisionSeconds(player.Group.LootRollTimerSeconds);

            return DecisionSeconds;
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

                LootRollChoice desiredChoice;
                bool consumesRollQuota = false;

                if (session.Mode == LootRollMode.NeedGreed)
                {
                    if (string.Equals(choice, "Need", StringComparison.OrdinalIgnoreCase))
                        desiredChoice = LootRollChoice.Need;
                    else if (string.Equals(choice, "Greed", StringComparison.OrdinalIgnoreCase))
                        desiredChoice = LootRollChoice.Greed;
                    else if (string.Equals(choice, "Pass", StringComparison.OrdinalIgnoreCase) || string.Equals(choice, "Close", StringComparison.OrdinalIgnoreCase))
                        desiredChoice = LootRollChoice.Pass;
                    else
                    {
                        error = "Choose Need, Greed, or Pass";
                        return false;
                    }
                }
                else
                {
                    if (string.Equals(choice, "Close", StringComparison.OrdinalIgnoreCase) || string.Equals(choice, "Pass", StringComparison.OrdinalIgnoreCase))
                    {
                        desiredChoice = LootRollChoice.Pass;
                    }
                    else if (string.Equals(choice, "Roll", StringComparison.OrdinalIgnoreCase))
                    {
                        desiredChoice = LootRollChoice.Roll;
                        consumesRollQuota = true;
                    }
                    else
                    {
                        error = "Choose Roll or Close";
                        return false;
                    }
                }

                if (consumesRollQuota)
                {
                    DateTime now = DateTime.UtcNow;
                    if (!TryConsumeRollQuota(player, now, out DateTime cooldownUntil))
                    {
                        error = $"You can roll again in {Math.Ceiling((cooldownUntil - now).TotalSeconds)} seconds";
                        state = BuildPlayerState(session, participant);
                        return false;
                    }

                    participant.CooldownUntilUtc = cooldownUntil;
                }

                participant.Choice = desiredChoice;
                state = BuildPlayerState(session, participant);
            }

            BroadcastUpdate(session);

            // Resolve early once every eligible player has made a choice, instead of waiting for the timer.
            if (AllPlayersChosen(session))
                Resolve(session.RollId);

            return true;
        }

        private static bool AllPlayersChosen(LootRollSession session)
        {
            lock (session.Sync)
            {
                if (session.Resolved)
                    return false;

                foreach (LootRollParticipant participant in session.Players.Values)
                {
                    if (participant.Choice == LootRollChoice.Pending)
                        return false;
                }

                return true;
            }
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

        private static async Task ResolveAfterDelay(string rollId, int delaySeconds)
        {
            await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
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
            bool forcedAllPass;
            lock (session.Sync)
            {
                if (session.Resolved)
                    return;

                session.Resolved = true;
                rollers = GatherRollers(session, out forcedAllPass);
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
                        Choice = participant.Choice.ToString(),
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

            // Pity is only tracked and adjusted in Raid mode. NeedGreed rolls never read or write pity.
            if (session.Mode == LootRollMode.Raid)
            {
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
            string winText = delivered
                ? $"{winner.Name} won {session.ItemName}."
                : $"{winner.Name} won {session.ItemName}, but their backpack was full. The item remains on the ground.";

            // NeedGreed: when everyone passed, we still force a greed roll so the item isn't lost. Say so.
            if (forcedAllPass && session.Mode == LootRollMode.NeedGreed)
                winText = $"All players passed, a greed roll was made and {winText}";

            session.ResultText = winText;

            BroadcastUpdate(session);
            SendResultMessages(session);
            RecordLootRollOutcome(session, delivered);
            Cleanup(session, removeWorldItem: delivered);
        }

        // Determines who actually rolls when a session resolves.
        // NeedGreed: Need choices win outright; if there are none, Greed choices roll; a Pass never rolls.
        // Raid: only Roll choices roll.
        // In either mode, if nobody would roll (everyone passed), every participant is forced to roll so the item is awarded rather than dropped.
        private static List<LootRollParticipant> GatherRollers(LootRollSession session, out bool forcedAllPass)
        {
            List<LootRollParticipant> allParticipants = new(session.Players.Count);
            List<LootRollParticipant> needRollers = new();
            List<LootRollParticipant> greedRollers = new();
            List<LootRollParticipant> raidRollers = new();

            foreach (LootRollParticipant participant in session.Players.Values)
            {
                allParticipants.Add(participant);
                switch (participant.Choice)
                {
                    case LootRollChoice.Need:
                        needRollers.Add(participant);
                        break;
                    case LootRollChoice.Greed:
                        greedRollers.Add(participant);
                        break;
                    case LootRollChoice.Roll:
                        raidRollers.Add(participant);
                        break;
                }
            }

            List<LootRollParticipant> rollers = session.Mode == LootRollMode.NeedGreed
                ? (needRollers.Count > 0 ? needRollers : greedRollers)
                : raidRollers;

            forcedAllPass = rollers.Count == 0;
            return forcedAllPass ? allParticipants : rollers;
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
                mode = session.Mode.ToString(),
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
                lines.Add($"{prefix}: {FormatRollResults(round.Results, session.Mode)}");
            }

            foreach (string line in lines)
                SendGroupMessageToParticipants(session.Players.Values, line);
        }

        private static string FormatRollResults(List<LootRollResult> results, LootRollMode mode)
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
                if (mode == LootRollMode.NeedGreed)
                {
                    // "PlayerName (Need/Greed) Number" - no pity breakdown. Anything that isn't Need
                    // (an explicit Greed, or a forced roll after everyone passed) reads as a greed roll.
                    string choiceLabel = string.Equals(result.Choice, nameof(LootRollChoice.Need), StringComparison.OrdinalIgnoreCase)
                        ? "Need"
                        : "Greed";
                    builder.Append(result.Name);
                    builder.Append(" (");
                    builder.Append(choiceLabel);
                    builder.Append(") ");
                    builder.Append(result.Total);
                }
                else
                {
                    builder.Append(result.Name);
                    builder.Append(' ');
                    builder.Append(result.Total);
                    builder.Append(" (");
                    builder.Append(result.RawRoll);
                    builder.Append('+');
                    builder.Append(result.Bonus);
                    builder.Append(')');
                }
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

            public LootRollSession(string rollId, string worldItemId, WorldInventoryItem worldItem, string sourceName, List<BTPlayer> players, LootRollMode mode, int decisionSeconds)
            {
                RollId = rollId;
                WorldItemId = worldItemId;
                WorldItem = worldItem;
                SourceName = sourceName;
                Mode = mode;
                DecisionSeconds = decisionSeconds;
                EndsAtUtc = DateTime.UtcNow.AddSeconds(decisionSeconds);
                ItemName = worldItem.Item.GetName(1, true);
                // NeedGreed never uses pity, so skip the pity key (and the pity load query) entirely.
                ItemPityKey = mode == LootRollMode.Raid ? GetItemPityKey(worldItem.Item) : string.Empty;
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
            public LootRollMode Mode { get; }
            public int DecisionSeconds { get; }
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
            Need,
            Greed,
            Pass
        }
    }

    public enum LootRollMode
    {
        Raid,
        NeedGreed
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
        public string mode { get; set; }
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
        public string Choice { get; set; }
        public int RawRoll { get; set; }
        public int PityBonus { get; set; }
        public int Bonus { get; set; }
        public int Total { get; set; }
    }
}
