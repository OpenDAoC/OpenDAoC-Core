using System;
using System.Collections.Generic;
using System.Threading;

namespace DOL.GS.Keeps
{
	public sealed class KeepCombatDamageWindow
	{
		private readonly Lock _sync = new();
		private readonly Dictionary<object, DamageWindow> _damageByTarget = new();

		public bool AddDamage(object target, int targetMaxHealth, int damageAmount, long currentTick, int thresholdPercent, int windowMinutes)
		{
			if (target == null || targetMaxHealth <= 0 || damageAmount <= 0)
				return false;

			if (thresholdPercent <= 0 || windowMinutes <= 0)
				return true;

			long windowMilliseconds = windowMinutes * 60L * 1000L;
			long oldestAllowedTick = currentTick - windowMilliseconds;
			long requiredDamage = Math.Max(1, (long)Math.Ceiling(targetMaxHealth * (thresholdPercent / 100.0)));

			lock (_sync)
			{
				if (!_damageByTarget.TryGetValue(target, out DamageWindow window))
				{
					window = new DamageWindow();
					_damageByTarget[target] = window;
				}

				window.RemoveOlderThan(oldestAllowedTick);
				window.Add(currentTick, damageAmount);

				return window.TotalDamage >= requiredDamage;
			}
		}

		public void Clear()
		{
			lock (_sync)
				_damageByTarget.Clear();
		}

		private sealed class DamageWindow
		{
			private readonly Queue<DamageSample> _samples = new();

			public long TotalDamage { get; private set; }

			public void Add(long tick, int damage)
			{
				_samples.Enqueue(new DamageSample(tick, damage));
				TotalDamage += damage;
			}

			public void RemoveOlderThan(long oldestAllowedTick)
			{
				while (_samples.Count > 0 && _samples.Peek().Tick < oldestAllowedTick)
				{
					TotalDamage -= _samples.Dequeue().Damage;
				}
			}
		}

		private readonly record struct DamageSample(long Tick, int Damage);
	}
}
