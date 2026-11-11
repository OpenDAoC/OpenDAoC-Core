using System.Linq;
using System.Numerics;
using Blackthorn.GS;

namespace DOL.GS.Bots
{
    public sealed partial class BotParty
    {
        /// <summary>No second exit this soon after one: the zone load takes a moment, and the leader still reads as inside.</summary>
        private const long DungeonExitCooldownMilliseconds = 20_000;
        /// <summary>The camp search waits this long after an exit, for everyone to land outside.</summary>
        private const long SearchAfterDungeonExitMilliseconds = 4_000;

        private long _leftDungeonAt = long.MinValue / 2;

        /// <summary>
        /// Set by <see cref="ChooseSpot"/> when it picked a free, safe camp near the party in its own
        /// colours - the only kind worth staying in a dungeon for.
        /// </summary>
        private bool _choseOwnCamp;

        /// <summary>
        /// In a dungeon with nothing good left - its monsters out of the party's colours, or no free camp
        /// of its own in reach - the party goes out by the dungeon's exit at once, as a player would
        /// port out, rather than walk the halls to it (most dungeons have no navmesh to walk).
        /// </summary>
        private bool LeaveSpentDungeon(BotPlayer leader)
        {
            Region region = leader?.CurrentRegion;
            if (!BotDungeons.IsDungeon(region))
                return false;
            bool good = _choseOwnCamp && Spot != null && Spot.Region == region.ID
                && BotDungeons.Suits(region.ID, MemberLevel(_members), _members.Length);
            return !good && LeaveDungeon(leader, "Nothing left for us down here; heading out.");
        }

        /// <summary>
        /// Every living member in the leader's dungeon goes through its nearest exit, the zone point a
        /// player would walk into. False when the leader isn't in a dungeon or has only just left one.
        /// </summary>
        internal bool LeaveDungeon(BotPlayer leader, string say)
        {
            long now = GameLoop.GameLoopTime;
            Region region = leader?.CurrentRegion;
            if (!BotDungeons.IsDungeon(region) || now - _leftDungeonAt < DungeonExitCooldownMilliseconds)
                return false;

            BotPlayer[] leaving = _members.Where(member => member.IsAlive && member.CurrentRegion == region).ToArray();
            Vector3 here = new(leader.X, leader.Y, leader.Z);
            BotDungeons.Door exit = BotDungeons.DoorsFor(Realm)
                .Where(door => door.Board.Region == region.ID && !BotDungeons.IsDungeon(door.Landing.Region))
                .Where(door => BotDungeons.MayEnter(leaving, door))
                .OrderBy(door => Vector3.DistanceSquared(door.Board.Position, here))
                .FirstOrDefault();
            NPCArea_ZonePoint point = exit == null ? null : region.Objects.OfType<NPCArea_ZonePoint>()
                .Where(npc => npc.Name == exit.Name && npc.ObjectState == GameObject.eObjectState.Active)
                .OrderBy(npc => Vector3.DistanceSquared(new Vector3(npc.X, npc.Y, npc.Z), exit.Board.Position))
                .FirstOrDefault();

            _leftDungeonAt = now;
            leader.Brain.Say(say);
            TravelLog.Info($"[autobot travel] {Id} {Realm} leaving dungeon {region.ID} by {(exit != null ? $"{exit.Name} to {exit.Landing.Region}" : "recall to town")}");
            foreach (BotPlayer member in leaving)
            {
                member.attackComponent.StopAttack();
                if (point != null)
                    point.OnEnterArea(member);
                else
                {
                    // No exit the whole party may take: go home the way a player recalls.
                    WorldPoint to = exit?.Landing ?? Town;
                    member.MoveTo(to.Region, (int) to.Position.X, (int) to.Position.Y, (int) to.Position.Z, member.Heading);
                }
            }

            // A trip to town carries on from outside; a camp is chosen again from out there.
            ResetTravel();
            if (Planner.Activity == BotActivity.TravellingToSpot)
                SetActivity(BotActivity.ChoosingSpot, "left the dungeon");
            if (Planner.Activity == BotActivity.ChoosingSpot)
            {
                Spot = null;
                _nextSpotSearch = now + SearchAfterDungeonExitMilliseconds;
            }
            return true;
        }
    }
}
