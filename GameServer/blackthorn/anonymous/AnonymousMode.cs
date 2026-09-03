namespace DOL.GS
{
    /// <summary>
    /// Scope of a player's anonymity. Stored on the character row as a byte, so
    /// existing values must keep their numbers. 2 is retired (was an RvR-only mode).
    /// </summary>
    public enum eAnonymousMode : byte
    {
        /// <summary>Visible to everyone.</summary>
        Off = 0,

        /// <summary>Hidden from everyone. Classic /anon.</summary>
        Full = 1,

        /// <summary>Still listed as online, but the zone is withheld.</summary>
        Location = 3,

        /// <summary>Hidden from everyone the player has not friended.</summary>
        Friends = 6,
    }

    public static class AnonymousModeUtil
    {
        /// <summary>
        /// Parses a /anon subject. Empty input means the plain full-anon toggle.
        /// </summary>
        public static bool TryParse(string subject, out eAnonymousMode mode)
        {
            switch (subject?.ToLowerInvariant())
            {
                case null:
                case "":
                    mode = eAnonymousMode.Full;
                    return true;
                case "loc":
                case "location":
                    mode = eAnonymousMode.Location;
                    return true;
                case "friend":
                case "friends":
                    mode = eAnonymousMode.Friends;
                    return true;
                case "off":
                case "none":
                    mode = eAnonymousMode.Off;
                    return true;
                default:
                    mode = eAnonymousMode.Off;
                    return false;
            }
        }

        /// <summary>Message shown when a mode is switched on.</summary>
        public static string GetEnabledMessage(eAnonymousMode mode)
        {
            switch (mode)
            {
                case eAnonymousMode.Location:
                    return "Your location is now hidden from player searches.";
                case eAnonymousMode.Friends:
                    return "You are now anonymous to everyone but the people on your friends list.";
                default:
                    return "You are now anonymous.";
            }
        }
    }
}
