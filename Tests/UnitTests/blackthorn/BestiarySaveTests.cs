using System.Collections.Concurrent;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

/// <summary>The account bestiary row is written off the game loop (Bestiary.QueueSave).</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class BestiarySaveCollection
{
    public const string Name = "Bestiary saves";
}

[Collection(BestiarySaveCollection.Name)]
public class BestiarySaveTests : IDisposable
{
    private readonly Action<string, byte[]> original = Bestiary.WriteBook;

    public void Dispose()
    {
        Assert.True(Bestiary.FlushSaves(5000));
        Bestiary.WriteBook = original;
    }

    [Fact]
    public void DigsDuringASlowWriteAreFoldedIntoOneLaterWriteOfTheNewestBits()
    {
        var writes = new ConcurrentQueue<byte[]>();
        using var firstStarted = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int writing = 0, mostAtOnce = 0;
        Bestiary.WriteBook = (_, bits) =>
        {
            int now = Interlocked.Increment(ref writing);
            mostAtOnce = Math.Max(mostAtOnce, now);
            firstStarted.Set();
            release.Wait(5000);
            writes.Enqueue(bits);
            Interlocked.Decrement(ref writing);
        };

        string account = "save-fold-" + Guid.NewGuid();
        byte[] a = { 1 }, b = { 3 }, c = { 7 };
        Bestiary.QueueSave(account, a);
        Assert.True(firstStarted.Wait(5000));
        Bestiary.QueueSave(account, b);
        Bestiary.QueueSave(account, c);
        release.Set();
        Assert.True(Bestiary.FlushSaves(5000));

        Assert.Equal(new[] { a, c }, writes.ToArray());
        Assert.Equal(1, mostAtOnce);
    }

    [Fact]
    public void QueueSaveReturnsBeforeTheWriteIsDone()
    {
        using var release = new ManualResetEventSlim();
        byte[] written = null;
        Bestiary.WriteBook = (_, bits) =>
        {
            release.Wait(5000);
            written = bits;
        };

        byte[] bits = { 5 };
        Bestiary.QueueSave("save-async-" + Guid.NewGuid(), bits);
        Assert.Null(written);
        Assert.False(Bestiary.FlushSaves(50));

        release.Set();
        Assert.True(Bestiary.FlushSaves(5000));
        Assert.Same(bits, written);
    }

    [Fact]
    public void AccountsAreWrittenIndependently()
    {
        var written = new ConcurrentDictionary<string, byte[]>();
        Bestiary.WriteBook = (account, bits) => written[account] = bits;

        string first = "save-a-" + Guid.NewGuid(), second = "save-b-" + Guid.NewGuid();
        Bestiary.QueueSave(first, new byte[] { 1 });
        Bestiary.QueueSave(second, new byte[] { 2 });
        Assert.True(Bestiary.FlushSaves(5000));

        Assert.Equal(new byte[] { 1 }, written[first]);
        Assert.Equal(new byte[] { 2 }, written[second]);
    }

    [Fact]
    public void AFailedWriteDoesNotStopTheNextOne()
    {
        int calls = 0;
        byte[] last = null;
        Bestiary.WriteBook = (_, bits) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new InvalidOperationException("database down");
            last = bits;
        };

        string account = "save-fail-" + Guid.NewGuid();
        Bestiary.QueueSave(account, new byte[] { 1 });
        Assert.True(Bestiary.FlushSaves(5000));
        Bestiary.QueueSave(account, new byte[] { 3 });
        Assert.True(Bestiary.FlushSaves(5000));

        Assert.Equal(new byte[] { 3 }, last);
    }
}
