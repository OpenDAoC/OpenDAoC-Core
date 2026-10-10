namespace DOL.GS
{
	/// <summary>
	/// Opens the guild BTUI: the player's own guild window when they are in a
	/// guild, otherwise the Guild Finder. The window closes again once the player
	/// is more than <see cref="NpcBoundWindowService.DefaultCloseDistance"/> units away.
	/// Spawn with ClassType "DOL.GS.GuildHerald".
	/// </summary>
	public class GuildHerald : GameNPC
	{
		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			string window = player.Guild != null ? "Guild" : "GuildFinder";
			NpcBoundWindowService.Open(player, this, window);
			return true;
		}
	}
}
