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
            0.00005,  // 50 µs
            0.0001,   // 100 µs
            0.0002,   // 200 µs
            0.0005,   // 500 µs
            0.001,    // 1 ms
            0.002,    // 2 ms
            0.003,    // 3 ms
            0.005,    // 5 ms
            0.007,    // 7 ms
            0.01      // 10 ms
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
