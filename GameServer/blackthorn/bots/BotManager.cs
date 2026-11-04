using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Creates, summons and dismisses companion bots. Saved bots live in <see cref="DBBotProfile"/>;
    /// a summoned bot is a <see cref="BotPlayer"/> in the owner's group.
    /// </summary>
    public static class BotManager
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const int MaxSavedBotsPerOwner = 15;
        private const string AccountPrefix = "bot_";

        // Owner character id -> that owner's summoned bots.
        private static readonly ConcurrentDictionary<string, List<BotPlayer>> _summoned = new(StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyList<BotPlayer> GetSummoned(GamePlayer owner)
        {
            if (owner == null || !_summoned.TryGetValue(owner.ObjectId, out List<BotPlayer> bots))
                return Array.Empty<BotPlayer>();
            lock (bots)
                return bots.ToList();
        }

        public static IEnumerable<BotPlayer> AllSummoned()
        {
            foreach (List<BotPlayer> bots in _summoned.Values)
            {
                BotPlayer[] copy;
                lock (bots)
                    copy = bots.ToArray();
                foreach (BotPlayer bot in copy)
                    yield return bot;
            }
        }

        public static List<DBBotProfile> GetSaved(GamePlayer owner)
        {
            return GameServer.Database.SelectObjects<DBBotProfile>(DB.Column(nameof(DBBotProfile.OwnerCharacterId)).IsEqualTo(owner.ObjectId))
                .OrderBy(profile => profile.CreatedAt)
                .ToList();
        }

        public static DBBotProfile FindSaved(GamePlayer owner, string name)
        {
            return GetSaved(owner).FirstOrDefault(profile => profile.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        public static BotPlayer FindSummoned(GamePlayer owner, string name)
        {
            return GetSummoned(owner).FirstOrDefault(bot => bot.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        public static bool TryCreate(GamePlayer owner, eCharacterClass characterClass, BotRole? role, string name, out DBBotProfile profile, out string message)
        {
            profile = null;

            if (BotRoles.RealmOf(characterClass) != owner.Realm || !BotRoles.Playable(owner.Realm).Contains(characterClass))
            {
                message = $"{characterClass} is not a class of your realm. Try: {string.Join(", ", BotRoles.Playable(owner.Realm))}.";
                return false;
            }

            List<DBBotProfile> saved = GetSaved(owner);
            if (saved.Count >= MaxSavedBotsPerOwner)
            {
                message = $"You already have {MaxSavedBotsPerOwner} bots. Delete one first.";
                return false;
            }

            name = string.IsNullOrWhiteSpace(name) ? GenerateName(saved) : name.Trim();
            if (!IsValidName(name))
            {
                message = "Bot names must be 3-20 letters.";
                return false;
            }

            if (saved.Any(existing => existing.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                || ClientService.Instance.GetPlayerByExactName(name) != null)
            {
                message = $"The name {name} is already taken.";
                return false;
            }

            profile = new DBBotProfile
            {
                OwnerCharacterId = owner.ObjectId,
                Name = name,
                ClassId = (int) characterClass,
                Role = (role ?? BotRoles.DefaultRole(characterClass)).ToString(),
                Active = false,
                CreatedAt = DateTime.UtcNow
            };
            GameServer.Database.AddObject(profile);
            message = $"Created {profile.Name}, a {characterClass} ({profile.Role}).";
            return true;
        }

        public static bool TryDelete(GamePlayer owner, string name, out string message)
        {
            DBBotProfile profile = FindSaved(owner, name);
            if (profile == null)
            {
                message = $"You have no bot named {name}.";
                return false;
            }

            BotPlayer bot = FindSummoned(owner, profile.Name);
            if (bot != null)
                Dismiss(bot, keepActive: false);

            GameServer.Database.DeleteObject(profile);
            message = $"Deleted {profile.Name}.";
            return true;
        }

        /// <summary>Summons a saved bot next to its owner and puts it in the owner's group.</summary>
        public static bool TrySummon(GamePlayer owner, DBBotProfile profile, out string message)
        {
            if (owner == null || profile == null)
            {
                message = "No such bot.";
                return false;
            }

            if (FindSummoned(owner, profile.Name) != null)
            {
                message = $"{profile.Name} is already with you.";
                return false;
            }

            // Bots already on the trial's roster may come back, e.g. after the owner relogs inside it.
            if (owner.CurrentRegion is TimeTrialInstance && !TimeTrialService.Instance.IsOnRoster(profile.BotProfileId, owner.CurrentRegion))
            {
                message = "A Time Trial's group is fixed when it starts. Summon bots before starting it.";
                return false;
            }

            if (!owner.IsAlive)
            {
                message = "You cannot summon bots while dead.";
                return false;
            }

            if (owner.Group != null && owner.Group.Leader != owner)
            {
                message = "Only the group leader can bring bots into the group.";
                return false;
            }

            int groupCount = owner.Group?.MemberCount ?? 1;
            if (groupCount >= GameServer.ServerRules.GetGroupCap(owner, owner))
            {
                message = "Your group is full.";
                return false;
            }

            BotPlayer bot;
            try
            {
                bot = Build(owner, profile);
            }
            catch (Exception e)
            {
                log.Error($"Failed to build bot {profile.Name} for {owner.Name}", e);
                message = $"{profile.Name} could not be summoned.";
                return false;
            }

            List<BotPlayer> bots = _summoned.GetOrAdd(owner.ObjectId, _ => new List<BotPlayer>());
            lock (bots)
                bots.Add(bot);

            if (!profile.Active)
            {
                profile.Active = true;
                AutoBotManager.Persist(profile);
            }

            // ClientService adds it to the world on its next tick; BotService joins it to the group then.
            ClientService.Instance.FakeClientsToAddToWorld.Add(bot.Client);
            message = $"{profile.Name} the {(eCharacterClass) profile.ClassId} answers your call.";
            return true;
        }

        /// <summary>Removes a bot from the world and its group.</summary>
        public static void Dismiss(BotPlayer bot, bool keepActive)
        {
            if (bot == null)
                return;

            if (bot.Owner != null && _summoned.TryGetValue(bot.Owner.ObjectId, out List<BotPlayer> bots))
                lock (bots)
                {
                    bots.Remove(bot);
                    if (bots.Count == 0)
                        _summoned.TryRemove(bot.Owner.ObjectId, out _);
                }

            if (!keepActive && bot.Profile.Active)
            {
                bot.Profile.Active = false;
                AutoBotManager.Persist(bot.Profile);
            }

            RemoveFromWorld(bot);
        }

        /// <summary>Takes any bot out of the world and frees its fake client, as a real disconnect would.</summary>
        internal static void RemoveFromWorld(BotPlayer bot)
        {
            if (bot == null)
                return;

            GameClient client = bot.Client;
            Exception firstFailure = null;

            // Cleanup must be best-effort and continue after one subsystem fails. The old linear
            // sequence could leave a removed bot rooted in a global client/player collection when
            // any earlier stop or save operation threw.
            void Try(string operation, Action action)
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    firstFailure ??= e;
                    log.Error($"Removing bot {bot.Name} failed during {operation}", e);
                }
            }

            Try("flushing the character save", () => AutoBotManager.FlushCharacterSave(bot));
            Try("removing pending autonomous move", () => AutoBotManager.ForgetMove(bot));
            Try("stopping the economy", () => bot.Economy.Stop());
            Try("cancelling enhancement requests", () => EnhancementRequestService.CancelForPlayer(bot));
            Try("stopping the brain", () => bot.Brain.Stop());
            Try("disposing the quest client", () => bot.QuestClient.Dispose());
            Try("clearing quest snapshots", () => GetQuests.ClearPlayerQuestSnapshots(bot));
            Try("removing active loot-roll participation", () => GroupLootRollService.RemovePlayer(bot));
            Try("removing enemy-mark participation", () => MarkEnemyPolicy.RemovePlayer(bot));
            Try("removing the bot from the contender hunt", () =>
            {
                ContenderBounty contenderUnit = ContenderHuntState.GetBountyForContender(bot);
                if (contenderUnit != null)
                    ContenderRoster.RemoveMemberFromUnit(contenderUnit, bot, voluntary: false);
                else
                    ContenderRoster.RemovePlayer(bot);
            });
            Try("notifying player quit handlers", () => bot.NotifyQuitLifecycle());
            Try("removing the queued fake client", () =>
            {
                if (client != null)
                    ClientService.Instance.FakeClientsToAddToWorld.Remove(client);
            });
            Try("removing the fake player", () => FakePlayerService.Remove(bot));
            Try("removing the group member", () => bot.Group?.RemoveMember(bot));
            Try("removing the group-size cache", () => GroupSizeCache.Forget(bot));
            Try("stopping the attack", () => bot.attackComponent?.StopAttack());
            Try("clearing pending casting requests", () => bot.castingComponent?.ClearPendingRequests());
            Try("discarding pending raid rewards", () => RaidEncounter.ForgetPendingRewards(bot));
            Try("deleting the player", () => bot.Delete());
            Try("clearing bot temporary properties", () =>
            {
                bot.SpellQueue.Clear();
                bot.TempProperties.RemoveAllProperties();
            });
            Try("clearing deferred temporary properties", () =>
                TempPropertiesManager.ClearForOwner(bot.DBCharacter.ObjectId));

            // What a real disconnect does for the client registration and its session id.
            Try("disconnecting the client", () =>
            {
                if (client != null)
                    ClientService.Instance.OnClientDisconnect(client);
            });
            Try("disposing the session id", () => client?.SessionId?.Dispose());

            // Do not let any remaining diagnostic/task reference keep the removed bot's world graph alive.
            Try("clearing the owner", () => bot.Owner = null);
            Try("clearing the party", () => bot.Party = null);
            Try("clearing the database row", () => bot.AutoBot = null);

            if (firstFailure != null)
                throw new InvalidOperationException($"Bot {bot.Name} could not be removed cleanly.", firstFailure);
        }

        public static void DismissAll(GamePlayer owner, bool keepActive)
        {
            foreach (BotPlayer bot in GetSummoned(owner))
                Dismiss(bot, keepActive);
            _summoned.TryRemove(owner.ObjectId, out _);
        }

        /// <summary>Called by <see cref="BotService"/> once ClientService has put the bot in the world.</summary>
        internal static void OnAddedToWorld(BotPlayer bot)
        {
            GamePlayer owner = bot.Owner;
            if (owner == null || owner.ObjectState != GameObject.eObjectState.Active)
            {
                Dismiss(bot, keepActive: true);
                return;
            }

            if (bot.Group == null)
            {
                if (owner.Group == null)
                {
                    Group group = new(owner);
                    GroupMgr.AddGroup(group);
                    group.AddMember(owner);
                }

                if (owner.Group.Leader == owner)
                    owner.Group.AddMember(bot);
            }

            owner.Out.SendMessage($"{bot.Name} has joined you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static BotPlayer Build(GamePlayer owner, DBBotProfile profile)
        {
            // Share the owner's bind point; a bot that releases ends up where its owner would.
            BotSpawn spawn = new(owner.Realm, owner.CurrentRegionID, owner.X, owner.Y, owner.Z, owner.Heading, owner.Level, 0,
                (ushort) owner.BindRegion, owner.BindXpos, owner.BindYpos, owner.BindZpos, (ushort) owner.BindHeading,
                owner.Client?.Account?.Language ?? "EN");
            return Build(profile, owner, spawn);
        }

        /// <summary>Where and how a bot comes into the world.</summary>
        internal readonly record struct BotSpawn(eRealm Realm, ushort Region, int X, int Y, int Z, ushort Heading, byte Level, long Experience,
            ushort BindRegion, int BindX, int BindY, int BindZ, ushort BindHeading, string Language = "EN", long Money = 0, long PlayedSeconds = 0);

        /// <summary>Makes the player object for a bot: account, character, fake client and a body for its level.</summary>
        internal static BotPlayer Build(DBBotProfile profile, GamePlayer owner, BotSpawn spawn)
        {
            (DbAccount account, DbCoreCharacter character) = NewRecords(profile, spawn);
            return Attach(profile, owner, account, character, newBody: true);
        }

        /// <summary>A fresh account and character for a bot, not yet in the database.</summary>
        internal static (DbAccount Account, DbCoreCharacter Character) NewRecords(DBBotProfile profile, BotSpawn spawn)
        {
            DbAccount account = new()
            {
                Name = AccountPrefix + profile.BotProfileId,
                // Never a password anyone can type: the hash of a random secret (a plain value would be
                // hashed and accepted at login).
                Password = PacketHandler.Client.v168.LoginRequestHandler.CryptPassword(Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")),
                PrivLevel = (uint) ePrivLevel.Player,
                Realm = (int) spawn.Realm,
                Language = spawn.Language,
                CreationDate = DateTime.UtcNow,
                LastLogin = DateTime.UtcNow
            };

            DbCoreCharacter character = new()
            {
                Name = profile.Name,
                AccountName = account.Name,
                Xpos = spawn.X,
                Ypos = spawn.Y,
                Zpos = spawn.Z,
                Direction = spawn.Heading,
                Region = spawn.Region,
                Realm = (int) spawn.Realm,
                GuildID = string.Empty,
                Level = spawn.Level,
                Experience = spawn.Experience,
                Class = profile.ClassId,
                // Local time: PlayedTime counts from LastPlayed with DateTime.Now, as for real logins.
                LastPlayed = DateTime.Now,
                PlayedTime = spawn.PlayedSeconds,
                CreationDate = DateTime.UtcNow,
                BindRegion = spawn.BindRegion,
                BindXpos = spawn.BindX,
                BindYpos = spawn.BindY,
                BindZpos = spawn.BindZ,
                BindHeading = spawn.BindHeading,
                // The defaults character creation sets; without them max endurance is 0 and bows,
                // styles and sprint never work.
                Endurance = 100,
                MaxEndurance = 100,
                Concentration = 100,
                MaxSpeed = GamePlayer.PLAYER_BASE_SPEED,
                Mithril = Money.GetMithril(spawn.Money),
                Platinum = Money.GetPlatinum(spawn.Money),
                Gold = Money.GetGold(spawn.Money),
                Silver = Money.GetSilver(spawn.Money),
                Copper = Money.GetCopper(spawn.Money)
            };
            // Stable across summons, so Time Trial rosters and logs name the same bot each time.
            character.ObjectId = profile.BotProfileId;
            return (account, character);
        }

        /// <summary>
        /// Makes the player object for a bot from its account and character: fake client, the character
        /// loaded as a player is (stats, specs, inventory), and a body. <paramref name="newBody"/> gives
        /// it class, gear and specs for its level; otherwise it keeps what it has.
        /// </summary>
        internal static BotPlayer Attach(DBBotProfile profile, GamePlayer owner, DbAccount account, DbCoreCharacter character, bool newBody)
        {
            account.Characters = new[] { character };

            FakeClient client = null;
            try
            {
                client = new FakeClient();
                client.Version = GameClient.eClientVersion.Version1127;
                client.ClientType = GameClient.eClientType.LabyrinthOfTheMinotaur;
                client.Account = account;
                // Not recording: a bot's client keeps only its last few messages.
                client.Out = new DummyPacketLib { Capture = false };
                client.OnConnect(GameServer.Instance.GetNewSessionId());

                BotPlayer bot = new(client, character, profile, owner);
                client.Player = bot;
                ((DummyPacketLib)client.Out).AutoResponsePlayer = bot;
                ((DummyPacketLib)client.Out).MessageSent = bot.RelayCombatMessage;
                bot.LoadFromDatabase(character);
                bot.X = character.Xpos;
                bot.Y = character.Ypos;
                bot.Z = character.Zpos;
                bot.Heading = (ushort) character.Direction;
                bot.CurrentRegionID = (ushort) character.Region;
                // Code all over reads Settings, which queries the database while there is none: a bot without a
                // row cost a query on every read (hundreds of thousands a minute).
                bot.Settings ??= new DBPlayerSettings { PlayerID = character.ObjectId, WorldCMMoney = 0 };

                if (newBody)
                    bot.BuildBody((byte) character.Level);
                else
                    bot.RestoreBody();
                bot.Realm = (eRealm) character.Realm;
                // Identity and account crafting skills are populated by LoadFromDatabase,
                // after the player constructor. Assigning roles earlier makes every new
                // bot hash the empty identity and misses previously learned professions.
                bot.Economy.Initialize();
                return bot;
            }
            catch
            {
                // OnConnect posts an asynchronous registration. If construction fails after the
                // player is attached, clean that partial player too before disposing the session.
                if (client != null)
                {
                    if (client.Player is BotPlayer partialBot)
                    {
                        try
                        {
                            RemoveFromWorld(partialBot);
                        }
                        catch (Exception cleanupException)
                        {
                            log.Error($"Failed to clean up partial bot {partialBot.Name}", cleanupException);
                        }
                    }

                    ClientService.Instance.FakeClientsToAddToWorld.Remove(client);
                    client.SessionId?.Dispose();
                }

                throw;
            }
        }

        private static bool IsValidName(string name)
        {
            return name.Length is >= 3 and <= 20 && name.All(char.IsLetter);
        }

        private static readonly string[] NameStarts = { "Al", "Bran", "Cor", "Dra", "El", "Fen", "Gar", "Hal", "Is", "Jor", "Kel", "Lor", "Mor", "Nor", "Os", "Rag", "Sig", "Tor", "Ul", "Vae", "Wyn", "Yr" };
        private static readonly string[] NameEnds = { "ric", "wen", "dor", "ia", "mund", "wyn", "gar", "is", "an", "eth", "olf", "ra", "rik", "ys", "mir", "ald" };

        private static string GenerateName(List<DBBotProfile> saved)
        {
            for (int attempt = 0; attempt < 50; attempt++)
            {
                string name = NameStarts[Util.Random(0, NameStarts.Length - 1)] + NameEnds[Util.Random(0, NameEnds.Length - 1)];
                if (saved.All(profile => !profile.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    && ClientService.Instance.GetPlayerByExactName(name) == null)
                    return name;
            }
            return "Bot" + Util.Random(1000, 9999);
        }

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, OnPlayerEntered);
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
        }

        private static void OnPlayerEntered(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer owner || owner is FakePlayer)
                return;

            foreach (DBBotProfile profile in GetSaved(owner).Where(profile => profile.Active))
            {
                if (!TrySummon(owner, profile, out string message))
                    owner.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GamePlayer owner && owner is not FakePlayer)
            {
                DismissAll(owner, keepActive: true);
                BotTrialMode.SetEnabled(owner, false);
            }
        }
    }
}
