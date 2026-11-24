using DOL.Database;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DOL.GS
{

    public class PendingJoinRequest
    {
        public string RequestorCharacterId { get; set; }
        public string RequestorName { get; set; } // Cached for display purposes
        public DateTime RequestedAt { get; set; }
        public DateTime ExpiresAt { get; set; }

        public DbLfgPostingRole Role { get; set; }
        public bool IsExpired() => DateTime.UtcNow >= ExpiresAt;
        
        /// <summary>
        /// Gets the requestor's GamePlayer if they are currently online
        /// </summary>
        public GamePlayer GetRequestor()
        {
            if (string.IsNullOrEmpty(RequestorCharacterId))
                return null;
            return ClientService.Instance.GetPlayerByID(RequestorCharacterId);
        }
    }

    public class LFGPosting
    { 
        // Configuration
        public eLFGActivityType ActivityType
        {
            get
            {
                return (eLFGActivityType)DBPosting.ActivityType;
            }
            set
            {
                DBPosting.ActivityType = (int)value;
            }
        }
         
        public eLFGTimeType TimeType
        {
            get
            {
                return (eLFGTimeType)DBPosting.TimeType;
            }
        }
        public List<LFGPostingRoleDto> Roles { get; set; } 
           
        public bool HasRefreshed { get; set; }

        public DbLfgPosting DBPosting
        {
            get;
            set;
        }

        // State
        public List<string> GroupMemberIds { get; set; }
        //public ConcurrentDictionary<string, DbLfgJoinRequest> PendingRequests { get; set; }

        // Helper methods
        public bool IsExpired() => DateTime.UtcNow >= DBPosting.ExpiresAt;
        
        /// <summary>
        /// Gets the creator's GamePlayer if they are currently online
        /// </summary>
        public GamePlayer GetCreator()
        {
            if (string.IsNullOrEmpty(DBPosting.CreatorCharacterId))
                return null;
            return ClientService.Instance.GetPlayerByID(DBPosting.CreatorCharacterId);
        }
        
        /// <summary>
        /// Checks if the creator is currently online
        /// </summary>
        public bool IsOnline()
        {
            var creator = GetCreator();
            return creator?.Client?.IsPlaying ?? false;
        }
        
        /// <summary>
        /// Gets list of currently online group members
        /// </summary>
        public List<GamePlayer> GetOnlineGroupMembers()
        {
            if (GroupMemberIds == null || GroupMemberIds.Count == 0)
                return new List<GamePlayer>();
                
            return GroupMemberIds
                .Select(id => ClientService.Instance.GetPlayerByID(id))
                .Where(p => p != null)
                .ToList();
        }
        
        public bool IsFull() => (GroupMemberIds?.Count ?? 1) >= 8;
        public int CurrentSize => GroupMemberIds?.Count ?? 1;
        /*
        public int MaxSize => GroupSize switch
        {
            eLFGGroupSize.Solo => 1,
            eLFGGroupSize.Small => 4,
            eLFGGroupSize.Medium => 6,
            eLFGGroupSize.Full => 8,
            _ => 8
        };*/

        /// <summary>
        /// Gets the age of the posting in minutes
        /// </summary>
        public int AgeInMinutes => (int)(DateTime.UtcNow - DBPosting.CreatedAt).TotalMinutes;
        public int TimeUntilInMinutes => (int)(DBPosting.StartTime - DateTime.UtcNow).TotalMinutes;

        /// <summary>
        /// Gets the time remaining until expiration in minutes
        /// </summary>
        public int MinutesUntilExpiration => (int)(DBPosting.ExpiresAt - DateTime.UtcNow).TotalMinutes;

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
        public string GetFormattedTimeUntil()
        {
            int until = TimeUntilInMinutes;
            if (until < 0)
            {
                return "expired";
            }
            if (until < 60)
                return $"{until} minutes";

            int totalHours = until / 60;
            int minutes = until % 60;
            
            if (totalHours < 24)
            {
                if (totalHours == 1)
                    return minutes == 0 ? "1 hour" : $"1 hour {minutes} mins";

                return minutes == 0 ? $"{totalHours} hours" : $"{totalHours} hours {minutes} mins";
            }

            int days = totalHours / 24;
            int hours = totalHours % 24;
            
            if (days == 1)
                return hours == 0 ? "1 day" : $"1 day {hours} hours";

            return hours == 0 ? $"{days} days" : $"{days} days {hours} hours";
        }


        public LFGPosting()
        {
            Roles = new List<LFGPostingRoleDto>();
            GroupMemberIds = new List<string>(); 
        }
    }

    public class LFGPostingRoleDto
    {
        public DbLfgPostingRole DBRole
        {
            get;
            set;
        }
        public ConcurrentBag<DbLfgJoinRequest> JoinRequests
        {
            get;
            set;
        }
      //  public readonly Lock joinLock = new();
        public SemaphoreSlim semaphore = new SemaphoreSlim(1, 1);
    }

    public class LFGPostingConfig
    {
        public eLFGActivityType ActivityType { get; set; } 
        public eLFGTimeType TimeType { get; set; }
        public string Objective { get; set; }
        public List<CreateLFGPostingNeededRoleDto> NeededRoles { get; set; }
        public int MinLevel { get; set; }
        public int MaxLevel { get; set; }
        public bool AutosplitCoins { get; set; }
        public bool AutosplitLoot { get; set; }
        public string GroupingMode { get; set; }
        public int Visibility { get; set; }
        public string VisibilityGuildId { get; set; }
        public DateTime StartTime
        {
            get;
            set;
        }

        public LFGPostingConfig()
        {
            NeededRoles = new List<CreateLFGPostingNeededRoleDto>()
            {
                new CreateLFGPostingNeededRoleDto()
                {
                    role = eLFGClassRole.Any,
                    countNeeded = 7
                }
            };
            AutosplitCoins = true;
            AutosplitLoot = true;
            GroupingMode = "roles";
            TimeType = eLFGTimeType.Live; // Default to Live
        }
    }
}
