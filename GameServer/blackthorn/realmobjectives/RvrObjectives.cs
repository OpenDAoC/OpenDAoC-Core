using System;
using System.Collections.Generic;
using System.Threading;
using Blackthorn.GS;
using DOL.GS.Keeps;

namespace DOL.GS
{
    /// <summary>
    /// The RvR objectives of the <see cref="EStandingBonus.RvrObjective"/> realm standing bonus, and
    /// the keep and relic hooks that report taking part and winning to <see cref="RealmObjectiveService"/>.
    ///
    /// The frontier keeps are the 21 keeps of the three home frontiers, found by their keep type of 1
    /// to 7 standing in their own realm's frontier region. That leaves out towers, relic keeps,
    /// portal keeps, the battleground keeps, and the copies of some keeps left in other regions.
    /// </summary>
    public sealed class RvrObjectiveCatalog : IRealmObjectiveCatalog
    {
        public const double KeepValue = 0.50;
        public const double RealmWideValue = 0.75;
        public const double RelicValue = 1.00;

        public static RvrObjectiveCatalog Instance { get; } = new();

        private readonly Lock _buildLock = new();
        private AbstractGameKeep[] _frontierKeeps;
        private IRealmObjectiveDefinition[] _definitions;
        private Dictionary<RealmObjectiveOption, IRealmObjectiveDefinition> _byOption;

        private RvrObjectiveCatalog()
        {
        }

        public ERealmObjectiveCategory Category => ERealmObjectiveCategory.RvR;

        public IReadOnlyList<IRealmObjectiveDefinition> Definitions
        {
            get
            {
                EnsureBuilt();
                return _definitions ?? Array.Empty<IRealmObjectiveDefinition>();
            }
        }

        public bool TryGetDefinition(RealmObjectiveOption option, out IRealmObjectiveDefinition definition)
        {
            EnsureBuilt();

            if (_byOption != null)
                return _byOption.TryGetValue(option, out definition);

            definition = null;
            return false;
        }

        public static bool IsFrontierKeep(AbstractGameKeep keep)
        {
            return keep is GameKeep
                && !keep.IsPortalKeep
                && !KeepSiegeService.IsBattlegroundKeep(keep)
                && keep.KeepType is >= AbstractGameKeep.eKeepType.Crauchon_Bledmeer_Benowyc and <= AbstractGameKeep.eKeepType.Scathaig_Arvakr_Hurbury
                && keep.OriginalRealm is not eRealm.None
                && FrontierMobilityPolicy.GetFrontierRealm(keep.Region) == keep.OriginalRealm;
        }

        /// <summary>
        /// Built on first use rather than at load, because the keeps are not in the manager until
        /// the world is up. A build that finds no keeps is not kept, so it is tried again later.
        /// </summary>
        private void EnsureBuilt()
        {
            if (_definitions != null || GameServer.KeepManager == null)
                return;

            lock (_buildLock)
            {
                if (_definitions != null)
                    return;

                List<AbstractGameKeep> keeps = new(24);

                foreach (AbstractGameKeep keep in GameServer.KeepManager.GetAllKeeps())
                {
                    if (IsFrontierKeep(keep))
                        keeps.Add(keep);
                }

                if (keeps.Count == 0)
                    return;

                keeps.Sort(static (left, right) =>
                {
                    int byRealm = left.OriginalRealm.CompareTo(right.OriginalRealm);
                    return byRealm != 0 ? byRealm : left.KeepType.CompareTo(right.KeepType);
                });

                AbstractGameKeep[] frontierKeeps = keeps.ToArray();
                List<IRealmObjectiveDefinition> definitions = new(frontierKeeps.Length + 4)
                {
                    new RvrObjective(
                        option: new RealmObjectiveOption(ERealmObjectiveKind.CaptureEnemyRelic, 0),
                        name: "Capture an Enemy Relic",
                        description: "Mount an enemy relic in one of your realm's relic keeps. Everyone of your realm near the relic when it is mounted takes part.",
                        valueFraction: RelicValue,
                        isPossible: static realm => HasRelicToWin(realm, enemy: true)),
                    new RvrObjective(
                        option: new RealmObjectiveOption(ERealmObjectiveKind.RestoreHomeRelic, 0),
                        name: "Retake a Home Relic",
                        description: "Carry one of your realm's own relics home and mount it. A relic that returns home on its own does not count. Everyone of your realm near the relic when it is mounted takes part.",
                        valueFraction: RelicValue,
                        isPossible: static realm => HasRelicToWin(realm, enemy: false)),
                    new RvrObjective(
                        option: new RealmObjectiveOption(ERealmObjectiveKind.RetakeHomeRealm, 0),
                        name: "Retake the Homeland",
                        description: "Hold every keep of your realm's own frontier at the same moment. Everyone of your realm near the lord when your realm takes any frontier keep while this runs takes part.",
                        valueFraction: RealmWideValue,
                        isPossible: realm => HasHomeKeepToWin(realm),
                        participationMessage: "You have helped take a keep towards retaking the homeland. You will be rewarded if your realm holds every home keep before the objective expires."),
                    new RvrObjective(
                        option: new RealmObjectiveOption(ERealmObjectiveKind.TakeDarknessFalls, 0),
                        name: "Take Darkness Falls",
                        description: "Win Darkness Falls for your realm, which answers to whichever realm holds the most frontier keeps. Everyone of your realm near the lord when your realm takes any frontier keep while this runs takes part.",
                        valueFraction: RealmWideValue,
                        isPossible: static realm => NPCArea_ZonePoint_DF.DarknessFallOwner != realm,
                        participationMessage: "You have helped take a keep towards winning Darkness Falls. You will be rewarded if Darkness Falls answers to your realm before the objective expires.")
                };

                for (int index = 0; index < frontierKeeps.Length; index++)
                {
                    AbstractGameKeep keep = frontierKeeps[index];

                    definitions.Add(new RvrObjective(
                        option: new RealmObjectiveOption(ERealmObjectiveKind.TakeKeep, keep.KeepID),
                        name: $"Take {keep.Name}",
                        description: $"Capture {keep.Name} for your realm. Everyone of your realm near the lord when it falls to your realm takes part.",
                        valueFraction: KeepValue,
                        isPossible: realm => keep.Realm != realm));
                }

                Dictionary<RealmObjectiveOption, IRealmObjectiveDefinition> byOption = new(definitions.Count);

                for (int index = 0; index < definitions.Count; index++)
                    byOption[definitions[index].Option] = definitions[index];

                _frontierKeeps = frontierKeeps;
                _byOption = byOption;
                _definitions = definitions.ToArray();
            }
        }

        private bool HasHomeKeepToWin(eRealm realm)
        {
            AbstractGameKeep[] keeps = _frontierKeeps;

            for (int index = 0; index < keeps.Length; index++)
            {
                if (keeps[index].OriginalRealm == realm && keeps[index].Realm != realm)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Whether a relic of the kind the objective asks for is anywhere but mounted in the realm's
        /// own keeps: an enemy relic when <paramref name="enemy"/> is set, one of the realm's own
        /// otherwise.
        /// </summary>
        private static bool HasRelicToWin(eRealm realm, bool enemy)
        {
            GameRelic[] relics = RelicMgr.GetRelics();

            for (int index = 0; index < relics.Length; index++)
            {
                GameRelic relic = relics[index];

                if ((relic.OriginalRealm != realm) != enemy)
                    continue;

                if (!relic.IsMounted || relic.Realm != realm)
                    return true;
            }

            return false;
        }

        private sealed class RvrObjective : IRealmObjectiveDefinition
        {
            private readonly Func<eRealm, bool> _isPossible;

            public RvrObjective(RealmObjectiveOption option, string name, string description, double valueFraction, Func<eRealm, bool> isPossible, string participationMessage = null)
            {
                Option = option;
                Name = name;
                Description = description;
                ValueFraction = valueFraction;
                ParticipationMessage = participationMessage;
                _isPossible = isPossible;
            }

            public RealmObjectiveOption Option { get; }
            public ERealmObjectiveCategory Category => ERealmObjectiveCategory.RvR;
            public string Name { get; }
            public string Description { get; }
            public double ValueFraction { get; }
            public string ParticipationMessage { get; }
            public ERealmObjectiveSettlement Settlement => ERealmObjectiveSettlement.OnWin;
            public IReadOnlyList<string> TargetNames => Array.Empty<string>();

            public bool IsPossible(eRealm realm)
            {
                return _isPossible(realm);
            }

            public bool IsAvailableTo(eRealm realm)
            {
                return true;
            }

            public bool IsQualified(DOL.Database.DBRealmObjectiveParticipant participant)
            {
                return participant.ContributorCharacterId != null;
            }
        }
    }

    /// <summary>The keep and relic events that move RvR objectives along.</summary>
    public static class RvrObjectives
    {
        private static readonly eRealm[] PlayerRealms = { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };

        /// <summary>
        /// A keep changed hands to <paramref name="capturingRealm"/>, and <paramref name="players"/>
        /// were credited with the capture. Runs after the Darkness Falls owner has been recounted.
        /// </summary>
        public static void OnKeepCaptured(AbstractGameKeep keep, eRealm capturingRealm, IEnumerable<GamePlayer> players)
        {
            if (!RvrObjectiveCatalog.IsFrontierKeep(keep))
                return;

            if (RealmObjectiveService.TryGetActive(realm: capturingRealm, category: ERealmObjectiveCategory.RvR, active: out RealmObjectiveService.ActiveObjective active))
            {
                ERealmObjectiveKind kind = active.Definition.Option.Kind;
                bool counts = kind is ERealmObjectiveKind.RetakeHomeRealm or ERealmObjectiveKind.TakeDarknessFalls
                    || (kind is ERealmObjectiveKind.TakeKeep && active.Definition.Option.TargetId == keep.KeepID);

                if (counts)
                    RealmObjectiveService.Credit(active: active, players: players);
            }

            // Darkness Falls can pass to a realm through a capture it had no hand in, when two other
            // realms trade a keep, so every realm's objective is looked at rather than the captor's.
            for (int index = 0; index < PlayerRealms.Length; index++)
            {
                eRealm realm = PlayerRealms[index];

                if (!RealmObjectiveService.TryGetActive(realm: realm, category: ERealmObjectiveCategory.RvR, active: out active))
                    continue;

                RealmObjectiveOption option = active.Definition.Option;
                bool won = option.Kind switch
                {
                    ERealmObjectiveKind.TakeKeep => realm == capturingRealm && option.TargetId == keep.KeepID,
                    ERealmObjectiveKind.RetakeHomeRealm or ERealmObjectiveKind.TakeDarknessFalls => !active.Definition.IsPossible(realm),
                    _ => false
                };

                if (won)
                    RealmObjectiveService.Complete(active);
            }
        }

        /// <summary>
        /// A player carried a relic to a pad of their realm and mounted it, and <paramref name="players"/>
        /// were credited with it. Never called for a relic returning home on its own.
        /// </summary>
        public static void OnRelicMounted(GameRelic relic, eRealm carrierRealm, IEnumerable<GamePlayer> players)
        {
            ERealmObjectiveKind kind = carrierRealm != relic.OriginalRealm
                ? ERealmObjectiveKind.CaptureEnemyRelic
                : ERealmObjectiveKind.RestoreHomeRelic;

            if (!RealmObjectiveService.TryGetActive(realm: carrierRealm, category: ERealmObjectiveCategory.RvR, active: out RealmObjectiveService.ActiveObjective active)
                || active.Definition.Option.Kind != kind)
            {
                return;
            }

            RealmObjectiveService.Credit(active: active, players: players);

            // The pad only finishes taking the relic over after this returns. Settling the win on a
            // later pass means the objective the vote promotes next is judged against the relic as
            // it now stands, not as it stood mid mount.
            GameLoopService.Instance.Post(static active => RealmObjectiveService.Complete(active), active);
        }
    }
}
