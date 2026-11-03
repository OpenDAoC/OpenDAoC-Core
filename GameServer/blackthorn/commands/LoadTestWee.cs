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
            return;
            GameNPC[] npcs = WorldMgr.GetAllRegions().SelectMany(r => r.Objects.OfType<GameNPC>()).ToArray();
            Group group = null;

            foreach (GamePlayer otherPlayer in ClientService.Instance.GetPlayers())
            {
                if (otherPlayer == null || otherPlayer is FakePlayer || otherPlayer.Client.ClientState is not GameClient.eClientState.Playing)
                    continue;

                otherPlayer.Group?.RemoveMember(otherPlayer);

                if (group == null || group.MemberCount == 8)
                {
                    group = new(otherPlayer);
                    group.AddMember(otherPlayer);
                    GroupMgr.AddGroup(group);
                }
                else
                    group.AddMember(otherPlayer);

                GameNPC npc = npcs[Util.Random(npcs.Length - 1)];

                ushort regionId;
                int x;
                int y;
                int z;
                ushort heading;

                if (otherPlayer == group.Leader)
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

                otherPlayer.MoveTo(regionId, x, y, z, heading);
            }
           // client.Player.Out.SendMessage($"We moved {moved} clients", PacketHandler.eChatType.CT_Items, PacketHandler.eChatLoc.CL_ChatWindow);
        }
    }
}
