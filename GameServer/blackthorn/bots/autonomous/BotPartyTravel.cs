using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.Database;
using Blackthorn.GS;
using DOL.GS.Scripts;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Journeys over teleporters, horse routes and the recall stone. The party plans with only what
    /// every member can take (see <see cref="BotTravelOptions"/>), gathers at the teleporter or stable
    /// master, and everyone takes it the way a player would: whispering the teleporter, buying the
    /// ticket, using the stone. Then on to the next leg once the leader has landed.
    /// </summary>
    public sealed partial class BotParty
    {
        private static readonly Logging.Logger TravelLog = Logging.LoggerManager.Create(typeof(BotParty));

        private const int BoardRadius = 200;
        private const int BoardGatherRadius = 350;
        private const long BoardGatherMilliseconds = 45_000;
        private const int HorseBoardStaggerMilliseconds = 200;
        private const int LandedRadius = 1500;
        private const long FailedLinkMilliseconds = 10 * 60_000;
        private const long UnlockCheckMilliseconds = 5000;
        private const long HorseMountMilliseconds = 15_000;
        private const int StragglerDistance = LandedRadius * 2;

        private List<TravelLeg> _legs;
        private int _legIndex;
        private bool _legBoarded;
        private long _legStartedAt;
        private long _boardGatherSince = -1;
        private long _nextUnlockCheck;
        private readonly Dictionary<(TravelLegKind Kind, string Option, WorldPoint Board), long> _failedLinks = new();

        /// <summary>The journey being taken, for status reports.</summary>
        public string RouteInfo { get; private set; } = "on foot";

        private void PlanJourney(BotPlayer leader, WorldPoint here, WorldPoint goal, long now)
        {
            foreach (var failed in _failedLinks.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList())
                _failedLinks.Remove(failed);

            List<TravelLink> links = BotTravelOptions.For(_members, Realm);
            links.RemoveAll(IsFailed);
            TravelLink? recall = BotTravelOptions.Recall(_members, here);
            if (recall is TravelLink stone && IsFailed(stone))
                recall = null;

            _legs = BotTravelNetwork.Plan(here, goal, links, recall);
            _legIndex = 0;
            _legBoarded = false;
            _boardGatherSince = -1;
            RouteInfo = _legs == null ? "no route" : Describe(_legs);
            if (_legs is { Count: > 1 })
            {
                leader.Brain.Say($"Going by {RouteInfo}.");
                TravelLog.Info($"[autobot travel] {Id} {Realm} from {here.Region} {here.Position} to {goal.Region} {goal.Position}: {RouteInfo} ({links.Count} links, recall {(recall != null ? "ready" : "no")})");
            }

            bool IsFailed(TravelLink link) => _failedLinks.ContainsKey(LinkKey(link.Kind, link.Option, link.Board));
        }

        private static string Describe(List<TravelLeg> legs) => string.Join(", then ", legs.Select(leg => leg.Kind switch
        {
            TravelLegKind.Teleport => $"teleporter to {leg.Option}",
            TravelLegKind.Horse => $"horse ({leg.Landing.Name})",
            TravelLegKind.Recall => "recall stone",
            TravelLegKind.ZonePoint => $"the way into {leg.Landing.Name ?? "the next region"}",
            _ => "foot"
        }));

        /// <summary>One step of a teleport, ride or recall leg.</summary>
        private bool TakeLeg(BotBrain brain, BotPlayer leader, WorldPoint here, long elapsed, long now)
        {
            TravelLeg leg = _legs[_legIndex];

            // On horseback: the horses know the way.
            if (_members.Any(member => member.IsAlive && member.IsRiding))
            {
                PullInfo = $"riding to {leg.Landing.Name}";
                return true;
            }

            if (_legBoarded)
            {
                if (leader.CurrentRegionID == leg.Landing.Region && here.DistanceTo(leg.Landing) <= LandedRadius)
                {
                    BringStragglers(leader);
                    _legIndex++;
                    _legBoarded = false;
                    _boardGatherSince = -1;
                    _travelProgress.Reset();
                    return true;
                }
                if (now - _legStartedAt > LegTimeout(leg))
                {
                    FailLeg(leader, leg, now, "never landed");
                    return true;
                }
                // Nobody got on a horse: the sale was refused, so don't stand here for the whole ride.
                if (leg.Kind == TravelLegKind.Horse && now - _legStartedAt > HorseMountMilliseconds)
                {
                    FailLeg(leader, leg, now, "never mounted");
                    return true;
                }
                brain.Halt();
                return true;
            }

            if (leg.Kind != TravelLegKind.Recall && (here.Region != leg.Board.Region || here.DistanceTo(leg.Board) > BoardReach(leg)))
            {
                if (here.Region != leg.Board.Region)
                {
                    _routed = false;
                    return true;
                }
                // A dungeon door moves whoever steps in: gather short of it, then everyone goes through together.
                return Walk(brain, leader, leg.Board.Position, leg.Kind == TravelLegKind.ZonePoint ? BotDungeons.GatherDistance : BoardRadius / 2, elapsed, now);
            }

            brain.Halt();
            if (!BoardGathered(leader, now))
            {
                PullInfo = "gathering to travel";
                return true;
            }

            if (leg.Kind == TravelLegKind.Recall)
            {
                // The stone needs everyone standing still and out of combat.
                foreach (BotPlayer member in _members)
                    if (member.IsAlive)
                        member.Brain.Halt();
                if (_members.Any(member => member.IsAlive && (member.IsMoving || member.InCombat || member.IsCasting)))
                    return true;
            }

            if (!Board(leader, leg, out string why))
            {
                FailLeg(leader, leg, now, why);
                return true;
            }
            _legBoarded = true;
            _legStartedAt = now;
            // Those steps lead to where the leader no longer is; anyone left behind would pace them.
            _trail.Clear();
            return true;
        }

        /// <summary>The recall is the same link wherever the party stands.</summary>
        private static (TravelLegKind, string, WorldPoint) LinkKey(TravelLegKind kind, string option, WorldPoint board)
            => (kind, option, kind == TravelLegKind.Recall ? default : board);

        private static int BoardReach(TravelLeg leg) => leg.Kind == TravelLegKind.ZonePoint ? BotDungeons.BoardReach : BoardRadius;

        /// <summary>The door named <paramref name="name"/> nearest <paramref name="bot"/>, if one is close.</summary>
        private static NPCArea_ZonePoint DoorNear(GamePlayer bot, string name)
            => bot.GetNPCsInRadius(BotDungeons.BoardReach + 300).OfType<NPCArea_ZonePoint>()
                .Where(point => point.Name == name).OrderBy(point => bot.GetDistanceTo(point)).FirstOrDefault();

        private static long LegTimeout(TravelLeg leg) => leg.Kind switch
        {
            TravelLegKind.Horse => (long) (leg.Cost / BotTravelNetwork.WalkSpeed * 1500) + 30_000,
            TravelLegKind.Recall => 30_000,
            _ => 20_000
        };

        /// <summary>Members who missed the leg can't walk a horse route's distance: they rejoin at the landing.</summary>
        private void BringStragglers(BotPlayer leader)
        {
            foreach (BotPlayer member in _members)
            {
                if (member == leader || !member.IsAlive || member.IsRiding || member.InCombat
                    || member.ObjectState != GameObject.eObjectState.Active
                    || member.CurrentRegion == leader.CurrentRegion && member.IsWithinRadius(leader, StragglerDistance))
                    continue;
                member.MoveTo(leader.CurrentRegionID, leader.X, leader.Y, leader.Z, leader.Heading);
            }
        }

        private void FailLeg(BotPlayer leader, TravelLeg leg, long now, string why)
        {
            _failedLinks[LinkKey(leg.Kind, leg.Option, leg.Board)] = now + FailedLinkMilliseconds;
            TravelLog.Warn($"[autobot travel] {Id} {leg.Kind} {leg.Option} failed: {why}; planning again");
            BotLearning.Record(IncidentKind.Stall, this, leader, null, $"travel {leg.Kind} {leg.Option} failed: {why}");
            _routed = false;
        }

        /// <summary>Everyone alive within a few steps of the leader, or long enough waiting for them.</summary>
        private bool BoardGathered(BotPlayer leader, long now)
        {
            if (_members.All(member => !member.IsAlive || member == leader
                    || member.CurrentRegion == leader.CurrentRegion && member.IsWithinRadius(leader, BoardGatherRadius)))
            {
                _boardGatherSince = -1;
                return true;
            }
            if (_boardGatherSince < 0)
                _boardGatherSince = now;
            return now - _boardGatherSince > BoardGatherMilliseconds;
        }

        /// <summary>Every living member takes the leg, as a player would. False when it cannot be taken here.</summary>
        private bool Board(BotPlayer leader, TravelLeg leg, out string why)
        {
            why = null;
            BotPlayer[] boarding = _members.Where(member => member.IsAlive && member.CurrentRegion == leader.CurrentRegion).ToArray();
            switch (leg.Kind)
            {
                case TravelLegKind.Teleport:
                {
                    UnlockTeleporter porter = leader.GetNPCsInRadius(BoardRadius * 3).OfType<UnlockTeleporter>()
                        .OrderBy(npc => leader.GetDistanceTo(npc)).FirstOrDefault();
                    if (porter == null) { why = "no teleporter here"; return false; }
                    leader.Brain.Say($"Porting to {leg.Option}.");
                    foreach (BotPlayer member in boarding)
                    {
                        member.attackComponent.StopAttack();
                        member.TargetObject = porter;
                        porter.WhisperReceive(member, leg.Option);
                    }
                    return true;
                }
                case TravelLegKind.Horse:
                {
                    GameStableMaster master = leader.GetNPCsInRadius(BoardRadius * 3).OfType<GameStableMaster>()
                        .OrderBy(npc => leader.GetDistanceTo(npc)).FirstOrDefault();
                    MerchantRow row = master?.TradeItems?.GetAllMerchantData().FirstOrDefault(item => item?.DbItemTemplate?.Id_nb == leg.Option);
                    if (row?.DbMerchantItem == null) { why = master == null ? "no stable master here" : "ticket not sold here"; return false; }
                    int slot = row.DbMerchantItem.PageNumber * MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS + row.DbMerchantItem.SlotPosition;
                    leader.Brain.Say($"Riding to {leg.Landing.Name}.");
                    // One after another, as a group of players would, not all on the same tick.
                    int delay = 0;
                    foreach (BotPlayer member in boarding.OrderBy(member => member == leader ? 0 : 1))
                    {
                        member.attackComponent.StopAttack();
                        member.TargetObject = master;
                        if (delay == 0)
                            master.OnPlayerBuy(member, slot, 1);
                        else
                        {
                            BotPlayer rider = member;
                            new ECSGameTimer(rider, _ =>
                            {
                                if (rider.IsAlive && rider.ObjectState == GameObject.eObjectState.Active && !rider.IsRiding
                                    && rider.CurrentRegion == master.CurrentRegion && rider.IsWithinRadius(master, BoardRadius * 3))
                                    master.OnPlayerBuy(rider, slot, 1);
                                return 0;
                            }, delay);
                        }
                        delay += HorseBoardStaggerMilliseconds;
                    }
                    return true;
                }
                case TravelLegKind.ZonePoint:
                {
                    NPCArea_ZonePoint door = DoorNear(leader, leg.Option);
                    if (door == null) { why = "no door here"; return false; }
                    leader.Brain.Say($"In we go: {leg.Landing.Name}.");
                    foreach (BotPlayer member in boarding)
                    {
                        member.attackComponent.StopAttack();
                        door.OnEnterArea(member);
                    }
                    return true;
                }
                case TravelLegKind.Recall:
                {
                    leader.Brain.Say("Recalling to our bind stone.");
                    foreach (BotPlayer member in boarding)
                    {
                        DbInventoryItem stone = BotTravelOptions.ReadyStone(member);
                        if (stone == null) { why = $"{member.Name} has no ready stone"; return false; }
                        member.UseSlot(stone.SlotPosition, (int) eUseType.Use1);
                    }
                    return true;
                }
            }
            why = "not a leg to board";
            return false;
        }

        /// <summary>One bot takes a leg on its own, as a player would. False when it cannot be taken here.</summary>
        internal static bool BoardAlone(BotPlayer bot, TravelLeg leg, out string why)
        {
            why = null;
            bot.attackComponent.StopAttack();
            switch (leg.Kind)
            {
                case TravelLegKind.Teleport:
                {
                    UnlockTeleporter porter = bot.GetNPCsInRadius(BoardRadius * 3).OfType<UnlockTeleporter>()
                        .OrderBy(npc => bot.GetDistanceTo(npc)).FirstOrDefault();
                    if (porter == null) { why = "no teleporter here"; return false; }
                    bot.TargetObject = porter;
                    porter.WhisperReceive(bot, leg.Option);
                    return true;
                }
                case TravelLegKind.Horse:
                {
                    GameStableMaster master = bot.GetNPCsInRadius(BoardRadius * 3).OfType<GameStableMaster>()
                        .OrderBy(npc => bot.GetDistanceTo(npc)).FirstOrDefault();
                    MerchantRow row = master?.TradeItems?.GetAllMerchantData().FirstOrDefault(item => item?.DbItemTemplate?.Id_nb == leg.Option);
                    if (row?.DbMerchantItem == null) { why = master == null ? "no stable master here" : "ticket not sold here"; return false; }
                    bot.TargetObject = master;
                    master.OnPlayerBuy(bot, row.DbMerchantItem.PageNumber * MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS + row.DbMerchantItem.SlotPosition, 1);
                    return true;
                }
                case TravelLegKind.ZonePoint:
                {
                    NPCArea_ZonePoint door = DoorNear(bot, leg.Option);
                    if (door == null) { why = "no door here"; return false; }
                    door.OnEnterArea(bot);
                    return true;
                }
                case TravelLegKind.Recall:
                {
                    DbInventoryItem stone = BotTravelOptions.ReadyStone(bot);
                    if (stone == null) { why = "no ready stone"; return false; }
                    bot.UseSlot(stone.SlotPosition, (int) eUseType.Use1);
                    return true;
                }
            }
            why = "not a leg to board";
            return false;
        }

        internal static bool Landed(BotPlayer bot, TravelLeg leg)
            => bot.CurrentRegionID == leg.Landing.Region
               && new WorldPoint(bot.CurrentRegionID, new Vector3(bot.X, bot.Y, bot.Z)).DistanceTo(leg.Landing) <= LandedRadius;

        internal static long LegTimeoutFor(TravelLeg leg) => LegTimeout(leg);

        /// <summary>Teleporters unlock for players who walk up to them; bots passing by unlock them too.</summary>
        private void UnlockPassedTeleporters(long now)
        {
            if (now < _nextUnlockCheck || !ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
                return;
            _nextUnlockCheck = now + UnlockCheckMilliseconds;
            foreach (BotPlayer member in _members)
                if (member.IsAlive && member.ObjectState == GameObject.eObjectState.Active)
                    UnlockTeleporter.UnlockNearestStartupLocation(member, WorldMgr.INTERACT_DISTANCE * 2);
        }

        /// <summary>Bound where the party trains, as players bind in town, so the recall stone brings everyone back together.</summary>
        internal void BindInTown(BotPlayer leader)
        {
            if (!leader.CurrentAreas.OfType<Area.BindArea>().Any())
                return;
            foreach (BotPlayer member in _members)
            {
                if (!member.IsAlive || member.CurrentRegion != leader.CurrentRegion || !member.IsWithinRadius(leader, BoardGatherRadius * 2))
                    continue;
                // Every player can have one from their capital's clerk for nothing.
                if (member.Inventory.CountItemTemplate(BotTravelOptions.RecallStoneId, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == 0
                    && GameServer.Database.FindObjectByKey<DbItemTemplate>(BotTravelOptions.RecallStoneId) is DbItemTemplate stone)
                    member.Inventory.AddTemplate(GameInventoryItem.Create(stone), 1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (member.BindRegion != member.CurrentRegionID || Vector2.Distance(new(member.BindXpos, member.BindYpos), new(member.X, member.Y)) > BotTravelOptions.BindSpread / 2)
                    member.Bind();
            }
        }
    }
}
