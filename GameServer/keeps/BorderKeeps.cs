using System.Collections.Generic;
using System.Linq;
using DOL.GS;

namespace DOL.GS.Keeps
{
	public static class BorderKeeps
	{
		// Zone IDs that contain a border keep. Used as a cheap pre-filter before calling GetAreasOfSpot.
		private static readonly HashSet<ushort> BorderKeepZoneIDs = new() { 11, 12, 102, 111, 206, 207 };

		public static bool IsBorderKeepZone(ushort zoneId)
		{
			return BorderKeepZoneIDs.Contains(zoneId);
		}

		public static bool IsInBorderKeepSafeArea(ushort zoneId, int y)
		{
			return IsBorderKeepZone(zoneId) && zoneId switch
			{
				11  => y >= 475678,  // Castle Sauvage     – Albion   zone OffY=51 → abs 475678
				12  => y >= 357463,  // Snowdonia Fortress – Albion   zone OffY=37 → abs 357463
				111 => y >= 668203,  // Svasud Faste       – Midgard  zone OffY=74 → abs 668203
				102 => y >= 737403,  // Vindsaul Faste     – Midgard  zone OffY=90 → abs 737403
				207 => y >= 418648,  // Druim Ligen        – Hibernia zone OffY=51 → abs 418648
				206 => y >= 484138,  // Druim Cain         – Hibernia zone OffY=59 → abs 484138
				_   => false
			};
		}

		public static bool IsPlayerInBorderKeepArea(GamePlayer player)
		{
			if (player == null)
				return false;

			return player.CurrentAreas.OfType<AbstractArea>().Any(area => area.Description is
				"Castle Sauvage" or
				"Snowdonia Fortress" or
				"Svasud Faste" or
				"Vindsaul Faste" or
				"Druim Ligen" or
				"Druim Cain");
		}
	}
}
