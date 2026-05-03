using DOL.Database.Diagnostics;
using OpenTelemetry.Metrics;

namespace DOL.GS.Metrics.Meters;

public class DatabaseMeterProvider : IMeterProvider
{
    public string MeterName => DatabaseDiagnostics.MeterName;

    public void Register(MeterProviderBuilder meterProviderBuilder)
    {
        meterProviderBuilder.AddMeter(MeterName);
    }
}
