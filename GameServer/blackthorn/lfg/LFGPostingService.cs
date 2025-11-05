using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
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
        }

        public void Start()
        {
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, new DOLEventHandler(OnPlayerLogout));
            GameEventMgr.AddHandler(GroupEvent.MemberJoined, new DOLEventHandler(OnGroupChanged));
            GameEventMgr.AddHandler(GroupEvent.MemberDisbanded, new DOLEventHandler(OnGroupChanged));
            log.Info("LFGPostingService started");
        }

        public override void Tick()
        {
            // Run cleanup every 60 seconds
            if (GameLoop.GameLoopTime - _lastCleanup > 60000)
            {
                PerformCleanup();
                _lastCleanup = GameLoop.GameLoopTime;
            }
        }

        public LFGPosting CreatePosting(GamePlayer creator, LFGPostingConfig config)
        {
            if (creator == null || config == null)
                return null;

            if (_postingsByCharacter.ContainsKey(creator.InternalID))
                return null; // Already has posting

            // Validate "Any" activity type is only for Solo postings
            if (config.ActivityType == eLFGActivityType.Any && config.GroupSize != eLFGGroupSize.Solo)
                return null;

            var posting = new LFGPosting
            {
                PostingId = Guid.NewGuid().ToString(),
                CreatorCharacterId = creator.InternalID,
                Creator = creator,
                ActivityType = config.ActivityType,
                GroupSize = config.GroupSize,
                Objective = config.Objective?.Substring(0, Math.Min(100, config.Objective?.Length ?? 0)),
                NeededRoles = config.NeededRoles ?? new HashSet<eLFGClassRole> { eLFGClassRole.Any },
                MinLevel = config.MinLevel,
                MaxLevel = config.MaxLevel,
                AutosplitCoins = config.AutosplitCoins,
                AutosplitLoot = config.AutosplitLoot,
                CreatedAt = DateTime.Now,
                ExpiresAt = DateTime.Now.AddHours(_expirationHours),
                Realm = (eRealm)creator.Realm,
                GroupMembers = creator.Group?.GetPlayersInTheGroup() ?? new List<GamePlayer> { creator },
                PendingRequests = new ConcurrentDictionary<string, PendingJoinRequest>()
            };

            _postingsById[posting.PostingId] = posting;
            _postingsByCharacter[creator.InternalID] = posting;

            // TODO: Autogroup enrollment if requested (will be implemented in later task)
            // if (config.EnrollInAutogroup)
            //     EnrollInAutogroup(creator, config);

            return posting;
        }

        public bool CancelPosting(GamePlayer player)
        {
            if (player == null)
                return false;

            if (_postingsByCharacter.TryRemove(player.InternalID, out var posting))
            {
                _postingsById.TryRemove(posting.PostingId, out _);
                return true;
            }
            return false;
        }

        public LFGPosting GetPlayerPosting(GamePlayer player)
        {
            if (player == null)
                return null;

            _postingsByCharacter.TryGetValue(player.InternalID, out var posting);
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

        public bool SendJoinRequest(GamePlayer requestor, string postingId)
        {
            if (requestor == null || string.IsNullOrEmpty(postingId))
                return false;

            if (!_postingsById.TryGetValue(postingId, out var posting))
                return false;

            // Basic validation
            if (posting.IsFull() ||
                (requestor.Group?.MemberCount >= 8) ||
                (posting.MinLevel.HasValue && requestor.Level < posting.MinLevel) ||
                (posting.MaxLevel.HasValue && requestor.Level > posting.MaxLevel))
            {
                return false;
            }

            // Check class role if specified
            if (!posting.NeededRoles.Contains(eLFGClassRole.Any))
            {
                var requestorRole = GetClassRole(requestor);
                if (!posting.NeededRoles.Contains(requestorRole))
                    return false;
            }

            // Prevent duplicate requests
            if (posting.PendingRequests.ContainsKey(requestor.InternalID))
                return false;

            var request = new PendingJoinRequest
            {
                Requestor = requestor,
                RequestedAt = DateTime.Now,
                ExpiresAt = DateTime.Now.AddMinutes(5)
            };

            posting.PendingRequests[requestor.InternalID] = request;

            // Send dialog to creator
            posting.Creator.Out.SendCustomDialog(
                $"{requestor.Name} (L{requestor.Level} {requestor.CharacterClass.Name} RR{requestor.RealmLevel}) requests to join your {posting.ActivityType} group.",
                (player, response) =>
                {
                    if (response == 0x01) // Accept
                        AcceptJoinRequest(player, requestor.InternalID);
                    else // Deny
                        DenyJoinRequest(player, requestor.InternalID);
                });

            return true;
        }

        public void AcceptJoinRequest(GamePlayer creator, string requestorId)
        {
            if (creator == null || string.IsNullOrEmpty(requestorId))
                return;

            var posting = GetPlayerPosting(creator);
            if (posting?.PendingRequests.TryRemove(requestorId, out var request) ?? false)
            {
                if (request.Requestor?.ObjectState == GameObject.eObjectState.Active)
                {
                    creator.Out.SendGroupInviteCommand(request.Requestor, $"{creator.Name} invites you to join their group.");
                    request.Requestor.Out.SendMessage($"You have been invited to join {creator.Name}'s group!",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        public void DenyJoinRequest(GamePlayer creator, string requestorId)
        {
            if (creator == null || string.IsNullOrEmpty(requestorId))
                return;

            var posting = GetPlayerPosting(creator);
            if (posting?.PendingRequests.TryRemove(requestorId, out var request) ?? false)
            {
                if (request.Requestor?.ObjectState == GameObject.eObjectState.Active)
                {
                    request.Requestor.Out.SendMessage($"{creator.Name} is looking for different classes right now. Keep searching!",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        public eLFGClassRole GetClassRole(GamePlayer player)
        {
            if (player?.CharacterClass == null)
                return eLFGClassRole.DPS;

            int classId = (int)player.CharacterClass.ID;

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

        private void OnPlayerLogout(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GamePlayer player)
                CancelPosting(player);
        }

        private void OnGroupChanged(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is Group group && group.Leader is GamePlayer leader)
            {
                var posting = GetPlayerPosting(leader);
                if (posting != null)
                {
                    posting.GroupMembers = group.GetPlayersInTheGroup();
                    if (posting.IsFull())
                    {
                        CancelPosting(leader);
                        leader.Out.SendMessage("Your group is now full! Your posting has been removed.",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
            }
        }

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
                    if (posting.Creator?.ObjectState == GameObject.eObjectState.Active)
                    {
                        posting.Creator.Out.SendMessage($"Your LFG posting expires in {(int)remaining.TotalMinutes} minutes. Use /lfgpost refresh to extend it!",
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                    posting.HasRefreshed = true;
                }

                // Remove expired or offline postings
                if (posting.IsExpired())
                {
                    if (posting.Creator?.ObjectState == GameObject.eObjectState.Active)
                    {
                        posting.Creator.Out.SendMessage($"Your {posting.ActivityType} posting has expired. Create a new one if you're still looking for members!",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    CancelPosting(posting.Creator);
                    removed++;
                    expiredCount++;
                }
                else if (!posting.IsOnline())
                {
                    CancelPosting(posting.Creator);
                    removed++;
                    offlineCount++;
                }
                else if (posting.IsFull())
                {
                    CancelPosting(posting.Creator);
                    removed++;
                    fullCount++;
                }

                // Clean expired join requests
                foreach (var kvp in posting.PendingRequests.Where(r => r.Value.IsExpired()).ToList())
                {
                    if (posting.PendingRequests.TryRemove(kvp.Key, out var expiredRequest))
                    {
                        if (expiredRequest.Requestor?.ObjectState == GameObject.eObjectState.Active)
                        {
                            expiredRequest.Requestor.Out.SendMessage($"Your request to join {posting.Creator?.Name}'s group has expired. They may be busy - try another group!",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                }
            }

            if (removed > 0)
                log.Info($"[LFG] Cleanup: {removed} postings removed ({expiredCount} expired, {offlineCount} offline, {fullCount} full)");
        }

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
            return true;
        }

        public bool UpdatePostingRoles(GamePlayer player, HashSet<eLFGClassRole> roles)
        {
            if (player == null || roles == null)
                return false;

            var posting = GetPlayerPosting(player);
            if (posting == null)
                return false;

            posting.NeededRoles = roles;
            return true;
        }
    }
}