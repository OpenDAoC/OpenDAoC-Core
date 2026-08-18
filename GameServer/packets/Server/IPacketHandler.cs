using System.Reflection;
using DOL.Logging;
using ECS.Debug;

namespace DOL.GS.PacketHandler
{
    public interface IPacketHandler
    {
        void HandlePacket(GameClient client, GSPacketIn packet);
    }

    public abstract class PacketHandler : IPacketHandler
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public void HandlePacket(GameClient client, GSPacketIn packet)
        {
            TickMonitor monitor = new();
            HandlePacketInternal(client, packet);

            if (monitor.IsLongTick(out long elapsedMs))
            {
                string context = GetLogContext(client, packet);
                string contextMsg = string.IsNullOrEmpty(context) ? string.Empty : $" Context: {context}";
                string packetName = ((eClientPackets) packet.Code).ToString();
                Diagnostics.RecordLongOperation("packet", packetName, elapsedMs, $"{client.Player?.Name}({client.Player?.ObjectID}) {context}");

                if (log.IsWarnEnabled)
                    log.Warn($"Long {nameof(PacketHandler)}.{nameof(HandlePacket)} ({packetName}) for {client.Player?.Name}({client.Player?.ObjectID}){contextMsg} Time: {elapsedMs}ms");
            }
        }

        protected abstract void HandlePacketInternal(GameClient client, GSPacketIn packet);

        protected virtual string GetLogContext(GameClient client, GSPacketIn packet)
        {
            return null;
        }
    }
}
