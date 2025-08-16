using System.Diagnostics;
using DOL.GS.Metrics.Meters;

namespace DOL.GS.PacketHandler.Client
{
    /// <summary>
    /// A wrapper class that measures the execution time of packet handlers
    /// </summary>
    public class PacketHandlerTelemetry : IPacketHandler
    {
        private readonly Stopwatch _stopwatch = new();
        private readonly IPacketHandler _originalHandler;
        private readonly eClientPackets _packetType;

        /// <summary>
        /// Creates a new instance of the PacketHandlerTelemetry class
        /// </summary>
        /// <param name="originalHandler">The original packet handler to wrap</param>
        /// <param name="packetType">The type of packet being handled</param>
        public PacketHandlerTelemetry(IPacketHandler originalHandler, eClientPackets packetType)
        {
            _originalHandler = originalHandler;
            _packetType = packetType;
        }

        /// <summary>
        /// Handles the packet and measures the execution time
        /// </summary>
        /// <param name="client">The game client</param>
        /// <param name="packet">The packet to handle</param>
        public void HandlePacket(GameClient client, GSPacketIn packet)
        {
            _stopwatch.Restart();

            try
            {
                _originalHandler.HandlePacket(client, packet);
            }
            finally
            {
                _stopwatch.Stop();
                PacketHandlerMeterProvider.RecordPacketHandlerTime(_packetType, _stopwatch);
            }
        }
    }
}
