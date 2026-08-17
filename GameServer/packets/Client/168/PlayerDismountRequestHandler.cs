using System.Reflection;
using DOL.GS.Keeps;
using DOL.Logging;

namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.PlayerDismountRequest, "Handles Player Dismount Request.", eClientStatus.PlayerInGame)]
    public class PlayerDismountRequestHandler : PacketHandler
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            GamePlayer player = client.Player;

            if (!player.IsRiding)
            {
                ChatUtil.SendSystemMessage(player, "You are not riding any steed!");
                return;
            }

            if (player.Steed is GameSiegeRam ram)
            {
                long now = GameLoop.GameLoopTime;
                long mountedAt = player.TempProperties.GetProperty<long>(GameSiegeRam.RiderMountedAtTickProperty);
                long lastMovement = ram.movementComponent.LastMovementTick;
                GameKeepDoor door = ram.TargetObject as GameKeepDoor;
                bool isMoving = ram.IsMoving || ram.IsMovingOnPath;
                long millisecondsSinceMount = mountedAt > 0 ? now - mountedAt : -1;
                long millisecondsSinceArrival = !isMoving && lastMovement > 0 ? now - lastMovement : -1;

                string doorCoordinates = door == null ? "none" : $"({door.X},{door.Y},{door.Z})";
                int distanceToDoor = door == null ? -1 : ram.GetDistanceTo(door);

                log.Info(
                    $"Siege ram dismount request: player={player.Name}, steedType={ram.GetType().FullName}, " +
                    $"ram=({ram.X},{ram.Y},{ram.Z}), door={doorCoordinates}, distanceToDoor={distanceToDoor}, " +
                    $"isMoving={isMoving}, riderSlot={ram.RiderSlot(player)}, " +
                    $"millisecondsSinceMount={millisecondsSinceMount}, millisecondsSinceArrival={millisecondsSinceArrival}");
            }

            player.DismountSteed(false);
        }
    }
}
