using System;
using System.Linq;
using DOL.GS.Effects;

namespace DOL.GS.Commands
{
    [Cmd(
        "&release", ["&rel"],
        ePrivLevel.Player,
        "When you are dead you can '/release'. This will bring you back to your bindpoint!",
        "/release")]
    public class ReleaseCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            // [BT] Check if player has SputinsLegacyRezzEffect and can use self-resurrection
            if (client.Player.effectListComponent != null)
            {
                var sputinsEffect = client.Player.effectListComponent.GetEffects(eEffect.SputinsLegacyRezz).FirstOrDefault() as SputinsLegacyRezzEffect;
                if (sputinsEffect != null)
                {
                    sputinsEffect.attemptRez();
                    return;
                }
            }

            if (args.Length <= 1)
            {
                client.Player.Release(eReleaseType.Normal, false);
                return;
            }

            string toArgument = args[1];

            if (toArgument.Equals("city", StringComparison.OrdinalIgnoreCase))
            {
                // Check if player has ever been to their realm's capital city
                if (!HasVisitedCapitalCity(client.Player))
                {
                    client.Out.SendMessage("You can not release to a city you have never visited.",
                        PacketHandler.eChatType.CT_System, PacketHandler.eChatLoc.CL_SystemWindow);
                    return;
                }
                
                client.Player.Release(eReleaseType.City, false);
                return;
            }

            if (toArgument.Equals("house", StringComparison.OrdinalIgnoreCase))
            {
                client.Player.Release(eReleaseType.House, false);
                return;
            }

            if (toArgument.Equals("bind", StringComparison.OrdinalIgnoreCase))
            {
                client.Player.Release(eReleaseType.Bind, false);
                return;
            }
        }
        
        /// <summary>
        /// Check if the player has ever visited their realm's capital city
        /// </summary>
        private bool HasVisitedCapitalCity(GamePlayer player)
        {
            if (!(player is BTPlayer btPlayer))
                return true;
                
            // Define the capital city region IDs for each realm
            ushort capitalRegionId;
            switch (player.Realm)
            {
                case eRealm.Albion:
                    capitalRegionId = 10; // City of Camelot
                    break;
                case eRealm.Midgard:
                    capitalRegionId = 101; // Jordheim
                    break;
                case eRealm.Hibernia:
                    capitalRegionId = 201; // Tir Na Nog
                    break;
                default:
                    return true; // Unknown realm, allow for safety
            }
            
            // Primary check: if player is currently in their capital or their bind point is there
            if (player.CurrentRegionID == capitalRegionId || player.BindRegion == capitalRegionId)
                return true;
            
            // NEW: Check if player has visited the capital (tracked by PlayerPositionUpdateHandler)
            string capitalVisitKey = $"visited_capital_{capitalRegionId}";
            if (btPlayer.ExploreList.Contains(capitalVisitKey))
                return true;
                
            // Secondary check: look for exploration areas in the capital city that the player has discovered
            string capitalAreaId = GetCapitalCityAreaId(player.Realm);
            if (!string.IsNullOrEmpty(capitalAreaId) && btPlayer.ExploreList.Contains(capitalAreaId))
                return true;
            
            // Tertiary check: check if player has discovered any exploration areas in the capital region
            var capitalExplorationAreas = ExplorationAreaControllerNPC.Areas
                .Where(area => area.CurrentRegionID == capitalRegionId)
                .Select(area => area.InternalID)
                .Where(areaId => !string.IsNullOrEmpty(areaId));
                
            return capitalExplorationAreas.Any(areaId => btPlayer.ExploreList.Contains(areaId));
        }
        
        /// <summary>
        /// Get the exploration area ID for the capital city of each realm
        /// </summary>
        private string GetCapitalCityAreaId(eRealm realm)
        {
            switch (realm)
            {
                case eRealm.Albion:
                    return "camelot_city_center";
                case eRealm.Midgard:
                    return "jordheim_city_center"; 
                case eRealm.Hibernia:
                    return "tirnanog_city_center";
                default:
                    return null;
            }
        }
    }
}
