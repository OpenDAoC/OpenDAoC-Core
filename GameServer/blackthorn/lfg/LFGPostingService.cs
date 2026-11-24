using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public sealed class LFGPostingService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static LFGPostingService _instance;
        public static LFGPostingService Instance => _instance ??= new LFGPostingService();

        // Thread-safe storage
        private readonly ConcurrentDictionary<string, LFGPosting> _postingsByCharacter;
        private readonly ConcurrentDictionary<string, LFGPosting> _postingsById;
        private readonly ConcurrentDictionary<string, byte> _sentStartReminders;
        private volatile List<LfgPostingSnapshot> _postingSnapshots;

        private int _expirationHours;
        private long _lastCleanup;
        private long _lastStartReminderCheck;

        private LFGPostingService()
        {
            _postingsByCharacter = new ConcurrentDictionary<string, LFGPosting>();
            _postingsById = new ConcurrentDictionary<string, LFGPosting>();
            _sentStartReminders = new ConcurrentDictionary<string, byte>();
            _postingSnapshots = new List<LfgPostingSnapshot>();
            _expirationHours = Properties.LFG_POSTING_EXPIRATION_HOURS;
            _lastCleanup = GameLoop.GameLoopTime;
            _lastStartReminderCheck = GameLoop.GameLoopTime;
            log.Info("LFGPostingService initialized");
        }


        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            LoadPostingsFromDatabase(); 
        }

        public override void Tick()
        {
            if (GameLoop.GameLoopTime - _lastStartReminderCheck > 30000)
            {
                SendUpcomingStartReminders();
                PruneSentReminders();
                RebuildPostingSnapshots();
                _lastStartReminderCheck = GameLoop.GameLoopTime;
            }

            // Run cleanup every 60 seconds
            if (GameLoop.GameLoopTime - _lastCleanup > 60000)
            {
                //PerformCleanup();
                _lastCleanup = GameLoop.GameLoopTime;
            }
        }

        private void PruneSentReminders()
        {
            foreach (var key in _sentStartReminders.Keys)
            {
                var postingId = key.AsSpan();
                int colonIndex = postingId.IndexOf(':');
                if (colonIndex > 0)
                    postingId = postingId.Slice(0, colonIndex);

                if (!_postingsById.ContainsKey(postingId.ToString()))
                    _sentStartReminders.TryRemove(key, out _);
            }
        }

        private void SendUpcomingStartReminders()
        {
            var now = DateTime.UtcNow;

            foreach (var posting in _postingsById.Values.ToList())
            {
                if (posting?.DBPosting == null || posting.IsExpired())
                    continue;

                var minutesUntilStart = (posting.DBPosting.StartTime - now).TotalMinutes;
                if (minutesUntilStart <= 0 || minutesUntilStart > 15)
                    continue;

                var reminderWindow = minutesUntilStart <= 5 ? "5" : "15";
                var postingReminderKey = $"{posting.DBPosting.ObjectId}:{reminderWindow}";
                if (!_sentStartReminders.TryAdd(postingReminderKey, 0))
                    continue;

                SendStartReminderToPostingParticipants(posting, minutesUntilStart);
            }
        }

        private void SendStartReminderToPostingParticipants(LFGPosting posting, double minutesUntilStart)
        {
            var minutesText = Math.Max(1, (int)Math.Ceiling(minutesUntilStart));
            var startText = posting.DBPosting.StartTime.ToLocalTime().ToString("HH:mm");
            var objective = string.IsNullOrWhiteSpace(posting.DBPosting.Objective)
                ? $"{posting.ActivityType}"
                : posting.DBPosting.Objective.Trim();
            var baseMessage = $"[LFG] {objective} with {posting.DBPosting.CreatorName} starts in {minutesText} minute{(minutesText == 1 ? "" : "s")} ({startText}).";

            var leader = posting.GetCreator();
            if (leader?.Client?.IsPlaying == true)
            {
                var pendingCount = posting.Roles.Sum(role => role.JoinRequests.Count(request => request.IsPending));
                var leaderMessage = pendingCount > 0
                    ? $"{baseMessage} You have {pendingCount} pending applicant{(pendingCount == 1 ? "" : "s")} to review."
                    : $"{baseMessage} Your accepted players have been reminded.";

                SendLfgReminder(leader, leaderMessage);
            }

            foreach (var request in posting.Roles.SelectMany(role => role.JoinRequests).ToList())
            {
                if (request.IsRejected)
                    continue;

                var player = ClientService.Instance.GetPlayerByID(request.CharacterId);
                if (player?.Client?.IsPlaying != true)
                    continue;

                var statusText = request.IsAccepted
                    ? "You have a reserved slot."
                    : "Your request is still pending.";

                SendLfgReminder(player, $"{baseMessage} {statusText}");
            }
        }

        private static void SendLfgReminder(GamePlayer player, string message)
        {
            player.Out.SendMessage(message, eChatType.CT_LookingForGroup, eChatLoc.CL_ChatWindow);
            player.Out.SendMessage(message, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
        }

        public LFGPosting CreatePosting(DbCoreCharacter creator, LFGPostingConfig config)
        { 
            if (creator == null || config == null)
                return null;
             
           // if (_postingsByCharacter.ContainsKey(creator.ObjectId))
             //   return null; // Already has posting
               
            // Get the creator's GamePlayer if they're online
            var creatorInGame = ClientService.Instance.GetPlayerByID(creator.ObjectId);

            // Get group member IDs
            var groupMemberIds = new List<string>();
            if (creatorInGame?.Group != null)
            {
                var groupMembers = creatorInGame.Group.GetPlayersInTheGroup();
                groupMemberIds = groupMembers?.Select(p => p.InternalID).ToList() ?? new List<string>();
            }
            if (groupMemberIds.Count == 0)
                groupMemberIds.Add(creator.ObjectId);

            DbLfgPosting dbPosting = new DbLfgPosting
            {
                ObjectId = System.Guid.NewGuid().ToString(),
                CreatorCharacterId = creator.ObjectId,
                CreatorName = creator.Name,
                CreatorAccountName = creator.AccountName,
                Visibility = config.Visibility,
                VisibilityGuildId = config.VisibilityGuildId,
                ActivityType = (int)config.ActivityType,
                TimeType = (int)config.TimeType,
                GroupingMode = config.GroupingMode,
                Objective = config.Objective,
                MinLevel = config.MinLevel,
                MaxLevel = config.MaxLevel,
                AutosplitCoins = config.AutosplitCoins,
                AutosplitLoot = config.AutosplitLoot,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = (config.StartTime > DateTime.UtcNow ? config.StartTime : DateTime.UtcNow).AddHours(Math.Max(1, _expirationHours)),
                Realm = creator.Realm,
                HasRefreshed = false,
                StartTime = config.StartTime,
                ExternalCode = new Random().Next(10000, 99999).ToString()
            };
            GameServer.Database.AddObject(dbPosting);
            var posting = new LFGPosting
            {
                DBPosting = dbPosting, 
            };

            posting.Roles = new List<LFGPostingRoleDto>();
            foreach (var role in config.NeededRoles)
            {
                var dbRole = new DbLfgPostingRole
                {
                    ObjectId = Guid.NewGuid().ToString(),
                    PostingId = dbPosting.ObjectId,
                    Role = role.role.ToString(),
                    CountNeeded = role.countNeeded,
                    Dirty = true
                };
                GameServer.Database.AddObject(dbRole);
                posting.Roles.Add(new LFGPostingRoleDto()
                {
                    DBRole = dbRole,
                    JoinRequests = new ConcurrentBag<DbLfgJoinRequest>()
                });
            }

            _postingsById[dbPosting.ObjectId] = posting;
            _postingsByCharacter[creator.ObjectId] = posting;
            RebuildPostingSnapshots();
             

            return posting;
        } 
        public LFGPosting GetPlayerPosting(GamePlayer player)
        {
            if (player == null)
                return null;

            return GetPlayerPosting(player.InternalID);
        }

        public LFGPosting GetPlayerPosting(string characterId)
        {
            if (string.IsNullOrEmpty(characterId))
                return null;

            _postingsByCharacter.TryGetValue(characterId, out var posting);
            return posting;
        }

        public LFGPosting GetPostingById(string postingId)
        {
            if (string.IsNullOrEmpty(postingId))
                return null;

            _postingsById.TryGetValue(postingId, out var posting);
            return posting?.IsExpired() == false ? posting : null;
        }

        public List<LFGPosting> GetPostingsForRealm(eRealm realm, Func<LFGPosting, bool> filter = null, LfgViewer viewer = null)
        {
            // Without a viewer only public postings are returned.
            var postings = _postingsById.Values.Where(p => !p.IsExpired() && (eRealm)p.DBPosting.Realm == realm &&
                (viewer == null ? !LfgVisibilityRules.IsRestricted(p.DBPosting) : LfgVisibilityRules.CanView(p, viewer)));
            if (filter != null)
                postings = postings.Where(filter);
            return postings.OrderByDescending(p => p.DBPosting.CreatedAt).ToList();
        }

        public List<LFGPosting> GetAllPostings()
        {
            var postings = _postingsById.Values;
            return postings.Where(p => !p.IsExpired()).OrderByDescending(p => p.DBPosting.CreatedAt).ToList();
        }

        public List<LfgPostingSnapshot> GetAllPostingSnapshots()
        {
            return _postingSnapshots;
        }

        public void RebuildPostingSnapshots()
        {
            _postingSnapshots = _postingsById.Values
                .Select(CreateSnapshot)
                .Where(snapshot => snapshot != null)
                .OrderByDescending(snapshot => snapshot.CreatedAt)
                .ToList();
        }

        private static LfgPostingSnapshot CreateSnapshot(LFGPosting posting)
        {
            if (posting?.DBPosting == null || posting.IsExpired())
                return null;

            var roles = posting.Roles?
                .Where(role => role?.DBRole != null)
                .Select(role => new LfgPostingRoleSnapshot
                {
                    Id = role.DBRole.ObjectId,
                    Role = role.DBRole.Role,
                    CountNeeded = role.DBRole.CountNeeded,
                    PostingId = role.DBRole.PostingId,
                    JoinRequests = (role.JoinRequests ?? new ConcurrentBag<DbLfgJoinRequest>())
                        .Select(request => new LfgJoinRequestSnapshot
                        {
                            Id = request.ObjectId,
                            CharacterId = request.CharacterId,
                            AccountName = request.AccountName,
                            CharacterName = request.CharacterName,
                            ClassId = request.ClassId,
                            Level = request.Level,
                            IsPending = request.IsPending,
                            IsAccepted = request.IsAccepted,
                            IsRejected = request.IsRejected
                        })
                        .ToList()
                })
                .ToList() ?? new List<LfgPostingRoleSnapshot>();

            var groupMemberIds = posting.GroupMemberIds?.ToList() ?? new List<string>();
            var now = DateTime.UtcNow;
            // Planned groups fill through accepted reservations before anyone is grouped in
            // game, so count the leader plus accepted players when that is larger.
            int acceptedCount = roles.Sum(role => role.JoinRequests.Count(request => request.IsAccepted));
            int currentSize = Math.Max(groupMemberIds.Count == 0 ? 1 : groupMemberIds.Count, 1 + acceptedCount);

            return new LfgPostingSnapshot
            {
                PostingId = posting.DBPosting.ObjectId,
                CreatorCharacterId = posting.DBPosting.CreatorCharacterId,
                CreatorName = posting.DBPosting.CreatorName,
                CreatorAccountName = posting.DBPosting.CreatorAccountName,
                CreatorClass = posting.DBPosting.CreatorClass,
                CreatorLevel = posting.DBPosting.CreatorLevel,
                ActivityType = posting.ActivityType.ToString(),
                GroupingMode = posting.DBPosting.GroupingMode,
                GroupSize = BuildGroupSizeLabel(posting, roles),
                TimeType = posting.TimeType.ToString(),
                Objective = posting.DBPosting.Objective,
                MinLevel = posting.DBPosting.MinLevel,
                MaxLevel = posting.DBPosting.MaxLevel,
                AutosplitCoins = posting.DBPosting.AutosplitCoins,
                AutosplitLoot = posting.DBPosting.AutosplitLoot,
                CreatedAt = posting.DBPosting.CreatedAt,
                ExpiresAt = posting.DBPosting.ExpiresAt,
                StartTime = posting.DBPosting.StartTime,
                Realm = posting.DBPosting.Realm,
                CurrentSize = currentSize,
                IsFull = currentSize >= 8,
                IsOnline = posting.GetCreator()?.Client?.IsPlaying ?? false,
                PendingRequestCount = roles.Sum(role => role.JoinRequests.Count(request => request.IsPending)),
                ExternalCode = posting.DBPosting.ExternalCode,
                PromoteMessage = posting.DBPosting.PromoteMessage,
                EndTime = posting.DBPosting.EndTime,
                Notes = posting.DBPosting.Notes,
                DiscordName = posting.DBPosting.DiscordName,
                Visibility = posting.DBPosting.Visibility,
                VisibilityGuildId = posting.DBPosting.VisibilityGuildId,
                Roles = roles,
                SnapshotAt = now
            };
        }

        private static string BuildGroupSizeLabel(LFGPosting posting, List<LfgPostingRoleSnapshot> roles)
        {
            if ((eLFGGroupType)posting.DBPosting.GroupType == eLFGGroupType.RealmGathering)
                return "Realm Gathering";

            if ((eLFGGroupType)posting.DBPosting.GroupType == eLFGGroupType.ServerGathering)
                return "Server Gathering";

            if ((eLFGGroupType)posting.DBPosting.GroupType == eLFGGroupType.Raid)
                return "Raid";

            var neededCount = roles?.Sum(role => role.CountNeeded) ?? 0;
            var totalPartySize = Math.Max(1, neededCount + 1);

            if (totalPartySize >= 8)
                return "8-Man";

            if (totalPartySize >= 6)
                return "Full Group";

            if (totalPartySize >= 4)
                return "XP Group";

            return totalPartySize <= 1 ? "Solo" : "Small Group";
        }
        /*
        /// <summary>
        /// Sends a join request using DbCoreCharacter
        /// </summary>
        /// <param name="requestor">The DbCoreCharacter object of the requestor</param>
        /// <param name="postingId">The posting ID to join</param>
        /// <param name="errorMessage">Error message if the request fails</param>
        /// <returns>True if the request was sent successfully</returns>
        public bool SendJoinRequest(DbCoreCharacter requestor, string postingId, out string errorMessage)
        {
            errorMessage = null;

            if (requestor == null || string.IsNullOrEmpty(postingId))
            {
                errorMessage = "Invalid request.";
                return false;
            }

            string requestorId = requestor.ObjectId;

            // Get the requestor's GamePlayer if they're online
            var requestorInGame = ClientService.Instance.GetPlayerByID(requestorId); 

            if (!_postingsById.TryGetValue(postingId, out var posting))
            {
                errorMessage = "Posting not found or has been removed.";
                return false;
            }

            // Check if group is full
            if (posting.IsFull())
            {
                errorMessage = "This group is full (8/8 members).";
                return false;
            }

            // Check if requestor is already in a full group (only if online)
            if (requestorInGame?.Group?.MemberCount >= 8)
            {
                errorMessage = "You are already in a full group (8 members).";
                return false;
            }

            // Check level requirements using character data
            if ( requestor.Level < posting.MinLevel)
            {
                errorMessage = $"Your level ({requestor.Level}) is outside the accepted range ({posting.MinLevel}-{posting.MaxLevel}).";
                return false;
            }

            if (requestor.Level > posting.MaxLevel)
            {
                errorMessage = $"Your level ({requestor.Level}) is outside the accepted range ({posting.MinLevel}-{posting.MaxLevel}).";
                return false;
            }

            
            // Check class role if specified
            if (!posting.NeededRoles.Contains(eLFGClassRole.Any))
            {
                var requestorRole = GetClassRole(requestor.Class);
                if (!posting.NeededRoles.Contains(requestorRole))
                {
                    var neededRolesStr = string.Join(", ", posting.NeededRoles);
                    errorMessage = $"This group is looking for: {neededRolesStr}. Your class doesn't match.";
                    return false;
                }
            }

            // Prevent duplicate requests
            if (posting.PendingRequests.ContainsKey(requestorId))
            {
                errorMessage = "You already have a pending request to this group.";
                return false;
            }

            var request = new PendingJoinRequest
            {
                RequestorCharacterId = requestorId,
                RequestorName = requestor.Name,
                RequestedAt = DateTime.Now,
                ExpiresAt = DateTime.Now.AddMinutes(5)
            };

            posting.PendingRequests[requestorId] = request;

            // Send dialog to creator if they're online
            var creator = posting.GetCreator();
            if (creator?.ObjectState == GameObject.eObjectState.Active)
            {
                var charClass = ScriptMgr.FindCharacterClass(requestor.Class);
                var className = charClass?.Name ?? "Unknown";
                
                creator.Out.SendCustomDialog(
                    $"{requestor.Name} (L{requestor.Level} {className} RR{requestor.RealmLevel}) requests to join your {posting.ActivityType} group.",
                    (player, response) =>
                    {
                        if (response == 0x01) // Accept
                            AcceptJoinRequest(player, requestorId);
                        else // Deny
                            DenyJoinRequest(player, requestorId);
                    });
            }

            return true;
        }*/

        /*
        // Overload for backward compatibility - accepts GamePlayer
        public bool SendJoinRequest(GamePlayer requestor, string postingId, out string errorMessage)
        {
            if (requestor == null)
            {
                errorMessage = "Invalid request.";
                return false;
            }
            
            var character = requestor.Client?.Account?.GetCharacter(requestor.InternalID);
            if (character == null)
            {
                errorMessage = "Character data not found.";
                return false;
            }
            
            return SendJoinRequest(character, postingId, out errorMessage);
        }

        // Overload for backward compatibility
        public bool SendJoinRequest(GamePlayer requestor, string postingId)
        {
            return SendJoinRequest(requestor, postingId, out _);
        }

        // Overload without error message output
        public bool SendJoinRequest(DbCoreCharacter requestor, string postingId)
        {
            return SendJoinRequest(requestor, postingId, out _);
        }
        */
        public void AcceptJoinRequest(GamePlayer creator, LFGPosting posting, string requestId)
        {
            /*
            if (creator == null)
                return;
             

            var postingf = GetPlayerPosting(creator);
            if (posting?.PendingRequests.TryRemove(requestorId, out var request) ?? false)
            {
                var requestor = request.GetRequestor();
                if (requestor?.ObjectState == GameObject.eObjectState.Active)
                {
                    creator.Out.SendGroupInviteCommand(requestor, $"{creator.Name} invites you to join their group.");
                    requestor.Out.SendMessage($"You have been invited to join {creator.Name}'s group!",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    
                    // Save to database with role ID if specified
                    SaveRegisteredPlayerToDatabase(posting.PostingId, requestorId, requestor?.Name, request.PostingRoleId);
                }
            }*/
        }

        public void DenyJoinRequest(GamePlayer creator, LFGPosting posting, string requestId)
        {/*
            if (creator == null)
                return;
             
            if (posting?.PendingRequests.TryRemove(requestorId, out var request) ?? false)
            {
                var requestor = request.GetRequestor();
                if (requestor?.ObjectState == GameObject.eObjectState.Active)
                {
                    requestor.Out.SendMessage($"{creator.Name} is looking for different classes right now. Keep searching!",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }*/
        }
        /*

        /// <summary>
        /// Gets the class role for a character class ID
        /// </summary>
        /// <param name="classId">The character class ID</param>
        /// <returns>The LFG class role</returns>
        public eLFGClassRole GetClassRole(int classId)
        {
            // Support/Healer classes
            if (new[] { 48, 6, 47, 10, 26, 28, 46 }.Contains(classId))
                return eLFGClassRole.Support;

            // Tank classes
            if (new[] { 1, 2, 11, 19, 21, 22, 43, 44, 45 }.Contains(classId))
                return eLFGClassRole.Tank;

            // Speed classes
            if (new[] { 4, 24, 48 }.Contains(classId))
                return eLFGClassRole.Speed;

            // Stealth classes
            if (new[] { 3, 9, 23, 25, 49, 50 }.Contains(classId))
                return eLFGClassRole.Stealth;

            return eLFGClassRole.DPS;
        }

        /// <summary>
        /// Gets the class role for a GamePlayer
        /// </summary>
        /// <param name="player">The GamePlayer</param>
        /// <returns>The LFG class role</returns>
        public eLFGClassRole GetClassRole(GamePlayer player)
        {
            if (player?.CharacterClass == null)
                return eLFGClassRole.DPS;

            return GetClassRole((int)player.CharacterClass.ID);
        }

        /// <summary>
        /// Gets all class IDs that can fill a specific role
        /// </summary>
        /// <param name="role">The LFG class role</param>
        /// <returns>List of class IDs that can fill the role</returns>
        private List<int> GetClassIdsForRole(eLFGClassRole role)
        {
            
            switch (role)
            {
                case eLFGClassRole.Support:
                    return new List<int> { 48, 6, 47, 10, 26, 28, 46 };
                
                case eLFGClassRole.Tank:
                    return new List<int> { 1, 2, 11, 19, 21, 22, 43, 44, 45 };
                
                case eLFGClassRole.Speed:
                    return new List<int> { 4, 24, 48 };
                
                case eLFGClassRole.Stealth:
                    return new List<int> { 3, 9, 23, 25, 49, 50 };
                
                case eLFGClassRole.DPS:
                    // DPS includes all classes not in other specific roles
                    return new List<int> { 5, 7, 8, 12, 13, 14, 15, 16, 17, 18, 20, 27, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60 };
                
                case eLFGClassRole.Any:
                default:
                    // Any role accepts all classes (1-60)
                    var allClasses = new List<int>();
                    for (int i = 1; i <= 60; i++)
                    {
                        allClasses.Add(i);
                    }
                    return allClasses;
            }
            return new();
        }*/

/*
        /// <summary>
        /// Accepts a join request by player name
        /// </summary>
        public bool AcceptJoinRequestByName(GamePlayer creator, string requestorName)
        {
            if (creator == null || string.IsNullOrEmpty(requestorName))
                return false;

            var posting = GetPlayerPosting(creator);
            if (posting == null)
                return false;

            // Find request by player name
            var request = posting.PendingRequests.Values.FirstOrDefault(r =>
                r.RequestorName?.Equals(requestorName, StringComparison.OrdinalIgnoreCase) ?? false);

            if (request == null)
                return false;

            AcceptJoinRequest(creator, request.RequestorCharacterId);
            return true;
        }*/

        /*
        /// <summary>
        /// Denies a join request by player name
        /// </summary>
        public bool DenyJoinRequestByName(GamePlayer creator, string requestorName)
        {
            if (creator == null || string.IsNullOrEmpty(requestorName))
                return false;

            var posting = GetPlayerPosting(creator);
            if (posting == null)
                return false;

            // Find request by player name
            var request = posting.PendingRequests.Values.FirstOrDefault(r =>
                r.RequestorName?.Equals(requestorName, StringComparison.OrdinalIgnoreCase) ?? false);

            if (request == null)
                return false;

            DenyJoinRequest(creator, request.RequestorCharacterId);
            return true;
        }*/

        /// <summary>
        /// Called when group membership changes to update posting composition
        /// </summary>
        public void HandleGroupMembershipChange(Group group)
        {
            if (group?.Leader is not GamePlayer leader)
                return;

            var posting = GetPlayerPosting(leader);
            if (posting != null)
            {
                var groupMembers = group.GetPlayersInTheGroup();
                posting.GroupMemberIds = groupMembers?.Select(p => p.InternalID).ToList() ?? new List<string>();
                
                // Update in database
                UpdatePostingInDatabase(posting);
                RebuildPostingSnapshots();
                
                /*
                if (posting.IsFull())
                {
                    CancelPosting(leader);
                    leader.Out.SendMessage("Your group is now full! Your posting has been removed.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }*/
            }
        }

        /*
        private void PerformCleanup()
        {
            int removed = 0;
            int expiredCount = 0;
            int offlineCount = 0;
            int fullCount = 0;

            foreach (var posting in _postingsById.Values.ToList())
            {
                var remaining = posting.ExpiresAt - DateTime.Now;
                var total = posting.ExpiresAt - posting.CreatedAt;
                var percentRemaining = remaining.TotalSeconds / total.TotalSeconds;

                // Send 50% reminder once
                if (!posting.HasRefreshed && percentRemaining <= 0.5 && percentRemaining > 0.4)
                {
                    var creator = posting.GetCreator();
                    if (creator?.ObjectState == GameObject.eObjectState.Active)
                    {
                        creator.Out.SendMessage($"Your LFG posting expires in {(int)remaining.TotalMinutes} minutes. Use /lfgpost refresh to extend it!",
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                    posting.HasRefreshed = true;
                }

                // Remove expired or offline postings
                if (posting.IsExpired())
                {
                    var creator = posting.GetCreator();
                    if (creator?.ObjectState == GameObject.eObjectState.Active)
                    {
                        creator.Out.SendMessage($"Your {posting.ActivityType} posting has expired. Create a new one if you're still looking for members!",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    CancelPosting(posting.CreatorCharacterId);
                    removed++;
                    expiredCount++;
                }
                else if (!posting.IsOnline())
                {
                    CancelPosting(posting.CreatorCharacterId);
                    removed++;
                    offlineCount++;
                }
                else if (posting.IsFull())
                {
                    CancelPosting(posting.CreatorCharacterId);
                    removed++;
                    fullCount++;
                }

                // Clean expired join requests
                foreach (var kvp in posting.PendingRequests.Where(r => r.Value.IsExpired()).ToList())
                {
                    if (posting.PendingRequests.TryRemove(kvp.Key, out var expiredRequest))
                    {
                        var requestor = expiredRequest.GetRequestor();
                        if (requestor?.ObjectState == GameObject.eObjectState.Active)
                        {
                            requestor.Out.SendMessage($"Your request to join {posting.CreatorName}'s group has expired. They may be busy - try another group!",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                }
            }

            if (removed > 0)
                log.Info($"[LFG] Cleanup: {removed} postings removed ({expiredCount} expired, {offlineCount} offline, {fullCount} full)");
        }*/

        public bool RefreshPosting(GamePlayer player)
        {
            if (player == null)
                return false;

            var posting = GetPlayerPosting(player);
            if (posting == null)
                return false;

            // Can only refresh once per posting
            if (posting.HasRefreshed)
                return false;

            // Cannot refresh within 30 minutes of creation
            if ((DateTime.Now - posting.DBPosting.CreatedAt).TotalMinutes < 30)
                return false;

            posting.DBPosting.ExpiresAt = posting.DBPosting.ExpiresAt.AddHours(1);
            posting.HasRefreshed = true;
            
            // Update in database
            UpdatePostingInDatabase(posting);
            RebuildPostingSnapshots();
            
            return true;
        }

        public bool UpdatePostingObjective(GamePlayer player, string objective)
        {
            if (player == null)
                return false;

            var posting = GetPlayerPosting(player);
            if (posting == null)
                return false;

            posting.DBPosting.Objective = objective?.Substring(0, Math.Min(100, objective?.Length ?? 0));
            
            // Update in database
            UpdatePostingInDatabase(posting);
            RebuildPostingSnapshots();
            
            return true;
        }

        public bool UpdatePostingRoles(GamePlayer player, List<CreateLFGPostingNeededRoleDto> roles)
        {
            if (player == null || roles == null)
                return false;

            var posting = GetPlayerPosting(player);
            if (posting == null)
                return false;

            posting.Roles = new List<LFGPostingRoleDto>();
            foreach (var role in roles)
            {
                 var dbRole = new DbLfgPostingRole
                {
                    ObjectId = Guid.NewGuid().ToString(),
                    PostingId = posting.DBPosting.ObjectId,
                    Role = role.role.ToString(),
                    CountNeeded = role.countNeeded,
                    Dirty = true
                };
                GameServer.Database.AddObject(dbRole);
                posting.Roles.Add(new LFGPostingRoleDto()
                {
                    DBRole = dbRole,
                    JoinRequests = new ConcurrentBag<DbLfgJoinRequest>()
                });
            }
            
            // Update in database
            UpdatePostingInDatabase(posting);
            RebuildPostingSnapshots();
            
            return true;
        }

        public bool UpdatePosting(GamePlayer player, string postingId, LFGPostingConfig config)
        {
            if (player == null || config == null)
                return false;

            var posting = LFGPostingService.Instance.GetPostingById(postingId);
            if (posting == null)
                return false;

            // Update fields
            posting.ActivityType = config.ActivityType;
            posting.DBPosting.Objective = config.Objective?.Substring(0, Math.Min(100, config.Objective?.Length ?? 0));
            posting.DBPosting.MinLevel = config.MinLevel;
            posting.DBPosting.MaxLevel = config.MaxLevel;
            posting.DBPosting.AutosplitCoins = config.AutosplitCoins;
            posting.DBPosting.AutosplitLoot = config.AutosplitLoot;
            posting.DBPosting.StartTime = config.StartTime;

            foreach (var updatedRole in config.NeededRoles)
            {
                var existingRole = posting.Roles.FirstOrDefault(a => a.DBRole.ObjectId == updatedRole.id);
                if (!string.IsNullOrEmpty(updatedRole.id))
                {
                    if (existingRole != null)
                    {
                        log.Info($"updating existing role!");
                        existingRole.DBRole.CountNeeded = updatedRole.countNeeded;
                        GameServer.Database.SaveObject(existingRole.DBRole);
                    }
                }
                else
                {
                    //new role! add it
                    DbLfgPostingRole dbRole = new DbLfgPostingRole()
                    {
                        AllowAdd = true,
                        CountNeeded = updatedRole.countNeeded,
                        Role = updatedRole.role.ToString(),
                        PostingId = posting.DBPosting.ObjectId,
                    };
                    posting.Roles.Add(new LFGPostingRoleDto()
                    {
                        DBRole = dbRole,
                        JoinRequests = new ConcurrentBag<DbLfgJoinRequest>()
                    });
                    GameServer.Database.AddObject(dbRole);
                }
            }
            foreach (var postingRole in posting.Roles.ToList())
            {
                var updatedRole = config.NeededRoles.FirstOrDefault(a => a.id == postingRole.DBRole.ObjectId);
                if (updatedRole == null)
                {
                    //deleted role.. 

                    posting.Roles = posting.Roles.Where(a => a.DBRole.ObjectId != postingRole.DBRole.ObjectId).ToList();
                    GameServer.Database.DeleteObject(postingRole.DBRole);
                }
            }
            /*
             *  posting.Roles = new List<LFGPostingRoleDto>();
            foreach (var role in config.NeededRoles)
            {
                var dbRole = new DbLfgPostingRole
                {
                    ObjectId = Guid.NewGuid().ToString(),
                    PostingId = dbPosting.ObjectId,
                    Role = role.role.ToString(),
                    CountNeeded = role.countNeeded,
                    Dirty = true
                };
                GameServer.Database.AddObject(dbRole);
                posting.Roles.Add(new LFGPostingRoleDto()
                {
                    DBRole = dbRole,
                    JoinRequests = new ConcurrentBag<DbLfgJoinRequest>()
                });
            */ 
            // Update in database
            UpdatePostingInDatabase(posting);
            RebuildPostingSnapshots();

            return true;
        }


        public bool TransferOwnership(GamePlayer requestor, string postingId, string newOwnerId, out string error)
        {
            error = "";
            if (requestor == null)
            {
                error = "Invalid requestor.";
                return false;
            }

            var posting = GetPostingById(postingId);
            if (posting == null)
            {
                error = "Posting not found.";
                return false;
            }

            if (posting.DBPosting.CreatorCharacterId != requestor.InternalID)
            {
                error = "You are not the owner of this posting.";
                return false;
            }

            if (string.IsNullOrEmpty(newOwnerId))
            {
                error = "Invalid new owner.";
                return false;
            }

            // Get new owner character
            var newOwnerChar = BTUtils.GetPlayer(newOwnerId);
            if (newOwnerChar == null)
            {
                error = "New owner character not found.";
                return false;
            }

            // Check if new owner already has a posting
            if (_postingsByCharacter.ContainsKey(newOwnerId))
            {
                error = "The target player already has an active LFG posting.";
                return false;
            }

            // Update internal dictionaries
            if (_postingsByCharacter.TryRemove(posting.DBPosting.CreatorCharacterId, out _))
            {
                _postingsByCharacter[newOwnerId] = posting;
            }

            // Update posting object
            posting.DBPosting.CreatorCharacterId = newOwnerId;
            posting.DBPosting.CreatorName = newOwnerChar.Name;
            
            // Update database
            try 
            {
                var dbPosting = GameServer.Database.FindObjectByKey<DbLfgPosting>(posting.DBPosting.ObjectId);
                if (dbPosting != null)
                {
                    dbPosting.CreatorCharacterId = newOwnerId;
                    dbPosting.CreatorName = newOwnerChar.Name;
                    GameServer.Database.SaveObject(dbPosting);
                }
            }
            catch (Exception ex)
            {
                log.Error($"[LFG] Failed to update posting ownership in database: {ex.Message}");
                // Revert memory change if DB fails? ideally yes but for now let's just log
            }

            // Notify old owner
            requestor.Out.SendMessage($"You have transferred ownership of the LFG posting to {newOwnerChar.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Notify new owner if online
            var newOwnerPlayer = ClientService.Instance.GetPlayerByID(newOwnerId);
            if (newOwnerPlayer != null)
            {
                newOwnerPlayer.Out.SendMessage($"{requestor.Name} has transferred ownership of their LFG posting to you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            RebuildPostingSnapshots();

            return true;
        }

        #region Database Integration

        /// <summary>
        /// Loads all active LFG postings from the database
        /// </summary>
        public static void LoadPostingsFromDatabase()
        {
            try
            {
                if (_instance == null)
                {
                    _instance = new();
                }
                var dbPostings = GameServer.Database.SelectAllObjects<DbLfgPosting>();
                int loaded = 0;
                int expired = 0;

                foreach (var dbPosting in dbPostings)
                {
                    // Skip expired postings
                    /*if (dbPosting.ExpiresAt < DateTime.Now)
                    {
                        GameServer.Database.DeleteObject(dbPosting);
                        expired++;
                        continue;
                    }*/

            var posting = _instance.ConvertFromDbPosting(dbPosting);
                    if (posting != null)
                    {
                        _instance._postingsById[posting.DBPosting.ObjectId] = posting;
                        _instance._postingsByCharacter[posting.DBPosting.CreatorCharacterId] = posting;
                        loaded++;
                    }
                }

                _instance.RebuildPostingSnapshots();

                log.Info($"[LFG] Loaded {loaded} active postings from database ({expired} expired postings removed)");
            }
            catch (Exception ex)
            {
                log.Error($"[LFG] Failed to load postings from database: {ex.Message}");
            }
        } 
 

        /// <summary>
        /// Updates an existing LFG posting in the database
        /// </summary>
        private void UpdatePostingInDatabase(LFGPosting posting)
        {
            if (posting == null)
                return;

            GameServer.Database.SaveObject(posting.DBPosting); 
        }
 
         
        /// <summary>
        /// Converts a database object to an LFGPosting
        /// </summary>
        private LFGPosting ConvertFromDbPosting(DbLfgPosting dbPosting)
        {
            if (dbPosting == null)
                return null; 
             

            var posting = new LFGPosting
            { 
                DBPosting = dbPosting,
                Roles = new List<LFGPostingRoleDto>()
            };

            // Load roles
            if (dbPosting.PostingRoles != null)
            {
                foreach (var dbRole in dbPosting.PostingRoles)
                {
                    posting.Roles.Add(new LFGPostingRoleDto
                    {
                        DBRole = dbRole,
                        JoinRequests = new ConcurrentBag<DbLfgJoinRequest>()
                    });
                }
            }

            // Load requests
            if (dbPosting.JoinRequests != null)
            {
                foreach (var dbRequest in dbPosting.JoinRequests)
                {
                    // Load active requests. Accepted requests are group members/reservations.
                    if (!dbRequest.IsRejected)
                    {

                        // Add to specific role if applicable
                        if (!string.IsNullOrEmpty(dbRequest.PostingRoleId))
                        {
                            var roleDto = posting.Roles.FirstOrDefault(r => r.DBRole.ObjectId == dbRequest.PostingRoleId);
                            if (roleDto != null)
                            {
                                roleDto.JoinRequests.Add(dbRequest);
                            }
                        }
                    }
                }
            }

            return posting;
        }

        #endregion

    }

    public class LfgPostingSnapshot
    {
        public string PostingId { get; set; }
        public string CreatorCharacterId { get; set; }
        public string CreatorName { get; set; }
        public string CreatorAccountName { get; set; }
        public int CreatorClass { get; set; }
        public int CreatorLevel { get; set; }
        public string ActivityType { get; set; }
        public string GroupingMode { get; set; }
        public string GroupSize { get; set; }
        public string TimeType { get; set; }
        public string Objective { get; set; }
        public int MinLevel { get; set; }
        public int MaxLevel { get; set; }
        public bool AutosplitCoins { get; set; }
        public bool AutosplitLoot { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public DateTime StartTime { get; set; }
        public int Realm { get; set; }
        public int CurrentSize { get; set; }
        public bool IsFull { get; set; }
        public bool IsOnline { get; set; }
        public int PendingRequestCount { get; set; }
        public string ExternalCode { get; set; }
        public string PromoteMessage { get; set; }
        public DateTime EndTime { get; set; }
        public string Notes { get; set; }
        public string DiscordName { get; set; }
        public int Visibility { get; set; }
        public string VisibilityGuildId { get; set; }
        public List<LfgPostingRoleSnapshot> Roles { get; set; }
        public DateTime SnapshotAt { get; set; }
    }

    public class LfgPostingRoleSnapshot
    {
        public string Id { get; set; }
        public string Role { get; set; }
        public int CountNeeded { get; set; }
        public string PostingId { get; set; }
        public List<LfgJoinRequestSnapshot> JoinRequests { get; set; }
    }

    public class LfgJoinRequestSnapshot
    {
        public string Id { get; set; }
        public string CharacterId { get; set; }
        public string AccountName { get; set; }
        public string CharacterName { get; set; }
        public int ClassId { get; set; }
        public int Level { get; set; }
        public bool IsPending { get; set; }
        public bool IsAccepted { get; set; }
        public bool IsRejected { get; set; }
    }
}
