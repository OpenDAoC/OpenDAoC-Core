using System;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.Tests.Blackthorn.Weather;

[TestFixture]
public sealed class BlizzardScheduleTests
{
    private static readonly DateTime From = new(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc);

    private static BlizzardSchedule Default() => new(3, 180, 240, 45);

    [Test]
    public void BlizzardsInOneRealmAreThreeToFourHoursApart()
    {
        var schedule = Default();
        for (var lane = 0; lane < 3; lane++)
        {
            var slot = schedule.Next(lane, From);
            for (var i = 0; i < 500; i++)
            {
                var next = schedule.Next(lane, slot.StartUtc);
                Assert.That((next.StartUtc - slot.StartUtc).TotalMinutes, Is.InRange(180, 240));
                slot = next;
            }
        }
    }

    [Test]
    public void ARareLaneKeepsEveryOtherBlizzard()
    {
        // Hibernia (lane 2) at 241:2: six to eight hours apart, the others unchanged.
        var rare = new BlizzardSchedule(3, 180, 240, 45, everyNth: new[] { 1, 1, 2 });
        var plain = Default();
        var slot = rare.Next(2, From);
        for (var i = 0; i < 500; i++)
        {
            var next = rare.Next(2, slot.StartUtc);
            Assert.That((next.StartUtc - slot.StartUtc).TotalMinutes, Is.InRange(360, 480));
            Assert.That(next.Index - slot.Index, Is.EqualTo(2));
            slot = next;
        }
        Assert.That(rare.Next(0, From), Is.EqualTo(plain.Next(0, From)));
        Assert.That(rare.Next(1, From), Is.EqualTo(plain.Next(1, From)));
    }

    [Test]
    public void ASkippedSlotHasNoCurrentBlizzard()
    {
        var rare = new BlizzardSchedule(3, 180, 240, 45, everyNth: new[] { 1, 1, 2 });
        var kept = rare.Next(2, From);
        var skipped = rare.SlotAt(2, kept.Index + 1);
        Assert.That(rare.Current(2, kept.StartUtc + TimeSpan.FromMinutes(20)), Is.EqualTo(kept));
        Assert.That(rare.Current(2, skipped.StartUtc + TimeSpan.FromMinutes(20)), Is.Null);
        Assert.That(Default().Current(2, skipped.StartUtc + TimeSpan.FromMinutes(20)), Is.EqualTo(skipped));
    }

    [Test]
    public void RealmsTakeTurns()
    {
        var schedule = Default();
        var starts = Enumerable.Range(0, 3).Select(lane => schedule.Next(lane, From).StartUtc).OrderBy(t => t).ToArray();
        // A third of a period (70 min) apart, less up to 15 min of jitter each.
        Assert.That((starts[1] - starts[0]).TotalMinutes, Is.GreaterThanOrEqualTo(40));
        Assert.That((starts[2] - starts[1]).TotalMinutes, Is.GreaterThanOrEqualTo(40));
    }

    [Test]
    public void SameAnswerEveryTime()
    {
        var a = Default().Next(1, From);
        Assert.That(Default().Next(1, From), Is.EqualTo(a));
        Assert.That(new BlizzardSchedule(3, 180, 240, 45, seed: 7).Next(1, From).StartUtc, Is.Not.EqualTo(a.StartUtc));
    }

    [Test]
    public void CurrentCoversWarningAndBlizzardOnly()
    {
        var schedule = Default();
        var slot = schedule.Next(0, From);
        Assert.That(schedule.Current(0, slot.StartUtc - BlizzardSchedule.WarningTime - TimeSpan.FromSeconds(1)), Is.Null);
        Assert.That(schedule.Current(0, slot.StartUtc - BlizzardSchedule.WarningTime), Is.EqualTo(slot));
        Assert.That(schedule.Current(0, slot.StartUtc + TimeSpan.FromMinutes(20)), Is.EqualTo(slot));
        Assert.That(schedule.Current(0, slot.EndUtc), Is.Null);
        Assert.That(slot.EndUtc - slot.StartUtc, Is.EqualTo(TimeSpan.FromMinutes(45)));
    }

    [Test]
    public void PhasesRunWarningBuildUpPeakTaper()
    {
        var slot = Default().Next(2, From);
        Assert.That(BlizzardSchedule.PhaseOf(slot, slot.StartUtc - TimeSpan.FromMinutes(5), out _), Is.EqualTo(BlizzardSchedule.Phase.Warning));
        Assert.That(BlizzardSchedule.PhaseOf(slot, slot.StartUtc + TimeSpan.FromMinutes(5), out var build), Is.EqualTo(BlizzardSchedule.Phase.BuildUp));
        Assert.That(BlizzardSchedule.PhaseOf(slot, slot.StartUtc + TimeSpan.FromMinutes(22), out _), Is.EqualTo(BlizzardSchedule.Phase.Peak));
        Assert.That(BlizzardSchedule.PhaseOf(slot, slot.EndUtc - TimeSpan.FromMinutes(5), out var taper), Is.EqualTo(BlizzardSchedule.Phase.Taper));
        Assert.That(BlizzardSchedule.PhaseOf(slot, slot.EndUtc, out _), Is.EqualTo(BlizzardSchedule.Phase.None));
        Assert.That(build, Is.InRange(0.45, 0.55));
        Assert.That(taper, Is.InRange(0.45, 0.55));
    }

    [Test]
    public void IntensityRisesPeaksAndFallsInSteps()
    {
        Assert.That(BlizzardSchedule.Intensity(BlizzardSchedule.Phase.BuildUp, 0), Is.EqualTo(40));
        Assert.That(BlizzardSchedule.Intensity(BlizzardSchedule.Phase.BuildUp, 1), Is.EqualTo(90));
        Assert.That(BlizzardSchedule.Intensity(BlizzardSchedule.Phase.Peak, 0.5), Is.EqualTo(100));
        Assert.That(BlizzardSchedule.Intensity(BlizzardSchedule.Phase.Taper, 0), Is.EqualTo(90));
        Assert.That(BlizzardSchedule.Intensity(BlizzardSchedule.Phase.Taper, 1), Is.EqualTo(30));
        Assert.That(BlizzardSchedule.Intensity(BlizzardSchedule.Phase.None, 0.5), Is.EqualTo(0));
        for (var p = 0.0; p <= 1.0; p += 0.01)
            Assert.That(BlizzardSchedule.Intensity(BlizzardSchedule.Phase.BuildUp, p) % 10, Is.EqualTo(0));
    }

    [Test]
    public void DurationAlwaysEndsBeforeTheNextWarning()
    {
        var schedule = new BlizzardSchedule(1, 60, 60, 500);
        Assert.That(schedule.Duration + BlizzardSchedule.WarningTime, Is.LessThan(schedule.MinInterval));
    }
}
