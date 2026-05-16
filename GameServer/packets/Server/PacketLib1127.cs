using System;
using System.Linq;
using DOL.GS.Commands;

namespace DOL.GS.PacketHandler
{
    [PacketLib(1127, GameClient.eClientVersion.Version1127)]
    public class PacketLib1127 : PacketLib1126
    {
        public PacketLib1127(GameClient client) : base(client) { }

        /// 1127 login granted packet unchanged, work around for server type
        public override void SendLoginGranted(byte color)
        {
            byte serverId = 0x05;
             
            /* empty: commented out 14th march 2026, due to being replaced by our new system
            if (m_gameClient.Player is BTPlayer player)
            {
                // serverId += (byte)(player.Specs.FirstOrDefault(s => s.Active)?.SpecId - 1 ?? 0); 
                if (player.Client.Account.ActiveSpecId > 0)
                {
                    serverId += (byte)(player.Client.Account.ActiveSpecId - 1);
                }
            }*/

            // work around for character screen bugs when server type sent as 00 but player doesnt have a realm
            // 0x07 allows for characters in all realms
            using (var pak = PooledObjectFactory.GetForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.LoginGranted)))
            {
                pak.WritePascalString(m_gameClient.Account.Name);
                pak.WritePascalString(GameServer.Instance.Configuration.ServerNameShort); //server name
                pak.WriteByte(serverId); //Server ID, seems irrelevant
                var type = color == 0 ? 7 : color;
                pak.WriteByte((byte)type); // 00 normal type?, 01 mordred type, 03 gaheris type, 07 ywain type
                pak.WriteByte(0x00); // Trial switch 0x00 - subbed, 0x01 - trial acc
                SendTCP(pak);
            }
        }

        public override void SendMessage(string msg, eChatType type, eChatLoc loc)
        {
            SnoopManager.CheckAndBroadcast(m_gameClient.Player, msg, type, loc);

            if (m_gameClient.DisabledChatTypes.Contains(type))
                return;

            SendRawMessage(msg, type, loc);
            DOL.GS.API.Realtime.CommandCenterBridge.NotifyDelivered(m_gameClient, msg, type, loc);
            DOL.GS.API.Realtime.LauncherChatBridge.NotifyDelivered(m_gameClient, msg, type, loc);
        }

        public override void SendRawMessage(string msg, eChatType type, eChatLoc loc)
        {
            if (m_gameClient.ClientState is GameClient.eClientState.CharScreen)
                return;
            if (m_gameClient.Player is BTPlayer btp && btp.BTPlayerType == BTPlayerType.LoadTestWizard) return;

            var pak = PooledObjectFactory.GetForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Message));
            pak.WriteByte((byte) type);

            // The @@ prefix seems to be technically needed only for the send reply feature.
            // Otherwise the client is able to print to the correct window based on eChatType.
            // We're keeping it here in case something else still needs it (more research needed).
            if (type is eChatType.CT_Send)
                pak.WriteNonNullTerminatedString("@@");
            else if (loc is eChatLoc.CL_PopupWindow)
                pak.WriteNonNullTerminatedString("##");

            pak.WriteString(DOL.GS.API.Realtime.LauncherChatBridge.StripLauncherOnlyMarkup(msg));
            SendTCP(pak);
        }
    }
}
