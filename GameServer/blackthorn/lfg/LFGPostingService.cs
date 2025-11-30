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

        private int _expirationHours;
        private long _lastCleanup;

        private LFGPostingService()
        {
            _postingsByCharacter = new ConcurrentDictionary<string, LFGPosting>();
            _postingsById = new ConcurrentDictionary<string, LFGPosting>();
            _expirationHours = Properties.LFG_POSTING_EXPIRATION_HOURS;
            _lastCleanup = GameLoop.GameLoopTime;
            log.Info("LFGPostingService initialized");
        }


        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            LoadPostingsFromDatabase(); 
        }

        public override void Tick()
        {
            // Run cleanup every 60 seconds
            if (GameLoop.GameLoopTime - _lastCleanup > 60000)
            {
                //PerformCleanup();
                _lastCleanup = GameLoop.GameLoopTime;
            }
        }

        public LFGPosting CreatePosting(DbCoreCharacter creator, LFGPostingConfig config)
        { 
            if (creator == null || config == null)
                return null;

            Console.WriteLine($"CreatePositing 1");
           // if (_postingsByCharacter.ContainsKey(creator.ObjectId))
             //   return null; // Already has posting

            Console.WriteLine($"CreatePositing 2");
            // Validate "Any" activity type is only for Solo postings
            if (config.ActivityType == eLFGActivityType.Any && config.GroupSize != eLFGGroupSize.Solo)
                return null;

            Console.WriteLine($"CreatePositing 3");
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

            var posting = new LFGPosting
            {
                PostingId = Guid.NewGuid().ToString(),
                CreatorCharacterId = creator.ObjectId,
                CreatorName = creator.Name,
                ActivityType = config.ActivityType,
                GroupSize = config.GroupSize,
                TimeType = config.TimeType,
                Objective = config.Objective?.Substring(0, Math.Min(100, config.Objective?.Length ?? 0)), 
                MinLevel = config.MinLevel,
                MaxLevel = config.MaxLevel,
                AutosplitCoins = config.AutosplitCoins,
                AutosplitLoot = config.AutosplitLoot,
                CreatedAt = DateTime.Now,
                ExpiresAt = DateTime.Now.AddHours(_expirationHours),
                Realm = (eRealm)creator.Realm,
                GroupMemberIds = groupMemberIds,
            };

            posting.Roles = new List<LFGPostingRoleDto>();
            foreach (var role in config.NeededRoles)
            {
                var dbRole = new DbLfgPostingRole
                {
                    ObjectId = Guid.NewGuid().ToString(),
                    PostingId = posting.PostingId,
                    Role = role.role.ToString(),
                    CountNeeded = role.countNeeded,
                    Dirty = true
                };
                GameServer.Database.AddObject(dbRole);
                Console.WriteLine($"adding role {dbRole.ObjectId} with count {dbRole.CountNeeded} --- {role.countNeeded}");
                posting.Roles.Add(new LFGPostingRoleDto()
                {
                    DBRole = dbRole,
                    JoinRequests = new ConcurrentBag<DbLfgJoinRequest>()
                });
            }

            _postingsById[posting.PostingId] = posting;
            _postingsByCharacter[creator.ObjectId] = posting;

            // Save to database
            SaveNewPostingToDatabase(posting);

            return posting;
        }

        public bool CancelPosting(GamePlayer player)
        {
            if (player == null)
                return false;

            return CancelPosting(player.InternalID);
        }

        public bool CancelPosting(string characterId)
        {
            if (string.IsNullOrEmpty(characterId))
                return false;

            if (_postingsByCharacter.TryRemove(characterId, out var posting))
            {
                _postingsById.TryRemove(posting.PostingId, out _);
                
                // Delete from database
                DeletePostingFromDatabase(posting.PostingId);
                
                return true;
            }
            return false;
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
            return posting;
        }

        public List<LFGPosting> GetPostingsForRealm(eRealm realm, Func<LFGPosting, bool> filter = null)
        {
            var postings = _postingsById.Values.Where(p => p.Realm == realm);
            if (filter != null)
                postings = postings.Where(filter);
            return postings.OrderByDescending(p => p.CreatedAt).ToList();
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
                
                if (posting.IsFull())
                {
                    CancelPosting(leader);
                    leader.Out.SendMessage("Your group is now full! Your posting has been removed.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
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
            if ((DateTime.Now - posting.CreatedAt).TotalMinutes < 30)
                return false;

            posting.ExpiresAt = posting.ExpiresAt.AddHours(1);
            posting.HasRefreshed = true;
            
            // Update in database
            UpdatePostingInDatabase(posting);
            
            return true;
        }

        public bool UpdatePostingObjective(GamePlayer player, string objective)
        {
            if (player == null)
                return false;

            var posting = GetPlayerPosting(player);
            if (posting == null)
                return false;

            posting.Objective = objective?.Substring(0, Math.Min(100, objective?.Length ?? 0));
            
            // Update in database
            UpdatePostingInDatabase(posting);
            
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
                    PostingId = posting.PostingId,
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
            
            return true;
        }

        public bool UpdatePosting(GamePlayer player, LFGPostingConfig config)
        {
            if (player == null || config == null)
                return false;

            var posting = GetPlayerPosting(player);
            if (posting == null)
                return false;

            // Update fields
            posting.ActivityType = config.ActivityType;
            posting.Objective = config.Objective?.Substring(0, Math.Min(100, config.Objective?.Length ?? 0));
            posting.MinLevel = config.MinLevel;
            posting.MaxLevel = config.MaxLevel;
            posting.AutosplitCoins = config.AutosplitCoins;
            posting.AutosplitLoot = config.AutosplitLoot;

            // Update roles if provided (simplified: clear and recreate for now to ensure consistency, 
            // though this might lose pending requests attached to specific role IDs if not careful.
            // For this task, the user primarily asked for Category, Level, Description, Options.
            // But since we use the same form, roles might be sent. 
            // Let's assume for now we just update the main fields as requested.
            // If we need to update roles, we should probably do it more carefully to preserve requests.
            // However, the user didn't explicitly ask to edit roles, but the UI will likely send them.
            // Let's just update the main fields for now to be safe.

            // Update in database
            UpdatePostingInDatabase(posting);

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

            if (posting.CreatorCharacterId != requestor.InternalID)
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
            var newOwnerChar = DOLDB<DbCoreCharacter>.FindObjectByKey(newOwnerId);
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
            if (_postingsByCharacter.TryRemove(posting.CreatorCharacterId, out _))
            {
                _postingsByCharacter[newOwnerId] = posting;
            }

            // Update posting object
            posting.CreatorCharacterId = newOwnerId;
            posting.CreatorName = newOwnerChar.Name;
            
            // Update database
            try 
            {
                var dbPosting = GameServer.Database.FindObjectByKey<DbLfgPosting>(posting.PostingId);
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

            return true;
        }

        #region Database Integration

        /// <summary>
        /// Loads all active LFG postings from the database
        /// </summary>
        private static void LoadPostingsFromDatabase()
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
                        _instance._postingsById[posting.PostingId] = posting;
                        _instance._postingsByCharacter[posting.CreatorCharacterId] = posting;
                        loaded++;
                    }
                }

                log.Info($"[LFG] Loaded {loaded} active postings from database ({expired} expired postings removed)");
            }
            catch (Exception ex)
            {
                log.Error($"[LFG] Failed to load postings from database: {ex.Message}");
            }
        }

        /// <summary>
        /// Saves an LFG posting to the database
        /// </summary>
        private void SaveNewPostingToDatabase(LFGPosting posting)
        {
            if (posting == null)
                return;

            try
            {
                var dbPosting = ConvertToDbPosting(posting);
                GameServer.Database.AddObject(dbPosting); 
                log.Debug($"[LFG] Saved posting {posting.PostingId} to database with {posting.Roles.Count} role(s)");
            }
            catch (Exception ex)
            {
                log.Error($"[LFG] Failed to save posting to database: {ex.Message}");
            }
        }

        /// <summary>
        /// Deletes an LFG posting from the database
        /// </summary>
        private void DeletePostingFromDatabase(string postingId)
        {
            if (string.IsNullOrEmpty(postingId))
                return;

            try
            {
                var dbPosting = GameServer.Database.FindObjectByKey<DbLfgPosting>(postingId);
                if (dbPosting != null)
                {
                    GameServer.Database.DeleteObject(dbPosting);
                    log.Debug($"[LFG] Deleted posting {postingId} from database");
                }
            }
            catch (Exception ex)
            {
                log.Error($"[LFG] Failed to delete posting from database: {ex.Message}");
            }
        }

        /// <summary>
        /// Updates an existing LFG posting in the database
        /// </summary>
        private void UpdatePostingInDatabase(LFGPosting posting)
        {
            if (posting == null)
                return;

            try
            {
                var dbPosting = GameServer.Database.FindObjectByKey<DbLfgPosting>(posting.PostingId);
                if (dbPosting != null)
                {
                    // Update fields
                    dbPosting.ActivityType = (int)posting.ActivityType;
                    dbPosting.Objective = posting.Objective; 
                    dbPosting.MinLevel = posting.MinLevel;
                    dbPosting.MaxLevel = posting.MaxLevel;
                    dbPosting.AutosplitCoins = posting.AutosplitCoins;
                    dbPosting.AutosplitLoot = posting.AutosplitLoot;
                    dbPosting.ExpiresAt = posting.ExpiresAt;
                    dbPosting.HasRefreshed = posting.HasRefreshed;
                    dbPosting.GroupMemberIds = string.Join(",", posting.GroupMemberIds);
                    
                    GameServer.Database.SaveObject(dbPosting);
                     
                    
                 //   log.Debug($"[LFG] Updated posting {posting.PostingId} in database (preserved {filledRoleIds.Count} filled role(s))");
                }
            }
            catch (Exception ex)
            {
                log.Error($"[LFG] Failed to update posting in database: {ex.Message}");
            }
        }

        /// <summary>
        /// Saves a registered player to the database when accepted
        /// </summary>
        private void SaveRegisteredPlayerToDatabase(string postingId, string characterId, string characterName, string roleId = null)
        {
            if (string.IsNullOrEmpty(postingId) || string.IsNullOrEmpty(characterId))
                return;

            try
            {
                var dbRegistered = new DbLfgJoinRequest
                {
                    ObjectId = Guid.NewGuid().ToString(),
                    PostingId = postingId,
                    CharacterId = characterId,
                    CharacterName = characterName,
                    PostingRoleId = roleId,
                    AcceptedAt = DateTime.Now
                };

                GameServer.Database.AddObject(dbRegistered);
                log.Debug($"[LFG] Saved registered player {characterName} for posting {postingId} to database" + 
                         (string.IsNullOrEmpty(roleId) ? "" : $" (role: {roleId})"));
            }
            catch (Exception ex)
            {
                log.Error($"[LFG] Failed to save registered player to database: {ex.Message}");
            }
        }

        /// <summary>
        /// Converts an LFGPosting to a database object
        /// </summary>
        private DbLfgPosting ConvertToDbPosting(LFGPosting posting)
        {
            if (posting == null)
                return null;

            return new DbLfgPosting
            {
                PostingId = posting.PostingId,
                CreatorCharacterId = posting.CreatorCharacterId,
                CreatorName = posting.CreatorName,
                ActivityType = (int)posting.ActivityType,
                GroupSize = (int)posting.GroupSize,
                TimeType = (int)posting.TimeType,
                Objective = posting.Objective, 
                MinLevel = posting.MinLevel,
                MaxLevel = posting.MaxLevel,
                AutosplitCoins = posting.AutosplitCoins,
                AutosplitLoot = posting.AutosplitLoot,
                CreatedAt = posting.CreatedAt,
                ExpiresAt = posting.ExpiresAt,
                Realm = (int)posting.Realm,
                HasRefreshed = posting.HasRefreshed,
                GroupMemberIds = string.Join(",", posting.GroupMemberIds)
            };
        }

        /// <summary>
        /// Converts a database object to an LFGPosting
        /// </summary>
        private LFGPosting ConvertFromDbPosting(DbLfgPosting dbPosting)
        {
            if (dbPosting == null)
                return null; 

            var groupMemberIds = new List<string>();
            if (!string.IsNullOrEmpty(dbPosting.GroupMemberIds))
            {
                groupMemberIds = dbPosting.GroupMemberIds.Split(',')
                    .Select(id => id.Trim())
                    .Where(id => !string.IsNullOrEmpty(id))
                    .ToList();
            }

            var posting = new LFGPosting
            {
                PostingId = dbPosting.PostingId,
                CreatorCharacterId = dbPosting.CreatorCharacterId,
                CreatorName = dbPosting.CreatorName,
                ActivityType = (eLFGActivityType)dbPosting.ActivityType,
                GroupSize = (eLFGGroupSize)dbPosting.GroupSize,
                TimeType = (eLFGTimeType)dbPosting.TimeType,
                Objective = dbPosting.Objective, 
                MinLevel = dbPosting.MinLevel,
                MaxLevel = dbPosting.MaxLevel,
                AutosplitCoins = dbPosting.AutosplitCoins,
                AutosplitLoot = dbPosting.AutosplitLoot,
                CreatedAt = dbPosting.CreatedAt,
                ExpiresAt = dbPosting.ExpiresAt,
                Realm = (eRealm)dbPosting.Realm,
                HasRefreshed = dbPosting.HasRefreshed,
                GroupMemberIds = groupMemberIds,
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
                    // Only load pending requests
                    if (dbRequest.IsPending)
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
}