using System;

namespace DOL.GS
{
	/// <summary>
	/// When each realm's blizzards happen: worked out from UTC alone, so every
	/// restart (and every server) agrees without storing anything.
	/// Lane n of N starts n/N of a period later than lane 0, so realms take turns.
	/// Each blizzard's start is jittered by up to a quarter of (max - min) either
	/// way, which keeps any two in a row between min and max apart.
	/// A lane can keep only every Nth slot (rarer blizzards in one realm).
	/// </summary>
	public sealed class BlizzardSchedule
	{
		public enum Phase
		{
			None,
			Warning,
			BuildUp,
			Peak,
			Taper,
		}

		public readonly record struct Slot(int Lane, long Index, DateTime StartUtc, DateTime EndUtc);

		public static readonly DateTime Epoch = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

		public static readonly TimeSpan WarningTime = TimeSpan.FromMinutes(10);

		public int LaneCount { get; }
		public TimeSpan MinInterval { get; }
		public TimeSpan MaxInterval { get; }
		public TimeSpan Duration { get; }
		public ulong Seed { get; }
		private readonly int[] _everyNth;

		private TimeSpan Period => TimeSpan.FromTicks((MinInterval.Ticks + MaxInterval.Ticks) / 2);
		private long Spread => (MaxInterval.Ticks - MinInterval.Ticks) / 4;

		public BlizzardSchedule(int laneCount, int minMinutes, int maxMinutes, int durationMinutes, ulong seed = 0x426C697A7A617264UL,
			int[] everyNth = null)
		{
			LaneCount = Math.Max(1, laneCount);
			_everyNth = everyNth ?? Array.Empty<int>();
			var min = Math.Max(30, minMinutes);
			var max = Math.Max(min, maxMinutes);
			MinInterval = TimeSpan.FromMinutes(min);
			MaxInterval = TimeSpan.FromMinutes(max);
			// A blizzard always ends (and its warning fits) before the next one starts.
			Duration = TimeSpan.FromMinutes(Math.Clamp(durationMinutes, 5, min - (int) WarningTime.TotalMinutes - 5));
			Seed = seed;
		}

		public Slot SlotAt(int lane, long index)
		{
			var nominal = Epoch.Ticks + index * Period.Ticks + Period.Ticks * lane / LaneCount;
			var jitter = (long) ((Unit(Seed, lane, index) * 2.0 - 1.0) * Spread);
			var start = new DateTime(nominal + jitter, DateTimeKind.Utc);
			return new Slot(lane, index, start, start + Duration);
		}

		/// <summary>1 for every slot, 2 for every other one, ...</summary>
		public int EveryNth(int lane)
		{
			return lane >= 0 && lane < _everyNth.Length ? Math.Max(1, _everyNth[lane]) : 1;
		}

		/// <summary>Whether this lane has a blizzard in this slot.</summary>
		public bool Kept(int lane, long index)
		{
			var n = EveryNth(lane);
			return n <= 1 || ((index % n) + n) % n == 0;
		}

		/// <summary>The blizzard going on at this moment, or whose warning has begun.</summary>
		public Slot? Current(int lane, DateTime utc)
		{
			var guess = IndexNear(lane, utc);
			for (var k = guess - 1; k <= guess + 1; k++)
			{
				if (!Kept(lane, k))
					continue;
				var slot = SlotAt(lane, k);
				if (utc >= slot.StartUtc - WarningTime && utc < slot.EndUtc)
					return slot;
			}
			return null;
		}

		/// <summary>The next blizzard to start after this moment.</summary>
		public Slot Next(int lane, DateTime utc)
		{
			for (var k = IndexNear(lane, utc) - 1; ; k++)
			{
				if (!Kept(lane, k))
					continue;
				var slot = SlotAt(lane, k);
				if (slot.StartUtc > utc)
					return slot;
			}
		}

		/// <summary>Build-up and taper take a little under a quarter each (10 of 45 minutes).</summary>
		public static Phase PhaseOf(Slot slot, DateTime utc, out double progress)
		{
			progress = 0;
			if (utc < slot.StartUtc - WarningTime || utc >= slot.EndUtc)
				return Phase.None;
			if (utc < slot.StartUtc)
			{
				progress = (utc - (slot.StartUtc - WarningTime)).TotalSeconds / WarningTime.TotalSeconds;
				return Phase.Warning;
			}
			var length = (slot.EndUtc - slot.StartUtc).TotalSeconds;
			var ramp = length * 2.0 / 9.0;
			var t = (utc - slot.StartUtc).TotalSeconds;
			if (t < ramp)
			{
				progress = t / ramp;
				return Phase.BuildUp;
			}
			if (t >= length - ramp)
			{
				progress = (t - (length - ramp)) / ramp;
				return Phase.Taper;
			}
			progress = (t - ramp) / (length - 2 * ramp);
			return Phase.Peak;
		}

		/// <summary>
		/// Storm intensity for the weather packet. The client's snow is full by 100; above that
		/// the game pulls its draw distance in steeply (100: ~4000 units, 120: ~1700), so the
		/// blizzard peaks at 100.
		/// </summary>
		public static ushort Intensity(Phase phase, double progress)
		{
			progress = Math.Clamp(progress, 0, 1);
			// Steps of 10, so a ramp re-sends the storm every minute or so, not every tick.
			static ushort Step(double value) => (ushort) (Math.Round(value / 10.0) * 10);
			return phase switch
			{
				Phase.BuildUp => Step(40 + 50 * progress),
				Phase.Peak => 100,
				Phase.Taper => Step(90 - 60 * progress),
				_ => 0,
			};
		}

		private long IndexNear(int lane, DateTime utc)
		{
			var offset = Period.Ticks * lane / LaneCount;
			return (long) Math.Floor((utc.Ticks - Epoch.Ticks - offset) / (double) Period.Ticks);
		}

		private static double Unit(ulong seed, int lane, long index)
		{
			// SplitMix64 over the three numbers: the same answer on every machine.
			var x = seed ^ ((ulong) lane * 0x9E3779B97F4A7C15UL) ^ ((ulong) index * 0xBF58476D1CE4E5B9UL);
			x += 0x9E3779B97F4A7C15UL;
			x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
			x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
			x ^= x >> 31;
			return (x >> 11) * (1.0 / (1UL << 53));
		}
	}
}
