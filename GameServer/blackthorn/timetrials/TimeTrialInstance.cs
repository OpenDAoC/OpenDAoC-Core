using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using Blackthorn.GS.NpcDirector;

namespace DOL.GS
{
    public sealed class TimeTrialInstance : RegionInstance
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public TimeTrialDefinition Definition { get; private set; }
        public TimeTrialRunState Run { get; set; }
        public List<GameNPC> ObjectiveMobs { get; } = new();
        public GameLocation EntryLocation { get; private set; }
        public bool HasPlayersInside => PlayersInside.Count > 0;
        private readonly List<GameNPC> _waveTemplates = new();
        // The source rows being cloned while LoadTimeTrial runs, when they were read before it.
        private TimeTrialSourceRows _sourceRows;

        public TimeTrialInstance(ushort id, RegionData data) : base(id, data)
        {
            DestroyWhenEmpty = false;
        }

        public bool LoadTimeTrial(TimeTrialDefinition definition, out string error) =>
            LoadTimeTrial(definition, null, out error);

        /// <param name="sourceRows">The source region's rows read before the start reached the game
        /// loop, or null to read them here.</param>
        public bool LoadTimeTrial(TimeTrialDefinition definition, TimeTrialSourceRows sourceRows, out string error)
        {
            error = string.Empty;
            Definition = definition;

            Region sourceRegion = WorldMgr.GetRegion((ushort)definition.SourceRegionId);
            if (sourceRegion == null)
            {
                error = $"Source region {definition.SourceRegionId} was not found.";
                return false;
            }

            // Instance zones get new ids, so no navmesh file loads for them; they share the source
            // zone's mesh. Turn pathing on so trial monsters walk around walls like they do outside.
            foreach (Zone zone in Zones)
                zone.IsPathfindingEnabled = PathfindingProvider.Instance.HasNavmesh(zone);

            if (sourceRows != null && sourceRows.RegionId != definition.SourceRegionId)
                sourceRows = null;
            List<DbMob> sourceMobs = sourceRows?.Mobs
                ?? DOLDB<DbMob>.SelectObjects(DB.Column(nameof(DbMob.Region)).IsEqualTo(definition.SourceRegionId));
            DbMob[] mobsToClone = sourceMobs
                .Where(mob => ShouldCloneMob(sourceRegion, mob, definition.SourceZoneId)
                    && (definition.ObjectiveType != "wave_survival" || mob.Name.IndexOf(definition.Rules.ObjectiveNameContains, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(mob => mob.ObjectId, StringComparer.Ordinal)
                .Take(definition.ObjectiveType == "wave_survival" ? 64 : int.MaxValue)
                .ToArray();
            if (definition.ObjectiveType != "wave_survival")
                mobsToClone = KeepShare(mobsToClone, definition.Rules.MobKeepPercent);

            if (mobsToClone.Length <= 0)
            {
                error = $"No mobs were found for Time Trial source zone {definition.SourceZoneId}.";
                return false;
            }

            long mobCount = 0;
            long merchantCount = 0;
            long itemCount = 0;
            long bindCount = 0;
            _sourceRows = sourceRows;
            try
            {
                LoadFromDatabase(mobsToClone, ref mobCount, ref merchantCount, ref itemCount, ref bindCount);
            }
            finally
            {
                _sourceRows = null;
            }

            ObjectiveMobs.Clear();
            foreach (GameNPC mob in GetMobsInsideInstance(false))
            {
                if (mob is GameMerchant) continue;
                // Every cloned monster is finite; only the configured subset contributes score.
                mob.RespawnInterval = -1;
                // Keep wave source levels unchanged; spawned copies receive the bonus once.
                if (definition.ObjectiveType != "wave_survival")
                {
                    byte level = definition.Rules.GetMobLevel(mob.Level);
                    if (level != mob.Level)
                    {
                        mob.Level = level;
                        mob.Health = mob.MaxHealth;
                    }
                }
                if (string.IsNullOrWhiteSpace(definition.Rules.ObjectiveNameContains)
                    || mob.Name.IndexOf(definition.Rules.ObjectiveNameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                    ObjectiveMobs.Add(mob);
            }

            foreach (GameNPC mob in ObjectiveMobs)
            {
                mob.RespawnInterval = -1;
                GameEventMgr.AddHandler(mob, GameLivingEvent.Dying, OnObjectiveMobDying);
            }

            if (ObjectiveMobs.Count <= 0)
            {
                error = "The Time Trial instance did not create any objective mobs.";
                return false;
            }

            if (definition.ObjectiveType == "wave_survival")
                return PrepareWaveArena(out error);

            TimeTrialPosition entry = definition.Rules.EntryPosition;
            if (entry != null)
            {
                Zone entryZone = GetZone(entry.X, entry.Y);
                if (entryZone == null || (definition.SourceZoneId > 0
                    && entryZone.ZoneSkinID != definition.SourceZoneId && entryZone.ID != definition.SourceZoneId))
                {
                    error = "The Time Trial entry position must be inside the source zone.";
                    return false;
                }
                EntryLocation = new GameLocation(definition.DisplayName, ID, entry.X, entry.Y, entry.Z, entry.Heading);
            }
            else
            {
                GameNPC entryMob = ObjectiveMobs.OrderBy(mob => mob.Level).First();
                EntryLocation = new GameLocation(definition.DisplayName, ID, entryMob.X, entryMob.Y, entryMob.Z, entryMob.Heading);
            }

            if (log.IsInfoEnabled)
                log.Info($"Loaded Time Trial {definition.DefinitionId} in instance {ID} with {ObjectiveMobs.Count} objective mobs.");

            return true;
        }

        protected override IList<DbWorldObject> SelectSkinStaticObjects() =>
            _sourceRows != null && _sourceRows.RegionId == Skin ? _sourceRows.StaticObjects : base.SelectSkinStaticObjects();

        protected override IList<DbArea> SelectSkinAreas() =>
            _sourceRows != null && _sourceRows.RegionId == Skin ? _sourceRows.Areas : base.SelectSkinAreas();

        public override void OnPlayerEnterInstance(GamePlayer player)
        {
            base.OnPlayerEnterInstance(player);
            TimeTrialService.Instance.OnPlayerEnteredInstance(this, player);
        }

        public override void OnPlayerLeaveInstance(GamePlayer player)
        {
            // The trial service closes empty runs after the movement callback returns,
            // including clients still loading. BaseInstance's eager collapse cannot do that.
            DestroyWhenEmpty = false;
            base.OnPlayerLeaveInstance(player);
            TimeTrialService.Instance.OnPlayerLeftInstance(this, player);
        }

        public override void OnCollapse()
        {
            CleanupObjectiveHandlers();
            TimeTrialService.Instance.OnInstanceCollapsed(this);

            // The world registry has already dropped this instance. Clear the remaining local
            // object graph as well, so queued callbacks cannot retain every cloned mob/template.
            ObjectiveMobs.Clear();
            _waveTemplates.Clear();
            _sourceRows = null;
            Definition = null;
            EntryLocation = null;
            base.OnCollapse();
        }

        private void OnObjectiveMobDying(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GameNPC mob)
                TimeTrialService.Instance.OnObjectiveMobDying(this, mob);
        }

        private bool PrepareWaveArena(out string error)
        {
            error = string.Empty;
            foreach (string bossId in Definition.Rules.WaveBossDirectorIds)
                if (!NpcDirectorRegistry.TryGetById(bossId, out NpcDirectorDefinition boss)
                    || boss.Passive || boss.Realm != 0 || boss.Visibility != global::Blackthorn.GS.DirectorVisibility.Live)
                {
                    error = $"Wave boss '{bossId}' must be a loaded, live, hostile realm-zero NPC Director.";
                    return false;
                }
            TimeTrialPosition entry = Definition.Rules.WaveEntry;
            TimeTrialPosition spawn = Definition.Rules.WaveSpawn;
            Zone entryZone = GetZone(entry.X, entry.Y);
            Zone spawnZone = GetZone(spawn.X, spawn.Y);
            long dx = (long)entry.X - spawn.X;
            long dy = (long)entry.Y - spawn.Y;
            if (entryZone == null || spawnZone == null || entryZone != spawnZone
                || (Definition.SourceZoneId > 0 && entryZone.ZoneSkinID != Definition.SourceZoneId && entryZone.ID != Definition.SourceZoneId)
                || dx * dx + dy * dy > 4096L * 4096 || dx * dx + dy * dy < 256L * 256)
            {
                error = "Wave entry and spawn must be in the source zone, 256-4096 units apart.";
                return false;
            }

            foreach (GameNPC mob in ObjectiveMobs)
            {
                // Scripted bosses cannot safely be flattened into a generic wave copy.
                if (mob.GetType() != typeof(GameNPC))
                {
                    error = "Wave source mobs must be ordinary GameNPC templates.";
                    return false;
                }
                _waveTemplates.Add(mob.Copy());
            }
            ClearWave();
            // Any filtered source whose runtime template renamed it is not part of this arena.
            foreach (GameNPC remaining in GetMobsInsideInstance(false))
                remaining.Delete();
            EntryLocation = new GameLocation(Definition.DisplayName, ID, entry.X, entry.Y, entry.Z, entry.Heading);
            return true;
        }

        public bool SpawnWave(int wave)
        {
            ClearWave();
            if (_waveTemplates.Count == 0) return false;
            TimeTrialPosition spawn = Definition.Rules.WaveSpawn;
            int count = Definition.Rules.GetWaveMobCount(wave);
            for (int i = 0; i < count; i++)
            {
                GameNPC template = _waveTemplates[i % _waveTemplates.Count];
                string bossId = i == 0 ? Definition.Rules.GetWaveBossDirectorId(wave) : null;
                if (bossId != null)
                {
                    if (!NpcDirectorRegistry.TrySpawnAt(bossId, this, spawn.X, spawn.Y, spawn.Z, spawn.Heading, out GameNPC boss))
                    {
                        ClearWave();
                        return false;
                    }
                    boss.Level = Definition.Rules.GetWaveMobLevel(boss.Level, wave);
                    boss.Health = boss.MaxHealth;
                    ObjectiveMobs.Add(boss);
                    GameEventMgr.AddHandler(boss, GameLivingEvent.Dying, OnObjectiveMobDying);
                    continue;
                }
                GameNPC mob = template.Copy(new TimeTrialWaveMob());
                mob.CurrentRegion = this;
                mob.X = spawn.X;
                mob.Y = spawn.Y;
                mob.Z = spawn.Z;
                mob.Heading = spawn.Heading;
                mob.Level = Definition.Rules.GetWaveMobLevel(template.Level, wave);
                mob.Health = mob.MaxHealth;
                mob.RespawnInterval = -1;
                mob.SaveInDB = false;
                mob.PathID = string.Empty;
                mob.RoamingRange = 0;
                ObjectiveMobs.Add(mob);
                GameEventMgr.AddHandler(mob, GameLivingEvent.Dying, OnObjectiveMobDying);
                if (!mob.AddToWorld())
                {
                    ClearWave();
                    return false;
                }
            }
            return true;
        }

        public void ClearWave()
        {
            CleanupObjectiveHandlers();
            foreach (GameNPC mob in ObjectiveMobs)
                mob.Delete();
            ObjectiveMobs.Clear();
        }

        private void CleanupObjectiveHandlers()
        {
            foreach (GameNPC mob in ObjectiveMobs)
                GameEventMgr.RemoveHandler(mob, GameLivingEvent.Dying, OnObjectiveMobDying);
        }

        /// <summary>
        /// Every named monster plus <paramref name="keepPercent"/>% of the rest, picked evenly
        /// through the (ObjectId-ordered) list so the same rows are kept on every run.
        /// </summary>
        public static DbMob[] KeepShare(DbMob[] mobs, int keepPercent)
        {
            if (keepPercent >= 100)
                return mobs;

            List<DbMob> kept = new(mobs.Length);
            int ordinary = 0;
            foreach (DbMob mob in mobs)
            {
                if (mob.IsNamed)
                {
                    kept.Add(mob);
                    continue;
                }
                // Keep the i-th ordinary monster when the running share crosses a whole number.
                if ((ordinary + 1) * keepPercent / 100 > ordinary * keepPercent / 100)
                    kept.Add(mob);
                ordinary++;
            }
            return kept.ToArray();
        }

        private static bool ShouldCloneMob(Region sourceRegion, DbMob mob, int sourceZoneId)
        {
            // Zone points and their targets belong to the real world: a copied zone point would
            // move players out of the trial, and portals find their destination by the target's
            // name, so a copied target could send players from the real world into the instance.
            if (IsZonePointObject(mob.ClassType))
                return false;

            if (sourceZoneId <= 0)
                return true;

            Zone zone = sourceRegion.GetZone(mob.X, mob.Y);
            return zone != null && (zone.ID == sourceZoneId || zone.ZoneSkinID == sourceZoneId);
        }

        // NPCArea_ZonePoint and its subclasses (_DF, _ThidCK) share its name prefix.
        public static bool IsZonePointObject(string classType) =>
            !string.IsNullOrEmpty(classType)
            && (classType.StartsWith(typeof(global::Blackthorn.GS.NPCArea_ZonePoint).FullName, StringComparison.Ordinal)
                || classType == typeof(global::Blackthorn.GS.ZonePointTarget).FullName);
    }

    /// <summary>
    /// The rows a Time Trial instance clones from its source region: the same three selects the
    /// start would otherwise run on the game loop, read beforehand on another thread.
    /// </summary>
    public sealed class TimeTrialSourceRows
    {
        public ushort RegionId { get; private init; }
        public List<DbMob> Mobs { get; private init; }
        public IList<DbWorldObject> StaticObjects { get; private init; }
        public IList<DbArea> Areas { get; private init; }

        public static TimeTrialSourceRows Load(ushort regionId) => new()
        {
            RegionId = regionId,
            Mobs = DOLDB<DbMob>.SelectObjects(DB.Column(nameof(DbMob.Region)).IsEqualTo(regionId)),
            StaticObjects = DOLDB<DbWorldObject>.SelectObjects(DB.Column("Region").IsEqualTo(regionId)),
            Areas = DOLDB<DbArea>.SelectObjects(DB.Column("Region").IsEqualTo(regionId))
        };
    }

    // Wave mobs must not turn an instance into a repeatable source of ordinary loot/XP.
    public sealed class TimeTrialWaveMob : GameNPC
    {
        public override bool CanDropLoot => false;
        public override RewardEligibility RewardStatus => RewardEligibility.DeniedInvalid;
    }
}
