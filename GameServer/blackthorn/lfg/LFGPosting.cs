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