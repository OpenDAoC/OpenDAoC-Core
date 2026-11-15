using System;
using System.Collections.Generic;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// Thidranki battleground boss. The spawn location follows the realm that owns the
    /// Thidranki central keep.
    /// </summary>
    public sealed class BwcaRingleader : GameNPC
    {
        private const ushort THIDRANKI_REGION = OldThidranki.RegionId;
        private const ushort THIDRANKI_ZONE = OldThidranki.ZoneId;
        private const bool SPAWN_ENABLED = true;

        // Replace these placeholders with the final realm-specific coordinates.
        private const int HIBERNIA_SPAWN_X = 543559;
        private const int HIBERNIA_SPAWN_Y = 607106;
        private const int HIBERNIA_SPAWN_Z = 5390;

        private const int MIDGARD_SPAWN_X = 570547;
        private const int MIDGARD_SPAWN_Y = 618093;
        private const int MIDGARD_SPAWN_Z = 5601;

        private const int ALBION_SPAWN_X =  535313;
        private const int ALBION_SPAWN_Y = 638688;
        private const int ALBION_SPAWN_Z = 5722;

        private const ushort PLACEHOLDER_HEADING = 0;

        private const int RESPAWN_INTERVAL_MS = 20 * 60 * 1000;
        private const int SPAWN_WARNING_MS = 90 * 1000;
        private const int TARGET_SCAN_RADIUS = 1500;
        private const int MAX_COMBAT_RANGE = 5000;
        private const int MAX_HEALTH = 20000;
        private const int PARTICIPATION_POINTS = 50;
        private const byte MOB_LEVEL = 45;
        private const double DAMAGE_FACTOR = 0.35;

        private static readonly string[] BOSS_ORB_IDS =
        {
            "rare_ethereal_orb_armor",
            "rare_ethereal_orb_weaponry",
            "rare_ethereal_orb_jewelry"
        };

        private static BwcaRingleader _instance;
        private ECSGameTimer _spawnWarningTimer;
        private short _baseMaxSpeed;
        private int _attackAnnouncementSent;

        public BwcaRingleader()
        {
            Name = "Bwca Ringleader";
            Model = 128;
            Level = MOB_LEVEL;
            Size = 250;
            Realm = eRealm.None;
            IsNamed = true;
            DamageFactor = DAMAGE_FACTOR;
            TetherRange = MAX_COMBAT_RANGE;
        }

        public override bool IsNamed
        {
            get => true;
            set { }
        }

        public override string GetFirstKillTrackingKey(GamePlayer player) => $"{Name}@{player.Level}";

        public override int MaxHealth => MAX_HEALTH;
        public override short MaxSpeedBase
        {
            get => _baseMaxSpeed;
            set
            {
                _baseMaxSpeed = value;
                base.MaxSpeedBase = value;
            }
        }
        public override bool CanDropLoot => false;
        public override int RespawnInterval
        {
            get => RESPAWN_INTERVAL_MS;
            set => base.RespawnInterval = value;
        }

        private readonly struct SpawnPosition
        {
            public SpawnPosition(int x, int y, int z, ushort heading)
            {
                X = x;
                Y = y;
                Z = z;
                Heading = heading;
            }

            public int X { get; }
            public int Y { get; }
            public int Z { get; }
            public ushort Heading { get; }
        }

        private static readonly SpawnPosition HIBERNIA_SPAWN_POSITION = new(
            HIBERNIA_SPAWN_X, HIBERNIA_SPAWN_Y, HIBERNIA_SPAWN_Z, PLACEHOLDER_HEADING);
        private static readonly SpawnPosition MIDGARD_SPAWN_POSITION = new(
            MIDGARD_SPAWN_X, MIDGARD_SPAWN_Y, MIDGARD_SPAWN_Z, PLACEHOLDER_HEADING);
        private static readonly SpawnPosition ALBION_SPAWN_POSITION = new(
            ALBION_SPAWN_X, ALBION_SPAWN_Y, ALBION_SPAWN_Z, PLACEHOLDER_HEADING);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (!SPAWN_ENABLED)
            {
                log.Warn("Bwca Ringleader spawn is disabled until final Thidranki coordinates are supplied.");
                return;
            }

            if (WorldMgr.GetNPCsByNameFromRegion("Bwca Ringleader", THIDRANKI_REGION, eRealm.None).Length > 0)
                return;

            if (_instance != null && (_instance.IsRespawning || _instance.ObjectState != GameObject.eObjectState.Deleted))
                return;

            BwcaRingleader bwca = new()
            {
                CurrentRegionID = THIDRANKI_REGION,
                LoadedFromScript = true
            };

            if (!bwca.TryApplyRealmSpawnPosition())
                return;

            _instance = bwca;
            bwca.BroadcastToThidranki($"{bwca.Name} will spawn in 90 seconds.");
            bwca._spawnWarningTimer = new ECSGameTimer(bwca, new ECSGameTimer.ECSTimerCallback(bwca.SpawnInitial), SPAWN_WARNING_MS);
        }

        public override bool AddToWorld()
        {
            Level = MOB_LEVEL;
            Interlocked.Exchange(ref _attackAnnouncementSent, 0);
            _spawnWarningTimer?.Stop();
            _spawnWarningTimer = null;
            SetOwnBrain(new BwcaRingleaderBrain());
            return base.AddToWorld();
        }

        public override void StartRespawn()
        {
            base.StartRespawn();

            int warningDelay = RespawnInterval - SPAWN_WARNING_MS;
            if (!IsRespawning || warningDelay <= 0)
                return;

            _spawnWarningTimer?.Stop();
            _spawnWarningTimer = new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(SendSpawnWarning), warningDelay);
        }

        public override int RespawnTimerCallback(ECSGameTimer respawnTimer)
        {
            if (!TryApplyRealmSpawnPosition())
            {
                log.Warn("Bwca Ringleader respawn skipped because no realm currently owns the Thidranki keep.");
                return 0;
            }

            return base.RespawnTimerCallback(respawnTimer);
        }

        private int SendSpawnWarning(ECSGameTimer timer)
        {
            _spawnWarningTimer = null;
            if (IsRespawning)
                BroadcastToThidranki($"{Name} will return in 90 seconds.");

            return 0;
        }

        private int SpawnInitial(ECSGameTimer timer)
        {
            _spawnWarningTimer = null;
            if (!TryApplyRealmSpawnPosition() || !AddToWorld())
            {
                _instance = null;
                log.Error("Failed to spawn Bwca Ringleader in Thidranki.");
            }

            return 0;
        }

        private bool TryApplyRealmSpawnPosition()
        {
            eRealm owningRealm = GameServer.KeepManager?.ThidrankiCK?.Realm ?? eRealm.None;
            SpawnPosition spawnPosition;

            switch (owningRealm)
            {
                case eRealm.Hibernia:
                    spawnPosition = HIBERNIA_SPAWN_POSITION;
                    break;
                case eRealm.Midgard:
                    spawnPosition = MIDGARD_SPAWN_POSITION;
                    break;
                case eRealm.Albion:
                    spawnPosition = ALBION_SPAWN_POSITION;
                    break;
                default:
                    spawnPosition = Util.Random(0, 2) switch
                    {
                        0 => HIBERNIA_SPAWN_POSITION,
                        1 => MIDGARD_SPAWN_POSITION,
                        _ => ALBION_SPAWN_POSITION
                    };
                    log.Warn("The Thidranki keep has no realm owner; Bwca Ringleader is using a random realm spawn position.");
                    break;
            }

            X = spawnPosition.X;
            Y = spawnPosition.Y;
            Z = spawnPosition.Z;
            Heading = spawnPosition.Heading;
            SpawnPoint = new Point3D(spawnPosition.X, spawnPosition.Y, spawnPosition.Z);
            SpawnHeading = spawnPosition.Heading;
            return true;
        }

        public override void OnAttackedByEnemy(AttackData ad)
        {
            if (ad?.Attacker != null && Interlocked.Exchange(ref _attackAnnouncementSent, 1) == 0)
                BroadcastToThidranki($"{Name} is under attack!");

            base.OnAttackedByEnemy(ad);
        }

        public override void ProcessDeath(GameObject killer, PerformanceMeasurer performanceMeasurer)
        {
            List<GamePlayer> attackers = GetAttackingPlayers(killer);
            eRealm killingRealm = GetKillingRealm(killer);

            AwardBossLoot(attackers);
            foreach (GamePlayer attacker in attackers)
            {
                if (attacker is BTPlayer btPlayer)
                    ThidrankiParticipationService.PlayerKillsNamedMob(btPlayer, PARTICIPATION_POINTS);
            }

            BroadcastToThidranki($"{Name} has been slain by {GetRealmName(killingRealm)}!");
            base.ProcessDeath(killer, performanceMeasurer);
        }

        private List<GamePlayer> GetAttackingPlayers(GameObject killer)
        {
            List<GamePlayer> attackers = new();
            HashSet<GamePlayer> uniqueAttackers = new();

            lock (XpGainersLock)
            {
                foreach (KeyValuePair<GameLiving, double> pair in XPGainers)
                    AddAttacker(ResolvePlayer(pair.Key), attackers, uniqueAttackers);
            }

            AddAttacker(ResolvePlayer(killer), attackers, uniqueAttackers);
            return attackers;
        }

        private void AddAttacker(GamePlayer player, List<GamePlayer> attackers, HashSet<GamePlayer> uniqueAttackers)
        {
            if (player == null || player.ObjectState != GameObject.eObjectState.Active || player.CurrentRegion != CurrentRegion || !player.IsWithinRadius(this, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                return;

            if (uniqueAttackers.Add(player))
                attackers.Add(player);
        }

        private eRealm GetKillingRealm(GameObject killer)
        {
            GamePlayer player = ResolvePlayer(killer);
            if (player != null && player.Realm != eRealm.None)
                return player.Realm;

            eRealm realm = eRealm.None;
            double highestDamage = 0;
            lock (XpGainersLock)
            {
                foreach (KeyValuePair<GameLiving, double> pair in XPGainers)
                {
                    GamePlayer attacker = ResolvePlayer(pair.Key);
                    if (attacker != null && pair.Value > highestDamage)
                    {
                        highestDamage = pair.Value;
                        realm = attacker.Realm;
                    }
                }
            }

            return realm;
        }

        private static GamePlayer ResolvePlayer(GameObject killer)
        {
            if (killer is GamePlayer player)
                return player;

            if (killer is GameNPC npc && npc.Brain is IControlledBrain controlledBrain)
                return controlledBrain.GetPlayerOwner();

            return null;
        }

        private void AwardBossLoot(List<GamePlayer> attackers)
        {
            foreach (GamePlayer player in attackers)
            {
                foreach (string orbId in BOSS_ORB_IDS)
                {
                    DbItemTemplate template = StartDbCache.GetItemTemplate(orbId);
                    if (template == null)
                    {
                        log.Error($"Missing Bwca Ringleader loot template '{orbId}'.");
                        continue;
                    }

                    GameInventoryItem item = GameInventoryItem.Create(template);
                    item.Creator = Name;
                    if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
                        player.Out.SendMessage($"You receive 1 {item.Name} from {Name}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    else
                        player.Out.SendMessage($"Your inventory is full. The {item.Name} from {Name} was lost.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private void BroadcastToThidranki(string message)
        {
            Zone zone = WorldMgr.GetZone(THIDRANKI_ZONE);
            if (zone == null)
                return;

            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfZone(zone))
            {
                player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage(message, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }
        }

        private static string GetRealmName(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "Albion",
                eRealm.Midgard => "Midgard",
                eRealm.Hibernia => "Hibernia",
                _ => "an unknown realm"
            };
        }
    }

    public sealed class BwcaRingleaderBrain : StandardMobBrain
    {
        private const int TARGET_SCAN_RADIUS = 1500;
        private bool _isReturningFromTether;

        public BwcaRingleaderBrain()
        {
            AggroLevel = 100;
            AggroRange = TARGET_SCAN_RADIUS;
        }

        public override void Think()
        {
            if (_isReturningFromTether)
            {
                // Allow the encounter to resume while the boss is walking back.
                // The leash is armed again once the boss is back inside the area.
                if (!Body.IsOutOfTetherRange)
                    _isReturningFromTether = false;
            }
            else if (Body.IsAlive && Body.IsOutOfTetherRange && HasAggro)
            {
                _isReturningFromTether = true;
                Body.Health = Body.MaxHealth;
                Disengage();

                foreach (ECSGameEffect effect in Body.effectListComponent.GetEffects())
                {
                    if (effect.SpellHandler?.Spell?.IsHarmful == true)
                        effect.End();
                }

                FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
            }

            base.Think();
        }

        protected override GameLiving CalculateNextAttackTarget()
        {
            List<GamePlayer> nearbyPlayers = Body.GetPlayersInRadius(TARGET_SCAN_RADIUS);
            int albion = 0;
            int midgard = 0;
            int hibernia = 0;

            foreach (GamePlayer player in nearbyPlayers)
            {
                if (!player.IsAlive || player.IsStealthed || !CanAggroTarget(player))
                    continue;

                switch (player.Realm)
                {
                    case eRealm.Albion:
                        albion++;
                        break;
                    case eRealm.Midgard:
                        midgard++;
                        break;
                    case eRealm.Hibernia:
                        hibernia++;
                        break;
                }
            }

            int highestCount = Math.Max(albion, Math.Max(midgard, hibernia));
            if (highestCount == 0)
                return base.CalculateNextAttackTarget();

            eRealm targetRealm = GetTargetRealm(highestCount, albion, midgard, hibernia);
            foreach (GamePlayer player in nearbyPlayers)
            {
                if (player.IsAlive && !player.IsStealthed && player.Realm == targetRealm && CanAggroTarget(player))
                {
                    if (!IsInAggroList(player))
                        AddToAggroList(player);
                    return player;
                }
            }

            return base.CalculateNextAttackTarget();
        }

        private eRealm GetTargetRealm(int highestCount, int albion, int midgard, int hibernia)
        {
            if (Body.TargetObject is GamePlayer currentTarget && currentTarget.IsAlive)
            {
                int currentCount = currentTarget.Realm switch
                {
                    eRealm.Albion => albion,
                    eRealm.Midgard => midgard,
                    eRealm.Hibernia => hibernia,
                    _ => 0
                };

                if (currentCount == highestCount)
                    return currentTarget.Realm;
            }

            if (albion == highestCount)
                return eRealm.Albion;
            if (midgard == highestCount)
                return eRealm.Midgard;
            return eRealm.Hibernia;
        }
    }
}
