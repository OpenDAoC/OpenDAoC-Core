using DOL.Database;

namespace DOL.GS
{
    internal static class GuildFinderListingPersistence
    {
        /// <summary>
        /// Saves a listing and restores it only when its cached primary key no longer exists.
        /// This makes a cache entry deleted outside this process recoverable without treating
        /// ordinary database failures as inserts.
        /// </summary>
        internal static bool Save(DbGuildFinderListing listing)
        {
            if (string.IsNullOrEmpty(listing.ObjectId))
                return GameServer.Database.AddObject(listing);

            if (GameServer.Database.SaveObject(listing))
                return true;

            if (GameServer.Database.FindObjectByKey<DbGuildFinderListing>(listing.ObjectId) != null)
                return false;

            listing.IsPersisted = false;
            return GameServer.Database.AddObject(listing);
        }
    }
}
