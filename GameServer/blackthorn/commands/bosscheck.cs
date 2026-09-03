using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&bosscheck",
        ePrivLevel.Player,
        "Report whether the world bosses your realm standing lets you watch are alive.",
        "/bosscheck - report every boss your standing has opened",
        "/bosscheck dragon - your realm's dragon",
        "/bosscheck df - the Darkness Falls bosses",
        "/bosscheck sh - the Summoner's Hall boss")]
    public class BossCheckCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        /// <summary>The step of the Boss Check bonus that opens each group of bosses.</summary>
        private const int DRAGON_TIER = 1;
        private const int DARKNESS_FALLS_TIER = 2;
        private const int SUMMONERS_HALL_TIER = 3;

        /// <summary>
        /// How long to wait before walking the world again for a boss that could not be found, or
        /// whose cached NPC has since been deleted. Resolving visits every NPC in the world, so a
        /// boss that is simply not placed must not make the command repeat that walk every time.
        /// </summary>
        private const int RESCAN_INTERVAL_MS = 60000;

        /// <summary>
        /// A boss the command reports on: the name the player is shown, the step of the bonus that
        /// opens it, and the realm it belongs to. <see cref="eRealm.None"/> means every realm sees
        /// it; each dragon is shown only to its own realm.
        /// </summary>
        private readonly struct BossWatch
        {
            public BossWatch(string name, Type type, int tier, eRealm realm)
            {
                Name = name;
                Type = type;
                Tier = tier;
                Realm = realm;
            }

            public string Name { get; }
            public Type Type { get; }
            public int Tier { get; }
            public eRealm Realm { get; }
        }

        private static readonly BossWatch[] BOSSES =
        [
            new BossWatch("Golestandt", typeof(AlbGolestandt), DRAGON_TIER, eRealm.Albion),
            new BossWatch("Gjalpinulva", typeof(MidGjalpinulva), DRAGON_TIER, eRealm.Midgard),
            new BossWatch("Cuuldurach the Glimmer King", typeof(HibCuuldurach), DRAGON_TIER, eRealm.Hibernia),
            new BossWatch("Legion", typeof(DOL.GS.Scripts.Legion), DARKNESS_FALLS_TIER, eRealm.None),
            new BossWatch("High Lord Baelerdoth", typeof(HighLordBaelerdoth), DARKNESS_FALLS_TIER, eRealm.None),
            new BossWatch("Grand Summoner Govannon", typeof(GrandSummonerGovannon), SUMMONERS_HALL_TIER, eRealm.None)
        ];

        /// <summary>Boss type to its slot in <see cref="BOSSES"/>, so a walk costs one lookup per NPC.</summary>
        private static readonly Dictionary<Type, int> BOSS_INDEX_BY_TYPE = BuildIndex();

        /// <summary>
        /// The NPC behind each entry in <see cref="BOSSES"/>, or null while unresolved. A boss keeps
        /// the same GameNPC instance across death and respawn, so a reference stays good once found.
        /// </summary>
        private static readonly GameNPC[] RESOLVED = new GameNPC[BOSSES.Length];

        private static readonly System.Threading.Lock _resolveLock = new();
        private static long _nextScanTime;

        private static Dictionary<Type, int> BuildIndex()
        {
            Dictionary<Type, int> index = new(BOSSES.Length);

            for (int i = 0; i < BOSSES.Length; i++)
                index[BOSSES[i].Type] = i;

            return index;
        }

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (IsSpammingCommand(client.Player, "bosscheck"))
                return;

            int tier = RealmStandingBonusMgr.GetBonusTier(player: client.Player, bonus: EStandingBonus.BossCheck);

            if (tier <= 0)
            {
                Send(client, "You have no sense of where the great beasts of the world are. Perhaps with enough realm standing you would gain such knowledge.");
                return;
            }

            int requestedTier = 0;

            if (args.Length > 1)
            {
                if (!TryParseGroup(args[1], out requestedTier))
                {
                    Send(client, "Usage: /bosscheck [dragon | df | sh]");
                    return;
                }

                if (tier < requestedTier)
                {
                    Send(client, $"Your standing does not reach that far yet. Boss Check opens {DescribeGroup(requestedTier)} at rank {GetGroupRank(requestedTier)}.");
                    return;
                }
            }

            Resolve();
            Report(client, tier, requestedTier);
        }

        /// <summary>
        /// Sends one line per boss the player may see. A <paramref name="requestedTier"/> of 0 reports
        /// every group the player's step has opened, otherwise only that group.
        /// </summary>
        private static void Report(GameClient client, int tier, int requestedTier)
        {
            eRealm realm = client.Player.Realm;

            for (int i = 0; i < BOSSES.Length; i++)
            {
                BossWatch boss = BOSSES[i];

                if (boss.Tier > tier)
                    continue;

                if (requestedTier != 0 && boss.Tier != requestedTier)
                    continue;

                if (boss.Realm != eRealm.None && boss.Realm != realm)
                    continue;

                GameNPC npc = RESOLVED[i];
                string state;

                if (npc == null)
                    state = "Unknown";
                else
                    // IsAlive already reports a mob waiting on its respawn timer as not alive.
                    state = npc.IsAlive ? "Alive" : "Dead";

                Send(client, $"{boss.Name}: {state}");
            }
        }

        /// <summary>
        /// Finds the NPC behind every entry that is not already cached. NpcMgr keeps a boss in its NPC
        /// list while it is dead and waiting to respawn, so one walk finds every boss whatever state
        /// the world is in. The walk is skipped entirely once everything is resolved and still placed.
        /// </summary>
        private static void Resolve()
        {
            if (!NeedsScan())
                return;

            lock (_resolveLock)
            {
                if (!NeedsScan())
                    return;

                List<GameNPC> npcs = NpcMgr.GetNPCs();

                for (int i = 0; i < npcs.Count; i++)
                {
                    GameNPC npc = npcs[i];

                    if (BOSS_INDEX_BY_TYPE.TryGetValue(npc.GetType(), out int index))
                        RESOLVED[index] = npc;
                }

                _nextScanTime = GameLoop.GameLoopTime + RESCAN_INTERVAL_MS;
            }
        }

        /// <summary>
        /// True when a boss is still missing, or a cached NPC has been deleted from the world by a
        /// reload, and the retry interval has passed.
        /// </summary>
        private static bool NeedsScan()
        {
            bool missing = false;

            for (int i = 0; i < RESOLVED.Length; i++)
            {
                GameNPC npc = RESOLVED[i];

                if (npc == null || npc.ObjectState == GameObject.eObjectState.Deleted)
                {
                    missing = true;
                    break;
                }
            }

            return missing && GameLoop.GameLoopTime >= _nextScanTime;
        }

        private static bool TryParseGroup(string argument, out int tier)
        {
            if (argument.Equals("dragon", StringComparison.OrdinalIgnoreCase))
                tier = DRAGON_TIER;
            else if (argument.Equals("df", StringComparison.OrdinalIgnoreCase))
                tier = DARKNESS_FALLS_TIER;
            else if (argument.Equals("sh", StringComparison.OrdinalIgnoreCase))
                tier = SUMMONERS_HALL_TIER;
            else
            {
                tier = 0;
                return false;
            }

            return true;
        }

        private static string DescribeGroup(int tier)
        {
            return tier switch
            {
                DARKNESS_FALLS_TIER => "Darkness Falls",
                SUMMONERS_HALL_TIER => "Summoner's Hall",
                _ => "the realm dragons"
            };
        }

        private static int GetGroupRank(int tier)
        {
            return tier switch
            {
                DARKNESS_FALLS_TIER => 6,
                SUMMONERS_HALL_TIER => 8,
                _ => 4
            };
        }

        private static void Send(GameClient client, string message)
        {
            client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
