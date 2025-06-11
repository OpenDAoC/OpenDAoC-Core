using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using DOL.GS.PacketHandler;
using DOL.Logging;
using OpenTelemetry.Metrics;

namespace DOL.GS.Metrics.Meters
{
    public class PacketHandlerMeterProvider : IMeterProvider
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        // Dictionary to store histograms for each packet type
        private static readonly Dictionary<eClientPackets, Histogram<long>> PacketHistograms = new();
        
        public string MeterName => "GameServer.PacketHandlerMetrics";

        // Register the PacketHandler Metrics
        public void Register(MeterProviderBuilder meterProviderBuilder)
        {
            meterProviderBuilder.AddMeter(MeterName);
            Meter meter = new(MeterName);

            // Create histograms for all packet types
            foreach (eClientPackets packetType in Enum.GetValues<eClientPackets>())
            {
                string packetName = packetType.ToString();
                var histogram = meter.CreateHistogram<long>(
                    $"daoc.packet.handler.duration",
                    unit: "ms",
                    description: "Duration of packet handler execution in milliseconds"
                );
                
                PacketHistograms[packetType] = histogram;
            }
        }

        /// <summary>
        /// Records the execution time for a packet handler
        /// </summary>
        /// <param name="packetType">The type of packet being handled</param>
        /// <param name="elapsedMilliseconds">The time taken to handle the packet in milliseconds</param>
        public static void RecordPacketHandlerTime(eClientPackets packetType, long elapsedMilliseconds)
        {
            try
            {
                if (PacketHistograms.TryGetValue(packetType, out var histogram))
                {
                    histogram.Record(elapsedMilliseconds, new KeyValuePair<string, object>("packet_type", packetType.ToString()));
                }
            }
            catch (Exception e)
            {
                log.Error($"Error recording packet handler time for {packetType}", e);
            }
        }
    }
}
