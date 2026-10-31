using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DOL.GS.Bots
{
    /// <summary>
    /// The settings a party plays by that it can tune for itself: when to rest and get up, when the
    /// puller chains the next pull, how big a pack to take, how far to walk for a camp of its own.
    /// Each party has its own; the ones that kill most for the fewest deaths spread (see
    /// <see cref="BotEvolution"/>). Saved with the party as "key=value;...".
    /// </summary>
    public sealed class BotPolicy
    {
        /// <summary>A setting: its name, default, and the bounds evolution keeps it within.</summary>
        public sealed record Knob(string Name, double Default, double Min, double Max);

        public static readonly Knob RestBelowManaKnob = new("restBelowMana", 25, 10, 45);
        public static readonly Knob RestUntilHealthKnob = new("restUntilHealth", 75, 55, 95);
        public static readonly Knob RestUntilManaKnob = new("restUntilMana", 60, 35, 90);
        public static readonly Knob ChainPullHealthKnob = new("chainPullHealth", 50, 20, 80);
        public static readonly Knob MaxPackKnob = new("maxPack", 4, 1, 5);
        public static readonly Knob NearCampKnob = new("nearCamp", 25_000, 8_000, 50_000);

        public static readonly IReadOnlyList<Knob> Knobs = new[] { RestBelowManaKnob, RestUntilHealthKnob, RestUntilManaKnob, ChainPullHealthKnob, MaxPackKnob, NearCampKnob };

        private readonly Dictionary<string, double> _values = new();

        public BotPolicy()
        {
            foreach (Knob knob in Knobs)
                _values[knob.Name] = knob.Default;
        }

        public double this[Knob knob]
        {
            get => _values[knob.Name];
            set => _values[knob.Name] = Math.Clamp(value, knob.Min, knob.Max);
        }

        public int RestBelowMana => (int) Math.Round(this[RestBelowManaKnob]);
        public int RestUntilHealth => (int) Math.Round(this[RestUntilHealthKnob]);
        // Getting up below where a rest starts would rest again straight away.
        public int RestUntilMana => Math.Max((int) Math.Round(this[RestUntilManaKnob]), RestBelowMana + 10);
        public int ChainPullHealth => (int) Math.Round(this[ChainPullHealthKnob]);
        public int MaxPack => (int) Math.Round(this[MaxPackKnob]);
        public float NearCamp => (float) this[NearCampKnob];

        public BotPolicy Clone()
        {
            BotPolicy copy = new();
            foreach (Knob knob in Knobs)
                copy[knob] = this[knob];
            return copy;
        }

        /// <summary>
        /// A copy with a few settings nudged: each with a chance <paramref name="rate"/>, by up to
        /// <paramref name="size"/> of its range either way.
        /// </summary>
        public BotPolicy Mutated(Func<double> random, double rate = 0.3, double size = 0.15)
        {
            BotPolicy copy = Clone();
            foreach (Knob knob in Knobs)
            {
                if (random() < rate)
                    copy[knob] = copy[knob] + (random() * 2 - 1) * size * (knob.Max - knob.Min);
            }
            return copy;
        }

        public string Serialize() => string.Join(";", Knobs.Select(knob => $"{knob.Name}={this[knob].ToString("0.##", CultureInfo.InvariantCulture)}"));

        /// <summary>Settings saved with a party; unknown or missing ones keep their defaults.</summary>
        public static BotPolicy Parse(string text)
        {
            BotPolicy policy = new();
            if (string.IsNullOrWhiteSpace(text))
                return policy;
            foreach (string part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] pair = part.Split('=', 2);
                Knob knob = Knobs.FirstOrDefault(k => pair.Length == 2 && k.Name == pair[0].Trim());
                if (knob != null && double.TryParse(pair[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                    policy[knob] = value;
            }
            return policy;
        }

        public override string ToString() => $"rest below {RestBelowMana}% power until {RestUntilHealth}% hp/{RestUntilMana}% power, chain at {ChainPullHealth}%, packs up to {MaxPack}, own camp within {NearCamp:0}";
    }

    /// <summary>
    /// Self-tuning: every half hour the parties of each kind are ranked by kills a minute, less a
    /// price for each death, under their current settings; the bottom fifth copies the settings of one
    /// of the top fifth, nudged a little, and starts measuring again. Over a few hours the settings that
    /// work spread without anyone tuning them.
    /// </summary>
    public static class BotEvolution
    {
        public const long GenerationMilliseconds = 30 * 60_000;
        /// <summary>A party is judged only after this long under its settings.</summary>
        public const long MeasureMilliseconds = 20 * 60_000;
        /// <summary>A death costs as much as this many kills: the time to get up and back, and the risk.</summary>
        public const double DeathCostInKills = 5;
        private const double Fraction = 0.2;

        private static long _nextGeneration = GenerationMilliseconds;
        private static readonly List<string> _log = new();

        public static int Generation { get; private set; }

        /// <summary>The last generations, newest last, for the report.</summary>
        public static IReadOnlyList<string> Log
        {
            get
            {
                lock (_log)
                    return _log.ToList();
            }
        }

        public static double Fitness(double killsPerMinute, double deathsPerMinute) => killsPerMinute - DeathCostInKills * deathsPerMinute;

        internal static void Tick(long now, IEnumerable<BotParty> parties)
        {
            if (now < _nextGeneration)
                return;
            _nextGeneration = now + GenerationMilliseconds;
            Evolve(now, parties.ToList(), () => Util.RandomDouble());
        }

        /// <summary>One generation: within each kind, the worst fifth copies (and nudges) the best fifth.</summary>
        internal static void Evolve(long now, List<BotParty> parties, Func<double> random)
        {
            Generation++;
            List<string> lines = new();
            foreach (IGrouping<BotPartyKind, BotParty> kind in parties.GroupBy(party => party.Kind))
            {
                List<(BotParty Party, double Fitness)> judged = kind
                    .Where(party => now - party.PolicySince >= MeasureMilliseconds)
                    .Select(party => (party, Fitness(party.PolicyKillsPerMinute(now), party.PolicyDeathsPerMinute(now))))
                    .OrderByDescending(entry => entry.Item2)
                    .ToList();
                if (judged.Count < 5)
                    continue;

                int take = Math.Max(1, (int) (judged.Count * Fraction));
                List<(BotParty Party, double Fitness)> best = judged.Take(take).ToList();
                List<(BotParty Party, double Fitness)> worst = judged.Skip(judged.Count - take).ToList();
                foreach ((BotParty party, _) in worst)
                {
                    BotParty model = best[(int) (random() * best.Count) % best.Count].Party;
                    party.AdoptPolicy(model.Policy.Mutated(random), now);
                }
                // The best keep theirs but start a fresh measurement, so luck doesn't keep them on top for ever.
                foreach ((BotParty party, _) in best)
                    party.AdoptPolicy(party.Policy, now);

                double average = judged.Average(entry => entry.Fitness);
                lines.Add($"gen {Generation} {kind.Key}: {judged.Count} judged, best {best[0].Fitness:0.00}, average {average:0.00}, worst {judged[^1].Fitness:0.00}; best plays: {best[0].Party.Policy}");
            }

            lock (_log)
            {
                _log.AddRange(lines);
                if (_log.Count > 60)
                    _log.RemoveRange(0, _log.Count - 60);
            }
        }

        /// <summary>The settings averaged over the parties of a kind: where the population has moved to.</summary>
        internal static string Average(IEnumerable<BotParty> parties)
        {
            List<BotParty> list = parties.ToList();
            if (list.Count == 0)
                return "none";
            return string.Join(", ", BotPolicy.Knobs.Select(knob => $"{knob.Name} {list.Average(party => party.Policy[knob]):0.#} (default {knob.Default:0.#})"));
        }

        /// <summary>For tests.</summary>
        internal static void Reset()
        {
            Generation = 0;
            _nextGeneration = GenerationMilliseconds;
            lock (_log)
                _log.Clear();
        }
    }
}
