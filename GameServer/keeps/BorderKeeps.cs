using System.Linq;
using DOL.GS;

namespace DOL.GS.Keeps
{
	public static class BorderKeeps
	{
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
