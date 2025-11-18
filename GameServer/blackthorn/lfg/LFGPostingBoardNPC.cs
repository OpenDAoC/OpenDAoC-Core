using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.GS
{
    /// <summary>
    /// LFG Posting Board NPC - Interactive NPC for group finding
    /// Players can create, browse, and manage LFG postings through this NPC
    /// </summary>
    public class LFGPostingBoardNPC : GameNPC
    {
        private new static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // Thread-safe storage for player interaction states
        private readonly ConcurrentDictionary<string, NPCInteractionState> _playerStates = new();

        public LFGPostingBoardNPC() : base()
        {
            Name = "Guild Recruiter";
            Model = 51;
            Size = 50;
            Level = 50;
            Flags = eFlags.PEACE;
        }

        /// <summary>
        /// Handle player interaction (right-click)
        /// </summary>
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player);

            SayTo(player, "Greetings, adventurer! I help brave souls find companions for their journeys.\n\n" +
                         "Would you like to [Create a Posting], [Browse Postings], or [Manage My Posting]?");

            return true;
        }

        /// <summary>
        /// Handle player whisper messages for menu navigation
        /// </summary>
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (!(source is GamePlayer player))
                return false;

            var input = text.ToLower().Trim();
            var state = _playerStates.GetOrAdd(player.InternalID, _ => new NPCInteractionState());

            state.LastInteraction = DateTime.Now;

            try
            {
                // Handle back/exit commands at any time
                if (input.Contains("back") || input.Contains("return") || input.Contains("cancel") || input.Contains("exit"))
                {
                    if (state.CurrentMenu == NPCMenuState.MainMenu)
                    {
                        SayTo(player, "Safe travels, adventurer!");
                        state.Reset();
                        return true;
                    }
                    else
                    {
                        // Return to main menu
                        state.Reset();
                        SayTo(player, "Would you like to [Create a Posting], [Browse Postings], or [Manage My Posting]?");
                        return true;
                    }
                }

                // Route based on current menu state
                if (state.CurrentMenu == NPCMenuState.MainMenu)
                    HandleMainMenu(player, input, state);
                else if (state.CurrentMenu == NPCMenuState.CreatePosting)
                    HandleCreateFlow(player, input, state);
                else if (state.CurrentMenu == NPCMenuState.BrowsePostings)
                    HandleBrowse(player, input, state);
                else if (state.CurrentMenu == NPCMenuState.ViewingPostingDetails)
                    HandlePostingDetailsView(player, input, state);
                else if (state.CurrentMenu == NPCMenuState.ManageExisting)
                    HandleManageExisting(player, input, state);
                else if (state.CurrentMenu == NPCMenuState.FilterMenu)
                    HandleFilterMenu(player, input, state);
            }
            catch (Exception ex)
            {
                log.Error($"[LFG NPC] Error handling whisper from {player.Name}: {ex.Message}", ex);
                SayTo(player, "An error occurred. Please try again.");
                state.Reset();
            }

            return true;
        }

        /// <summary>
        /// Handle main menu selection
        /// </summary>
        private void HandleMainMenu(GamePlayer player, string input, NPCInteractionState state)
        {
            if (input.Contains("create"))
            {
                var existing = LFGPostingService.Instance.GetPlayerPosting(player);
                if (existing != null)
                {
                    SayTo(player, $"You already have a {existing.ActivityType} posting active. Would you like to [Cancel It] or [Keep It]?");
                    state.CurrentMenu = NPCMenuState.ManageExisting;
                }
                else
                {
                    StartCreateFlow(player, state);
                }
            }
            else if (input.Contains("browse"))
            {
                StartBrowse(player, state);
            }
            else if (input.Contains("manage"))
            {
                var posting = LFGPostingService.Instance.GetPlayerPosting(player);
                if (posting == null)
                {
                    SayTo(player, "You don't have an active posting. Would you like to [Create One]?");
                }
                else
                {
                    ShowManageMenu(player, posting, state);
                }
            }
            else
            {
                SayTo(player, "I didn't understand that. Would you like to [Create a Posting], [Browse Postings], or [Manage My Posting]?");
            }
        }

        /// <summary>
        /// Start the posting creation flow
        /// </summary>
        private void StartCreateFlow(GamePlayer player, NPCInteractionState state)
        {
            state.CurrentMenu = NPCMenuState.CreatePosting;
            state.Step = 0;
            state.Config = new LFGPostingConfig();

            SayTo(player, "What type of activity are you planning?\n" +
                         "[Any] (Solo only) [RvR] [PvE Leveling] [Dragon Raid] [Darkness Falls]\n" +
                         "[Thidranki] [Keep Siege] [Relic Raid] [Questing] [Other]");
        }

        /// <summary>
        /// Handle posting creation flow (step-by-step)
        /// </summary>
        private void HandleCreateFlow(GamePlayer player, string input, NPCInteractionState state)
        {
            switch (state.Step)
            {
                case 0: // Activity Type Selection
                    HandleStep0_ActivityType(player, input, state);
                    break;
                case 1: // Group Size Selection
                    HandleStep1_GroupSize(player, input, state);
                    break;
                case 2: // Objective Text Input
                    HandleStep2_Objective(player, input, state);
                    break;
                case 3: // Class Roles Selection
                    HandleStep3_ClassRoles(player, input, state);
                    break;
                case 4: // Level Range Selection
                    HandleStep4_LevelRange(player, input, state);
                    break;
                case 5: // Autosplit Settings
                    HandleStep5_Autosplit(player, input, state);
                    break;
                case 6: // Autogroup Enrollment
                    HandleStep6_Autogroup(player, input, state);
                    break;
                default:
                    // Invalid step, reset
                    SayTo(player, "Something went wrong. Let's start over.");
                    state.Reset();
                    break;
            }
        }

        /// <summary>
        /// Step 0: Activity Type Selection
        /// </summary>
        private void HandleStep0_ActivityType(GamePlayer player, string input, NPCInteractionState state)
        {
            var activityType = ParseActivityType(input);
            state.Config.ActivityType = activityType;

            // If Dragon Raid, automatically assign dragon based on realm
            if (activityType == eLFGActivityType.DragonRaid)
            {
                string dragonName = player.Realm switch
                {
                    eRealm.Albion => "Golestandt",
                    eRealm.Midgard => "Gjalpinulva",
                    eRealm.Hibernia => "Cuuldurach",
                    _ => "Dragon"
                };

                state.Config.Objective = dragonName;
            }

            // Move to next step
            state.Step = 1;
            SayTo(player, "What size group are you forming?\n" +
                         "[Solo] - Just looking to join a group\n" +
                         "[Small] - 2-4 players\n" +
                         "[Medium] - 5-6 players\n" +
                         "[Full] - 7-8 players");
        }

        /// <summary>
        /// Step 1: Group Size Selection
        /// </summary>
        private void HandleStep1_GroupSize(GamePlayer player, string input, NPCInteractionState state)
        {
            var groupSize = ParseGroupSize(input);
            state.Config.GroupSize = groupSize;

            // Validate "Any" activity type is only for Solo postings
            if (state.Config.ActivityType == eLFGActivityType.Any && groupSize != eLFGGroupSize.Solo)
            {
                SayTo(player, "The 'Any' activity type is only available for Solo postings. Let's start over.\n\n" +
                             "What type of activity are you planning?\n" +
                             "[RvR] [PvE Leveling] [Dragon Raid] [Darkness Falls]\n" +
                             "[Thidranki] [Keep Siege] [Relic Raid] [Questing] [Other]");
                state.Step = 0;
                state.Config = new LFGPostingConfig();
                return;
            }

            // Solo players looking to join - simplified flow with smart defaults
            if (groupSize == eLFGGroupSize.Solo)
            {
                // Set smart defaults for solo LFG
                state.Config.NeededRoles = new HashSet<eLFGClassRole> { eLFGClassRole.Any };
                state.Config.MinLevel = Math.Max(1, player.Level - 5);
                state.Config.MaxLevel = Math.Min(50, player.Level + 5);
                state.Config.AutosplitCoins = true;
                state.Config.AutosplitLoot = true;
                state.Config.EnrollInAutogroup = false;

                // Auto-set level range for Thidranki
                if (state.Config.ActivityType == eLFGActivityType.Thidranki)
                {
                    state.Config.MinLevel = 10;
                    state.Config.MaxLevel = 35;
                }

                // Offer optional personal message
                state.Step = 2;
                SayTo(player, "You're looking to join a group! Would you like to add a brief message about yourself?\n" +
                             "(Max 100 characters, or [Skip] to use defaults)\n\n" +
                             "Example: 'Experienced healer' or 'Casual player, new to RvR'");
                return;
            }

            // Group leaders - full configuration flow
            // Auto-set level range for Thidranki
            if (state.Config.ActivityType == eLFGActivityType.Thidranki)
            {
                state.Config.MinLevel = 10;
                state.Config.MaxLevel = 35;
            }

            // Move to next step
            state.Step = 2;

            // Check if we already have an objective from dragon sub-step
            if (state.Config.ActivityType == eLFGActivityType.DragonRaid && !string.IsNullOrEmpty(state.Config.Objective))
            {
                // Skip objective entry since we already have dragon name
                state.Step = 3;
                SayTo(player, "What class roles are you looking for? (Select multiple, separated by spaces)\n" +
                             "[Any] [Tank] [Support] [DPS] [Speed] [Stealth]\n" +
                             "Example: 'tank support dps' or just 'any' for all roles");
            }
            else
            {
                SayTo(player, "What's your objective? (Max 100 characters, or [Skip] to leave blank)\n" +
                             "Example: 'Farm XP in Dartmoor' or 'Need 4 more for dragon raid'");
            }
        }

        /// <summary>
        /// Step 2: Objective Text Input
        /// </summary>
        private void HandleStep2_Objective(GamePlayer player, string input, NPCInteractionState state)
        {
            if (input.Contains("skip"))
            {
                state.Config.Objective = null;
            }
            else
            {
                // Truncate to 100 characters
                state.Config.Objective = input.Length > 100 ? input.Substring(0, 100) : input;
            }

            // Solo players - finalize posting immediately with defaults already set in Step 1
            if (state.Config.GroupSize == eLFGGroupSize.Solo)
            {
                // Create the posting with smart defaults
                var posting = LFGPostingService.Instance.CreatePosting(player, state.Config);

                if (posting == null)
                {
                    SayTo(player, "Failed to create your posting. You may already have an active posting, or there was a validation error.");
                    state.Reset();
                    return;
                }

                // Build simple confirmation message for solo LFG
                var confirmation = $"You're now listed as LFG for {posting.ActivityType}!\n\n";
                confirmation += $"Your Info: {player.Name} (L{player.Level} {player.CharacterClass.Name}";
                if (player.RealmLevel > 0)
                    confirmation += $" RR{player.RealmLevel}";
                confirmation += ")\n";

                if (!string.IsNullOrEmpty(posting.Objective))
                    confirmation += $"Message: \"{posting.Objective}\"\n";

                var expiresIn = (int)(posting.ExpiresAt - DateTime.Now).TotalMinutes;
                confirmation += $"\nYour posting will be visible for {expiresIn} minutes.\n";
                confirmation += "Group leaders can now find you and send you invites!";

                SayTo(player, confirmation);

                // Reset state
                state.Reset();
                return;
            }

            // Group leaders - continue with full flow
            state.Step = 3;
            SayTo(player, "What class roles are you looking for? (Select multiple, separated by spaces)\n" +
                         "[Any] [Tank] [Support] [DPS] [Speed] [Stealth]\n" +
                         "Example: 'tank support dps' or just 'any' for all roles");
        }

        /// <summary>
        /// Step 3: Class Roles Selection
        /// </summary>
        private void HandleStep3_ClassRoles(GamePlayer player, string input, NPCInteractionState state)
        {
            var roles = ParseClassRoles(input);
            state.Config.NeededRoles = roles;

            // Move to next step
            state.Step = 4;

            // If Thidranki, skip level range prompt since it's already set
            if (state.Config.ActivityType == eLFGActivityType.Thidranki)
            {
                state.Step = 5;
                SayTo(player, $"Level range automatically set to 10-35 for Thidranki.\n\n" +
                             "Do you want to autosplit coins and loot?\n" +
                             "[Both] - Split both coins and loot (default)\n" +
                             "[Coins] - Only split coins\n" +
                             "[Loot] - Only split loot\n" +
                             "[Neither] - No autosplit");
            }
            else
            {
                SayTo(player, "What level range are you looking for?\n" +
                             "Enter as 'min-max' (e.g., '40-50') or [Any] for no restrictions");
            }
        }

        /// <summary>
        /// Step 4: Level Range Selection
        /// </summary>
        private void HandleStep4_LevelRange(GamePlayer player, string input, NPCInteractionState state)
        {
            if (input.Contains("any"))
            {
                state.Config.MinLevel = null;
                state.Config.MaxLevel = null;
            }
            else
            {
                // Try to parse min-max format
                var parts = input.Split(new[] { '-', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && int.TryParse(parts[0], out int minLevel) && int.TryParse(parts[1], out int maxLevel))
                {
                    state.Config.MinLevel = Math.Max(1, Math.Min(50, minLevel));
                    state.Config.MaxLevel = Math.Max(1, Math.Min(50, maxLevel));

                    // Ensure min <= max
                    if (state.Config.MinLevel > state.Config.MaxLevel)
                    {
                        var temp = state.Config.MinLevel;
                        state.Config.MinLevel = state.Config.MaxLevel;
                        state.Config.MaxLevel = temp;
                    }
                }
                else
                {
                    // Invalid format, try again
                    SayTo(player, "Invalid format. Please enter as 'min-max' (e.g., '40-50') or [Any] for no restrictions");
                    return;
                }
            }

            // Move to next step
            state.Step = 5;
            SayTo(player, "Do you want to autosplit coins and loot?\n" +
                         "[Both] - Split both coins and loot (default)\n" +
                         "[Coins] - Only split coins\n" +
                         "[Loot] - Only split loot\n" +
                         "[Neither] - No autosplit");
        }

        /// <summary>
        /// Step 5: Autosplit Settings
        /// </summary>
        private void HandleStep5_Autosplit(GamePlayer player, string input, NPCInteractionState state)
        {
            if (input.Contains("both"))
            {
                state.Config.AutosplitCoins = true;
                state.Config.AutosplitLoot = true;
            }
            else if (input.Contains("coins"))
            {
                state.Config.AutosplitCoins = true;
                state.Config.AutosplitLoot = false;
            }
            else if (input.Contains("loot"))
            {
                state.Config.AutosplitCoins = false;
                state.Config.AutosplitLoot = true;
            }
            else if (input.Contains("neither") || input.Contains("none"))
            {
                state.Config.AutosplitCoins = false;
                state.Config.AutosplitLoot = false;
            }
            else
            {
                // Default to both if unclear
                state.Config.AutosplitCoins = true;
                state.Config.AutosplitLoot = true;
            }

            // Move to next step
            state.Step = 6;
            SayTo(player, "Would you like to enroll in the autogroup queue?\n" +
                         "This will automatically match you with other players looking for similar activities.\n" +
                         "[Yes] or [No]");
        }

        /// <summary>
        /// Step 6: Autogroup Enrollment (Final Step)
        /// </summary>
        private void HandleStep6_Autogroup(GamePlayer player, string input, NPCInteractionState state)
        {
            state.Config.EnrollInAutogroup = input.Contains("yes") || input.Contains("y");

            // Create the posting
            var posting = LFGPostingService.Instance.CreatePosting(player, state.Config);

            if (posting == null)
            {
                SayTo(player, "Failed to create your posting. You may already have an active posting, or there was a validation error.");
                state.Reset();
                return;
            }

            // Build confirmation message
            var confirmation = $"Your {posting.ActivityType} posting has been created!\n\n";
            confirmation += $"Posting ID: {posting.PostingId.Substring(0, 8)}...\n";
            confirmation += $"Group Size: {posting.CurrentSize}/{posting.MaxSize}\n";

            if (!string.IsNullOrEmpty(posting.Objective))
                confirmation += $"Objective: {posting.Objective}\n";

            var rolesStr = posting.NeededRoles.Contains(eLFGClassRole.Any)
                ? "Any"
                : string.Join(", ", posting.NeededRoles);
            confirmation += $"Looking for: {rolesStr}\n";

            if (posting.MinLevel.HasValue || posting.MaxLevel.HasValue)
                confirmation += $"Level Range: {posting.MinLevel ?? 1}-{posting.MaxLevel ?? 50}\n";

            var autosplitStr = (posting.AutosplitCoins && posting.AutosplitLoot) ? "Coins & Loot" :
                               posting.AutosplitCoins ? "Coins only" :
                               posting.AutosplitLoot ? "Loot only" : "Disabled";
            confirmation += $"Autosplit: {autosplitStr}\n";

            if (state.Config.EnrollInAutogroup)
                confirmation += "Enrolled in autogroup queue\n";

            var expiresIn = (int)(posting.ExpiresAt - DateTime.Now).TotalMinutes;
            confirmation += $"\nExpires in: {expiresIn} minutes\n";
            confirmation += "\nOther players can now find your posting and request to join!";

            SayTo(player, confirmation);

            // Reset state
            state.Reset();
        }

        /// <summary>
        /// Start browsing postings
        /// </summary>
        private void StartBrowse(GamePlayer player, NPCInteractionState state)
        {
            state.CurrentMenu = NPCMenuState.BrowsePostings;

            // Get postings for player's realm
            var postings = LFGPostingService.Instance.GetPostingsForRealm((eRealm)player.Realm);

            if (postings == null || postings.Count == 0)
            {
                SayTo(player, "There are no active postings for your realm right now.\n\n" +
                             "Would you like to [Create a Posting] or [Back]?");
                return;
            }

            // Display first 10 postings
            var displayCount = Math.Min(10, postings.Count);
            var message = $"Active Postings ({postings.Count} total):\n\n";

            for (int i = 0; i < displayCount; i++)
            {
                var posting = postings[i];
                var timeSince = GetTimeSincePosted(posting);
                message += $"[{i + 1}] {posting.ActivityType} - {posting.Creator.Name} (L{posting.Creator.Level}) - {posting.CurrentSize}/{posting.MaxSize} - {timeSince}\n";

                if (!string.IsNullOrEmpty(posting.Objective))
                {
                    var shortObjective = posting.Objective.Length > 40 ? posting.Objective.Substring(0, 37) + "..." : posting.Objective;
                    message += $"    \"{shortObjective}\"\n";
                }
            }

            message += "\nType a posting number to view details";
            if (postings.Count > 10)
                message += ", [Next] for more";
            message += ", or [Back] to return.";

            SayTo(player, message);
        }

        /// <summary>
        /// Handle browsing postings
        /// </summary>
        private void HandleBrowse(GamePlayer player, string input, NPCInteractionState state)
        {
            // Check if player is selecting a posting number
            if (int.TryParse(input, out int postingNumber))
            {
                ShowPostingDetails(player, postingNumber - 1, state); // -1 because display is 1-indexed
                return;
            }

            // Handle filter command
            if (input.Contains("filter"))
            {
                ShowFilterMenu(player, state);
                return;
            }

            // Handle pagination
            if (input.Contains("next"))
            {
                state.BrowsePageIndex++;
                RefreshBrowseList(player, state);
                return;
            }

            if (input.Contains("prev") || input.Contains("previous"))
            {
                state.BrowsePageIndex = Math.Max(0, state.BrowsePageIndex - 1);
                RefreshBrowseList(player, state);
                return;
            }

            // Handle clear filters
            if (input.Contains("clear"))
            {
                state.BrowseFilter = null;
                state.BrowsePageIndex = 0;
                RefreshBrowseList(player, state);
                return;
            }

            // Handle refresh
            if (input.Contains("refresh"))
            {
                RefreshBrowseList(player, state);
                return;
            }

            // Unknown input
            SayTo(player, "Type a posting number to view details, 'filter' to set filters, 'next'/'prev' for pages, or 'back' to return.");
        }

        /// <summary>
        /// Show manage menu for existing posting
        /// </summary>
        private void ShowManageMenu(GamePlayer player, LFGPosting posting, NPCInteractionState state)
        {
            var remaining = (posting.ExpiresAt - DateTime.Now).TotalMinutes;
            SayTo(player, $"Your {posting.ActivityType} posting:\n" +
                         $"Group: {posting.CurrentSize}/{posting.MaxSize}\n" +
                         $"Expires in: {(int)remaining} minutes\n\n" +
                         "Would you like to [Cancel Posting] or [Back]?");

            state.CurrentMenu = NPCMenuState.ManageExisting;
        }

        /// <summary>
        /// Handle managing existing posting
        /// </summary>
        private void HandleManageExisting(GamePlayer player, string input, NPCInteractionState state)
        {
            if (input.Contains("cancel"))
            {
                if (LFGPostingService.Instance.CancelPosting(player))
                {
                    SayTo(player, "Your posting has been cancelled.");
                }
                else
                {
                    SayTo(player, "Could not cancel your posting.");
                }
                state.Reset();
            }
            else if (input.Contains("keep"))
            {
                SayTo(player, "Your posting remains active. Safe travels!");
                state.Reset();
            }
            else
            {
                SayTo(player, "Would you like to [Cancel It] or [Keep It]?");
            }
        }

        /// <summary>
        /// Quest indicator for the NPC
        /// </summary>
        public override eQuestIndicator GetQuestIndicator(GamePlayer player)
        {
            return eQuestIndicator.Available;
        }

        #region Browse Helper Methods

        /// <summary>
        /// Show detailed view of a specific posting
        /// </summary>
        private void ShowPostingDetails(GamePlayer player, int postingIndex, NPCInteractionState state)
        {
            // Get filtered postings
            var postings = GetFilteredPostings(player, state);

            if (postings == null || postingIndex < 0 || postingIndex >= postings.Count)
            {
                SayTo(player, "Invalid posting number. Please try again or type 'back' to return to the listing.");
                return;
            }

            var posting = postings[postingIndex];

            // Build detailed message
            var message = $"=== {posting.ActivityType} Group ===\n\n";
            message += $"Leader: {posting.Creator.Name} (L{posting.Creator.Level} {posting.Creator.CharacterClass.Name})";

            if (posting.Creator.RealmLevel > 0)
                message += $" RR{posting.Creator.RealmLevel}";

            message += $"\n\nGroup Size: {posting.CurrentSize}/{posting.MaxSize}\n";

            // Objective
            if (!string.IsNullOrEmpty(posting.Objective))
                message += $"Objective: {posting.Objective}\n";

            // Roles needed
            var rolesStr = posting.NeededRoles.Contains(eLFGClassRole.Any)
                ? "Any class welcome"
                : "Looking for: " + string.Join(", ", posting.NeededRoles);
            message += $"\n{rolesStr}\n";

            // Group composition
            if (posting.GroupMembers != null && posting.GroupMembers.Count > 0)
            {
                message += "\nCurrent Members:\n";
                foreach (var member in posting.GroupMembers)
                {
                    if (member == posting.Creator)
                        message += $"  [Leader] {member.Name} (L{member.Level} {member.CharacterClass.Name})\n";
                    else
                        message += $"  {member.Name} (L{member.Level} {member.CharacterClass.Name})\n";
                }
            }

            // Level range
            if (posting.MinLevel.HasValue || posting.MaxLevel.HasValue)
                message += $"\nLevel Range: {posting.MinLevel ?? 1}-{posting.MaxLevel ?? 50}\n";

            // Loot rules
            var autosplitStr = (posting.AutosplitCoins && posting.AutosplitLoot) ? "Coins & Loot" :
                               posting.AutosplitCoins ? "Coins only" :
                               posting.AutosplitLoot ? "Loot only" : "Disabled";
            message += $"Autosplit: {autosplitStr}\n";

            // Time info
            var timeSince = GetTimeSincePosted(posting);
            var timeRemaining = (int)(posting.ExpiresAt - DateTime.Now).TotalMinutes;
            message += $"\nPosted: {timeSince}\n";
            message += $"Expires in: {timeRemaining} minutes\n";

            // Pending requests count (only show to posting creator)
            if (player.InternalID == posting.Creator.InternalID && posting.PendingRequests.Count > 0)
                message += $"\n({posting.PendingRequests.Count} pending request(s))\n";

            message += "\n[Request to Join] or [Back] to return to listings";

            // Store the posting ID for join requests
            state.SelectedPostingId = posting.PostingId;
            state.CurrentMenu = NPCMenuState.ViewingPostingDetails;

            SayTo(player, message);
        }

        /// <summary>
        /// Refresh the browse listing
        /// </summary>
        private void RefreshBrowseList(GamePlayer player, NPCInteractionState state)
        {
            var postings = GetFilteredPostings(player, state);

            if (postings == null || postings.Count == 0)
            {
                SayTo(player, "No postings found matching your criteria. [Clear] filters or [Back] to return.");
                return;
            }

            // Pagination
            int pageSize = 10;
            int totalPages = (int)Math.Ceiling(postings.Count / (double)pageSize);
            state.BrowsePageIndex = Math.Max(0, Math.Min(state.BrowsePageIndex, totalPages - 1));

            int startIndex = state.BrowsePageIndex * pageSize;
            int displayCount = Math.Min(pageSize, postings.Count - startIndex);

            var message = $"Active Postings (Page {state.BrowsePageIndex + 1}/{totalPages}, {postings.Count} total";
            if (state.BrowseFilter != null)
                message += ", filtered";
            message += "):\n\n";

            // Get player's class role for highlighting
            var playerRole = LFGPostingService.Instance.GetClassRole(player);

            for (int i = 0; i < displayCount; i++)
            {
                var posting = postings[startIndex + i];
                var timeSince = GetTimeSincePosted(posting);

                // Check if posting needs player's role
                bool needsPlayerRole = !posting.NeededRoles.Contains(eLFGClassRole.Any) &&
                                       posting.NeededRoles.Contains(playerRole);

                var listingNum = startIndex + i + 1;
                message += $"[{listingNum}] {posting.ActivityType} - {posting.Creator.Name} (L{posting.Creator.Level}) - {posting.CurrentSize}/{posting.MaxSize} - {timeSince}";

                if (needsPlayerRole)
                    message += " *MATCH*";

                message += "\n";

                if (!string.IsNullOrEmpty(posting.Objective))
                {
                    var shortObjective = posting.Objective.Length > 40 ? posting.Objective.Substring(0, 37) + "..." : posting.Objective;
                    message += $"    \"{shortObjective}\"\n";
                }
            }

            message += "\nType a number to view details";
            if (totalPages > 1)
                message += ", [Next]/[Prev] for pages";
            if (state.BrowseFilter != null)
                message += ", [Clear] filters";
            message += ", or [Back] to return.";

            SayTo(player, message);
        }

        /// <summary>
        /// Get filtered postings based on browse state
        /// </summary>
        private List<LFGPosting> GetFilteredPostings(GamePlayer player, NPCInteractionState state)
        {
            Func<LFGPosting, bool> filter = null;

            if (state.BrowseFilter != null)
            {
                filter = (posting) =>
                {
                    // Activity type filter
                    if (state.BrowseFilter.ActivityType.HasValue &&
                        posting.ActivityType != state.BrowseFilter.ActivityType.Value)
                        return false;

                    // Level range filter
                    if (state.BrowseFilter.CheckLevelRange)
                    {
                        if (posting.MinLevel.HasValue && player.Level < posting.MinLevel.Value)
                            return false;
                        if (posting.MaxLevel.HasValue && player.Level > posting.MaxLevel.Value)
                            return false;
                    }

                    // Class role filter
                    if (state.BrowseFilter.CheckClassRole)
                    {
                        if (!posting.NeededRoles.Contains(eLFGClassRole.Any))
                        {
                            var playerRole = LFGPostingService.Instance.GetClassRole(player);
                            if (!posting.NeededRoles.Contains(playerRole))
                                return false;
                        }
                    }

                    // Keyword filter
                    if (!string.IsNullOrEmpty(state.BrowseFilter.Keyword))
                    {
                        if (string.IsNullOrEmpty(posting.Objective) ||
                            !posting.Objective.ToLower().Contains(state.BrowseFilter.Keyword.ToLower()))
                            return false;
                    }

                    return true;
                };
            }

            return LFGPostingService.Instance.GetPostingsForRealm((eRealm)player.Realm, filter);
        }

        /// <summary>
        /// Show filter menu
        /// </summary>
        private void ShowFilterMenu(GamePlayer player, NPCInteractionState state)
        {
            state.CurrentMenu = NPCMenuState.FilterMenu;

            SayTo(player, "Filter postings by:\n\n" +
                         "[Activity] - Filter by activity type\n" +
                         "[Level] - Show only postings accepting your level\n" +
                         "[Role] - Show only postings that need your class\n" +
                         "[Keyword] - Search objectives for specific words\n" +
                         "[Back] - Return to listings");
        }

        /// <summary>
        /// Handle filter menu
        /// </summary>
        private void HandleFilterMenu(GamePlayer player, string input, NPCInteractionState state)
        {
            // Check if we're in a filter configuration sub-step
            if (!string.IsNullOrEmpty(state.FilterConfigMode))
            {
                HandleFilterConfiguration(player, input, state);
                return;
            }

            // Initial filter menu selection
            if (input.Contains("level"))
            {
                if (state.BrowseFilter == null)
                    state.BrowseFilter = new BrowseFilter();
                state.BrowseFilter.CheckLevelRange = true;
                SayTo(player, "Filter enabled: Only show postings accepting your level.\n\n[Back] to return to listings.");
            }
            else if (input.Contains("role"))
            {
                if (state.BrowseFilter == null)
                    state.BrowseFilter = new BrowseFilter();
                state.BrowseFilter.CheckClassRole = true;
                SayTo(player, "Filter enabled: Only show postings that need your class.\n\n[Back] to return to listings.");
            }
            else if (input.Contains("activity"))
            {
                // Start activity type filter configuration
                state.FilterConfigMode = "activity";
                SayTo(player, "Which activity type would you like to filter by?\n\n" +
                             "[RvR] [PvE Leveling] [Dragon Raid] [Darkness Falls]\n" +
                             "[Thidranki] [Keep Siege] [Relic Raid] [Questing] [Other]\n\n" +
                             "Or [Cancel] to go back.");
            }
            else if (input.Contains("keyword"))
            {
                // Start keyword filter configuration
                state.FilterConfigMode = "keyword";
                SayTo(player, "Type a keyword to search for in posting objectives (e.g., 'Emain', 'XP', 'dragon').\n\n" +
                             "Or [Cancel] to go back.");
            }
            else
            {
                // Return to browse for any other input
                state.CurrentMenu = NPCMenuState.BrowsePostings;
                RefreshBrowseList(player, state);
            }
        }

        /// <summary>
        /// Handle filter configuration sub-steps
        /// </summary>
        private void HandleFilterConfiguration(GamePlayer player, string input, NPCInteractionState state)
        {
            if (input.Contains("cancel"))
            {
                state.FilterConfigMode = null;
                ShowFilterMenu(player, state);
                return;
            }

            if (state.FilterConfigMode == "activity")
            {
                // Parse activity type
                var activityType = ParseActivityType(input);

                if (state.BrowseFilter == null)
                    state.BrowseFilter = new BrowseFilter();

                state.BrowseFilter.ActivityType = activityType;
                state.FilterConfigMode = null;

                SayTo(player, $"Filter enabled: Only show {activityType} postings.\n\n[Back] to return to listings.");
            }
            else if (state.FilterConfigMode == "keyword")
            {
                // Store keyword
                if (state.BrowseFilter == null)
                    state.BrowseFilter = new BrowseFilter();

                state.BrowseFilter.Keyword = input.Trim();
                state.FilterConfigMode = null;

                SayTo(player, $"Filter enabled: Searching for '{input.Trim()}' in objectives.\n\n[Back] to return to listings.");
            }
        }

        /// <summary>
        /// Handle join request from posting details view
        /// </summary>
        private void HandlePostingDetailsView(GamePlayer player, string input, NPCInteractionState state)
        {
            if (input.Contains("request") || input.Contains("join"))
            {
                // Send join request
                if (string.IsNullOrEmpty(state.SelectedPostingId))
                {
                    SayTo(player, "Error: No posting selected. Returning to listings.");
                    state.CurrentMenu = NPCMenuState.BrowsePostings;
                    RefreshBrowseList(player, state);
                    return;
                }

                if (LFGPostingService.Instance.SendJoinRequest(player, state.SelectedPostingId, out string errorMessage))
                {
                    SayTo(player, "Join request sent! You will be notified when the group leader responds.\n\n[Back] to return to listings.");
                }
                else
                {
                    SayTo(player, $"Could not send join request: {errorMessage}\n\n[Back] to return to listings.");
                }
            }
            else if (input.Contains("back") || input.Contains("return"))
            {
                state.CurrentMenu = NPCMenuState.BrowsePostings;
                RefreshBrowseList(player, state);
            }
            else
            {
                SayTo(player, "[Request to Join] or [Back] to return to listings");
            }
        }

        #endregion

        #region Parsing Helper Methods

        /// <summary>
        /// Parse activity type from player input
        /// </summary>
        private eLFGActivityType ParseActivityType(string input)
        {
            if (input.Contains("any")) return eLFGActivityType.Any;
            if (input.Contains("rvr") || input.Contains("pvp")) return eLFGActivityType.RvR;
            if (input.Contains("pve") || input.Contains("leveling")) return eLFGActivityType.PvELeveling;
            if (input.Contains("dragon")) return eLFGActivityType.DragonRaid;
            if (input.Contains("df") || input.Contains("darkness") || input.Contains("falls")) return eLFGActivityType.DarknessFalls;
            if (input.Contains("thid")) return eLFGActivityType.Thidranki;
            if (input.Contains("keep") || input.Contains("siege")) return eLFGActivityType.KeepSiege;
            if (input.Contains("relic")) return eLFGActivityType.RelicRaid;
            if (input.Contains("quest")) return eLFGActivityType.Questing;
            if (input.Contains("other")) return eLFGActivityType.Other;

            // Default to Other if nothing matches
            return eLFGActivityType.Other;
        }

        /// <summary>
        /// Parse group size from player input
        /// </summary>
        private eLFGGroupSize ParseGroupSize(string input)
        {
            if (input.Contains("solo")) return eLFGGroupSize.Solo;
            if (input.Contains("small")) return eLFGGroupSize.Small;
            if (input.Contains("medium") || input.Contains("med")) return eLFGGroupSize.Medium;
            if (input.Contains("full") || input.Contains("8")) return eLFGGroupSize.Full;

            // Default to Full
            return eLFGGroupSize.Full;
        }

        /// <summary>
        /// Parse class roles from player input (supports multi-select)
        /// </summary>
        private HashSet<eLFGClassRole> ParseClassRoles(string input)
        {
            var roles = new HashSet<eLFGClassRole>();

            // If "any" is specified, return just "Any"
            if (input.Contains("any"))
            {
                roles.Add(eLFGClassRole.Any);
                return roles;
            }

            // Parse multiple roles
            if (input.Contains("tank"))
                roles.Add(eLFGClassRole.Tank);
            if (input.Contains("support") || input.Contains("heal"))
                roles.Add(eLFGClassRole.Support);
            if (input.Contains("dps") || input.Contains("damage"))
                roles.Add(eLFGClassRole.DPS);
            if (input.Contains("speed"))
                roles.Add(eLFGClassRole.Speed);
            if (input.Contains("stealth"))
                roles.Add(eLFGClassRole.Stealth);

            // If no roles specified, default to "Any"
            if (roles.Count == 0)
                roles.Add(eLFGClassRole.Any);

            return roles;
        }

        /// <summary>
        /// Get color-coded text based on posting age
        /// </summary>
        private string GetExpirationColor(LFGPosting posting)
        {
            var remaining = posting.ExpiresAt - DateTime.Now;
            var total = posting.ExpiresAt - posting.CreatedAt;
            var percentRemaining = remaining.TotalSeconds / total.TotalSeconds;

            if (percentRemaining > 0.5)
                return ""; // Fresh - no color needed (will appear as default/white)
            if (percentRemaining > 0.25)
                return ""; // Aging - would be yellow in requirements but DAoC chat doesn't support inline colors easily

            return ""; // Expiring soon - would be red but DAoC chat doesn't support inline colors easily
        }

        /// <summary>
        /// Get time since posting was created in human-readable format
        /// </summary>
        private string GetTimeSincePosted(LFGPosting posting)
        {
            var elapsed = DateTime.Now - posting.CreatedAt;

            if (elapsed.TotalMinutes < 1)
                return "just now";
            if (elapsed.TotalMinutes < 60)
                return $"{(int)elapsed.TotalMinutes}m ago";
            if (elapsed.TotalHours < 24)
                return $"{(int)elapsed.TotalHours}h ago";

            return $"{(int)elapsed.TotalDays}d ago";
        }

        #endregion
    }

    /// <summary>
    /// Tracks player interaction state with the NPC
    /// </summary>
    internal class NPCInteractionState
    {
        public NPCMenuState CurrentMenu { get; set; } = NPCMenuState.MainMenu;
        public int Step { get; set; }
        public LFGPostingConfig Config { get; set; }
        public DateTime LastInteraction { get; set; } = DateTime.Now;

        // Browse state
        public int BrowsePageIndex { get; set; }
        public BrowseFilter BrowseFilter { get; set; }
        public string SelectedPostingId { get; set; }
        public string FilterConfigMode { get; set; } // Tracks filter configuration sub-step (e.g., "activity", "keyword")

        /// <summary>
        /// Reset state to main menu
        /// </summary>
        public void Reset()
        {
            CurrentMenu = NPCMenuState.MainMenu;
            Step = 0;
            Config = null;
            BrowsePageIndex = 0;
            BrowseFilter = null;
            SelectedPostingId = null;
            FilterConfigMode = null;
        }

        /// <summary>
        /// Check if interaction has timed out (60 seconds)
        /// </summary>
        public bool IsTimedOut()
        {
            return DateTime.Now - LastInteraction > TimeSpan.FromSeconds(60);
        }
    }

    /// <summary>
    /// Browse filter configuration
    /// </summary>
    internal class BrowseFilter
    {
        public eLFGActivityType? ActivityType { get; set; }
        public bool CheckLevelRange { get; set; }
        public bool CheckClassRole { get; set; }
        public string Keyword { get; set; }
    }

    /// <summary>
    /// Enum for NPC menu states
    /// </summary>
    internal enum NPCMenuState
    {
        MainMenu,
        CreatePosting,
        ManageExisting,
        BrowsePostings,
        ViewingPostingDetails,
        FilterMenu
    }
}