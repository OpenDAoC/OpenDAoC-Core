using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.Metrics.Meters;
using DOL.GS.Versioning;
using DOL.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace DOL.GS.Metrics;

public static class MeterRegistry
{
    private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

    public static void RegisterMeterProviders()
    {
        if (log.IsInfoEnabled)
            log.Info("Configuring Meter Providers");

        double[] packetDurationBoundaries =
        [
            0.0005, // 500 µs
            0.001,  // 1 ms
            0.002,  // 2 ms
            0.004,  // 4 ms
            0.006,  // 6 ms
            0.008,  // 8 ms
            0.012,  // 12 ms
            0.016,  // 16 ms
            0.020,  // 20 ms
            0.025,  // 25 ms
            0.0333, // 30 ms
            0.050,  // 50 ms
            0.100   // 100 ms
        ];

        MeterProviderBuilder builder = Sdk.CreateMeterProviderBuilder()
            .ConfigureResource(resource => resource.AddService(
                serviceName: ApplicationVersion.ServiceName,
                serviceVersion: ApplicationVersion.Value))
            .AddRuntimeInstrumentation()
            .AddView(instrumentName: "daoc.packet.handler.duration", new ExplicitBucketHistogramConfiguration() { Boundaries = packetDurationBoundaries })
            .AddOtlpExporter((options, readerOptions) =>
            {
                options.Endpoint = GameServer.Instance.Configuration.OtlpEndpoint;
                readerOptions.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = GameServer.Instance.Configuration.MetricsExportInterval;
            });

        if (log.IsInfoEnabled)
            log.Info("Get all meters implementing IMeterProvider");

        List<IMeterProvider> meters =
        [
            ..Assembly.GetExecutingAssembly().GetTypes()
            .Where(t => t.GetInterfaces().Contains(typeof(IMeterProvider)))
            .Select(t => (IMeterProvider)Activator.CreateInstance(t))
        ];

        foreach (IMeterProvider meter in meters)
        {
            if (log.IsInfoEnabled)
                log.Info($"Registering {meter.MeterName}");

            meter.Register(builder);
        }

        MeterProvider meterProvider = builder.Build();
    }
}
