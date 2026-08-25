using Blackthorn.GS.Experience;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;
using DOL.Logging;
using ECS.Debug;
using System;
using System.Collections.Generic;
using System.Threading;

namespace DOL.GS
{
    public sealed class XpChargeService : GameServiceBase
    {
        private const int TickIntervalMilliseconds = 1000;
        private static readonly Logger log = LoggerManager.Create(typeof(XpChargeService));
        private readonly Lock _lock = new();
        private readonly Dictionary<GameNPC, XpChargeCampRuntime> _campByNpc = new();
        private readonly List<XpChargeCampRuntime> _camps = new();
        private bool _initialized;
        private XpChargeRegenerationSettings _regenerationSettings;
        private long _lastRegenerationTick;
        private long _nextTick;

        public static XpChargeService Instance { get; } = new();

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            Instance.Initialize();
        }

        public bool TryConsumeCharge(GameNPC killedNpc)
        {
            if (!Properties.XP_CHARGES_ENABLED || killedNpc == null)
                return false;

            EnsureInitialized();

            lock (_lock)
            {
                return _campByNpc.TryGetValue(killedNpc, out XpChargeCampRuntime camp) && camp.State.TryConsume();
            }
        }

        public override void Tick()
        {
            if (!Properties.XP_CHARGES_ENABLED || !GameServiceUtils.ShouldTick(_nextTick))
                return;

            _nextTick = GameLoop.GameLoopTime + TickIntervalMilliseconds;
            EnsureInitialized();

            long now = GameLoop.GameLoopTime;
            long elapsedMilliseconds = _lastRegenerationTick <= 0 ? 0 : now - _lastRegenerationTick;
            _lastRegenerationTick = now;

            if (elapsedMilliseconds <= 0)
                return;

            try
            {
                TickMonitor monitor = new();
                Regenerate(elapsedMilliseconds / 1000.0);

                if (monitor.IsLongTick(out long elapsedMs))
                {
                    Diagnostics.RecordLongOperation("xp-charges", ServiceName, elapsedMs, $"Camps={EntityCount}");

                    if (log.IsWarnEnabled)
                        log.Warn($"Long {ServiceName}.{nameof(Tick)} Time: {elapsedMs}ms");
                }
            }
            catch (Exception exception)
            {
                if (log.IsErrorEnabled)
                    log.Error($"{ServiceName}.{nameof(Tick)} failed.", exception);
            }
        }

        private void EnsureInitialized()
        {
            if (_initialized)
                return;

            Initialize();
        }

        private void Initialize()
        {
            if (!Properties.XP_CHARGES_ENABLED)
                return;

            lock (_lock)
            {
                if (_initialized)
                    return;

                Dictionary<GameNPC, XpChargeCampRuntime> discoveredByNpc = new();
                List<XpChargeCampRuntime> discoveredCamps = new();

                foreach (Zone zone in WorldMgr.Zones.Values)
                    DiscoverZoneCamps(zone, discoveredCamps, discoveredByNpc);

                _campByNpc.Clear();
                _camps.Clear();

                foreach (KeyValuePair<GameNPC, XpChargeCampRuntime> pair in discoveredByNpc)
                    _campByNpc.Add(pair.Key, pair.Value);

                _camps.AddRange(discoveredCamps);
                _regenerationSettings = new XpChargeRegenerationSettings(
                    Properties.XP_CHARGES_REGEN_ABOVE_80_SECONDS,
                    Properties.XP_CHARGES_REGEN_ABOVE_60_SECONDS,
                    Properties.XP_CHARGES_REGEN_ABOVE_40_SECONDS,
                    Properties.XP_CHARGES_REGEN_ABOVE_0_SECONDS);
                EntityCount = _camps.Count;
                _lastRegenerationTick = GameLoop.GameLoopTime;
                _initialized = true;

                if (log.IsInfoEnabled)
                    log.Info($"XP Charges initialized {_camps.Count} camps containing {_campByNpc.Count} NPC spawns.");
            }
        }

        private static void DiscoverZoneCamps(Zone zone, List<XpChargeCampRuntime> discoveredCamps, Dictionary<GameNPC, XpChargeCampRuntime> discoveredByNpc)
        {
            if (zone == null)
                return;

            List<GameNPC> zoneNpcs = zone.GetNPCsOfZone(eRealm.None);
            List<GameNPC> candidates = new(zoneNpcs.Count);
            List<XpCampSpawn> spawns = new(zoneNpcs.Count);

            for (int i = 0; i < zoneNpcs.Count; i++)
            {
                GameNPC npc = zoneNpcs[i];

                if (!IsEligibleSpawn(npc))
                    continue;

                candidates.Add(npc);
                Point3D spawnPoint = npc.SpawnPoint;
                spawns.Add(new XpCampSpawn(npc.InternalID, zone.ID, spawnPoint.X, spawnPoint.Y, spawnPoint.Z, npc.Level));
            }

            List<List<int>> clusters = XpCampClusterer.BuildCamps(spawns, Properties.XP_CHARGES_CAMP_RADIUS,
                Properties.XP_CHARGES_LEVEL_TOLERANCE, Properties.XP_CHARGES_MIN_CAMP_SIZE);

            for (int clusterIndex = 0; clusterIndex < clusters.Count; clusterIndex++)
            {
                List<int> cluster = clusters[clusterIndex];
                GameNPC[] members = new GameNPC[cluster.Count];

                for (int memberIndex = 0; memberIndex < cluster.Count; memberIndex++)
                    members[memberIndex] = candidates[cluster[memberIndex]];

                XpChargeCampRuntime camp = new(members, Properties.XP_CHARGES_MAXIMUM);
                discoveredCamps.Add(camp);

                for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                    discoveredByNpc[members[memberIndex]] = camp;
            }
        }

        private static bool IsEligibleSpawn(GameNPC npc)
        {
            return npc != null &&
                npc.Realm == eRealm.None &&
                npc.Level > 0 &&
                !string.IsNullOrEmpty(npc.InternalID) &&
                !npc.LoadedFromScript &&
                !npc.IsNamed &&
                string.IsNullOrEmpty(npc.PathID) &&
                npc is not GameMerchant &&
                npc is not GameKeepGuard &&
                npc is not GameGuard &&
                npc is not GameSummonedPet &&
                npc is not GameTrainingDummy &&
                npc.Brain is not IControlledBrain &&
                !npc.Flags.HasFlag(GameNPC.eFlags.PEACE) &&
                !npc.Flags.HasFlag(GameNPC.eFlags.CANTTARGET) &&
                !npc.Flags.HasFlag(GameNPC.eFlags.DONTSHOWNAME) &&
                !npc.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS);
        }

        private void Regenerate(double elapsedSeconds)
        {
            lock (_lock)
            {
                for (int campIndex = 0; campIndex < _camps.Count; campIndex++)
                {
                    XpChargeCampRuntime camp = _camps[campIndex];
                    int aliveMembers = 0;

                    for (int memberIndex = 0; memberIndex < camp.Members.Length; memberIndex++)
                    {
                        if (camp.Members[memberIndex]?.IsAlive == true)
                            aliveMembers++;
                    }

                    camp.State.Advance(elapsedSeconds, aliveMembers, _regenerationSettings);
                }
            }
        }

        private sealed class XpChargeCampRuntime
        {
            public XpChargeCampRuntime(GameNPC[] members, int maximumCharges)
            {
                Members = members;
                State = new XpChargeState(members.Length, maximumCharges);
            }

            public GameNPC[] Members { get; }
            public XpChargeState State { get; }
        }
    }
}
