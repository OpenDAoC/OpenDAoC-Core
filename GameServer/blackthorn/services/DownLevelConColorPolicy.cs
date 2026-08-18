namespace DOL.GS
{
    /// <summary>
    /// Rules mapping a requested con color against a mob to the level a player has to downlevel to.
    /// </summary>
    public static class DownLevelConColorPolicy
    {
        public const byte MinimumDownLevel = 10;

        public static bool TryParseColor(string name, out ConColor color)
        {
            switch (name?.ToLowerInvariant())
            {
                case "grey":
                case "gray":
                    color = ConColor.Grey;
                    return true;
                case "green":
                    color = ConColor.Green;
                    return true;
                case "blue":
                    color = ConColor.Blue;
                    return true;
                case "yellow":
                    color = ConColor.Yellow;
                    return true;
                case "orange":
                    color = ConColor.Orange;
                    return true;
                case "red":
                    color = ConColor.Red;
                    return true;
                case "purple":
                    color = ConColor.Purple;
                    return true;
                default:
                    color = ConColor.Unknown;
                    return false;
            }
        }

        /// <summary>
        /// The highest level in [<see cref="MinimumDownLevel"/>, playerRealLevel - 1] at which a mob of
        /// <paramref name="mobLevel"/> cons <paramref name="desiredColor"/>, or 0 when no such level exists.
        /// </summary>
        public static byte GetLevelForConColor(byte playerRealLevel, byte mobLevel, ConColor desiredColor)
        {
            if (playerRealLevel <= MinimumDownLevel)
                return 0;

            for (byte level = (byte) (playerRealLevel - 1); level >= MinimumDownLevel; level--)
            {
                if (CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(level, mobLevel)) == desiredColor)
                    return level;
            }

            return 0;
        }
    }
}
