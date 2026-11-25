using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Monster bodies (<see cref="MonsterCorpse"/>), dug as players dig them. When a monster dies near
    /// an autonomous bot that has not discovered its species, the bot may claim the body (at
    /// <see cref="Properties.AUTOBOT_DIG_CORPSE_CHANCE"/>). Once its party is out of the fight it walks
    /// over and digs through the real /dig (<see cref="Commands.DigCommandHandler.StartDig"/>): the same
    /// kneel and three seconds, the species goes into its bestiary and the body sinks for it. It gives
    /// up after a short while, and never wanders off from its leader to do it.
    /// </summary>
    public sealed partial class BotParty
    {
        /// <summary>How long a body left only for a bot to dig stays on the ground.</summary>
        public const int BotOnlyBodyMilliseconds = 30_000;
        /// <summary>Only bodies this close to the bot when the monster dies: no long detours.</summary>
        internal const int DigClaimRadius = 900;
        /// <summary>The leader must stay this close to the body, or the follower digging it lets it go.</summary>
        internal const int DigLeashRadius = 1500;
        /// <summary>From the kill to the start of the dig, fights included; after that the bot lets it go.</summary>
        internal const int DigGiveUpMilliseconds = 15_000;
        /// <summary>The dig itself (DigCommandHandler: three seconds), with room to spare.</summary>
        internal const int DigFinishMilliseconds = 6_000;
        /// <summary>How close the bot kneels by the body (DigCommandHandler reaches 500).</summary>
        private const int DigStandDistance = 120;

        private sealed class BodyDig
        {
            internal BotPlayer Bot;
            internal MonsterCorpse Body;
            internal long ClaimedAt;
            internal long StartedAt = -1;
        }

        private BodyDig _bodyDig;

        /// <summary>Bodies the party's bots have dug, and how many were new species, for /autobot info.</summary>
        public int BodiesDug { get; private set; }
        public int SpeciesDiscovered { get; private set; }

        private static int _totalDug;
        private static int _totalDiscovered;
        private static int _totalAbandoned;
        private static readonly Queue<string> RecentDigs = new();
        private const int RecentDigsKept = 20;

        /// <summary>Server-wide: bodies dug by bots, of which new species, and claims given up.</summary>
        public static (int Dug, int Discovered, int Abandoned) DigTotals => (_totalDug, _totalDiscovered, _totalAbandoned);

        /// <summary>The last few digs and claims given up, newest last (for /autobot and test seeds).</summary>
        public static string[] RecentDigLog()
        {
            lock (RecentDigs)
                return RecentDigs.ToArray();
        }

        private static void NoteDig(string line)
        {
            lock (RecentDigs)
            {
                RecentDigs.Enqueue($"{DateTime.Now:HH:mm:ss} {line}");
                while (RecentDigs.Count > RecentDigsKept)
                    RecentDigs.Dequeue();
            }
            if (log.IsDebugEnabled)
                log.Debug($"[AutoBotDig] {line}");
        }

        /// <summary>One roll per kill: whether any bot near it may dig its body.</summary>
        public static bool RollToDig()
        {
            int chance = Properties.AUTOBOT_DIG_CORPSE_CHANCE;
            return chance > 0 && (chance >= 100 || Util.Chance(chance));
        }

        /// <summary>
        /// The activities in which a bot may stop for a body: in the field, at camp or on the road (a body
        /// left by a fight on the way is dug as players do, within the leash). Not in town, in a Time
        /// Trial or while the party is dead.
        /// </summary>
        internal static bool ActivityAllowsDigging(BotActivity activity) =>
            activity is BotActivity.Hunting or BotActivity.Resting or BotActivity.Questing or BotActivity.ChoosingSpot
                or BotActivity.TravellingToSpot or BotActivity.TravellingToTown or BotActivity.Wandering;

        /// <summary>
        /// Whether a bot may claim a body: its party has a moment for it and digs one at a time, the bot
        /// is alive and close, and the species is new to it.
        /// </summary>
        internal static bool MayClaim(BotActivity activity, bool paused, bool alreadyDigging, bool alive, float distance, bool discovered) =>
            !paused && !alreadyDigging && alive && !discovered && ActivityAllowsDigging(activity) && distance <= DigClaimRadius;

        /// <summary>Why a claimed body is let go, or null to keep at it.</summary>
        internal static string WhyGiveUp(long sinceClaim, long sinceStart, bool bodyThere, bool alive, bool sameRegion,
            float leaderDistance, bool paused, BotActivity activity)
        {
            if (sinceStart >= 0)
                return sinceStart > DigFinishMilliseconds ? "dig never finished" : null;
            if (!alive)
                return "died";
            if (!bodyThere || !sameRegion)
                return "body gone";
            if (paused)
                return "party paused";
            if (!ActivityAllowsDigging(activity))
                return $"party moved on ({activity})";
            if (leaderDistance > DigLeashRadius)
                return "leader moved on";
            if (sinceClaim > DigGiveUpMilliseconds)
                return "took too long";
            return null;
        }

        /// <summary>Called as the monster dies, before its body exists: whether this bot would dig it.</summary>
        internal bool WouldDig(BotPlayer bot, GameNPC npc) =>
            !IsDedicatedCrafter && MayClaim(Planner.Activity, Paused, LiveDig(GameLoop.GameLoopTime) != null, bot.IsAlive && bot.ObjectState == GameObject.eObjectState.Active,
                bot.CurrentRegion == npc.CurrentRegion ? Vector2.Distance(new(bot.X, bot.Y), new(npc.X, npc.Y)) : float.MaxValue,
                Services.Bestiary.HasDiscovered(bot, npc.Name)) && Services.Bestiary.CanDiscover(bot);

        /// <summary>The body exists now: this bot goes to dig it when the party is out of the fight.</summary>
        internal void ClaimBody(BotPlayer bot, MonsterCorpse body)
        {
            // Monsters die on the game loop's worker threads: the first claim wins. A claim left behind
            // (its bot died, or stopped thinking before giving it up) is replaced.
            long now = GameLoop.GameLoopTime;
            BodyDig current = _bodyDig;
            if (current == null || LiveDig(now) == null)
                Interlocked.CompareExchange(ref _bodyDig, new BodyDig { Bot = bot, Body = body, ClaimedAt = now }, current);
        }

        /// <summary>The claim in hand, unless it is older than any dig can take.</summary>
        private BodyDig LiveDig(long now)
        {
            BodyDig dig = _bodyDig;
            return dig != null && now - dig.ClaimedAt <= DigGiveUpMilliseconds + DigFinishMilliseconds ? dig : null;
        }

        /// <summary>
        /// A member's turn while it has a body to dig: walk to it once the party is safe, kneel and dig.
        /// True while the dig drives the bot; false to let it think as usual (fights first).
        /// </summary>
        internal bool CorpseDigMovement(BotPlayer member, BotBrain brain, long elapsed, long now)
        {
            BodyDig dig = _bodyDig;
            if (dig == null || dig.Bot != member)
                return false;

            MonsterCorpse body = dig.Body;
            BotPlayer leader = Leader;
            float leaderDistance = leader == null || leader == member || leader.CurrentRegion != body.CurrentRegion
                ? 0
                : Vector2.Distance(new(leader.X, leader.Y), new(body.X, body.Y));
            string giveUp = WhyGiveUp(now - dig.ClaimedAt, dig.StartedAt < 0 ? -1 : now - dig.StartedAt,
                body.ObjectState == GameObject.eObjectState.Active && !body.WasDugBy(member), member.IsAlive,
                member.CurrentRegion == body.CurrentRegion, leaderDistance, Paused, Planner.Activity);
            if (giveUp != null)
            {
                EndDig(dig);
                if (dig.StartedAt < 0)
                {
                    Interlocked.Increment(ref _totalAbandoned);
                    NoteDig($"{member.Name} left the body of {body.Name}: {giveUp}");
                }
                return false;
            }

            if (dig.StartedAt >= 0)
            {
                // Kneeling over it: stay put until DigCommandHandler's timer ends (OnBodyDug).
                brain.Halt();
                return true;
            }

            // Safe first: no one fighting and nothing coming for the party.
            if (AnyFighting || UnderAttack(leader ?? member))
                return false;

            if (!member.IsWithinRadius(body, DigStandDistance))
            {
                member.Sit(false);
                brain.WalkTo(new Vector3(body.X, body.Y, body.Z), DigStandDistance - 40, elapsed);
                return true;
            }

            brain.Halt();
            dig.StartedAt = now;
            if (!body.Interact(member))
            {
                EndDig(dig);
                return false;
            }
            return true;
        }

        private void EndDig(BodyDig dig) => Interlocked.CompareExchange(ref _bodyDig, null, dig);

        /// <summary>
        /// DigCommandHandler finished a bot's dig. A new species gets a cheer that nearby players see,
        /// and now and then a word about it; nothing more.
        /// </summary>
        internal void OnBodyDug(BotPlayer bot, MonsterCorpse body, bool discovered)
        {
            BodyDig dig = _bodyDig;
            if (dig != null && dig.Bot == bot)
                EndDig(dig);

            BodiesDug++;
            Interlocked.Increment(ref _totalDug);
            if (discovered)
            {
                SpeciesDiscovered++;
                Interlocked.Increment(ref _totalDiscovered);
            }
            NoteDig($"{bot.Name} dug the body of {body.Name} in {bot.CurrentZone?.Description ?? "?"}{(discovered ? " (new species)" : "")}");

            if (!discovered)
                return;

            bot.Emote(eEmote.Cheer);
            if (Util.Chance(DiscoveryRemarkChance))
                Remark(bot, DiscoveryRemark(body.Name, Util.Random(DiscoveryRemarks.Length - 1)));
        }

        internal const int DiscoveryRemarkChance = 25;

        private static readonly string[] DiscoveryRemarks =
        {
            "Never seen a {0} up close before.",
            "So that's what a {0} looks like underneath. Into the bestiary it goes.",
            "One more for the bestiary: {0}.",
            "Huh. Noting that one down. {0}."
        };

        internal static string DiscoveryRemark(string species, int index) =>
            string.Format(DiscoveryRemarks[Math.Clamp(index, 0, DiscoveryRemarks.Length - 1)], species);

        /// <summary>Said aloud to real players in earshot, and to the group, without the say events NPCs listen for.</summary>
        private static void Remark(BotPlayer bot, string text)
        {
            bot.Brain?.Say(text);
            foreach (GamePlayer player in bot.GetPlayersInRadius(WorldMgr.SAY_DISTANCE))
            {
                if (player is not FakePlayer && player.Group != bot.Group)
                    player.Out.SendMessage($"{bot.Name} says, \"{text}\"", eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            }
        }

        private void AppendDigDiagnostics(List<string> lines)
        {
            BodyDig dig = _bodyDig;
            if (BodiesDug > 0 || dig != null)
                lines.Add($"Bodies dug: {BodiesDug} ({SpeciesDiscovered} new species){(dig != null ? $"; {dig.Bot.Name} {(dig.StartedAt >= 0 ? "digging" : "going to dig")} {dig.Body.Name}" : "")}");
        }
    }
}
