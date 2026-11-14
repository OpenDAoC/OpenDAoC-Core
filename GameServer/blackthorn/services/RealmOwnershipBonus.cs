using DOL.GS.Keeps;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DOL.GS
{
    /// <summary>
    /// The realm-wide contribution bonus from holding keeps (towers do not count):
    ///
    ///   +5% for a foothold (at least one keep) in the home frontier,
    ///   +5% for a foothold in the first enemy frontier,
    ///   +5% for a foothold in the second enemy frontier,
    ///   +5% more for holding every keep in the home frontier,
    ///
    /// at most +20%. More keeps in a frontier do not add to its foothold. The first enemy frontier
    /// is the next realm in Albion -> Midgard -> Hibernia order. It multiplies RvR contribution
    /// ticks only, worked out at the moment the tick pays.
    /// </summary>
    public static class RealmOwnershipBonus
    {
        public const int FootholdPercent = 5;
        public const int FullHomePercent = 5;

        public sealed class Result
        {
            public int Percent;
            public List<string> Breakdown = new();
            public double Multiplier => 1.0 + Percent / 100.0;
        }

        /// <summary>
        /// A contribution tick pays every participant at once, so a realm's result is worked out once
        /// and reused until a keep changes realm (<see cref="Invalidate"/>), or after this long as a
        /// safety net for keeps added or removed without a realm change.
        /// </summary>
        public const long CacheMs = 30_000;

        private sealed class Cached
        {
            public long At;
            public int Version;
            public Result Value;
        }

        private static readonly Cached[] _cache = new Cached[4];
        private static int _version;

        /// <summary>Called whenever a keep's realm changes.</summary>
        public static void Invalidate()
        {
            Interlocked.Increment(ref _version);
        }

        /// <summary>The realm's current bonus. Shared between callers: treat it, and its breakdown, as read-only.</summary>
        public static Result Calculate(eRealm realm)
        {
            int index = (int)realm;

            if (index is < 1 or > 3)
                return new Result();

            long now = GameLoop.GameLoopTime;
            int version = Volatile.Read(ref _version);
            Cached cached = Volatile.Read(ref _cache[index]);

            if (cached != null && cached.Version == version && now >= cached.At && now - cached.At < CacheMs)
                return cached.Value;

            Result result = CalculateNow(realm);
            Volatile.Write(ref _cache[index], new Cached { At = now, Version = version, Value = result });
            return result;
        }

        private static Result CalculateNow(eRealm realm)
        {
            Result result = new();

            if (realm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
                return result;

            eRealm firstEnemy = Next(realm);
            eRealm secondEnemy = Next(firstEnemy);
            List<AbstractGameKeep> keeps = GameServer.KeepManager.GetFrontierKeeps()
                .Where(k => k is GameKeep && !KeepSiegeService.IsBattlegroundKeep(k))
                .ToList();

            AddFoothold(result, keeps, realm, realm, "home frontier");
            AddFoothold(result, keeps, realm, firstEnemy, $"{GlobalConstants.RealmToName(firstEnemy)} frontier");
            AddFoothold(result, keeps, realm, secondEnemy, $"{GlobalConstants.RealmToName(secondEnemy)} frontier");

            List<AbstractGameKeep> home = keeps.Where(k => FrontierMobilityPolicy.GetFrontierRealm(k.Region) == realm).ToList();

            if (home.Count > 0 && home.All(k => k.Realm == realm))
            {
                result.Percent += FullHomePercent;
                result.Breakdown.Add($"+{FullHomePercent}% all {home.Count} home frontier keeps held");
            }

            return result;
        }

        private static void AddFoothold(Result result, List<AbstractGameKeep> keeps, eRealm realm, eRealm frontier, string label)
        {
            int held = keeps.Count(k => k.Realm == realm && FrontierMobilityPolicy.GetFrontierRealm(k.Region) == frontier);

            if (held <= 0)
                return;

            result.Percent += FootholdPercent;
            result.Breakdown.Add($"+{FootholdPercent}% foothold in the {label} ({held} keep{(held == 1 ? "" : "s")})");
        }

        private static eRealm Next(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => eRealm.Midgard,
                eRealm.Midgard => eRealm.Hibernia,
                _ => eRealm.Albion,
            };
        }
    }
}
