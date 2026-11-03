using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace DOL.GS
{
    /// <summary>
    /// Keywords that turn a plain /lfg broadcast into an actual LFG flag or group purpose.
    /// Edit blackthorn/lfg-keywords.json to change them without a code change.
    /// </summary>
    public static class LfgChatKeywords
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const string CatalogFileName = "lfg-keywords.json";
        private static readonly Lazy<KeywordCatalog> Catalog = new(Load);

        public static bool MatchesLfg(string message)
        {
            return ContainsKeyword(message, Catalog.Value.LfgKeywords);
        }

        public static bool MatchesLfm(string message)
        {
            return ContainsKeyword(message, Catalog.Value.LfmKeywords);
        }

        private static bool ContainsKeyword(string message, HashSet<string> keywords)
        {
            if (string.IsNullOrWhiteSpace(message) || keywords.Count == 0)
                return false;

            HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = keywords.GetAlternateLookup<ReadOnlySpan<char>>();
            ReadOnlySpan<char> span = message;
            int wordStart = -1;

            for (int index = 0; index <= span.Length; index++)
            {
                bool isWordCharacter = index < span.Length && char.IsLetterOrDigit(span[index]);

                if (isWordCharacter)
                {
                    if (wordStart < 0)
                        wordStart = index;

                    continue;
                }

                if (wordStart >= 0)
                {
                    if (lookup.Contains(span[wordStart..index]))
                        return true;

                    wordStart = -1;
                }
            }

            return false;
        }

        private static KeywordCatalog Load()
        {
            KeywordCatalog catalog = new();
            string path = GetCatalogPath();

            if (string.IsNullOrEmpty(path))
            {
                log.Warn($"Could not find {CatalogFileName}, /lfg keyword flagging is disabled");
                return catalog;
            }

            try
            {
                KeywordCatalogFile file = JsonConvert.DeserializeObject<KeywordCatalogFile>(File.ReadAllText(path));
                AddKeywords(catalog.LfgKeywords, file?.lfgKeywords);
                AddKeywords(catalog.LfmKeywords, file?.lfmKeywords);
            }
            catch (Exception ex)
            {
                log.Error($"Failed to load {path}, /lfg keyword flagging is disabled", ex);
            }

            return catalog;
        }

        private static void AddKeywords(HashSet<string> target, IEnumerable<string> keywords)
        {
            if (keywords == null)
                return;

            foreach (string keyword in keywords)
            {
                if (!string.IsNullOrWhiteSpace(keyword))
                    target.Add(keyword.Trim());
            }
        }

        private static string GetCatalogPath()
        {
            string[] candidates =
            {
                Path.Combine(AppContext.BaseDirectory, "blackthorn", CatalogFileName),
                Path.Combine(Directory.GetCurrentDirectory(), "GameServer", "blackthorn", "lfg", CatalogFileName),
                Path.Combine(Directory.GetCurrentDirectory(), "blackthorn", CatalogFileName),
                Path.Combine("GameServer", "blackthorn", "lfg", CatalogFileName)
            };

            return candidates.FirstOrDefault(File.Exists);
        }

        private sealed class KeywordCatalog
        {
            public readonly HashSet<string> LfgKeywords = new(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> LfmKeywords = new(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class KeywordCatalogFile
        {
            public string[] lfgKeywords { get; set; }
            public string[] lfmKeywords { get; set; }
        }
    }
}
