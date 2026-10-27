using DOL.GS.Keeps;

namespace DOL.GS.PacketHandler.Client.v168
{
	[PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.KeepComponentInteract, "Keep component interact", eClientStatus.PlayerInGame)]
	public class KeepComponentInteractHandler : PacketHandler
	{
		protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
		{
			ushort keepId = packet.ReadShort();
			ushort wallId = packet.ReadShort();
			ushort responce = packet.ReadShort();
			int HPindex = packet.ReadShort();

			AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepId);

			if (keep == null || !(GameServer.ServerRules.IsSameRealm(client.Player, (GameKeepComponent)keep.KeepComponents[wallId], true) || client.Account.PrivLevel > 1))
				return;

			if (responce == 0x00)//show info
				client.Out.SendKeepComponentInteract(((GameKeepComponent)keep.KeepComponents[wallId]));
			else if (responce == 0x01)// click on hookpoint button
				client.Out.SendKeepComponentHookPoint(((GameKeepComponent)keep.KeepComponents[wallId]), HPindex);
			else if (responce == 0x02)//select an hookpoint
			{
				GameKeepComponent hp = keep.KeepComponents[wallId];
				GameKeepHookPoint selectedHookPoint = hp?.HookPoints?[HPindex];

				if (selectedHookPoint == null || !selectedHookPoint.IsAvailable || !selectedHookPoint.IsFree)
				{
					// The client can have a stale hookpoint list if another action
					// occupied the hookpoint after the list was sent.
					client.Out.SendClearKeepComponentHookPoint(hp, HPindex);
					return;
				}

				if (client.Account.PrivLevel == 1 && !client.Player.IsWithinRadius(selectedHookPoint, hp.InteractDistance))
				{
					client.Out.SendMessage("The Hookpoint is too far away", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
					return;
				}

				if (client.Account.PrivLevel > 1)
					client.Out.SendMessage("DEBUG : selected hookpoint id " + HPindex, eChatType.CT_Say, eChatLoc.CL_SystemWindow);

				client.Out.SendClearKeepComponentHookPoint(hp, HPindex);
				client.Out.SendHookPointStore(selectedHookPoint);
			}
		}
	}
}
