using DOL.AI.Brain;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Services;

namespace DOL.GS
{
    /// <summary>
    /// The body a monster leaves on the ground when it dies, for the players nearby who have not
    /// discovered its species yet (Bestiary). It is a separate, brainless, dead NPC that copies the
    /// look of the monster, so the monster itself still leaves the world and respawns exactly as
    /// before. Right-clicking the body digs through it: the same as /dig after killing the monster
    /// (its possible loot; nothing is handed out), and the species goes into the player's bestiary.
    /// It then sinks for that player; the others still see it until it decays.
    /// On the client it is a corpse: every time it is created for a player it is removed as dead
    /// at once with a "BTNC" marker (ClientService, PacketLib168.SendObjectRemove), and btmod's
    /// monster corpses keep it with its id so it can be right-clicked; it gets no position updates.
    /// Stock clients show it as the usual 20 s corpse.
    /// Autonomous bots dig bodies too (BotPartyCorpseDigging): at autobot_dig_corpse_chance a nearby
    /// bot claims the body as the monster dies, walks over once its party is safe and digs it.
    /// </summary>
    public class MonsterCorpse : GameNPC
    {
        // Never matches a loot list set, so AddToWorld does not dress the body in loot equipment.
        private const string NO_LOOT_SET = "monster_corpse_no_loot_set";

        // /dig reach (DigCommandHandler: "too far away from your last mob kill").
        private const int DIG_RANGE = 500;

        private ECSGameTimer _decayTimer;
        private long _expiresAt;
        private string _sourceLootList;
        private string _sourceName;
        private GameNPC _source;
        private readonly System.Collections.Generic.HashSet<GamePlayer> _dugBy = new();
        private readonly object _dugByLock = new();

        /// <summary>Seconds this body has left on the ground (sent to clients that see it lie down).</summary>
        /// <summary>
        /// The dying monster this body stands in for, while it is still in the world (the moment
        /// of death), else 0. Clients that saw it die keep its own corpse, already falling from
        /// the killing blow, as the body (btmod monster corpses), so it does not fall twice.
        /// </summary>
        public ushort DyingSourceId => _source is { ObjectState: eObjectState.Active } source ? source.ObjectID : (ushort) 0;

        public ushort SecondsLeft => (ushort) System.Math.Clamp((_expiresAt - GameLoop.GameLoopTime + 999) / 1000, 1, ushort.MaxValue);

        public MonsterCorpse() : base(new BlankBrain()) { }

        /// <summary>
        /// Leaves a body for a monster that is dying, when someone nearby has not discovered its
        /// species yet. Call before the monster leaves the world.
        /// </summary>
        public static MonsterCorpse TrySpawnFor(GameNPC npc)
        {
            int seconds = Properties.MONSTER_CORPSE_DURATION;

            if (seconds <= 0 || npc == null || npc.CurrentRegion == null || npc.ObjectState != eObjectState.Active)
                return null;

            if (npc is MonsterCorpse || !Bestiary.IsEligible(npc) || (npc.Flags & eFlags.INVISIBLETOPLAYERS) != 0)
                return null;

            if (!AnyoneToShow(npc, out bool forPlayers, out Bots.BotPlayer digger))
                return null;

            // Never outlive the respawn, so the living monster and its body are not seen side by side.
            int lifetimeMs = seconds * 1000;

            // A body left only for an autonomous bot to dig need not lie there long.
            if (!forPlayers)
                lifetimeMs = System.Math.Min(lifetimeMs, Bots.BotParty.BotOnlyBodyMilliseconds);

            if (npc.RespawnInterval > 0)
                lifetimeMs = System.Math.Min(lifetimeMs, npc.RespawnInterval);

            if (lifetimeMs < 1000)
                return null;

            MonsterCorpse corpse = new()
            {
                Name = npc.Name,
                GuildName = npc.GuildName,
                Model = npc.Model,
                Size = npc.Size,
                Level = npc.Level,
                Race = npc.Race,
                BodyType = npc.BodyType,
                Gender = npc.Gender,
                Realm = eRealm.None,
                CurrentRegion = npc.CurrentRegion,
                X = npc.X,
                Y = npc.Y,
                Z = npc.Z,
                Heading = npc.Heading,
                LootListID = NO_LOOT_SET,
                RespawnInterval = -1,
                Flags = npc.Flags & eFlags.FLYING
            };

            if (npc.Inventory is GameNpcInventoryTemplate template)
                corpse.Inventory = template.CloneTemplate();
            else if (npc.Inventory != null)
                corpse.Inventory = npc.Inventory;

            corpse.VisibleActiveWeaponSlots = npc.VisibleActiveWeaponSlots;
            corpse._expiresAt = GameLoop.GameLoopTime + lifetimeMs;
            // The loot list /dig would use for this kill (AbstractServerRules.RecordLastMobKill).
            corpse._sourceLootList = string.IsNullOrEmpty(npc.LootListID) ? npc.Name?.ToLowerInvariant() : npc.LootListID;
            corpse._sourceName = npc.Name;
            corpse._source = npc;

            if (!corpse.AddToWorld())
                return null;

            corpse._decayTimer = new ECSGameTimer(corpse, _ =>
            {
                corpse.Delete();
                return 0;
            }, lifetimeMs);

            digger?.Party?.ClaimBody(digger, corpse);
            return corpse;
        }

        // Someone in sight who could dig it: a player in game without this species in their bestiary
        // (forPlayers), or an autonomous bot that has rolled to dig it (digger). Bots alone only leave a
        // body at the dig chance, so thousands of them hunting do not fill the world with bodies.
        private static bool AnyoneToShow(GameNPC npc, out bool forPlayers, out Bots.BotPlayer digger)
        {
            forPlayers = false;
            digger = null;
            bool botsMayDig = Bots.BotParty.RollToDig();

            foreach (GamePlayer player in npc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player is FakePlayer)
                {
                    // A healer is the last choice: it keeps healing between pulls and seldom gets there.
                    if (botsMayDig && (digger == null || digger.Role == Bots.BotRole.Healer) &&
                        player is Bots.BotPlayer { Party: { } party } bot && (digger == null || bot.Role != Bots.BotRole.Healer) &&
                        party.WouldDig(bot, npc))
                        digger = bot;
                }
                else if (!forPlayers && player.Client?.ClientState == GameClient.eClientState.Playing && Bestiary.CanDiscover(player) &&
                    !Bestiary.HasDiscovered(player, npc.Name))
                    forPlayers = true;

                if (forPlayers && (!botsMayDig || digger is { Role: not Bots.BotRole.Healer }))
                    break;
            }

            return forPlayers || digger != null;
        }

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            // GameNPC.AddToWorld heals to full; the body is dead from the start. Clients get the 0%
            // health in the next object update and lay the model down.
            base.Health = 0;
            return true;
        }

        public override int Health
        {
            get => base.Health;
            set
            {
                // Bodies stay dead: no healing, regeneration or damage.
            }
        }

        public override void StartHealthRegeneration() { }

        protected override void BuildAmbientTexts() { }

        public override void FireAmbientSentence(eAmbientTrigger trigger, GameObject living) { }

        public override eQuestIndicator GetQuestIndicator(GamePlayer player) => eQuestIndicator.None;

        public override void StartRespawn() { }

        public override bool Interact(GamePlayer player)
        {
            // Deliberately skips GameNPC/GameObject.Interact: the body must not trigger quests,
            // dialogue or scripts that listen for interacting with the monster's name.
            if (player == null)
                return false;

            if (!IsWithinRadius(player, DIG_RANGE))
            {
                player.Out.SendMessage($"You are too far away from {GetName(0, false)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (string.IsNullOrEmpty(_sourceLootList))
                return false;

            Commands.DigCommandHandler.StartDig(player, _sourceLootList, _sourceName, this);
            return true;
        }

        /// <summary>
        /// This player has dug through the body: it sinks into the ground for them alone and stays
        /// hidden from them; everyone else keeps seeing it until it decays.
        /// </summary>
        public void SinkFor(GamePlayer player)
        {
            lock (_dugByLock)
            {
                if (!_dugBy.Add(player))
                    return;
            }

            // A "BTNC" removal with 0 seconds (see PacketLib168.SendObjectRemove): btmod sinks it.
            player.Out.SendObjectRemove(this);
        }

        /// <summary>
        /// This player has just discovered this species: every body of it they can see sinks for them.
        /// </summary>
        public static void SinkAllFor(GamePlayer player, string speciesName)
        {
            foreach (GameNPC npc in player.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (npc is MonsterCorpse body && string.Equals(body.Name, speciesName, System.StringComparison.OrdinalIgnoreCase))
                    body.SinkFor(player);
            }
        }

        public bool WasDugBy(GamePlayer player)
        {
            lock (_dugByLock)
            {
                return _dugBy.Contains(player);
            }
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            // Only for those who still have this species to discover (and have not dug it already).
            if (checkObject is GamePlayer player && (WasDugBy(player) || Bestiary.HasDiscovered(player, Name)))
                return false;

            return base.IsVisibleTo(checkObject);
        }

        public override void Delete()
        {
            _source = null;
            _decayTimer?.Stop();
            _decayTimer = null;
            base.Delete();
        }

        public override void SaveIntoDatabase() { }
    }
}
