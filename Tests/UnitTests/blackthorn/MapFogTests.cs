using System.Diagnostics;
using DOL.Database;
using DOL.GS.MapFog;
using Xunit.Abstractions;

namespace Blackthorn.UnitTests;

public sealed class MapFogTests
{
    private const int Zone = 65536;
    private readonly ITestOutputHelper _output;

    public MapFogTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Reveal_is_a_disc_around_the_cell_centre()
    {
        byte[] grid = new byte[MapFogGrid.ByteCount];
        int cell = MapFogGrid.CellIndex(32768, 32768, Zone, Zone);
        Assert.True(MapFogGrid.Stamp(grid, cell, MapFogGrid.GetDisc(Zone, Zone)));

        int cx = cell % MapFogGrid.GridSize;
        int cy = cell / MapFogGrid.GridSize;
        double cellSize = Zone / (double)MapFogGrid.GridSize;
        for (int y = 0; y < MapFogGrid.GridSize; y++)
        {
            for (int x = 0; x < MapFogGrid.GridSize; x++)
            {
                double dx = (x - cx) * cellSize;
                double dy = (y - cy) * cellSize;
                bool inside = dx * dx + dy * dy <= (double)MapFogGrid.RevealRadius * MapFogGrid.RevealRadius;
                Assert.Equal(inside, MapFogGrid.IsSet(grid, y * MapFogGrid.GridSize + x));
            }
        }

        // 4000 units on 512 unit cells: a disc of about pi * 7.8^2 = 192 cells.
        int revealed = MapFogGrid.CountRevealed(grid);
        Assert.InRange(revealed, 170, 215);
        Assert.False(MapFogGrid.Stamp(grid, cell, MapFogGrid.GetDisc(Zone, Zone)));
    }

    [Fact]
    public void Reveal_is_clipped_at_the_zone_edge()
    {
        byte[] grid = new byte[MapFogGrid.ByteCount];
        Assert.True(MapFogGrid.Stamp(grid, MapFogGrid.CellIndex(0, 0, Zone, Zone), MapFogGrid.GetDisc(Zone, Zone)));
        Assert.True(MapFogGrid.IsSet(grid, 0));
        Assert.False(MapFogGrid.IsSet(grid, MapFogGrid.GridSize - 1));
        Assert.False(MapFogGrid.IsSet(grid, (MapFogGrid.GridSize - 1) * MapFogGrid.GridSize));
        Assert.Equal(-1, MapFogGrid.CellIndex(Zone, 10, Zone, Zone));
        Assert.Equal(-1, MapFogGrid.CellIndex(-1, 10, Zone, Zone));
    }

    [Fact]
    public void Pack_round_trips_and_is_small_for_a_mostly_fogged_zone()
    {
        byte[] grid = new byte[MapFogGrid.ByteCount];
        MapFogGrid.Stamp(grid, MapFogGrid.CellIndex(20000, 41000, Zone, Zone), MapFogGrid.GetDisc(Zone, Zone));
        string packed = MapFogGrid.Pack(grid);
        Assert.Equal(grid, MapFogGrid.Unpack(packed));
        Assert.True(packed.Length < 200, $"packed {packed.Length} chars");
        Assert.Equal(new byte[MapFogGrid.ByteCount], MapFogGrid.Unpack("not base64!"));
    }

    [Fact]
    public void Moving_inside_one_cell_does_nothing_and_saves_only_changed_zones()
    {
        var fog = new PlayerMapFog("char-1");
        // 600 and 900 both fall in cell (1, 1) of a 512 unit grid.
        Assert.True(fog.OnMove(1, 600, 600, Zone, Zone));
        Assert.False(fog.OnMove(1, 900, 700, Zone, Zone));
        Assert.False(fog.OnMove(1, 900, 900, Zone, Zone));

        var dirty = fog.TakeDirty();
        Assert.NotNull(dirty);
        Assert.Single(dirty);
        Assert.Null(fog.TakeDirty());
    }

    [Fact]
    public void Loaded_rows_merge_with_reveals_made_before_the_load()
    {
        var stored = new byte[MapFogGrid.ByteCount];
        MapFogGrid.Stamp(stored, MapFogGrid.CellIndex(50000, 50000, Zone, Zone), MapFogGrid.GetDisc(Zone, Zone));

        var fog = new PlayerMapFog("char-1");
        fog.OnMove(1, 1000, 1000, Zone, Zone);
        fog.Load(new[] { new DBCharacterMapFog { CharacterID = "char-1", ZoneID = 1, Cells = MapFogGrid.Pack(stored) } });

        byte[] grid = fog.CopyGrid(1)!;
        Assert.True(MapFogGrid.IsSet(grid, MapFogGrid.CellIndex(1000, 1000, Zone, Zone)));
        Assert.True(MapFogGrid.IsSet(grid, MapFogGrid.CellIndex(50000, 50000, Zone, Zone)));
        Assert.NotNull(fog.TakeDirty());
    }

    [Fact]
    public void Movement_cost_stays_tiny_for_thousands_of_players()
    {
        const int players = 2000;
        const int updates = 300; // 60 s of running at 5 position updates a second
        var fogs = new PlayerMapFog[players];
        var rng = new Random(5);
        var pos = new (double X, double Y, double A)[players];
        for (int i = 0; i < players; i++)
        {
            fogs[i] = new PlayerMapFog($"c{i}");
            pos[i] = (rng.Next(2000, 63000), rng.Next(2000, 63000), rng.NextDouble() * Math.PI * 2);
        }

        // Warm up the disc cache and JIT.
        fogs[0].OnMove(1, 100, 100, Zone, Zone);

        long reveals = 0;
        var sw = Stopwatch.StartNew();
        for (int u = 0; u < updates; u++)
        {
            for (int i = 0; i < players; i++)
            {
                var p = pos[i];
                // Run speed ~ 190 units per 200 ms update, with a slow turn.
                p.A += (rng.NextDouble() - 0.5) * 0.3;
                p.X = Math.Clamp(p.X + Math.Cos(p.A) * 190, 0, Zone - 1);
                p.Y = Math.Clamp(p.Y + Math.Sin(p.A) * 190, 0, Zone - 1);
                pos[i] = p;
                if (fogs[i].OnMove(1, (int)p.X, (int)p.Y, Zone, Zone))
                {
                    reveals++;
                }
            }
        }

        sw.Stop();
        double perUpdateNs = sw.Elapsed.TotalMilliseconds * 1e6 / (players * (double)updates);
        _output.WriteLine($"{players * updates:N0} moves, {reveals:N0} reveals, {sw.Elapsed.TotalMilliseconds:F1} ms, {perUpdateNs:F0} ns per move");

        // Generous bound so slow CI machines pass; locally this is tens of ns.
        Assert.True(perUpdateNs < 2000, $"{perUpdateNs:F0} ns per move");
    }
}
