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
        private readonly Dictionary<GameNPC, XpChargeMemberRuntime> _memberByNpc = new();
        private readonly List<XpChargeCampRuntime> _camps = new();
        private readonly List<XpChargeCampRuntime> _activeCamps = new();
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
                if (!_memberByNpc.TryGetValue(killedNpc, out XpChargeMemberRuntime member) || !member.Camp.State.TryConsume())
                    return false;

                UpdateActiveState(member.Camp);
                return true;
            }
        }

        public void NotifyMobDying(GameNPC npc)
        {
            if (!Properties.XP_CHARGES_ENABLED || npc == null || !_initialized)
                return;

            lock (_lock)
            {
                if (_memberByNpc.TryGetValue(npc, out XpChargeMemberRuntime member) && member.Camp.MarkDead(member.MemberIndex))
                    UpdateActiveState(member.Camp);
            }
        }

        public void NotifyMobRespawned(GameNPC npc)
        {
            if (!Properties.XP_CHARGES_ENABLED || npc == null || !_initialized)
                return;

            lock (_lock)
            {
                if (_memberByNpc.TryGetValue(npc, out XpChargeMemberRuntime member) && member.Camp.MarkAlive(member.MemberIndex))
                    UpdateActiveState(member.Camp);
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

                Dictionary<GameNPC, XpChargeMemberRuntime> discoveredByNpc = new();
                List<XpChargeCampRuntime> discoveredCamps = new();

                foreach (Zone zone in WorldMgr.Zones.Values)
                    DiscoverZoneCamps(zone, discoveredCamps, discoveredByNpc);

                _memberByNpc.Clear();
                _camps.Clear();
                _activeCamps.Clear();

                foreach (KeyValuePair<GameNPC, XpChargeMemberRuntime> pair in discoveredByNpc)
                    _memberByNpc.Add(pair.Key, pair.Value);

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
                    log.Info($"XP Charges initialized {_camps.Count} camps containing {_memberByNpc.Count} NPC spawns.");
            }
        }

        private static void DiscoverZoneCamps(Zone zone, List<XpChargeCampRuntime> discoveredCamps, Dictionary<GameNPC, XpChargeMemberRuntime> discoveredByNpc)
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
                    discoveredByNpc[members[memberIndex]] = new XpChargeMemberRuntime(camp, memberIndex);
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
                for (int campIndex = _activeCamps.Count - 1; campIndex >= 0; campIndex--)
                {
                    XpChargeCampRuntime camp = _activeCamps[campIndex];
                    camp.State.Advance(elapsedSeconds, camp.AliveMembers, _regenerationSettings);
                    UpdateActiveState(camp);
                }
            }
        }

        private void UpdateActiveState(XpChargeCampRuntime camp)
        {
            bool shouldBeActive = camp.State.Charges < camp.State.MaximumCharges && camp.AliveMembers > 0 && camp.AliveMembers < camp.MemberCount;

            if (shouldBeActive == (camp.ActiveIndex >= 0))
                return;

            if (shouldBeActive)
            {
                camp.ActiveIndex = _activeCamps.Count;
                _activeCamps.Add(camp);
                return;
            }

            int removedIndex = camp.ActiveIndex;
            int lastIndex = _activeCamps.Count - 1;
            XpChargeCampRuntime lastCamp = _activeCamps[lastIndex];
            _activeCamps[removedIndex] = lastCamp;
            lastCamp.ActiveIndex = removedIndex;
            _activeCamps.RemoveAt(lastIndex);
            camp.ActiveIndex = -1;
        }

        private sealed class XpChargeCampRuntime
        {
            public XpChargeCampRuntime(GameNPC[] members, int maximumCharges)
            {
                _aliveMembers = new bool[members.Length];
                Array.Fill(_aliveMembers, true);
                MemberCount = members.Length;
                AliveMembers = members.Length;
                State = new XpChargeState(members.Length, maximumCharges);
            }

            private readonly bool[] _aliveMembers;
            public int MemberCount { get; }
            public int AliveMembers { get; private set; }
            public int ActiveIndex { get; set; } = -1;
            public XpChargeState State { get; }

            public bool MarkDead(int memberIndex)
            {
                if (!_aliveMembers[memberIndex])
                    return false;

                _aliveMembers[memberIndex] = false;
                AliveMembers--;
                return true;
            }

            public bool MarkAlive(int memberIndex)
            {
                if (_aliveMembers[memberIndex])
                    return false;

                _aliveMembers[memberIndex] = true;
                AliveMembers++;
                return true;
            }
        }

        private readonly record struct XpChargeMemberRuntime(XpChargeCampRuntime Camp, int MemberIndex);
    }
}