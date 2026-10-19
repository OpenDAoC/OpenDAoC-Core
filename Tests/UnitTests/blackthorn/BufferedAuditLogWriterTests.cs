using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class BufferedAuditLogWriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "blackthorn-audit-tests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SmallRecordsRemainBufferedUntilShutdownWhichDrainsEveryBatch()
    {
        using (var writer = new BufferedAuditLogWriter(_directory, null, batchBytes: 1024, flushIntervalMs: 60000))
        {
            Assert.True(writer.TryEnqueue("{\"text\":\"雪\\nquoted \\\"text\\\"\"}"));
            Assert.Equal(0, TotalBytes());
            for (int i = 0; i < 2000; i++)
                Assert.True(writer.TryEnqueue($"{{\"id\":{i}}}"));
        }
        Assert.Equal(2001, ReadRecords().Count);
    }

    [Fact]
    public void TimerFlushesLowVolumeWithoutShutdown()
    {
        using var writer = new BufferedAuditLogWriter(_directory, null, flushIntervalMs: 50);
        Assert.True(writer.TryEnqueue("{}"));
        Assert.True(SpinWait.SpinUntil(() => TotalBytes() == 3, 5000));
    }

    [Fact]
    public void ByteThresholdFlushesBeforeLongTimer()
    {
        using var writer = new BufferedAuditLogWriter(_directory, null, batchBytes: 6, flushIntervalMs: 60000);
        Assert.True(writer.TryEnqueue("{}"));
        Assert.Equal(0, TotalBytes());
        Assert.True(writer.TryEnqueue("{}"));
        Assert.True(SpinWait.SpinUntil(() => TotalBytes() == 6, 5000));
    }

    [Fact]
    public void SizeRotationPreservesCompleteLinesAndRestartCreatesNewFiles()
    {
        for (int run = 0; run < 2; run++)
        {
            using var writer = new BufferedAuditLogWriter(_directory, null, batchBytes: 12, maxFileBytes: 15);
            for (int i = 0; i < 30; i++)
                Assert.True(writer.TryEnqueue("{}"));
        }
        string[] files = Directory.GetFiles(_directory);
        Assert.True(files.Length > 2);
        foreach (string file in files)
            Assert.InRange(new FileInfo(file).Length, 1, 15);
        Assert.Equal(60, ReadRecords().Count);
    }

    [Fact]
    public void UtcDateChangeRotatesFile()
    {
        long ticks = new DateTime(2026, 10, 15, 23, 59, 59, DateTimeKind.Utc).Ticks;
        using (var writer = new BufferedAuditLogWriter(_directory, null, batchBytes: 3,
                   utcNow: () => new DateTime(Interlocked.Read(ref ticks), DateTimeKind.Utc)))
        {
            Assert.True(writer.TryEnqueue("{}"));
            Assert.True(SpinWait.SpinUntil(() => TotalBytes() == 3, 5000));
            Interlocked.Add(ref ticks, TimeSpan.TicksPerDay);
            Assert.True(writer.TryEnqueue("{}"));
        }
        Assert.Single(Directory.GetFiles(_directory, "audit-20261015-*.ndjson"));
        Assert.Single(Directory.GetFiles(_directory, "audit-20261016-*.ndjson"));
        Assert.Equal(2, ReadRecords().Count);
    }

    [Fact]
    public void FirstRecordAfterIdleMidnightUsesNewDate()
    {
        long ticks = new DateTime(2026, 10, 15, 23, 59, 59, DateTimeKind.Utc).Ticks;
        using (var writer = new BufferedAuditLogWriter(_directory, null,
                   utcNow: () => new DateTime(Interlocked.Read(ref ticks), DateTimeKind.Utc)))
        {
            Interlocked.Add(ref ticks, TimeSpan.TicksPerDay);
            Assert.True(writer.TryEnqueue("{}"));
        }
        string current = Assert.Single(Directory.GetFiles(_directory, "audit-20261016-*.ndjson"));
        Assert.Equal("{}\n", File.ReadAllText(current));
    }

    [Fact]
    public void ConcurrentProducersAreDrainedAndLateRecordsRejected()
    {
        var writer = new BufferedAuditLogWriter(_directory, null, batchBytes: 128);
        try
        {
            Parallel.For(0, 2000, i => Assert.True(writer.TryEnqueue($"{{\"id\":{i}}}")));
        }
        finally { writer.Dispose(); }
        Assert.False(writer.TryEnqueue("{}"));
        var ids = new HashSet<int>();
        foreach (string line in ReadRecords())
        {
            using JsonDocument doc = JsonDocument.Parse(line);
            Assert.True(ids.Add(doc.RootElement.GetProperty("id").GetInt32()));
        }
        Assert.Equal(2000, ids.Count);
        writer.Dispose();
    }

    [Fact]
    public void QueueLimitRejectsExcessWithoutDiscardingAcceptedRecords()
    {
        using (var writer = new BufferedAuditLogWriter(_directory, null, batchBytes: 1024,
                   flushIntervalMs: 60000, maxPendingBytes: 5))
        {
            Assert.True(writer.TryEnqueue("{}"));
            Assert.False(writer.TryEnqueue("{}"));
        }
        Assert.Single(ReadRecords());
    }

    [Fact]
    public void OversizedSingleRecordIsNotSplitAcrossFiles()
    {
        using (var writer = new BufferedAuditLogWriter(_directory, null, batchBytes: 10, maxFileBytes: 10))
        {
            Assert.True(writer.TryEnqueue("{\"text\":\"long record\"}"));
            Assert.True(writer.TryEnqueue("{}"));
        }
        Assert.Equal(2, Directory.GetFiles(_directory).Length);
        Assert.Equal(2, ReadRecords().Count);
    }

    [Fact]
    public void FailedBatchIsRetainedAndRetriedDuringShutdown()
    {
        int fail = 0;
        using var errorSeen = new ManualResetEventSlim();
        var writer = new BufferedAuditLogWriter(_directory, _ => errorSeen.Set(), batchBytes: 3,
            utcNow: () => Interlocked.Exchange(ref fail, 0) == 1 ? throw new IOException("Injected failure") : DateTime.UtcNow);
        try
        {
            Volatile.Write(ref fail, 1);
            Assert.True(writer.TryEnqueue("{}"));
            Assert.True(errorSeen.Wait(5000));
        }
        finally { writer.Dispose(); }
        Assert.Single(ReadRecords());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PartialWriteOrFailedFlushIsRolledBackBeforeRetry(bool failOnFlush)
    {
        int opened = 0;
        using var errorSeen = new ManualResetEventSlim();
        var writer = new BufferedAuditLogWriter(_directory, _ => errorSeen.Set(), batchBytes: 6,
            openFile: (path, mode) => Interlocked.Increment(ref opened) == 1
                ? new FailingFileStream(path, mode, failOnFlush)
                : new FileStream(path, mode, FileAccess.Write, FileShare.Read, 1));
        try
        {
            Assert.True(writer.TryEnqueue("{}"));
            Assert.True(writer.TryEnqueue("{}"));
            Assert.True(errorSeen.Wait(5000));
        }
        finally { writer.Dispose(); }
        Assert.Equal(2, ReadRecords().Count);
        Assert.Equal(6, TotalBytes());
    }

    [Fact]
    public async Task ShutdownWaitsForActiveWriteAndDrainsRemainingBatches()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int calls = 0;
        var writer = new BufferedAuditLogWriter(_directory, null, batchBytes: 3, utcNow: () =>
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                entered.Set();
                if (!release.Wait(5000))
                    throw new TimeoutException();
            }
            return DateTime.UtcNow;
        });
        Task? shutdown = null;
        try
        {
            Assert.True(writer.TryEnqueue("{}"));
            Assert.True(entered.Wait(5000));
            for (int i = 0; i < 1000; i++)
                Assert.True(writer.TryEnqueue("{}"));
            shutdown = Task.Run(writer.Dispose);
            await Task.Delay(50);
            Assert.False(shutdown.IsCompleted);
        }
        finally
        {
            release.Set();
            if (shutdown != null)
                await shutdown.WaitAsync(TimeSpan.FromSeconds(10));
            else
                writer.Dispose();
        }
        Assert.Equal(1001, ReadRecords().Count);
    }

    [Fact]
    public void PermanentFailureIsReportedByShutdownInsteadOfClaimingSuccess()
    {
        int calls = 0;
        var writer = new BufferedAuditLogWriter(_directory, null,
            utcNow: () => Interlocked.Increment(ref calls) > 1 ? throw new IOException("Disk unavailable") : DateTime.UtcNow);
        Assert.True(writer.TryEnqueue("{}"));
        IOException error = Assert.Throws<IOException>(writer.Dispose);
        Assert.Contains("3 bytes unwritten", error.Message);
        Assert.False(writer.TryEnqueue("{}"));
    }

    private sealed class FailingFileStream : FileStream
    {
        private readonly bool _failOnFlush;

        public FailingFileStream(string path, FileMode mode, bool failOnFlush)
            : base(path, mode, FileAccess.Write, FileShare.Read, 1) => _failOnFlush = failOnFlush;

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_failOnFlush)
                base.Write(buffer, offset, count);
            else
            {
                base.Write(buffer, offset, count / 2);
                throw new IOException("Injected partial write");
            }
        }

        public override void Flush(bool flushToDisk)
        {
            if (_failOnFlush)
                throw new IOException("Injected flush failure");
            base.Flush(flushToDisk);
        }
    }

    private long TotalBytes()
    {
        long total = 0;
        foreach (string file in Directory.GetFiles(_directory, "*.ndjson"))
            total += new FileInfo(file).Length;
        return total;
    }

    private List<string> ReadRecords()
    {
        var records = new List<string>();
        foreach (string file in Directory.GetFiles(_directory, "*.ndjson"))
        {
            byte[] bytes = File.ReadAllBytes(file);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf);
            if (bytes.Length > 0)
                Assert.Equal((byte)'\n', bytes[^1]);
            foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
            {
                using JsonDocument doc = JsonDocument.Parse(line);
                records.Add(line);
            }
        }
        return records;
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
