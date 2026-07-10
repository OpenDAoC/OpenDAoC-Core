using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Reflection;
using DOL.Logging;
using OpenTelemetry.Metrics;

namespace DOL.GS.Metrics.Meters;

public class GameLoopMeterProvider : IMeterProvider
{
    private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

    public string MeterName => "GameServer.GameLoopMetrics";

    public void Register(MeterProviderBuilder meterProviderBuilder)
    {
        meterProviderBuilder.AddMeter(MeterName);
        Meter meter = new(MeterName);

        meter.CreateObservableGauge(
            "daoc.game_loop.tps",
            GameLoopTps,
            unit: "{tick}/s",
            description: "Average game loop ticks per second by rolling window"
        );

        meter.CreateObservableGauge(
            "daoc.game_loop.tps.target.percent",
            GameLoopTpsTargetPercent,
            unit: "%",
            description: "Average game loop TPS as a percentage of the configured target by rolling window"
        );
    }

    private static List<Measurement<double>> GameLoopTps()
    {
        try
        {
            List<(int intervalMs, double averageTps)> averageTps = GameLoop.GetAverageTps();
            List<Measurement<double>> measurements = new(averageTps.Count);

            foreach ((int intervalMs, double tps) in averageTps)
            {
                measurements.Add(new Measurement<double>(
                    tps,
                    new KeyValuePair<string, object>("window_seconds", intervalMs / 1000)
                ));
            }

            return measurements;
        }
        catch (Exception e)
        {
            log.Error("Error collecting game loop TPS metrics", e);
            return [];
        }
    }

    private static List<Measurement<double>> GameLoopTpsTargetPercent()
    {
        try
        {
            if (GameLoop.TickDuration <= 0)
                return [];

            double targetTps = 1000.0 / GameLoop.TickDuration;

            if (targetTps <= 0)
                return [];

            List<(int intervalMs, double averageTps)> averageTps = GameLoop.GetAverageTps();
            List<Measurement<double>> measurements = new(averageTps.Count);

            foreach ((int intervalMs, double tps) in averageTps)
            {
                measurements.Add(new Measurement<double>(
                    tps / targetTps * 100.0,
                    new KeyValuePair<string, object>("window_seconds", intervalMs / 1000)
                ));
            }

            return measurements;
        }
        catch (Exception e)
        {
            log.Error("Error collecting game loop TPS target percentage metrics", e);
            return [];
        }
    }
}
