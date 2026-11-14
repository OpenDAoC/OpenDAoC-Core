using System.Collections.Generic;
using System.Numerics;
using DOL.GS.Keeps;

namespace DOL.GS.Bots
{
    public sealed partial class BotParty
    {
        /// <summary>A keep this idle party decided to hit on its own; see <see cref="BotKeepAssault"/>.</summary>
        internal AutoBotObjective KeepAssault;
        internal long KeepAssaultRetryAt;
    }

    /// <summary>Autonomous parties standing idle near an enemy keep attack it: break the gates on the way to
    /// the lord, then kill him. Uses the same raid targeting as GM keep objectives. Runs on the bot service
    /// thread from <see cref="AutoBotObjectives.Tick"/>, before party brains.</summary>
    internal static class BotKeepAssault
    {
        internal const int StartRadius = 2500;
        internal const int GiveUpRadius = 5000;
        internal const long TimeoutMilliseconds = 15 * 60_000;
        private const long ScanInterval = 3000;
        private const long RetryMilliseconds = 5 * 60_000;
        private static long _nextScan;

        internal static bool Any { get; private set; }

        /// <summary>Returns true when any party's assault started or ended this tick.</summary>
        internal static bool Tick(long now)
        {
            if (now < _nextScan)
                return false;
            _nextScan = now + ScanInterval;
            bool changed = false, any = false;
            foreach (BotParty party in AutoBotManager.LiveParties)
            {
                AutoBotObjective current = party.KeepAssault;
                AutoBotObjective next = current != null ? (StillOn(party, current, now) ? current : null) : TryStart(party, now);
                if (next != current)
                {
                    if (next == null)
                    {
                        party.KeepAssaultRetryAt = now + RetryMilliseconds;
                        AutoBotObjectiveNews.Add(current, $"{party.Leader?.Name ?? "a party"}'s party stopped attacking {current.Name} after {(now - current.Started) / 1000} s ("
                            + (current.Keep.Realm == current.Realm ? "keep taken" : "gave up") + ")");
                    }
                    else
                        AutoBotObjectiveNews.Add(next, $"{party.Leader?.Name}'s party ({party.Members.Count} bots, level {party.Level}) started attacking {next.Name}, held by {GlobalConstants.RealmToName(next.Keep.Realm)}");
                    party.KeepAssault = next;
                    changed = true;
                }
                any |= next != null;
            }
            Any = any;
            return changed;
        }

        private static bool StillOn(BotParty party, AutoBotObjective assault, long now)
        {
            BotPlayer leader = party.Leader;
            if (leader == null || party.Paused || now - assault.Started > TimeoutMilliseconds
                || assault.Keep.Realm == assault.Realm || assault.Keep.IsPortalKeep)
                return false;
            if (leader.CurrentRegionID != assault.Rally.Region)
                return false;
            if (Vector3.DistanceSquared(new Vector3(leader.X, leader.Y, leader.Z), new Vector3(assault.Keep.X, assault.Keep.Y, assault.Keep.Z)) > (float) GiveUpRadius * GiveUpRadius)
                return false;
            // Done once nothing attackable is left (lord dead and the defenders cleared).
            return assault.NextTarget(leader) != null || leader.InCombat;
        }

        private static AutoBotObjective TryStart(BotParty party, long now)
        {
            BotPlayer leader = party.Leader;
            if (now < party.KeepAssaultRetryAt || leader == null || party.Paused || !leader.IsAlive || leader.IsRiding || party.AnyFighting
                || leader.ObjectState != GameObject.eObjectState.Active
                || leader.Realm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
                return null;
            IReadOnlyList<BotPlayer> members = party.Members;
            for (int i = 0; i < members.Count; i++)
                if (!members[i].IsAlive || members[i].Brain.HasRealmObjective)
                    return null;
            ICollection<AbstractGameKeep> keeps = GameServer.KeepManager?.GetKeepsOfRegion(leader.CurrentRegionID);
            if (keeps == null)
                return null;
            foreach (AbstractGameKeep keep in keeps)
            {
                if (keep.IsPortalKeep || keep.Realm == leader.Realm || !GameServer.KeepManager.IsEnemy(keep, leader)
                    || Vector3.DistanceSquared(new Vector3(leader.X, leader.Y, leader.Z), new Vector3(keep.X, keep.Y, keep.Z)) > (float) StartRadius * StartRadius)
                    continue;
                GuardLord lord = null;
                foreach (GameKeepGuard guard in keep.Guards.Values)
                    if (guard is GuardLord found && found.IsAlive && found.ObjectState == GameObject.eObjectState.Active)
                        lord = found;
                if (lord == null || !GameServer.ServerRules.IsAllowedToAttack(leader, lord, true))
                    continue;
                WorldPoint rally = new(leader.CurrentRegionID, new Vector3(leader.X, leader.Y, leader.Z));
                return new AutoBotObjective(leader.Realm, rally, null, keep, started: now, assault: true)
                {
                    Forced = true,
                    Phase = BotObjectivePhase.Attacking
                };
            }
            return null;
        }
    }
}
