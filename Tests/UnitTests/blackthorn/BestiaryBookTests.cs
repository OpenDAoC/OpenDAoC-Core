using DOL.GS;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public class BestiaryBookTests
{
    private const ushort Downs = 1, Forest = 2, Swamp = 3, Elsewhere = 4;

    private static ZoneBestiary.Entry Entry(string name, int minLevel, int maxLevel, params string[] drops)
    {
        var entry = new ZoneBestiary.Entry
        {
            name = name,
            habitats = new List<ZoneBestiary.Spot> { new(2048, 2048, 3) },
        };
        entry.AddSpawn(minLevel);
        entry.AddSpawn(maxLevel);
        foreach (string drop in drops)
            entry.drops.Add(drop);
        return entry;
    }

    private static readonly Dictionary<ushort, ZoneBestiary.Entry[]> World = new()
    {
        [Downs] = new[] { Entry("badger", 2, 4, "badger pelt"), Entry("wolf pup", 3, 5), Entry("young boar", 1, 2) },
        [Forest] = new[] { Entry("Badger", 8, 10, "badger claw"), Entry("forest troll", 20, 22) },
        [Swamp] = new[] { Entry("bog creeper", 14, 16), Entry("swamp rat", 12, 13, "rat tail") },
        [Elsewhere] = new[] { Entry("ice wolf", 30, 32) },
    };

    private static BestiaryBook.Book Build(IReadOnlyCollection<string> discovered, ushort[] tomes = null, ushort? current = null,
        Dictionary<string, DateTime> dates = null)
    {
        ZoneBestiary.Publish(World);
        return BestiaryBook.Build(new BestiaryBook.Input
        {
            Discovered = discovered,
            DiscoveredAt = dates ?? new Dictionary<string, DateTime>(),
            TomeZones = new HashSet<ushort>(tomes ?? Array.Empty<ushort>()),
            CurrentZoneId = current,
            ForZone = id => World.TryGetValue(id, out var entries) ? entries : Array.Empty<ZoneBestiary.Entry>(),
            ForSpecies = name => World.SelectMany(z => z.Value.Where(e => e.name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(e => (z.Key, e))).ToList(),
            Zone = id => new BestiaryBook.ZoneInfo(id, $"Zone {id}", 1, 65536, 65536, false),
        });
    }

    [Fact]
    public void DugSpeciesListsEveryHomeWithMergedLevelsAndDrops()
    {
        var book = Build(new[] { "Badger" });

        var badger = Assert.Single(book.species);
        Assert.True(badger.discovered);
        Assert.Equal(2, badger.minLevel);
        Assert.Equal(10, badger.maxLevel);
        Assert.Equal(new[] { Downs, Forest }, badger.homes.Select(h => h.zoneId).OrderBy(id => id));
        Assert.Equal(new[] { "badger claw", "badger pelt" }, badger.drops);
        Assert.Equal(1, book.discovered);

        // Both zones it lives in are listed, counted but not named beyond what was dug.
        Assert.Equal(new[] { Downs, Forest }, book.zones.Select(z => z.id).OrderBy(id => id));
        var downs = book.zones.Single(z => z.id == Downs);
        Assert.Equal((3, 1, 1), (downs.total, downs.discovered, downs.known));
    }

    [Fact]
    public void TomeRevealsItsZoneWithoutCountingAsDugOrLeakingOtherZones()
    {
        var book = Build(Array.Empty<string>(), tomes: new[] { Swamp });

        var swamp = Assert.Single(book.zones);
        Assert.True(swamp.tome);
        Assert.Equal((2, 0, 2), (swamp.total, swamp.discovered, swamp.known));
        Assert.Equal(new[] { "bog creeper", "swamp rat" }, book.species.Select(s => s.name));
        Assert.All(book.species, s => Assert.False(s.discovered));
        Assert.All(book.species, s => Assert.Null(s.discoveredAt));
        Assert.Equal(0, book.discovered);
    }

    [Fact]
    public void TomeRevealedSpeciesOnlyShowsTomeZoneHomes()
    {
        var book = Build(Array.Empty<string>(), tomes: new[] { Forest });

        var badger = book.species.Single(s => s.name == "Badger");
        Assert.Equal(new[] { Forest }, badger.homes.Select(h => h.zoneId));
        Assert.DoesNotContain(book.zones, z => z.id == Downs);
    }

    [Fact]
    public void CurrentZoneIsListedBeforeAnythingIsFoundThere()
    {
        var book = Build(Array.Empty<string>(), current: Elsewhere);

        var zone = Assert.Single(book.zones);
        Assert.Equal((Elsewhere, 1, 0, 0), (zone.id, zone.total, zone.discovered, zone.known));
        Assert.Empty(book.species);
    }

    [Fact]
    public void DiscoveryDateIsIsoUtcAndOnlyForDugSpecies()
    {
        var at = new DateTime(2026, 11, 20, 18, 30, 0, DateTimeKind.Utc);
        var book = Build(new[] { "swamp rat" }, tomes: new[] { Swamp },
            dates: new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase) { ["Swamp Rat"] = at, ["bog creeper"] = at });

        Assert.Equal(at, DateTime.Parse(book.species.Single(s => s.name == "swamp rat").discoveredAt).ToUniversalTime());
        Assert.Null(book.species.Single(s => s.name == "bog creeper").discoveredAt);
    }

    [Fact]
    public void SpeciesWithoutHabitatIsStillListed()
    {
        var book = Build(new[] { "Lord Named" });

        var named = Assert.Single(book.species);
        Assert.Empty(named.homes);
        Assert.Equal((0, 0), (named.minLevel, named.maxLevel));
        Assert.Empty(book.zones);
    }

    [Fact]
    public void ZoneBestiaryIndexFindsSpeciesAcrossZonesIgnoringCase()
    {
        ZoneBestiary.Publish(World);

        Assert.Equal(new[] { Downs, Forest }, ZoneBestiary.ForSpecies(" BADGER ").Select(h => h.zoneId).OrderBy(id => id));
        Assert.Empty(ZoneBestiary.ForSpecies("dragon"));
        Assert.Equal(3, ZoneBestiary.ForZone(Downs).Count);
    }

    [Theory]
    [InlineData(new[] { "bestiary" }, false)]
    [InlineData(new[] { "bestiary", "list" }, true)]
    [InlineData(new[] { "bestiary", "LIST", "2" }, true)]
    [InlineData(new[] { "bestiary", "3" }, true)]
    [InlineData(new[] { "bestiary", "wolf" }, false)]
    public void SlashBestiaryOpensTheWindowUnlessAListIsAsked(string[] args, bool list) =>
        Assert.Equal(list, DOL.GS.Commands.BestiaryCommandHandler.WantsTextList(args));

    [Fact]
    public void TomeAloneNeverRevealsWhereASpeciesLives()
    {
        var book = Build(new[] { "swamp rat" }, tomes: new[] { Swamp });

        // The tome names it and its zone, with levels and spawn counts...
        var creeper = book.species.Single(s => s.name == "bog creeper");
        Assert.False(creeper.discovered);
        Assert.Equal(Swamp, Assert.Single(creeper.homes).zoneId);
        Assert.Equal((14, 16), (creeper.minLevel, creeper.maxLevel));

        // ...but where it lives is only given for a species dug up.
        ZoneBestiary.Publish(World);
        Assert.Null(BestiaryBook.Habitats("bog creeper", dug: false));
        var rat = Assert.Single(BestiaryBook.Habitats("swamp rat", dug: true));
        Assert.Equal(Swamp, rat.zoneId);
        Assert.NotEmpty(rat.habitats);
    }

    [Fact]
    public void HabitatsListEveryZoneADugSpeciesLivesIn()
    {
        ZoneBestiary.Publish(World);
        var badger = BestiaryBook.Habitats(" BADGER ", dug: true);
        Assert.Equal(new[] { Downs, Forest }, badger.Select(h => h.zoneId).OrderBy(id => id));
        Assert.Empty(BestiaryBook.Habitats("nothing like it", dug: true));
        Assert.Null(BestiaryBook.Habitats("", dug: true));
    }

    [Fact]
    public void BookCarriesNoHabitatCells()
    {
        // The cells are fetched per species (GET /bestiary/habitats), not with the book every open and dig reloads.
        Assert.Null(typeof(BestiaryBook.HomeDto).GetProperty("habitats"));
    }

    [Fact]
    public void ZoneMapBestiaryShowsHabitatsOnlyForDugSpecies()
    {
        ZoneBestiary.Publish(World);
        Func<string, bool> dug = name => name == "swamp rat";

        var withTome = ZoneBestiary.ForPlayer(Swamp, tomeUnlocked: true, dug);
        Assert.Equal(new[] { "bog creeper", "swamp rat" }, withTome.Select(e => e.name));
        var creeper = withTome.Single(e => e.name == "bog creeper");
        Assert.False(creeper.located);
        Assert.Empty(creeper.habitats);
        Assert.Equal((14, 16, 2), (creeper.minLevel, creeper.maxLevel, creeper.spawnCount));
        Assert.Same(creeper, ZoneBestiary.ForPlayer(Swamp, true, dug).Single(e => e.name == "bog creeper"));
        var rat = withTome.Single(e => e.name == "swamp rat");
        Assert.True(rat.located);
        Assert.NotEmpty(rat.habitats);
        Assert.Equal(new[] { "rat tail" }, rat.drops);

        // The shared entry itself keeps its habitats.
        Assert.NotEmpty(World[Swamp].Single(e => e.name == "bog creeper").habitats);

        var withoutTome = ZoneBestiary.ForPlayer(Swamp, tomeUnlocked: false, dug);
        Assert.Equal(new[] { "swamp rat" }, withoutTome.Select(e => e.name));
    }
}
