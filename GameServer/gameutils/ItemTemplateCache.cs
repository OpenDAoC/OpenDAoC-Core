using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Centralized cache for DbItemTemplate objects to avoid repeated database queries.
    /// All item templates are loaded at server startup and cached in memory.
    /// </summary>
    public static class ItemTemplateCache
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConcurrentDictionary<string, DbItemTemplate> _cache = new();
        private static bool _initialized = false;

        /// <summary>
        /// Loads all item templates from the database into the cache.
        /// Should be called once at server startup.
        /// </summary>
        public static bool Init()
        {
            if (_initialized)
                return true;

            try
            {
                log.Info("Loading item template cache...");
                var allTemplates = GameServer.Database.SelectAllObjects<DbItemTemplate>();

                foreach (var template in allTemplates)
                {
                    if (template != null && !string.IsNullOrEmpty(template.Id_nb))
                        _cache[template.Id_nb.ToLower()] = template;
                }

                _initialized = true;
                log.Info($"Item template cache loaded: {_cache.Count} templates");
                return true;
            }
            catch (System.Exception e)
            {
                log.Error("Failed to initialize item template cache", e);
                return false;
            }
        }

        /// <summary>
        /// Gets an item template by ID. Returns cached value if available, otherwise queries database.
        /// </summary>
        /// <param name="itemId">The item template ID (case-insensitive)</param>
        /// <returns>The item template, or null if not found</returns>
        public static DbItemTemplate GetTemplate(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
                return null;

            string key = itemId.ToLower();

            // Try cache first
            if (_cache.TryGetValue(key, out var template))
                return template;

            // Cache miss - query database and cache result
            template = GameServer.Database.FindObjectByKey<DbItemTemplate>(itemId);
            if (template != null)
            {
                _cache[key] = template;
                log.Debug($"Item template cache miss for '{itemId}' - loaded and cached from database");
            }

            return template;
        }

        /// <summary>
        /// Clears and reloads the cache from the database.
        /// </summary>
        public static void Reload()
        {
            _cache.Clear();
            _initialized = false;
            Init();
        }

        /// <summary>
        /// Gets the number of cached templates
        /// </summary>
        public static int Count => _cache.Count;
    }
}