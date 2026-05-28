using System.Reflection;
using DOL.Logging;

namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.PetWindow, "Handle Pet Window Command", eClientStatus.PlayerInGame)]
    public class PetWindowHandler : PacketHandler
    {
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            byte aggroState = (byte) packet.ReadByte(); // 1-Aggressive, 2-Defensive, 3-Passive
            byte walkState = (byte) packet.ReadByte(); // 1-Follow, 2-Stay, 3-GoTarget, 4-Here
            byte command = (byte) packet.ReadByte(); // 1-Attack, 2-Release
            GamePlayer player = client.Player;
            BTPlayer btPlayer = player as BTPlayer;

            switch (aggroState)
            {
                case 0:
                    break; // Ignore.
                case 1:
                {
                    if (btPlayer?.IsRecording == true) { btPlayer.RecordPetCommand("aggressive"); return; }
                    player.CommandNpcAgressive();
                    return;
                }
                case 2:
                {
                    if (btPlayer?.IsRecording == true) { btPlayer.RecordPetCommand("defensive"); return; }
                    player.CommandNpcDefensive();
                    return;
                }
                case 3:
                {
                    if (btPlayer?.IsRecording == true) { btPlayer.RecordPetCommand("passive"); return; }
                    player.CommandNpcPassive();
                    return;
                }
                default:
                {
                    Log.Warn($"unknown aggro state {aggroState}, player={player.Name}  version={player.Client.Version}  client type={player.Client.ClientType}");
                    break;
                }
            }

            switch (walkState)
            {
                case 0:
                    break; // Ignore.
                case 1:
                {
                    if (btPlayer?.IsRecording == true) { btPlayer.RecordPetCommand("follow"); return; }
                    player.CommandNpcFollow();
                    break;
                }
                case 2:
                {
                    if (btPlayer?.IsRecording == true) { btPlayer.RecordPetCommand("stay"); return; }
                    player.CommandNpcStay();
                    return;
                }
                case 3:
                {
                    if (btPlayer?.IsRecording == true) { btPlayer.RecordPetCommand("gotarget"); return; }
                    player.CommandNpcGoTarget();
                    return;
                }
                case 4:
                {
                    if (btPlayer?.IsRecording == true) { btPlayer.RecordPetCommand("comehere"); return; }
                    player.CommandNpcComeHere();
                    return;
                }
                default:
                {
                    Log.Warn($"unknown walk state {walkState}, player={player.Name}  version={player.Client.Version}  client type={player.Client.ClientType}");
                    break;
                }
            }

            switch (command)
            {
                case 0:
                    break; // Ignore.
                case 1:
                {
                    if (btPlayer?.IsRecording == true) { btPlayer.RecordPetCommand("attack"); return; }
                    player.CommandNpcAttack();
                    return;
                }
                case 2:
                {
                    if (btPlayer?.IsRecording == true) { btPlayer.RecordPetCommand("release"); return; }
                    player.CommandNpcRelease();
                    return;
                }
                default:
                {
                    Log.Warn($"unknown command state {command}, player={player.Name}  version={player.Client.Version}  client type={player.Client.ClientType}");
                    break;
                }
            }
        }
    }
}
