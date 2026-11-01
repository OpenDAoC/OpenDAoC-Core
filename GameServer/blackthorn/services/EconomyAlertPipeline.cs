using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace DOL.GS.Services;

/// <summary>
/// Producers only enqueue scalar evidence and request urgent containment. Local logging/
/// serialization and slow staff/Discord delivery have independent bounded consumers.
/// </summary>
internal sealed class EconomyAlertPipeline
{
    private readonly Channel<EconomyAlert> _evidence;
    private readonly Channel<EconomyAlert> _notifications;
    private readonly Action<EconomyAlert> _persist;
    private readonly Func<EconomyAlert, Task> _notify;
    private readonly Action<EconomyAlert> _contain;
    private readonly Action _reportFailure;
    private readonly Task _evidenceWorker, _notificationWorker;
    private long _raised, _droppedEvidence, _droppedNotifications, _persistenceFailures, _notificationFailures;

    internal EconomyAlertPipeline(Action<EconomyAlert> persist, Func<EconomyAlert, Task> notify,
        Action<EconomyAlert> contain, Action reportFailure, int evidenceCapacity = 256, int notificationCapacity = 128)
    {
        _persist = persist;
        _notify = notify;
        _contain = contain;
        _reportFailure = reportFailure;
        _evidence = CreateQueue(evidenceCapacity);
        _notifications = CreateQueue(notificationCapacity);
        _evidenceWorker = Task.Run(Persist);
        _notificationWorker = Task.Run(Notify);
    }

    internal long Raised => Interlocked.Read(ref _raised);
    internal long DroppedEvidence => Interlocked.Read(ref _droppedEvidence);
    internal long DroppedNotifications => Interlocked.Read(ref _droppedNotifications);
    internal long PersistenceFailures => Interlocked.Read(ref _persistenceFailures);
    internal long NotificationFailures => Interlocked.Read(ref _notificationFailures);

    internal bool TryPublish(EconomyAlert alert)
    {
        Interlocked.Increment(ref _raised);
        // This must run before attempting either queue, including when they are full.
        if (alert.Critical && !alert.Test) _contain?.Invoke(alert);
        if (_evidence.Writer.TryWrite(alert)) return true;
        Interlocked.Increment(ref _droppedEvidence);
        return false;
    }

    private static Channel<EconomyAlert> CreateQueue(int capacity) =>
        Channel.CreateBounded<EconomyAlert>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false,
            AllowSynchronousContinuations = false
        });

    private async Task Persist()
    {
        await foreach (EconomyAlert alert in _evidence.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { _persist(alert); }
            catch (Exception)
            {
                Interlocked.Increment(ref _persistenceFailures);
                ReportFailure();
            }
            if (alert.RequiresNotification && !_notifications.Writer.TryWrite(alert))
                Interlocked.Increment(ref _droppedNotifications);
        }
        _notifications.Writer.TryComplete();
    }

    private async Task Notify()
    {
        await foreach (EconomyAlert alert in _notifications.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { await _notify(alert).ConfigureAwait(false); }
            catch (Exception)
            {
                Interlocked.Increment(ref _notificationFailures);
                ReportFailure();
            }
        }
    }

    private void ReportFailure()
    {
        // Diagnostics must never terminate the evidence consumer and strand its queue.
        try { _reportFailure?.Invoke(); }
        catch (Exception) { }
    }

    internal async Task CompleteAsync(TimeSpan notificationDrainTimeout)
    {
        _evidence.Writer.TryComplete();
        // Accepted local evidence drains before AuditLogService closes its writer.
        await _evidenceWorker.ConfigureAwait(false);
        try { await _notificationWorker.WaitAsync(notificationDrainTimeout).ConfigureAwait(false); }
        catch (TimeoutException) { /* Remote backlogs cannot block character saves/audit draining. */ }
    }
}
