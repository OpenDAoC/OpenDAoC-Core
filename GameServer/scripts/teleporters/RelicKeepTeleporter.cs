using System;
using System.Collections.Generic;
using System.Text;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    public class RelicKeepTeleporter : GameNPC
    {
        /// <summary>
        /// Where each home keep is landed at, keyed by the keep's own id. The hand placed spots sit
        /// a few hundred units off the keep itself; the rest are the keep's own position, which is
        /// what the frontier release already drops a player at.
        /// </summary>
        private static readonly Dictionary<int, GameLocation> KeepLocations = new()
        {
            [50] = new GameLocation("Caer Benowyc", 239, 652772, 345115, 4696, 31),
            [52] = new GameLocation("Caer Erasleigh", 239, 620234, 370246, 4768, 2430),
            [53] = new GameLocation("Caer Boldiam", 239, 622384, 408551, 4208, 2301),
            [54] = new GameLocation("Caer Sursbrooke", 239, 581836, 365566, 4728, 3846),
            [51] = new GameLocation("Caer Berkstead", 239, 585113, 389951, 4744, 124),
            [55] = new GameLocation("Caer Hurbury", 239, 547402, 337351, 3808, 666),
            [56] = new GameLocation("Caer Renaris", 239, 580092, 429526, 3304, 2149),
            [75] = new GameLocation("Bledmeer Faste", 240, 648140, 582796, 7008, 3105),
            [76] = new GameLocation("Nottmoor Faste", 240, 677607, 627153, 4712, 4015),
            [78] = new GameLocation("Blendrake Faste", 240, 702063, 628568, 3808, 2940),
            [77] = new GameLocation("Hlidskialf Faste", 240, 679612, 654727, 4408, 3702),
            [79] = new GameLocation("Glenlock Faste", 240, 707549, 657959, 4304, 1198),
            [80] = new GameLocation("Fensalir Faste", 240, 739114, 656701, 6496, 153),
            [81] = new GameLocation("Arvakr Faste", 240, 697263, 681179, 6211, 2776),
            [100] = new GameLocation("Dun Crauchon", 241, 426775, 319183, 4328, 2042),
            [101] = new GameLocation("Dun Crimthain", 241, 436678, 367420, 3184, 64),
            [102] = new GameLocation("Dun Bolg", 241, 403256, 367772, 3872, 542),
            [103] = new GameLocation("Dun nGed", 241, 396934, 398866, 3472, 3319),
            [104] = new GameLocation("Dun da Behnn", 241, 432884, 403024, 4296, 856),
            [105] = new GameLocation("Dun Scathaig", 241, 415232, 441996, 1923, 4060),
            [106] = new GameLocation("Dun Ailinne", 241, 369379, 395637, 3696, 2320)
        };

        private const string ReinforceCommand = "reinforce";
        private const string GroupReinforceCommand = "group reinforce";
        private const string NoKeepMessage = "Our frontier keeps are all under attack or lost. I cannot send you to the front right now.";

        public override bool Interact(GamePlayer player)
        {
            if (player == null)
                return false;

            if (GameRelic.IsPlayerCarryingRelic(player))
            {
                SayTo(player, "I cannot send you to the front while you carry a relic!");
                return false;
            }

            if (player.Realm != Realm && player.Client.Account.PrivLevel == 1)
                return false;

            if (!base.Interact(player))
                return false;

            TurnTo(player, 600);

            AbstractGameKeep keep = GetPortableKeep(player.Realm);

            if (keep == null)
            {
                SayTo(player, NoKeepMessage);
                return true;
            }

            SayTo(player, $"Our forces are currently reinforcing {keep.Name}. Whisper [{ReinforceCommand}] to me and I will send you to join them.");

            List<AbstractGameKeep> fallbacks = GetFallbackKeeps(player, keep);

            if (fallbacks.Count > 0)
                SayTo(player, $"Your standing also opens the keeps behind the front to you. Whisper one of {DescribeKeeps(fallbacks)} and I will send you there instead.");

            if (player.Group != null && player.Group.Leader == player)
                SayTo(player, $"You lead a group. Whisper [{GroupReinforceCommand}] to me and I will send those of your companions who stand here with you.");

            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (source is not GamePlayer player)
                return false;

            if (GameRelic.IsPlayerCarryingRelic(player))
                return false;

            if (player.Realm != Realm && player.Client.Account.PrivLevel == 1)
                return false;

            string whisper = text.Trim();

            if (whisper.StartsWith(GroupReinforceCommand, StringComparison.OrdinalIgnoreCase))
            {
                // A named keep after the command sends the group there instead of to the front.
                string groupKeepName = whisper[GroupReinforceCommand.Length..].Trim();
                return SendGroup(player, groupKeepName);
            }

            if (whisper.Equals(ReinforceCommand, StringComparison.OrdinalIgnoreCase))
                return SendOne(player, keepName: null);

            // Anything else is only a keep name for someone whose standing opens the choice.
            return TryGetFallbackKeep(player, whisper, out _) && SendOne(player, whisper);
        }

        private bool SendOne(GamePlayer player, string keepName)
        {
            if (!TryGetDestination(player, keepName, out GameLocation destination, out string failure))
            {
                SayTo(player, failure);
                return true;
            }

            player.MoveTo(destination);
            return true;
        }

        private bool SendGroup(GamePlayer player, string keepName)
        {
            if (player.Group == null || player.Group.Leader != player)
            {
                SayTo(player, "Only a group leader may send their companions to the front.");
                return true;
            }

            if (!TryGetDestination(player, keepName, out GameLocation destination, out string failure))
            {
                SayTo(player, failure);
                return true;
            }

            foreach (GamePlayer member in player.Group.GetPlayersInTheGroup())
            {
                if (member == null)
                    continue;

                if (GameRelic.IsPlayerCarryingRelic(member))
                    continue;

                if (member.Realm != Realm && member.Client.Account.PrivLevel == 1)
                    continue;

                if (!IsWithinRadius(member, RelicMgr.RelicTempleLordLinkRadius))
                    continue;

                member.MoveTo(destination);
            }

            return true;
        }

        /// <summary>
        /// Where the whisper leads: the keep the leader named when their standing opens it, or the
        /// front otherwise. A keep named by somebody without the standing is simply not theirs to
        /// pick, so they are sent to the front like anyone else.
        /// </summary>
        private bool TryGetDestination(GamePlayer player, string keepName, out GameLocation destination, out string failure)
        {
            destination = null;
            failure = NoKeepMessage;

            if (!string.IsNullOrEmpty(keepName) && TryGetFallbackKeep(player, keepName, out AbstractGameKeep named))
                return KeepLocations.TryGetValue(named.KeepID, out destination);

            destination = GetDestination(player.Realm);
            return destination != null;
        }

        /// <summary>
        /// The keeps behind the front this player may fall back to instead, which is nothing at all
        /// without the Frontier Mobility standing bonus.
        /// </summary>
        private static List<AbstractGameKeep> GetFallbackKeeps(GamePlayer player, AbstractGameKeep front)
        {
            List<AbstractGameKeep> fallbacks = new();

            if (!FrontierMobilityPolicy.HasBonus(player))
                return fallbacks;

            foreach (AbstractGameKeep keep in ExposedKeepService.Instance.GetShelteredKeeps(player.Realm))
            {
                if (front != null && keep.KeepID == front.KeepID)
                    continue;

                if (KeepLocations.ContainsKey(keep.KeepID))
                    fallbacks.Add(keep);
            }

            return fallbacks;
        }

        private static bool TryGetFallbackKeep(GamePlayer player, string keepName, out AbstractGameKeep keep)
        {
            keep = null;

            if (string.IsNullOrWhiteSpace(keepName))
                return false;

            foreach (AbstractGameKeep candidate in GetFallbackKeeps(player, GetPortableKeep(player.Realm)))
            {
                if (candidate.Name.Equals(keepName, StringComparison.OrdinalIgnoreCase))
                {
                    keep = candidate;
                    return true;
                }
            }

            return false;
        }

        private static string DescribeKeeps(List<AbstractGameKeep> keeps)
        {
            StringBuilder builder = new();

            for (int index = 0; index < keeps.Count; index++)
            {
                if (index > 0)
                    builder.Append(index == keeps.Count - 1 ? " or " : ", ");

                builder.Append('[').Append(keeps[index].Name).Append(']');
            }

            return builder.ToString();
        }

        /// <summary>The keep to reinforce, or null when there is none or none this teleporter can land at.</summary>
        private static AbstractGameKeep GetPortableKeep(eRealm realm)
        {
            AbstractGameKeep keep = ExposedKeepService.Instance.GetPortableHomeKeep(realm);
            return keep != null && KeepLocations.ContainsKey(keep.KeepID) ? keep : null;
        }

        private static GameLocation GetDestination(eRealm realm)
        {
            AbstractGameKeep keep = ExposedKeepService.Instance.GetPortableHomeKeep(realm);
            return keep != null && KeepLocations.TryGetValue(keep.KeepID, out GameLocation destination)
                ? destination
                : null;
        }
    }
}
