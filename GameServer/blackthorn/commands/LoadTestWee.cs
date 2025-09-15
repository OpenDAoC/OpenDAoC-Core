using System.Linq;

namespace DOL.GS.Commands
{
    [Cmd("&wee",
        ePrivLevel.Admin,
        "Wee",
        "/wee")]
    public class WeeCommand : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GameNPC[] npcs = WorldMgr.GetAllRegions().SelectMany(r => r.Objects.OfType<GameNPC>()).ToArray();
            Group group = null;

            client.Player.Out.SendMessage($"There are {npcs.Length} npcs!", PacketHandler.eChatType.CT_Skill, PacketHandler.eChatLoc.CL_ChatWindow);
            int moved = 0;
            foreach (GameClient otherClient in ClientService.Instance.GetClients())
            {
                if (otherClient.Player == null || otherClient.ClientState is not GameClient.eClientState.Playing)
                    continue;

                if (otherClient.Player != null && otherClient.Player is FakePlayer) continue;

                otherClient.Player.Group?.RemoveMember(otherClient.Player);

                if (group == null || group.MemberCount == 8)
                {
                    group = new(otherClient.Player);
                    group.AddMember(otherClient.Player);
                    GroupMgr.AddGroup(group);
                }
                else
                    group.AddMember(otherClient.Player);

                GameNPC npc = npcs[Util.Random(npcs.Length - 1)];

                ushort regionId;
                int x;
                int y;
                int z;
                ushort heading;

                if (otherClient.Player == group.Leader)
                {
                    regionId = npc.CurrentRegionID;
                    x = npc.X + Util.Random(-50, 50);
                    y = npc.Y + Util.Random(-50, 50);
                    z = npc.Z;
                    heading = npc.Heading;
                }
                else
                {
                    regionId = group.Leader.CurrentRegionID;
                    x = group.Leader.X + Util.Random(-50, 50);
                    y = group.Leader.Y + Util.Random(-50, 50);
                    z = group.Leader.Z;
                    heading = group.Leader.Heading;
                }

                otherClient.Player.MoveTo(regionId, x, y, z, heading);
                moved += 1;
            }
            client.Player.Out.SendMessage($"We moved {moved} clients", PacketHandler.eChatType.CT_Skill, PacketHandler.eChatLoc.CL_ChatWindow);
        }
    }
}