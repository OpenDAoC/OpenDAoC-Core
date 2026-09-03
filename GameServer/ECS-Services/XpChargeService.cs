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

        public string GetExamineDiagnostic(GameNPC npc)
        {
            if (!Properties.XP_CHARGES_ENABLED)
                return "XP charges: disabled by server property.";

            if (npc == null)
                return "XP charges: unavailable.";

            EnsureInitialized();

            lock (_lock)
            {
                if (!_memberByNpc.TryGetValue(npc, out XpChargeMemberRuntime member))
                {
                    string exclusionReason = GetEligibilityExclusionReason(npc);
                    return exclusionReason == null
                        ? "XP charges: no camp (spawn was not assigned to a qualifying cluster)."
                        : $"XP charges: ineligible ({exclusionReason}).";
                }

                XpChargeCampRuntime camp = member.Camp;
                string memberState = camp.IsAlive(member.MemberIndex) ? "alive" : "dead";
                string regenerationState = GetRegenerationDiagnostic(camp);
                return $"XP charges: {camp.State.Charges}/{camp.State.MaximumCharges}; camp alive: {camp.AliveMembers}/{camp.MemberCount}; this spawn: {memberState}; regen: {regenerationState}.";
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
            return GetEligibilityExclusionReason(npc) == null;
        }

        private static string GetEligibilityExclusionReason(GameNPC npc)
        {
            if (npc == null) return "missing NPC";
            if (npc.Realm != eRealm.None) return "realm-aligned spawn";
            if (npc.Level <= 0) return "invalid level";
            if (string.IsNullOrEmpty(npc.InternalID)) return "no persistent spawn ID";
            if (npc.LoadedFromScript) return "script-loaded spawn";
            if (npc.IsNamed) return "named monster";
            if (!string.IsNullOrEmpty(npc.PathID)) return "pathing spawn";
            if (npc is GameMerchant) return "merchant";
            if (npc is GameKeepGuard || npc is GameGuard) return "guard";
            if (npc is GameSummonedPet) return "summoned pet";
            if (npc is GameTrainingDummy) return "training dummy";
            if (npc.Brain is IControlledBrain) return "controlled creature";
            if (npc.Flags.HasFlag(GameNPC.eFlags.PEACE)) return "peaceful spawn";
            if (npc.Flags.HasFlag(GameNPC.eFlags.CANTTARGET)) return "untargetable spawn";
            if (npc.Flags.HasFlag(GameNPC.eFlags.DONTSHOWNAME)) return "hidden-name spawn";
            if (npc.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS)) return "invisible spawn";
            return null;
        }

        private string GetRegenerationDiagnostic(XpChargeCampRuntime camp)
        {
            if (camp.State.Charges >= camp.State.MaximumCharges)
                return "full";

            if (camp.AliveMembers == camp.MemberCount)
                return "paused until a member dies";

            if (camp.AliveMembers == 0)
                return "paused while camp is empty";

            double alivePercent = camp.AliveMembers * 100.0 / camp.MemberCount;
            int intervalSeconds = _regenerationSettings.GetIntervalSeconds(alivePercent);

            if (intervalSeconds <= 0)
                return "disabled for this alive band";

            int secondsRemaining = Math.Max(0, (int)Math.Ceiling((1.0 - camp.State.RegenerationProgress) * intervalSeconds));
            return $"next charge in about {secondsRemaining}s";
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

            public bool IsAlive(int memberIndex) => _aliveMembers[memberIndex];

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
