using System.Collections.Generic;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    public class RelicKeepTeleporter : GameNPC
    {
        private static readonly Dictionary<int, GameLocation> KeepLocations = new()
        {
            [50] = new GameLocation("Caer Benowyc", 239, 652772, 345115, 4696, 31),
            [52] = new GameLocation("Caer Erasleigh", 239, 630234, 370246, 4768, 2430),
            [53] = new GameLocation("Caer Boldiam", 239, 622384, 408551, 4208, 2301),
            [54] = new GameLocation("Caer Sursbrooke", 239, 581836, 365566, 4728, 3846),
            [51] = new GameLocation("Caer Berkstead", 239, 585113, 389951, 4744, 124),
            [75] = new GameLocation("Bledmeer Faste", 240, 648140, 582796, 7008, 3105),
            [76] = new GameLocation("Nottmoor Faste", 240, 677607, 627153, 4712, 4015),
            [78] = new GameLocation("Blendrake Faste", 240, 702063, 628568, 3808, 2940),
            [77] = new GameLocation("Hlidskialf Faste", 240, 679612, 654727, 4408, 3702),
            [79] = new GameLocation("Glenlock Faste", 240, 707549, 657959, 4304, 1198),
            [100] = new GameLocation("Dun Crauchon", 241, 426775, 319183, 4328, 2042),
            [101] = new GameLocation("Dun Crimthainn", 241, 436678, 367420, 3184, 64),
            [109] = new GameLocation("Dun Bolg", 241, 403256, 367772, 3872, 542),
            [104] = new GameLocation("Dun da Behnn", 241, 432884, 403024, 4296, 856),
            [110] = new GameLocation("Dun na nGed", 241, 396934, 398866, 3472, 3319)
        };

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

            AbstractGameKeep keep = GetPortableKeep(ExposedKeepService.GetStructureHealthPercent(player), player.Realm);

            if (keep == null)
            {
                SayTo(player, "Our frontier keeps are all under attack or lost. I cannot send you to the front right now.");
                return true;
            }

            SayTo(player, $"Our forces are currently reinforcing {keep.Name}. Whisper [reinforce] to me and I will send you to join them.");

            if (player.Group != null && player.Group.Leader == player)
                SayTo(player, "You lead a group. Whisper [group reinforce] to me and I will send those of your companions who stand here with you.");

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

            if (text.ToLower() == "group reinforce")
            {
                if (player.Group == null || player.Group.Leader != player)
                {
                    SayTo(player, "Only a group leader may send their companions to the front.");
                    return true;
                }

                List<GamePlayer> travellers = new();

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

                    travellers.Add(member);
                }

                // The group travels on its best standing, so one holder carries the rest to a keep
                // they could not have reached alone and nobody is left behind at a second keep.
                GameLocation groupDestination = GetDestination(ExposedKeepService.GetStructureHealthPercent(travellers), player.Realm);

                if (groupDestination == null)
                {
                    SayTo(player, "Our frontier keeps are all under attack or lost. I cannot send you to the front right now.");
                    return true;
                }

                for (int index = 0; index < travellers.Count; index++)
                    travellers[index].MoveTo(groupDestination);

                return true;
            }

            if (text.ToLower() != "reinforce")
                return false;

            GameLocation destination = GetDestination(ExposedKeepService.GetStructureHealthPercent(player), player.Realm);

            if (destination == null)
            {
                SayTo(player, "Our frontier keeps are all under attack or lost. I cannot send you to the front right now.");
                return true;
            }

            player.MoveTo(destination);
            return true;
        }

        /// <summary>The keep to reinforce, or null when there is none or none this teleporter can land at.</summary>
        private static AbstractGameKeep GetPortableKeep(int structureHealthPercent, eRealm realm)
        {
            AbstractGameKeep keep = ExposedKeepService.Instance.GetPortableHomeKeep(realm, structureHealthPercent);
            return keep != null && KeepLocations.ContainsKey(keep.KeepID) ? keep : null;
        }

        private static GameLocation GetDestination(int structureHealthPercent, eRealm realm)
        {
            AbstractGameKeep keep = ExposedKeepService.Instance.GetPortableHomeKeep(realm, structureHealthPercent);
            return keep != null && KeepLocations.TryGetValue(keep.KeepID, out GameLocation destination)
                ? destination
                : null;
        }
    }
}
