using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS;

namespace Blackthorn.UnitTests;

[CollectionDefinition("Spell lookup cache", DisableParallelization = true)]
public sealed class SpellLookupCollection { }

[Collection("Spell lookup cache")]
public sealed class SkillBaseFindSpellTests : SkillBase, IDisposable
{
    private const int Id = 2_100_100_000;
    private const int OtherId = Id + 1;
    private const int MissingId = Id + 2;
    private readonly string _key = "find-spell-test-" + Guid.NewGuid().ToString("N");
    private readonly string _otherKey = "find-spell-other-" + Guid.NewGuid().ToString("N");
    private static readonly ReaderWriterLockSlim Sync = (ReaderWriterLockSlim)typeof(SkillBase)
        .GetField("m_syncLockUpdates", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
    private SpellLine Line => new(_key, "Lookup test", "", false);

    private static Spell Make(int id, int level, string name = "Test") => new(name, id, 1, level, 0, eSpellType.DirectDamage);

    private void Seed(List<Spell> lineSpells, Spell? global = null)
    {
        Sync.EnterWriteLock();
        try
        {
            m_lineSpells[_key] = lineSpells;
            if (global != null) m_spellIndex[global.ID] = global;
        }
        finally { Sync.ExitWriteLock(); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void FindsFirstMiddleAndLastWithLineLevelAndDetachedClone(int position)
    {
        Spell original = Make(Id, 37, "Line");
        var spells = new List<Spell> { Make(OtherId, 2), Make(OtherId, 3) };
        spells.Insert(position, original);
        Seed(spells, Make(Id, 1, "Global"));
        Spell found = FindSpell(Id, Line);
        Assert.NotSame(original, found);
        Assert.Equal("Line", found.Name);
        Assert.Equal(37, found.Level);
        found.Level = 99;
        Spell again = FindSpell(Id, Line);
        Assert.NotSame(found, again);
        Assert.Equal(37, again.Level);
        Assert.Equal(37, original.Level);
    }

    [Fact]
    public void DuplicateIdsReturnTheFirstLineOccurrence()
    {
        Seed([Make(Id, 12, "First"), Make(Id, 42, "Second")], Make(Id, 1, "Global"));
        Spell found = FindSpell(Id, Line);
        Assert.Equal("First", found.Name);
        Assert.Equal(12, found.Level);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("unknown")]
    [InlineData("empty")]
    [InlineData("missing-id")]
    public void FallbackReturnsDetachedGlobalSpell(string kind)
    {
        Spell global = Make(Id, 1, "Global");
        Seed(kind == "missing-id" ? [Make(OtherId, 20)] : [], global);
        SpellLine? line = kind == "null" ? null : kind == "unknown" ? new(_otherKey, "Unknown", "", false) : Line;
        Spell found = FindSpell(Id, line);
        Assert.NotSame(global, found);
        Assert.Equal("Global", found.Name);
        Assert.Equal(1, found.Level);
        found.Level = 90;
        Assert.Equal(1, FindSpell(Id, line).Level);
    }

    [Fact]
    public void MissingSpellDoesNotBorrowAnotherLinesVariant()
    {
        Seed([Make(OtherId, 2)]);
        Sync.EnterWriteLock();
        try { m_lineSpells[_otherKey] = [Make(Id, 40)]; }
        finally { Sync.ExitWriteLock(); }
        Assert.Null(FindSpell(Id, Line));
        Assert.Null(FindSpell(MissingId, null));
    }

    [Fact]
    public void NullLineKeyStillThrowsAndReleasesReadLock()
    {
        Assert.Throws<ArgumentNullException>(() => FindSpell(Id, new SpellLine(null!, "Invalid", "", false)));
        Assert.False(Sync.IsReadLockHeld);
        Assert.True(Sync.TryEnterWriteLock(TimeSpan.FromSeconds(1)));
        Sync.ExitWriteLock();
    }

    [Fact]
    public void CloneFailurePropagatesAndReleasesReadLock()
    {
        Seed([new ThrowingSpell(Id)]);
        Assert.Throws<InvalidOperationException>(() => FindSpell(Id, Line));
        Assert.False(Sync.IsReadLockHeld);
        Seed([Make(Id, 15)]);
        Assert.Equal(15, FindSpell(Id, Line).Level);
    }

    [Fact]
    public void LineCloneIsProtectedFromWritersUntilComplete()
    {
        using var cloning = new ManualResetEventSlim();
        using var releaseClone = new ManualResetEventSlim();
        Seed([new BlockingSpell(Id, cloning, releaseClone)]);
        Task<Spell> reader = Task.Run(() => FindSpell(Id, Line));
        try
        {
            Assert.True(cloning.Wait(TimeSpan.FromSeconds(5)));
            bool acquired = Sync.TryEnterWriteLock(100);
            if (acquired) Sync.ExitWriteLock();
            Assert.False(acquired);
        }
        finally { releaseClone.Set(); }
        Assert.Equal(22, reader.GetAwaiter().GetResult().Level);
        Assert.True(Sync.TryEnterWriteLock(TimeSpan.FromSeconds(1)));
        Sync.ExitWriteLock();
    }

    [Fact]
    public void ConcurrentLineReplacementAndRemovalPreserveValidClonesAndFallback()
    {
        Seed([Make(Id, 12, "Old")], Make(Id, 1, "Global"));
        SpellLine line = Line;
        using var start = new ManualResetEventSlim();
        var readers = new Task[4];
        for (int worker = 0; worker < readers.Length; worker++)
        {
            readers[worker] = Task.Run(() =>
            {
                start.Wait();
                for (int i = 0; i < 1500; i++)
                {
                    Spell result = FindSpell(Id, line);
                    Assert.True(result.Name == "Old" && result.Level == 12 || result.Name == "New" && result.Level == 45 || result.Name == "Global" && result.Level == 1);
                    result.Level = 99;
                }
            });
        }
        Task writer = Task.Run(() =>
        {
            start.Wait();
            for (int i = 0; i < 500; i++)
            {
                Sync.EnterWriteLock();
                try
                {
                    if (i % 3 == 0) m_lineSpells.Remove(_key);
                    else m_lineSpells[_key] = [i % 3 == 1 ? Make(Id, 45, "New") : Make(Id, 12, "Old")];
                }
                finally { Sync.ExitWriteLock(); }
            }
        });
        start.Set();
        Task.WhenAll(Task.WhenAll(readers), writer).GetAwaiter().GetResult();
    }

    [Fact]
    public void PublicLineUpdatesAreSeenWithoutAnAdditionalIndex()
    {
        Seed([Make(Id, 12)], Make(Id, 1));
        AddSpellToSpellLine(_key, Id, 48);
        Assert.Equal(48, FindSpell(Id, Line).Level);
        Assert.Equal(1, FindSpell(Id, null).Level);
    }

    public void Dispose()
    {
        Sync.EnterWriteLock();
        try
        {
            m_lineSpells.Remove(_key);
            m_lineSpells.Remove(_otherKey);
            m_spellIndex.Remove(Id);
        }
        finally { Sync.ExitWriteLock(); }
    }

    private sealed class ThrowingSpell(int id) : Spell("Throwing", id, 1, 1, 0, eSpellType.DirectDamage)
    {
        public override Skill Clone() => throw new InvalidOperationException("Expected clone failure.");
    }

    private sealed class BlockingSpell(int id, ManualResetEventSlim cloning, ManualResetEventSlim release)
        : Spell("Blocking", id, 1, 22, 0, eSpellType.DirectDamage)
    {
        public override Skill Clone()
        {
            cloning.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Writer test did not release clone.");
            return base.Clone();
        }
    }
}
