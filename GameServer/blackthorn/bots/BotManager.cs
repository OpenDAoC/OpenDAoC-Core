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
                GameServer.Database.SaveObject(profile);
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
                    bots.Remove(bot);

            if (!keepActive && bot.Profile.Active)
            {
                bot.Profile.Active = false;
                GameServer.Database.SaveObject(bot.Profile);
            }

            ClientService.Instance.FakeClientsToAddToWorld.Remove(bot.Client);
            FakePlayerService.FakePlayers.Remove(bot);
            bot.Group?.RemoveMember(bot);
            bot.attackComponent.StopAttack();
            bot.Delete();

            // What a real disconnect does for the client registration and its session id.
            ClientService.Instance.OnClientDisconnect(bot.Client);
            bot.Client.SessionId.Dispose();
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
            DbAccount account = new()
            {
                Name = AccountPrefix + profile.BotProfileId,
                Password = "bot",
                PrivLevel = (uint) ePrivLevel.Player,
                Realm = (int) owner.Realm,
                Language = owner.Client?.Account?.Language ?? "EN",
                CreationDate = DateTime.UtcNow,
                LastLogin = DateTime.UtcNow
            };

            DbCoreCharacter character = new()
            {
                Name = profile.Name,
                AccountName = account.Name,
                Xpos = owner.X,
                Ypos = owner.Y,
                Zpos = owner.Z,
                Direction = owner.Heading,
                Region = owner.CurrentRegionID,
                Realm = (int) owner.Realm,
                GuildID = string.Empty,
                Level = owner.Level,
                Class = profile.ClassId,
                LastPlayed = DateTime.UtcNow,
                CreationDate = DateTime.UtcNow,
                // Share the owner's bind point; a bot that releases ends up where its owner would.
                BindRegion = owner.BindRegion,
                BindXpos = owner.BindXpos,
                BindYpos = owner.BindYpos,
                BindZpos = owner.BindZpos,
                BindHeading = owner.BindHeading,
                // The defaults character creation sets; without them max endurance is 0 and bows,
                // styles and sprint never work.
                Endurance = 100,
                MaxEndurance = 100,
                Concentration = 100,
                MaxSpeed = GamePlayer.PLAYER_BASE_SPEED
            };
            // Stable across summons, so Time Trial rosters and logs name the same bot each time.
            character.ObjectId = profile.BotProfileId;
            account.Characters = new[] { character };

            FakeClient client = new();
            client.Version = GameClient.eClientVersion.Version1127;
            client.ClientType = GameClient.eClientType.LabyrinthOfTheMinotaur;
            client.Account = account;
            client.Out = new DummyPacketLib();
            client.OnConnect(GameServer.Instance.GetNewSessionId());

            BotPlayer bot = new(client, character, profile, owner);
            client.Player = bot;
            bot.LoadFromDatabase(character);
            bot.X = owner.X;
            bot.Y = owner.Y;
            bot.Z = owner.Z;
            bot.Heading = owner.Heading;
            bot.CurrentRegionID = owner.CurrentRegionID;
            bot.BuildBody(owner.Level);
            bot.Realm = owner.Realm;
            return bot;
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
                DismissAll(owner, keepActive: true);
        }
    }
}
