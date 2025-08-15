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
        private static readonly Dictionary<eClientPackets, Histogram<double>> PacketHistograms = new();
        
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
                var histogram = meter.CreateHistogram<double>(
                    $"daoc.packet.handler.duration",
                    unit: "s",
                    description: "Duration of packet handler execution in seconds"
                );
                
                PacketHistograms[packetType] = histogram;
            }
        }

        /// <summary>
        /// Records the execution time for a packet handler
        /// </summary>
        /// <param name="packetType">The type of packet being handled</param>
        /// <param name="stopwatch">The stopwatch used to measure time intervals</param>
        public static void RecordPacketHandlerTime(eClientPackets packetType, Stopwatch stopwatch)
        {
            try
            {
                if (PacketHistograms.TryGetValue(packetType, out var histogram))
                {
                    histogram.Record(stopwatch.Elapsed.TotalSeconds, new KeyValuePair<string, object>("packet_type", packetType.ToString()));
                }
            }
            catch (Exception e)
            {
                log.Error($"Error recording packet handler time for {packetType}", e);
            }
        }
    }
}
