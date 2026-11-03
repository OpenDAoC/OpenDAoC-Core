using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Commands
{
    [Cmd(
        "&zonebonuses",
        ["&zb",],
        ePrivLevel.Player,
        "Displays currently active zone bonuses",
        "zonebonuses"
        )]
    public class ZoneBonusesCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand( GameClient client, string[] args )
        {
            List<string> output = new( 32 );

            DisplayBlockOfRegionBonuses( client, "Mainland", output, [(ushort) ERegion.AlbionMainland, (ushort) ERegion.MidgardMainland, (ushort) ERegion.HiberniaMainland] );

            DisplayBlockOfRegionBonuses( client, "Capital cities", output, 10, 101, 201 );    // Camelot, Jordheim, TNN

            DisplayBlockOfRegionBonuses( client, "Albion dungeons", output, 21, 22, 24, 23, 20 );   // Alb dungeons sorted by level
            DisplayBlockOfRegionBonuses( client, "Midgard dungeons", output, 129, 128, 126, 127, 125 );   // Mid dungeons sorted by level
            DisplayBlockOfRegionBonuses( client, "Hibernia dungeons", output, 221, 222, 223, 224, 220 );   // Hib dungeons sorted by level
            DisplayBlockOfRegionBonuses( client, "RvR dungeons", output, 245, 246, 247, 248, 249 );    // HotC, DG, MC, SH, DF

            DisplayBlockOfRegionBonuses( client, "Battlegrounds", output, GameServer.KeepManager.Battlegrounds.Select( bg => bg.RegionID ).ToArray() );  // Battlegrounds

            if( output.Count <= 0 )
                output.Add( "There are no zones with active bonuses at this time." );

            client.Out.SendCustomTextWindow( "Zones bonuses", output );
        }

        /// <summary>
        /// Displays the zone bonuses for the given list of regions
        /// </summary>
        /// <param name="client">game client at the origin of the action</param>
        /// <param name="blockName">name to display at the head of the block, if any of the zones within has zone bonuses</param>
        /// <param name="output">client custom text window list</param>
        /// <param name="regionids">list of region ids to display as part of this block</param>
        private static void DisplayBlockOfRegionBonuses( GameClient client, string blockName, List<string> output, params ReadOnlySpan<ushort> regionids )
        {
            // Only display if at least one zone in the region has bonus
            bool regionHasBonus = false;

            foreach( ushort regionid in regionids )
            {
                Region region = WorldMgr.GetRegion( regionid );
                if( region is null )
                    continue;

                if( region.IsDisabled )
                    continue;

                foreach( Zone zone in region.Zones.OrderBy( z => z.Description ) )
                {
                    if( zone is null )
                        continue;

                    // Display only if the player can go in region or this is a RvR zone/region
                    if( client.Account.PrivLevel > (uint) ePrivLevel.Player ||
                        zone.Realm == eRealm.None || client.Player.Realm == zone.Realm ||
                        zone.IsRvR || zone.IsBG || zone.IsOF ||
                        region.IsFrontier || region.IsRvR )
                    {
                        int xpBonus = ZoneBonus.GetXPBonus( zone );
                        int rpBonus = ZoneBonus.GetRPBonus( zone );
                        int bpBonus = ZoneBonus.GetBPBonus( zone );
                        int coinBonus = ZoneBonus.GetCoinBonus( zone );

                        if( xpBonus > 0 || rpBonus > 0 || bpBonus > 0 || coinBonus > 0 )
                        {
                            if( regionHasBonus == false )
                            {
                                output.Add( blockName.ToUpper() );
                                regionHasBonus = true;
                            }

                            output.Add( $"> {zone.Description} =>" +
                                        $"{( xpBonus != 0 ? $" {xpBonus:+#;-#;+0}%XP" : "" )}" +
                                        $"{( rpBonus != 0 ? $" {rpBonus:+#;-#;+0}%RP" : "" )}" +
                                        $"{( bpBonus != 0 ? $" {bpBonus:+#;-#;+0}%BP" : "" )}" +
                                        $"{( coinBonus != 0 ? $" {coinBonus:+#;-#;+0}%coin" : "" )}" );
                        }
                    }
                }
            }

            if( regionHasBonus )
                output.Add( "" );   // Add separator only if something was displayed
        }
    }
}