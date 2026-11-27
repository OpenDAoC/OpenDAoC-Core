using System.Collections;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public abstract class GameDragon : GameEpicBoss
    {
        public const ushort LAIR_RADIUS = 2000;

        protected abstract DragonConfig Config { get; }

        private bool _lairAreaAdded;

        public override bool IsVisibleToPlayers => true;
        public override int MeleeAttackRange => 350;
        public override int RespawnInterval { get => RaidBossRespawnInterval; set => base.RespawnInterval = value; }
        public override int MaxHealth => (int) (Config.BaseMaxHealth * RaidEncounterHealthScalingFactor);
        public override double GetArmorAbsorb(eArmorSlot slot) => 0.25;
        public override double GetArmorAF(eArmorSlot slot)
        {
            return 350 * ArmorFactorScalingFactor / DefaultArmorFactorScalingFactor;
        }
        public override ushort SpawnHeading { get => Config.SpawnHeading; set { } }
        public override Point3D SpawnPoint { get => Config.SpawnPoint; set { } }

        public override int GetResist(eDamageType damageType)
        {
            return damageType switch
            {
                eDamageType.Slash or eDamageType.Crush or eDamageType.Thrust => 40,
                _ => 70
            };
        }

        public override bool HasAbility(string keyName)
        {
            if (IsAlive && keyName == GS.Abilities.DamageImmunity && !this.IsWithinRadius(SpawnPoint, LAIR_RADIUS))
                return true;

            return base.HasAbility(keyName);
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            IList messages = base.GetExamineMessages(player);

            if (IsAlive && !this.IsWithinRadius(SpawnPoint, LAIR_RADIUS))
                messages.Add($"{Name} is immune to damage outside the lair and will return to its spawn point.");
            else if (Brain is DragonBrain { ReturningToLair: true })
                messages.Add($"{Name} is returning to its spawn point before resuming the fight.");

            if (movementComponent.HasAntiExploitImmunity)
                messages.Add($"{Name} is immune to damage and recovering health because it cannot reach its target.");

            return messages;
        }

        public override void LoadFromDatabase(DataObject obj)
        {
            base.LoadFromDatabase(obj);

            if (_lairAreaAdded)
                return;

            _lairAreaAdded = true;
            Region region = WorldMgr.GetRegion(CurrentRegionID);
            string lairName = $"{Name.Split(' ')[0]}'s Lair";

            foreach (IArea area in region.GetAreasOfSpot(Config.SpawnPoint))
            {
                if (area is Area.Circle circle && circle.Description == lairName)
                    return;
            }

            region.AddArea(new Area.Circle(lairName, Config.SpawnPoint.X, Config.SpawnPoint.Y, 0, LAIR_RADIUS + 200));
        }

        public override bool AddToWorld()
        {
            NpcTemplate template = NpcTemplateMgr.GetTemplate(Config.NpcTemplateId);
            Faction = FactionMgr.GetFactionByID(Config.FactionId);

            if (template == null || Faction == null || Config.MessengerPaths.Length != Config.AddReturnPaths.Length)
            {
                log.Error($"{GetType().Name} has an invalid config: template {Config.NpcTemplateId} {(template == null ? "missing" : "found")}, " +
                    $"faction {Config.FactionId} {(Faction == null ? "missing" : "found")}, " +
                    $"{Config.MessengerPaths.Length} messenger path(s) vs {Config.AddReturnPaths.Length} add return path(s).");
                return false;
            }

            LoadTemplate(template);
            if (!Config.RoamingEnabled)
                RoamingRange = 0;

            MeleeDamageType = Config.MeleeDamageType;
            TetherRange = LAIR_RADIUS;
            DragonBrain brain = new(Config);

            brain.RaidEncounter = new(brain)
            {
                BountyPointsReward = Config.BountyPointsReward,
                CurrencyItemTemplateId = Config.CurrencyItemTemplateId,
                CurrencyItemCount = Config.CurrencyItemCount
            };

            SetOwnBrain(brain);

            LoadedFromScript = false;
            SaveIntoDatabase();
            return base.AddToWorld();
        }

        public override bool CastSpell(Spell spell, SpellLine line, bool checkLos)
        {
            log.Info($"{Name} casting {spell.Name}");
            return base.CastSpell(spell, line, checkLos);
        }

        public override void EnemyKilled(GameLiving enemy, PerformanceMeasurer measure = null)
        {
            if (enemy is GamePlayer player)
                Message.MessageToZone(CurrentZone, string.Format(Config.EnemyKilledTaunt, Name, player.CharacterClass.Name), eChatType.CT_Say, eChatLoc.CL_ChatWindow);

            base.EnemyKilled(enemy, measure);
        }

        public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
        {
            RaidEncounter encounter = (Brain as StandardMobBrain)?.RaidEncounter;
            bool canReportNews = true;
            List<GamePlayer> participants = new();

            void Credit(GamePlayer player)
            {
                if (player.Client.Account.PrivLevel != (int) ePrivLevel.Player)
                    return;

                player.Notify(GameLivingEvent.EnemyKilled, player, new EnemyKilledEventArgs(this));
                player.KillsDragon++;
                player.Achieve(AchievementUtils.AchievementNames.Dragon_Kills);
            }

            if (encounter is { Active: true })
            {
                foreach (GamePlayer player in encounter.GrantToParticipants(Credit))
                {
                    if (player.Client.Account.PrivLevel != (int) ePrivLevel.Player)
                        continue;

                    participants.Add(player);

                    if (!GameServer.ServerRules.CanGenerateNews(player))
                        canReportNews = false;
                }
            }
            else
            {
                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    Credit(player);

                    if (player.Client.Account.PrivLevel != (int) ePrivLevel.Player)
                        continue;

                    participants.Add(player);

                    if (!GameServer.ServerRules.CanGenerateNews(player))
                        canReportNews = false;
                }
            }

            base.ProcessDeath(killer, measure);
            encounter?.Clear();

            foreach (string announce in Config.DeathAnnounces)
                Message.MessageToArea(this, string.Format(announce, Name), eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow, WorldMgr.VISIBILITY_DISTANCE);

            if (canReportNews && killer != null)
                ReportNews(killer, participants);
        }

        private void ReportNews(GameObject killer, List<GamePlayer> participants)
        {
            NewsMgr.CreateNews($"{Name} has been slain by a force of {participants.Count} warriors!", killer.Realm, eNewsType.PvE, true);

            if (Properties.GUILD_MERIT_ON_DRAGON_KILL <= 0)
                return;

            foreach (GamePlayer player in participants)
            {
                if (player.IsEligibleToGiveMeritPoints)
                    GuildEventHandler.MeritForNPCKilled(player, this, Properties.GUILD_MERIT_ON_DRAGON_KILL);
            }
        }
    }
}
