using System;
using System.Threading;
using System.Threading.Tasks;
using DOL.Events;

namespace DOL.GS
{
    internal static class WikiLifecycle
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(WikiLifecycle));
        private static readonly object Gate = new();
        private static CancellationTokenSource _shutdown;
        private static Task _worker;

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            lock (Gate)
            {
                if (_worker != null && !_worker.IsCompleted) return;
                _shutdown?.Dispose();
                _shutdown = new CancellationTokenSource();
                var token = _shutdown.Token;
                Log.Info("Wiki cache preload starting in the background.");
                _worker = Task.Run(async () =>
                {
                    try
                    {
                        int lastPages = -1;
                        string lastError = null;
                        await WikiService.RunAsync(token, (pages, error) =>
                        {
                            // The worker reports every loop; only log when the outcome changes.
                            if (pages == lastPages && error == lastError) return;
                            lastPages = pages;
                            lastError = error;
                            if (error == null) Log.Info($"Wiki cache ready: {pages} pages loaded and indexed.");
                            else Log.Warn($"Wiki cache has {pages} readable pages. {error}");
                        });
                    }
                    catch (Exception exception) { Log.Error("Wiki cache worker stopped unexpectedly.", exception); }
                });
            }
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            lock (Gate) _shutdown?.Cancel();
        }
    }
}
