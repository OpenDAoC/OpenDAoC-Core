/*using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	// This is debug command, this command activates all hookpoints the game.dll file can have. Never use this on production
	[CmdAttribute(
		"&hookpoints",
		ePrivLevel.GM,
		"Toggle keep hookpoint debug mode.",
		"/hookpoints on : enable showing all hookpoints for all loaded keep components",
		"/hookpoints off : disable show-all mode and remove non-db debug hookpoints (keeps occupied ones)",
		"/hookpoints reload : rebuild all keep hookpoints fresh from KeepHookPoint and KeepHookPointItem DB tables",
		"/hookpoints status : show current mode")]
	public class HookPointsCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (GameServer.KeepManager is not DefaultKeepManager keepManager)
			{
				DisplayMessage(client, "Keep manager does not support hookpoint debug toggling.");
				return;
			}

			if (args.Length != 2)
			{
				DisplaySyntax(client);
				return;
			}

			if (args[1].Equals("status", System.StringComparison.OrdinalIgnoreCase))
			{
				DisplayMessage(client, "Hookpoint show-all debug mode is " + (keepManager.ShowAllHookPointsForDebug ? "ON" : "OFF") + ".");
				return;
			}

			if (args[1].Equals("reload", System.StringComparison.OrdinalIgnoreCase))
			{
				keepManager.ReloadHookPointsFromDatabase(out int removedHookPointCount, out int loadedHookPointCount, out int loadedHookPointItemCount);
				client.Out.SendMessage(
					"Hookpoints reloaded from database. RemovedRuntime=" + removedHookPointCount +
					", LoadedRuntime=" + loadedHookPointCount +
					", SpawnedItems=" + loadedHookPointItemCount + ".",
					eChatType.CT_System,
					eChatLoc.CL_SystemWindow);
				return;
			}

			bool enabled;
			if (args[1].Equals("on", System.StringComparison.OrdinalIgnoreCase))
				enabled = true;
			else if (args[1].Equals("off", System.StringComparison.OrdinalIgnoreCase))
				enabled = false;
			else
			{
				DisplaySyntax(client);
				return;
			}

			keepManager.SetShowAllHookPointsForDebug(enabled, out int addedCount, out int removedCount, out int skippedOccupiedCount);

			client.Out.SendMessage(
				"Hookpoint show-all debug mode " + (enabled ? "ENABLED" : "DISABLED") +
				". Added=" + addedCount +
				", Removed=" + removedCount +
				", SkippedOccupied=" + skippedOccupiedCount + ".",
				eChatType.CT_System,
				eChatLoc.CL_SystemWindow);
		}
	}
}
*/