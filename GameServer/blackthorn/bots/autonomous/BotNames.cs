using System;
using System.Linq;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Names for autonomous bots in the style of each realm: Arthurian and old English for Albion,
    /// Norse for Midgard, Gaelic for Hibernia. Two or three syllables, so there are tens of thousands
    /// per realm. Pure: <see cref="AutoBotManager"/> checks them against names in use.
    /// </summary>
    public static class BotNames
    {
        private sealed record Syllables(string[] Starts, string[] Middles, string[] Ends);

        private static readonly Syllables Albion = new(
            new[]
            {
                "Al", "Ald", "Ar", "Ath", "Bed", "Ber", "Bors", "Bran", "Brid", "Cad", "Cal", "Ced", "Col", "Con", "Dun", "Ead", "Ed", "Eg",
                "El", "Em", "Fel", "Gar", "Gaw", "Ger", "God", "Guin", "Gwen", "Hal", "Har", "Hen", "Hug", "Is", "Iv", "Lan", "Leo", "Mar",
                "Mer", "Mor", "Nim", "Od", "Os", "Per", "Ran", "Ric", "Rob", "Rod", "Ros", "Sib", "Tam", "Tris", "Ul", "Val", "Wal", "Wil", "Wyn"
            },
            new[] { "a", "e", "i", "o", "an", "el", "er", "in", "or", "ar", "en", "il" },
            new[]
            {
                "ard", "ald", "bert", "bald", "ric", "win", "wyn", "wen", "mund", "ford", "ton", "ley", "dred", "ith", "elle", "ine", "ora",
                "ise", "ian", "ius", "an", "or", "red", "mer", "ric", "nor", "via", "eth", "wald", "frith", "helm", "stan", "gar", "lot"
            });

        private static readonly Syllables Midgard = new(
            new[]
            {
                "Arn", "Ask", "Asg", "Bal", "Bjor", "Brun", "Dag", "Egil", "Ein", "Eir", "Fen", "Frey", "Grim", "Gunn", "Hak", "Hal", "Hild",
                "Hrol", "Ing", "Ivar", "Kol", "Knut", "Lei", "Odd", "Orm", "Rag", "Rol", "Sig", "Sol", "Sten", "Svein", "Thor", "Tor", "Tyr",
                "Ulf", "Vald", "Vig", "Yng", "Ger", "Hel", "Ket", "Sto", "Bo", "Ey", "Har", "Ott", "Skal", "Thy"
            },
            new[] { "a", "e", "i", "u", "ar", "ir", "ul", "ey", "or", "in", "ald", "ve" },
            new[]
            {
                "ar", "olf", "ulf", "mund", "rik", "vald", "geir", "bjorn", "dis", "hild", "run", "laug", "ny", "grim", "stein", "frid",
                "veig", "a", "i", "ir", "ald", "gard", "ketil", "brand", "dan", "mar", "vor", "fast", "leif", "ny", "borg", "hall", "ard"
            });

        private static readonly Syllables Hibernia = new(
            new[]
            {
                "Aed", "Ail", "Bran", "Bri", "Cael", "Cian", "Cor", "Dair", "Dar", "Dei", "Ean", "Eog", "Fia", "Fin", "Fion", "Gra", "Iol",
                "Lia", "Lugh", "Mae", "Mor", "Niam", "Nua", "Oisi", "Orl", "Ros", "Rua", "Sean", "Sio", "Tad", "Tal", "Una", "Ai", "Bea",
                "Cail", "Dub", "Ead", "Fai", "Gor", "Ior", "Mel", "Neas", "Oen", "Sor", "Tor"
            },
            new[] { "a", "e", "i", "o", "ai", "ea", "ia", "an", "in", "ar", "ri", "lu" },
            new[]
            {
                "an", "ach", "in", "ra", "wyn", "ith", "ne", "dh", "ag", "lin", "nan", "bhe", "ga", "nach", "rin", "al", "ena", "ia", "och",
                "on", "agh", "aid", "ann", "ait", "ean", "id", "ir", "us", "re", "nait", "oc", "uin", "lan"
            });

        public const int MaxLength = 14;

        /// <summary>A new name for a bot of <paramref name="realm"/>; <paramref name="random"/>(n) gives 0..n-1.</summary>
        public static string Generate(eRealm realm, Func<int, int> random)
        {
            Syllables parts = realm switch
            {
                eRealm.Midgard => Midgard,
                eRealm.Hibernia => Hibernia,
                _ => Albion
            };

            for (int attempt = 0; attempt < 20; attempt++)
            {
                string name = parts.Starts[random(parts.Starts.Length)]
                    + (random(2) == 0 ? parts.Middles[random(parts.Middles.Length)] : string.Empty)
                    + parts.Ends[random(parts.Ends.Length)];
                if (name.Length <= MaxLength && !HasTripleLetter(name))
                    return name;
            }
            return parts.Starts[0] + parts.Ends[0];
        }

        /// <summary>How many different names a realm can produce, two and three syllables.</summary>
        public static int Combinations(eRealm realm)
        {
            Syllables parts = realm switch
            {
                eRealm.Midgard => Midgard,
                eRealm.Hibernia => Hibernia,
                _ => Albion
            };
            return parts.Starts.Length * parts.Ends.Length * (1 + parts.Middles.Length);
        }

        private static bool HasTripleLetter(string name)
        {
            string lower = name.ToLowerInvariant();
            return Enumerable.Range(0, Math.Max(0, lower.Length - 2)).Any(i => lower[i] == lower[i + 1] && lower[i] == lower[i + 2]);
        }
    }
}
