using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Realm-flavoured hunt messaging and unit-wide delivery.
    /// </summary>
    public static class ContenderMessages
    {
        // Realm-specific message helper methods
        internal static string GetJoinMessage(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "You take up the King's Blade. The throne will name your mark.",
                eRealm.Hibernia => "You join the Severing. The druids will mark a thread to cut.",
                eRealm.Midgard => "You take the Frost Pact. Skadi will mark your prey, Fenris will sharpen your bite, and Hel awaits their soul.",
                _ => "The Taskmaster acknowledges you. Your mark will be assigned soon."
            };
        }

        internal static string GetAssignmentMessage(eRealm realm, string targetName, string zoneName)
        {
            return realm switch
            {
                eRealm.Albion => $"The King names {targetName} as your mark. Strike them down in {zoneName}!",
                eRealm.Hibernia => $"The seers have woven {targetName}'s fate. Sever their thread in {zoneName}.",
                eRealm.Midgard => $"Skadi marks {targetName} as your prey. Hunt them in {zoneName} and send them to Hel's halls.",
                _ => $"Your mark is {targetName}, last seen in {zoneName}."
            };
        }

        internal static string GetContenderVictoryBroadcast(eRealm contenderRealm, string contenderName, string preyName, string locationMessage)
        {
            return contenderRealm switch
            {
                eRealm.Albion => $"The King's Blade strikes! {contenderName} claims {preyName} in {locationMessage}!",
                eRealm.Hibernia => $"Thread severed! {contenderName} cuts {preyName}'s fate in {locationMessage}!",
                eRealm.Midgard => $"Winter's Teeth claim another! {contenderName} drags {preyName} to Hel's frozen realm in {locationMessage}!",
                _ => $"{contenderName} has defeated {preyName} in {locationMessage}!"
            };
        }

        internal static string GetPreyVictoryBroadcast(eRealm preyRealm, string preyName, string contenderName, string locationMessage)
        {
            return preyRealm switch
            {
                eRealm.Albion => $"The blade breaks! {preyName} shatters {contenderName} in {locationMessage}!",
                eRealm.Hibernia => $"The thread tangles! {preyName} severs {contenderName} instead in {locationMessage}!",
                eRealm.Midgard => $"The tooth breaks! {preyName} shatters {contenderName} and defies winter's claim in {locationMessage}!",
                _ => $"{preyName} has defeated their hunter {contenderName} in {locationMessage}!"
            };
        }

        public static string GetRealmDisplayName(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "Albion",
                eRealm.Midgard => "Midgard",
                eRealm.Hibernia => "Hibernia",
                _ => "Unknown"
            };
        }

        internal static void MessageUnit(ContenderBounty unit, string message, eChatType chatType)
        {
            if (unit == null)
                return;

            foreach (GamePlayer member in unit.Members.ToList())
            {
                if (member?.Client?.IsPlaying == true)
                    member.Out.SendMessage(message, chatType, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
