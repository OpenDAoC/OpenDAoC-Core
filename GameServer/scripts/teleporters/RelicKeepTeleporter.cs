using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    public class RelicKeepTeleporter : GameNPC
    {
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

            string locationName;
            bool portalActive;

            switch (player.Realm)
            {
                case eRealm.Albion:
                    portalActive = FrontierPortalService.AlbPrimaryActive || FrontierPortalService.AlbSecondaryActive;
                    locationName = FrontierPortalService.AlbPrimaryActive ? "Hadrian's Wall" : "Pennine Mountains";
                    break;
                case eRealm.Midgard:
                    portalActive = FrontierPortalService.MidPrimaryActive || FrontierPortalService.MidSecondaryActive;
                    locationName = FrontierPortalService.MidPrimaryActive ? "Odin's Gate" : "Jamtland Mountains";
                    break;
                case eRealm.Hibernia:
                    portalActive = FrontierPortalService.HibPrimaryActive || FrontierPortalService.HibSecondaryActive;
                    locationName = FrontierPortalService.HibPrimaryActive ? "Emain Macha" : "Breifine";
                    break;
                default:
                    return false;
            }

            if (!portalActive)
            {
                SayTo(player, "Our frontier portals are currently unavailable. The enemy presence is too strong.");
                return true;
            }

            SayTo(player, $"Our forces are currently reinforcing {locationName}. Whisper [reinforce] to me and I will send you to join them.");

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

                    GameLocation memberDestination = GetDestination(member);

                    if (memberDestination == null)
                        continue;

                    member.MoveTo(memberDestination);
                }

                return true;
            }

            if (text.ToLower() != "reinforce")
                return false;

            GameLocation destination = GetDestination(player);
            if (destination == null)
            {
                SayTo(player, "Our frontier portals are currently unavailable.");
                return true;
            }

            player.MoveTo(destination);
            return true;
        }

        private static GameLocation GetDestination(GamePlayer player)
        {
            return player.Realm switch
            {
                eRealm.Albion when FrontierPortalService.AlbPrimaryActive => FrontierPortalService.AlbPrimaryLocation,
                eRealm.Albion when FrontierPortalService.AlbSecondaryActive => FrontierPortalService.AlbSecondaryLocation,
                eRealm.Midgard when FrontierPortalService.MidPrimaryActive => FrontierPortalService.MidPrimaryLocation,
                eRealm.Midgard when FrontierPortalService.MidSecondaryActive => FrontierPortalService.MidSecondaryLocation,
                eRealm.Hibernia when FrontierPortalService.HibPrimaryActive => FrontierPortalService.HibPrimaryLocation,
                eRealm.Hibernia when FrontierPortalService.HibSecondaryActive => FrontierPortalService.HibSecondaryLocation,
                _ => null
            };
        }
    }
}
