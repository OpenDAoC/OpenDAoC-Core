namespace DOL.GS
{
    /// <summary>
    /// Where Blackthorn's Old Thidranki battleground lives: zone 299 in its own region 5
    /// (moved out of region 238; same offsets, so world coordinates are unchanged).
    /// The original region 238 copy is kept as zone 166 for rollback, not in game.
    /// The battleground row for it is keyed by the zone id.
    /// </summary>
    public static class OldThidranki
    {
        public const ushort ZoneId = 299;
        public const ushort RegionId = 238;
    }
}
