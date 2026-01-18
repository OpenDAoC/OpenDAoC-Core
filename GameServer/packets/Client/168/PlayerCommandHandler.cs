using System.Linq;

namespace DOL.GS.PacketHandler.Client.v168
{
	[PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.CommandHandler, "Handles the players commands", eClientStatus.PlayerInGame)]
	public class PlayerCommandHandler : PacketHandler
	{
		protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
		{
			packet.Skip(1);
			if (client.Version < GameClient.eClientVersion.Version1127)
				packet.Skip(7);
			string cmdLine = packet.ReadString(255);
			if(!ScriptMgr.HandleCommand(client, cmdLine))
			{
				if (cmdLine[0] == '&')
					cmdLine = "/" + cmdLine.Remove(0, 1);
				client.Out.SendMessage($"No such command ({cmdLine}), did you mean one of the following?:", eChatType.CT_System,eChatLoc.CL_SystemWindow);
                string cmdName = cmdLine.Replace("/", "");
                var cmdList = ScriptMgr.GetCommands(cmdName);
                foreach (var cmd in cmdList.OrderBy(a => a.m_cmd))
                {
                    if (cmd.m_lvl > client.Account.PrivLevel)
                        continue;
                    client.Out.SendMessage($"{cmd.m_cmd.Replace("&", "/")} -  {cmd.m_desc}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
		}
	}
}