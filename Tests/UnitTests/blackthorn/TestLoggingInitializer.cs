using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.Logging;

namespace Blackthorn.UnitTests;

/// <summary>
/// Initialises the logging manager before any DOL type is touched.
///
/// <see cref="LoggerManager.Create"/> returns a NullLogger wrapping a null queue processor while the
/// manager is uninitialised, so any code path that logs throws a NullReferenceException instead of
/// doing what it is being tested for. Initialising with <see cref="LogLibrary.None"/> gives those
/// loggers a real processor that discards everything, keeping the test output silent.
/// </summary>
internal static class TestLoggingInitializer
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        LoggerManager.InitializeWithExplicitLibrary(configurationFilePath: null, loggingLibrary: LogLibrary.None);
        ServiceObjectStore.Init();
    }
}
