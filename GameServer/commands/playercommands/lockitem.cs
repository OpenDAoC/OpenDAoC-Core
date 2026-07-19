namespace DOL.GS.Commands
{
	[CmdAttribute("&lockitem",
		ePrivLevel.Player,
		"Lock an item so it cannot be salvaged, sold, dropped, destroyed, traded, or placed into a consignment merchant or house vault.",
		"Usage: /lockitem <on|off> <slot>",
		"Example: \"/lockitem on 40\" to lock the item in slot 40")]
	public class LockItemCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "lockitem"))
				return;

			if (args.Length != 3)
			{
				DisplaySyntax(client);
				return;
			}

			bool locked;

			switch (args[1].ToLower())
			{
				case "on":
					locked = true;
					break;
				case "off":
					locked = false;
					break;
				default:
					DisplaySyntax(client);
					return;
			}

			if (!int.TryParse(args[2], out int slot))
			{
				DisplaySyntax(client);
				return;
			}

			ItemLock.SetLockedBySlot(client.Player, (eInventorySlot) slot, locked);
		}
	}
}
