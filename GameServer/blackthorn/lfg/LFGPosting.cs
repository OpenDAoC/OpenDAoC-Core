using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    public class PendingJoinRequest
    {
        public GamePlayer Requestor { get; set; }
        public DateTime RequestedAt { get; set; }
        public DateTime ExpiresAt { get; set; }

        public bool IsExpired() => DateTime.Now >= ExpiresAt;
    }

    public class LFGPosting
    {
        // Identifiers
        public string PostingId { get; set; }
        public string CreatorCharacterId { get; set; }
        public GamePlayer Creator { get; set; }

        // Configuration
        public eLFGActivityType ActivityType { get; set; }
        public eLFGGroupSize GroupSize { get; set; }
        public string Objective { get; set; }
        public HashSet<eLFGClassRole> NeededRoles { get; set; }
        public int? MinLevel { get; set; }
        public int? MaxLevel { get; set; }
        public bool AutosplitCoins { get; set; }
        public bool AutosplitLoot { get; set; }

        // Metadata
        public DateTime CreatedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public eRealm Realm { get; set; }
        public bool HasRefreshed { get; set; }

        // State
        public List<GamePlayer> GroupMembers { get; set; }
        public ConcurrentDictionary<string, PendingJoinRequest> PendingRequests { get; set; }

        // Helper methods
        public bool IsExpired() => DateTime.Now >= ExpiresAt;
        public bool IsOnline() => Creator?.Client?.IsPlaying ?? false;
        public bool IsFull() => GroupMembers.Count >= 8;
        public int CurrentSize => GroupMembers?.Count ?? 1;
        public int MaxSize => GroupSize switch
        {
            eLFGGroupSize.Solo => 1,
            eLFGGroupSize.Small => 4,
            eLFGGroupSize.Medium => 6,
            eLFGGroupSize.Full => 8,
            _ => 8
        };

        /// <summary>
        /// Gets the age of the posting in minutes
        /// </summary>
        public int AgeInMinutes => (int)(DateTime.Now - CreatedAt).TotalMinutes;

        /// <summary>
        /// Gets the time remaining until expiration in minutes
        /// </summary>
        public int MinutesUntilExpiration => (int)(ExpiresAt - DateTime.Now).TotalMinutes;

        /// <summary>
        /// Determines the visual indicator color based on posting age and expiration
        /// Green: < 30 minutes old
        /// Yellow: 30-90 minutes old
        /// Red: > 90 minutes old OR expiring within 15 minutes
        /// </summary>
        public string GetAgeColor()
        {
            int age = AgeInMinutes;
            int remaining = MinutesUntilExpiration;

            // Red if expiring soon (within 15 minutes) or very old (>90 minutes)
            if (remaining <= 15 || age > 90)
                return "red";

            // Yellow if 30-90 minutes old
            if (age >= 30 && age <= 90)
                return "yellow";

            // Green if less than 30 minutes old
            return "green";
        }

        /// <summary>
        /// Gets a formatted string showing time since posting was created
        /// </summary>
        public string GetFormattedAge()
        {
            int age = AgeInMinutes;
            if (age < 1)
                return "just now";
            if (age == 1)
                return "1 minute ago";
            if (age < 60)
                return $"{age} minutes ago";

            int hours = age / 60;
            int minutes = age % 60;
            if (hours == 1)
                return minutes == 0 ? "1 hour ago" : $"1 hour {minutes} min ago";

            return minutes == 0 ? $"{hours} hours ago" : $"{hours} hours {minutes} min ago";
        }

        public LFGPosting()
        {
            NeededRoles = new HashSet<eLFGClassRole>();
            GroupMembers = new List<GamePlayer>();
            PendingRequests = new ConcurrentDictionary<string, PendingJoinRequest>();
        }
    }

    public class LFGPostingConfig
    {
        public eLFGActivityType ActivityType { get; set; }
        public eLFGGroupSize GroupSize { get; set; }
        public string Objective { get; set; }
        public HashSet<eLFGClassRole> NeededRoles { get; set; }
        public int? MinLevel { get; set; }
        public int? MaxLevel { get; set; }
        public bool AutosplitCoins { get; set; }
        public bool AutosplitLoot { get; set; }
        public bool EnrollInAutogroup { get; set; }

        public LFGPostingConfig()
        {
            NeededRoles = new HashSet<eLFGClassRole> { eLFGClassRole.Any };
            AutosplitCoins = true;
            AutosplitLoot = true;
            EnrollInAutogroup = false;
        }
    }
}