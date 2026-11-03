using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using static DOL.GS.GameObject;
using static DOL.GS.IGameStaticItemOwner;

namespace DOL.GS
{
	/// <summary>
	/// Battlegroups
	/// </summary>
	public class BattleGroup : IGameStaticItemOwner
	{
		public const string BATTLEGROUP_PROPERTY="battlegroup";

		public readonly Lock Lock = new();

		/// <summary>
		/// This holds all players inside the battlegroup
		/// </summary>
		protected HybridDictionary m_battlegroupMembers = new HybridDictionary();
		protected readonly Lock _battlegroupMembersLock = new();
        protected GamePlayer m_battlegroupLeader;
        protected List<GamePlayer> m_battlegroupModerators = new List<GamePlayer>();

        protected Dictionary<GamePlayer, int> m_battlegroupRolls;
        protected readonly Lock _battlegroupRolls = new();
        protected bool recordingRolls;
        protected int rollRecordThreshold;

        eBGLootType battlegroupLootType = eBGLootType.Normal;
        GamePlayer battlegroupTreasurer = null;
        int battlegroupLootLevelThreshold = 0;

        // Bans are enforced against the account, so a banned player can't rejoin on an alt.
        private readonly HashSet<string> m_bannedAccounts = new(StringComparer.OrdinalIgnoreCase);

        // The character each banned account was banned on, so the leader can lift a ban by the name they
        // typed even while the player is offline. Holds exactly one entry per banned account.
        // Both collections live only as long as the battlegroup, and are guarded by _battlegroupMembersLock.
        private readonly Dictionary<string, string> m_bannedPlayers = new(StringComparer.OrdinalIgnoreCase);

        // Loot roll mode for BTUI group loot rolls. Lives only as long as the battlegroup and takes
        // precedence over any member group's mode. A leader change does not reset it.
        public LootRollMode LootRollMode { get; set; } = LootRollMode.Raid;

        // Loot roll decision timer (seconds). Same lifetime/precedence rules as LootRollMode.
        public int LootRollTimerSeconds { get; set; } = GroupLootRollService.DecisionSeconds;

        // Minimum mob level for a drop to be rolled for. Null means "use the current mode's default".
        public int? LootRollMobMinimumLevel { get; set; }

        // Raid roll quota: max rolls a member may make per quota window. Same lifetime/precedence rules.
        public int LootRollMaxRolls { get; set; } = GroupLootRollService.RollsPerCooldownWindow;

        // Minimum item utility a Raid drop must have before it is rolled for. Same lifetime/precedence rules.
        public int LootRollMinUtility { get; set; } = GroupLootRollService.MinimumUtility;

        // True while the leader has paused Raid loot rolls. While paused, qualifying Raid drops are held in
        // PausedLootRolls instead of dropping/rolling, and released when the leader resumes. Same lifetime rules.
        public bool LootRollPaused { get; set; }
        public List<PausedLootRoll> PausedLootRolls { get; } = new();

		/// <summary>
		/// constructor of battlegroup
		/// </summary>
		public BattleGroup()
		{
            battlegroupLootType = eBGLootType.Normal;
            battlegroupTreasurer = null;
            m_battlegroupLeader = null;
		}

        public GameLiving Leader
        {
            get { return m_battlegroupLeader; }
        }

		public HybridDictionary Members
		{
			get{return m_battlegroupMembers;}
			set{m_battlegroupMembers=value;}
		}
		
		public List<GamePlayer> Moderators
		{
			get{return m_battlegroupModerators;}
			set{m_battlegroupModerators=value;}
		}

		private bool listen=false;
		public bool Listen
		{
			get{return listen;}
			set{listen = value;}
		}

		private bool ispublic=true;
		public bool IsPublic
		{
			get{return ispublic;}
			set{ispublic = value;}
		}

		private string password=string.Empty;
		public string Password
		{
			get{return password;}
			set{password = value;}
		}

		public string DiscordID { get; set; }

		/// <summary>
		/// Adds a player to the chatgroup
		/// </summary>
		/// <param name="player">GamePlayer to be added to the group</param>
		/// <param name="leader"></param>
		/// <returns>true if added successfully</returns>
		public virtual bool AddBattlePlayer(GamePlayer player,bool leader) 
		{
			if (player == null) return false;
			lock (_battlegroupMembersLock)
			{
				if (m_battlegroupMembers.Contains(player))
					return false;
				if (ContenderHuntState.PlayerIsActive(player) || ContenderHuntState.IsPlayerQueued(player))
				{
					player.Out.SendMessage("You cannot join a battle group while you are active or queued in the hunt. Leave the hunt first.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return false;
				}
				string accountName = GetAccountName(player);
				if (accountName != null && m_bannedAccounts.Contains(accountName))
				{
					player.Out.SendMessage("You are banned from this battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return false;
				}
				foreach (GamePlayer member in Members.Keys)
				{
					if (!CharacterModeRules.CanInteract(player, member))
						return false;
				}
				player.TempProperties.SetProperty(BATTLEGROUP_PROPERTY, this);
                player.Out.SendMessage("You join the battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				foreach(GamePlayer member in Members.Keys)
				{
                    member.Out.SendMessage(player.Name + " has joined the battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
				m_battlegroupMembers.Add(player,leader);

                player.isInBG = true; //Xarik: Player is in BG

                // Show the current leader icon on the map for the newly joined member.
                if (ServerProperties.Properties.BATTLEGROUP_LEADER_ICON_ENABLED && m_battlegroupLeader != null)
                    SendLeaderIconToPlayer(player);

                // Show all active beams to the newly joined member.
                if (ServerProperties.Properties.BATTLEGROUP_BEAM_ENABLED)
                    foreach (var (beamed, effectID) in m_beams)
                        player.Out.SendMinotaurRelicWindow(beamed, effectID, true);
			}
			return true;
		}

        public virtual bool IsInTheBattleGroup(GamePlayer player)
        {
            lock (_battlegroupMembersLock)
            {
                return m_battlegroupMembers.Contains(player);
            }
        }

        public eBGLootType GetBGLootType()
        {
            return battlegroupLootType;
        }
        
        public bool IsRecordingRolls()
        {
	        return recordingRolls;
        }
        
        public int GetRecordingThreshold()
        {
	        return rollRecordThreshold;
        }
        
        public void StartRecordingRolls(int maxRoll = 1000)
		{
	        recordingRolls = true;
	        rollRecordThreshold = maxRoll;
	        m_battlegroupRolls = new Dictionary<GamePlayer, int>();
	        
	        foreach (GamePlayer ply in Members.Keys)
	        {
		        ply.Out.SendMessage($"{Leader.Name} has initiated the recording. Use /random {maxRoll} now to roll for this item.",eChatType.CT_BattleGroupLeader, eChatLoc.CL_ChatWindow);
	        }
		}

        public void StopRecordingRolls()
        {
	        recordingRolls = false;
	        foreach (GamePlayer ply in Members.Keys)
	        {
		        ply.Out.SendMessage($"{Leader.Name} stopped the recording. Use /bg showrolls to display the results.",eChatType.CT_BattleGroupLeader, eChatLoc.CL_ChatWindow);
	        }
        }
        
        public void AddRoll(GamePlayer player, int roll)
		{
	        if(!recordingRolls)
		        return;
	        if (roll > rollRecordThreshold)
		        return;
	        lock (_battlegroupRolls)
	        {
		        if(m_battlegroupRolls.ContainsKey(player))
			        return;
		        m_battlegroupRolls.Add(player, roll);
	        }
		}
        public void ShowRollsWindow(GamePlayer player)
        {
	        if (recordingRolls)
	        {
		        player.Client.Out.SendMessage("Rolls are being recorded. Please wait.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
		        return;
	        }

	        if (m_battlegroupRolls == null || m_battlegroupRolls.Count == 0)
	        {
		        player.Client.Out.SendMessage("No rolls have been recorded yet.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
		        return;
	        }
	        
	        var output = new List<string>();

	        var sorted = new List<KeyValuePair<GamePlayer, int>>();

	        sorted = m_battlegroupRolls.ToList();
	        sorted.Sort((pair1, pair2) => pair2.Value.CompareTo(pair1.Value));
	        

	        var i = 1;
	        foreach (var value in sorted)
	        {
		        output.Add($"{i}) {value.Key.Name} rolled {value.Value}");
		        i++;
	        }
	        
	        player.Out.SendCustomTextWindow("LAST ROLL RESULTS", output);

        }

        public GamePlayer GetBGTreasurer()
        {
            return battlegroupTreasurer;
        }

        public GameLiving GetBGLeader()
        {
            return m_battlegroupLeader;
        }

        // Icon IDs used for the BG leader on the map.
        // 9 = Midgard, 19 = Hibernia, 29 = Albion correspond to realm-themed minotaur icons the client recognises.
        private static byte GetLeaderIconId(eRealm realm) => realm switch
        {
            eRealm.Midgard  => 9,
            eRealm.Hibernia => 19,
            eRealm.Albion   => 29,
            _               => 9
        };

        // Beam effects (159=red, 160=white, 161=yellow). Keyed by the beamed player.
        private readonly Dictionary<GamePlayer, int> m_beams = new();

        public void ApplyBeam(GamePlayer target, int effectID)
        {
            if (!ServerProperties.Properties.BATTLEGROUP_BEAM_ENABLED) return;

            // If the target already has a different beam, clear it on all clients first.
            if (m_beams.TryGetValue(target, out int existing) && existing != effectID)
            {
                foreach (GamePlayer member in Members.Keys)
                    member.Out.SendMinotaurRelicWindow(target, existing, false);
                target.Out.SendMinotaurRelicWindow(target, existing, false);
            }
            m_beams[target] = effectID;
            foreach (GamePlayer member in Members.Keys)
                member.Out.SendMinotaurRelicWindow(target, effectID, true);
        }

        public void RemoveBeam(GamePlayer target)
        {
            if (!m_beams.Remove(target, out int effectID)) return;
            foreach (GamePlayer member in Members.Keys)
                member.Out.SendMinotaurRelicWindow(target, effectID, false);
            target.Out.SendMinotaurRelicWindow(target, effectID, false);
        }

        // Called when a player leaves so their screen is cleaned up and
        // remaining members no longer see the departing player's beam.
        // Must be called AFTER the player has been removed from m_battlegroupMembers.
        private void CleanupBeamsOnLeave(GamePlayer departing)
        {
            if (m_beams.Remove(departing, out int ownEffect))
            {
                foreach (GamePlayer member in Members.Keys)
                    member.Out.SendMinotaurRelicWindow(departing, ownEffect, false);
                departing.Out.SendMinotaurRelicWindow(departing, ownEffect, false);
            }
            foreach (var kv in m_beams)
                departing.Out.SendMinotaurRelicWindow(kv.Key, kv.Value, false);
        }

        // Called directly from PlayerInitRequestHandler when a BG member enters a new region.
        // Re-sends the leader icon and all active beams to that player (their client re-initialised),
        // and if they carry a beam their new OID is broadcast to all other members.
        public void OnMemberEnteredRegion(GamePlayer player)
        {
            if (ServerProperties.Properties.BATTLEGROUP_LEADER_ICON_ENABLED)
                SendLeaderIconToPlayer(player);

            if (!ServerProperties.Properties.BATTLEGROUP_BEAM_ENABLED || m_beams.Count == 0) return;

            // Step 1: player's client is fresh — send every active beam to them.
            foreach (var (beamed, effectID) in m_beams)
                player.Out.SendMinotaurRelicWindow(beamed, effectID, true);

            // Step 2: if this player has a beam, their OID changed — update all other members.
            if (m_beams.TryGetValue(player, out int myEffect))
                foreach (GamePlayer member in Members.Keys)
                    if (member != player)
                        member.Out.SendMinotaurRelicWindow(player, myEffect, true);
        }

        private void SendLeaderIconToPlayer(GamePlayer recipient)
        {
            if (m_battlegroupLeader == null || recipient == null) return;
            recipient.Out.SendMinotaurRelicMapUpdate(
                GetLeaderIconId(m_battlegroupLeader.Realm),
                m_battlegroupLeader.CurrentRegionID,
                m_battlegroupLeader.X, m_battlegroupLeader.Y, m_battlegroupLeader.Z);
        }

        private void SendLeaderIconToAllMembers()
        {
            if (m_battlegroupLeader == null) return;
            byte iconId = GetLeaderIconId(m_battlegroupLeader.Realm);
            _leaderIconId = iconId;
            _leaderIconRegion = m_battlegroupLeader.CurrentRegionID;
            _leaderIconHasBeenSent = true;
            foreach (GamePlayer member in Members.Keys)
                member.Out.SendMinotaurRelicMapUpdate(iconId,
                    m_battlegroupLeader.CurrentRegionID,
                    m_battlegroupLeader.X, m_battlegroupLeader.Y, m_battlegroupLeader.Z);
        }

        private static void RemoveLeaderIconFromPlayer(GamePlayer player, eRealm leaderRealm)
        {
            player.Out.SendMinotaurRelicMapRemove(GetLeaderIconId(leaderRealm));
        }

        private void RemoveLeaderIconFromAllMembers()
        {
            if (m_battlegroupLeader == null && !_leaderIconHasBeenSent) return;
            byte iconId = _leaderIconHasBeenSent ? _leaderIconId : GetLeaderIconId(m_battlegroupLeader.Realm);
            foreach (GamePlayer member in Members.Keys)
                member.Out.SendMinotaurRelicMapRemove(iconId);
            _leaderIconHasBeenSent = false;
        }

        // Throttled: sends the leader's current position to all members (max once per second).
        private long _leaderIconLastUpdateTick = 0;
        private ushort _leaderIconRegion;
        private byte _leaderIconId;
        private bool _leaderIconHasBeenSent;

        public void BroadcastLeaderIcon()
        {
            if (!ServerProperties.Properties.BATTLEGROUP_LEADER_ICON_ENABLED || m_battlegroupLeader == null) return;
            long now = GameLoop.GameLoopTime;
            if (now - _leaderIconLastUpdateTick < 1000) return;
            _leaderIconLastUpdateTick = now;

            byte iconId = GetLeaderIconId(m_battlegroupLeader.Realm);
            if (_leaderIconHasBeenSent && (_leaderIconRegion != m_battlegroupLeader.CurrentRegionID || _leaderIconId != iconId))
            {
                foreach (GamePlayer member in Members.Keys)
                    member.Out.SendMinotaurRelicMapRemove(_leaderIconId);
            }

            SendLeaderIconToAllMembers();
        }

        public bool SetBGLeader(GamePlayer player)
        {
            if (player == null) return false;
            if (m_battlegroupLeader == player) return true; // already leader, nothing to do

            if (ServerProperties.Properties.BATTLEGROUP_LEADER_ICON_ENABLED)
                RemoveLeaderIconFromAllMembers();
            m_battlegroupLeader = player;
            if (ServerProperties.Properties.BATTLEGROUP_LEADER_ICON_ENABLED)
                SendLeaderIconToAllMembers();
            return true;
        }
        public bool IsBGTreasurer(GameLiving living)
        {
            if (battlegroupTreasurer != null && living != null)
            {
                return battlegroupTreasurer == living;
            }

            return false;
        }
        public bool IsBGLeader(GameLiving living)
        {
            if (m_battlegroupLeader != null && living != null)
            {
                return m_battlegroupLeader == living;
            }

            return false;
        }
        
        private static string GetAccountName(GamePlayer player)
        {
            return player?.Client?.Account?.Name;
        }

        /// <summary>
        /// Checks a player's account against the ban list, and reports the character the ban was issued on
        /// (which may be a different character of the same account).
        /// </summary>
        public bool IsBanned(GamePlayer player, out string bannedName)
        {
            bannedName = null;
            string accountName = GetAccountName(player);

            if (string.IsNullOrEmpty(accountName))
                return false;

            lock (_battlegroupMembersLock)
            {
                if (!m_bannedAccounts.Contains(accountName))
                    return false;

                foreach (KeyValuePair<string, string> banned in m_bannedPlayers)
                {
                    if (banned.Value.Equals(accountName, StringComparison.OrdinalIgnoreCase))
                    {
                        bannedName = banned.Key;
                        break;
                    }
                }

                return true;
            }
        }

        /// <summary>
        /// Bans a player's account from the battlegroup and removes them from it, so they can't rejoin on
        /// another character. Returns false if the account is already banned.
        /// </summary>
        public bool BanPlayer(GamePlayer player)
        {
            if (player == null)
                return false;

            string accountName = GetAccountName(player);

            if (string.IsNullOrEmpty(accountName))
                return false;

            lock (_battlegroupMembersLock)
            {
                if (!m_bannedAccounts.Add(accountName))
                    return false;

                m_bannedPlayers[player.Name] = accountName;
            }

            // Done outside the lock: RemoveBattlePlayer takes it again and can recurse when the battlegroup disbands.
            // The ban is already recorded, so a concurrent join attempt is rejected regardless of ordering.
            // It also hands off the treasurer role, so a banned treasurer stops receiving the battlegroup's loot.
            RemoveBattlePlayer(player);
            return true;
        }

        /// <summary>
        /// Lifts the ban on the account that was banned on the given character. Accepts a full character name,
        /// or a unique prefix of one, so it works while the player is offline. Returns false if nothing matched.
        /// </summary>
        public bool UnbanPlayer(string playerName, out string bannedName)
        {
            bannedName = null;

            if (string.IsNullOrEmpty(playerName))
                return false;

            lock (_battlegroupMembersLock)
            {
                string exactName = null;
                string exactAccount = null;
                string prefixName = null;
                string prefixAccount = null;
                bool ambiguousPrefix = false;

                foreach (KeyValuePair<string, string> banned in m_bannedPlayers)
                {
                    if (banned.Key.Equals(playerName, StringComparison.OrdinalIgnoreCase))
                    {
                        exactName = banned.Key;
                        exactAccount = banned.Value;
                        break;
                    }

                    if (!banned.Key.StartsWith(playerName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (prefixName != null)
                    {
                        ambiguousPrefix = true;
                        continue;
                    }

                    prefixName = banned.Key;
                    prefixAccount = banned.Value;
                }

                string accountName;

                if (exactName != null)
                {
                    bannedName = exactName;
                    accountName = exactAccount;
                }
                else if (prefixName != null && !ambiguousPrefix)
                {
                    bannedName = prefixName;
                    accountName = prefixAccount;
                }
                else
                    return false; // Nothing matched, or the prefix was ambiguous.

                m_bannedAccounts.Remove(accountName);
                return m_bannedPlayers.Remove(bannedName);
            }
        }

        public bool IsBGModerator(GamePlayer living)
        {
	        if (m_battlegroupModerators != null && living != null)
	        {
		        var ismod = m_battlegroupModerators.Contains(living);
		        return ismod;
	        }

	        return false;
        }

        public int GetBGLootLevelThreshold()
        {
            return battlegroupLootLevelThreshold;
        }

        public bool SetBGLootLevelThreshold(int thresh)
        {
            battlegroupLootLevelThreshold = thresh;

            if (thresh < 0 || thresh > 100)
            {
                battlegroupLootLevelThreshold = 0;
                return false;
            }
            else
            {
                return true;
            }
        }

        public void SetBGLootType(eBGLootType type)
        {
            battlegroupLootType = type;
        }

        public void SetBGTreasurer(GamePlayer treasurer)
        {
            if (treasurer != null)
            {
                foreach (GamePlayer member in Members.Keys)
                {
                    if (!CharacterModeRules.CanInteract(treasurer, member))
                        return;
                }
            }

            battlegroupTreasurer = treasurer;
            battlegroupLootType = treasurer != null ? eBGLootType.Treasurer : eBGLootType.Normal;
        }

        public int PlayerCount
        {
            get { return m_battlegroupMembers.Count; }
        }

		public string Name => $"{(Leader == null || PlayerCount <= 0 ? "leaderless" : $"{Leader.Name}'s")} battlegroup (size: {PlayerCount})";

		public object GameStaticItemOwnerComparand => null;

		public TryPickUpResult TryAutoPickUpMoney(GameMoney money)
		{
			return TryPickUpMoney(Leader as GamePlayer, money);
		}

		public TryPickUpResult TryAutoPickUpItem(WorldInventoryItem worldItem)
		{
			// We don't care if players have auto loot enabled, or if they can see the item (the item isn't added to the world yet anyway), or who attacked last, etc.
			// This is especially important for battlegroups since they can have an illimited amount of players.
			return TryPickUpItem(battlegroupTreasurer, worldItem);
		}

		public TryPickUpResult TryPickUpMoney(GamePlayer source, GameMoney money)
		{
			money.AssertLockAcquisition();

			// Splitting money in a battlegroup could cause performance issues. Let it fallback to group then solo logic.
			return TryPickUpResult.DoesNotWant;
		}

		public TryPickUpResult TryPickUpItem(GamePlayer source, WorldInventoryItem item)
		{
			item.AssertLockAcquisition();

			if(GetBGLootType() == eBGLootType.Split)
			{
				return TryBGAutosplitItem(item);
			}

			// A battlegroup is only able to pick up items if it has a treasurer, otherwise it's supposed to fallback to group then solo logic.
			// There is no range check. If you're in a BG, every item goes to the treasurer or stay on the ground.
			// If his inventory is full, the item should simply stay on the ground until he makes some room, or another treasurer is appointed.
			// Items discarded by players can only be picked up by those same players.
			if (!(GetBGLootType() == eBGLootType.Treasurer) || battlegroupTreasurer == null || item.IsPlayerDiscarded)
				return TryPickUpResult.DoesNotWant;

			// A loot level threshold of 0 means the treasurer takes everything. Otherwise items below that level
			// aren't worth hoarding and are autosplit among the battlegroup instead.
			if (battlegroupLootLevelThreshold > 0 && item.Item.Level < battlegroupLootLevelThreshold)
				return TryBGAutosplitItem(item);

            if (source != null && !CharacterModeRules.CanInteract(source, battlegroupTreasurer))
                return TryPickUpResult.Blocked;

			if (!GiveItem(battlegroupTreasurer, item.Item))
			{
				battlegroupTreasurer.Out.SendMessage(LanguageMgr.GetTranslation(battlegroupTreasurer.Client.Account.Language, "GamePlayer.PickupObject.BackpackFull"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return TryPickUpResult.Blocked;
			}

			// Trigger LootItem action for quest system - only for items that came from mobs
			if (battlegroupTreasurer is BTPlayer btPlayer && !string.IsNullOrEmpty(item.Item.Creator) && !item.Item.IsCrafted)
			{
				btPlayer.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(item.Item));
			}

			battlegroupTreasurer.Out.SendMessage(LanguageMgr.GetTranslation(battlegroupTreasurer.Client.Account.Language, "GamePlayer.PickupObject.YouGet", item.Item.GetName(1, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
			Message.SystemToOthers(source, LanguageMgr.GetTranslation(battlegroupTreasurer.Client.Account.Language, "GamePlayer.PickupObject.GroupMemberPicksUp", Name, item.Item.GetName(1, false)), eChatType.CT_System);
			InventoryLogging.LogInventoryAction("(ground)", battlegroupTreasurer, eInventoryActionType.Loot, item.Item.Template, item.Item.IsStackable ? item.Item.Count : 1);
			item.RemoveFromWorld();
			return TryPickUpResult.Success;

			static bool GiveItem(GamePlayer player, DbInventoryItem item)
			{
				if (item.IsStackable)
					return player.Inventory.AddTemplate(item, item.Count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

				return player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item);
			}
		}

		public TryPickUpResult TryBGAutosplitItem(WorldInventoryItem item)
		{
			List<GamePlayer> eligibleMembers = new(Members.Count);

			foreach (GamePlayer member in Members.Keys)
			{
                if (member.ObjectState is eObjectState.Active
                    && member.AutoSplitLoot
                    && member.CanSeeObject(item)
                    && (Leader is not GamePlayer leaderPlayer || CharacterModeRules.CanInteract(leaderPlayer, member, true)))
                    eligibleMembers.Add(member);
            }

            if (eligibleMembers.Count == 0)
            {
				if(Leader != null && Leader is BTPlayer btp)
					btp.Out.SendMessage(LanguageMgr.GetTranslation(btp.Client.Account.Language, "GamePlayer.PickupObject.NoOneWantsThis", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
				return TryPickUpResult.Blocked;
            }

            if (!GiveItemToRandomEligibleMember(eligibleMembers, item.Item, out GamePlayer eligibleMember))
                return TryPickUpResult.Blocked;

            // Only trigger for items that came from mobs
            if (eligibleMember is BTPlayer btPlayer && !string.IsNullOrEmpty(item.Item.Creator) && !item.Item.IsCrafted)
            {
                btPlayer.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(item.Item));
            }

            Message.SystemToOthers(eligibleMember, LanguageMgr.GetTranslation(eligibleMember.Client.Account.Language, "GamePlayer.PickupObject.GroupMemberPicksUp", Name, item.Item.GetName(1, false)), eChatType.CT_System);
            SendMessageToBattleGroupMembers(LanguageMgr.GetTranslation(eligibleMember.Client.Account.Language, "GamePlayer.PickupObject.Autosplit", item.Item.GetName(1, true), eligibleMember.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            InventoryLogging.LogInventoryAction("(ground)", eligibleMember, eInventoryActionType.Loot, item.Item.Template, item.Item.IsStackable ? item.Item.Count : 1);
            _ = item.RemoveFromWorld();
            return TryPickUpResult.Success;

            static bool GiveItemToRandomEligibleMember(List<GamePlayer> eligibleMembers, DbInventoryItem item, out GamePlayer eligibleMember)
            {
                int randomIndex;
                int lastIndex;

                do
                {
                    lastIndex = eligibleMembers.Count - 1;
                    randomIndex = Util.Random(0, lastIndex);
                    eligibleMember = eligibleMembers[randomIndex];

                    if (GiveItem(eligibleMember, item))
                        return true;

                    eligibleMember.Out.SendMessage(LanguageMgr.GetTranslation(eligibleMember.Client.Account.Language, "GamePlayer.PickupObject.BackpackFull"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    eligibleMembers.SwapRemoveAt(randomIndex);
                } while (eligibleMembers.Count > 0);

                return false;

                static bool GiveItem(GamePlayer player, DbInventoryItem item)
                {
                    return item.IsStackable ?
                        player.Inventory.AddTemplate(item, item.Count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) :
                        player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item);
                }
            }
        }

        public virtual void SendMessageToBattleGroupMembers(string msg, eChatType type, eChatLoc loc)
        {
            foreach (GamePlayer player in Members.Keys)
                player.Out.SendMessage(msg, type, loc);
        }

        /// <summary>
        /// Picks the next leader when the current one departs: the first moderator, then the treasurer,
        /// then a random member. Caller must hold _battlegroupMembersLock, and must already have removed
        /// the departing leader from the members.
        /// </summary>
        private GamePlayer FindSuccessorLeader()
        {
            foreach (GamePlayer moderator in m_battlegroupModerators)
            {
                if (m_battlegroupMembers.Contains(moderator))
                    return moderator;
            }

            if (battlegroupTreasurer != null && m_battlegroupMembers.Contains(battlegroupTreasurer))
                return battlegroupTreasurer;

            ArrayList bgPlayers = new(m_battlegroupMembers.Count);
            bgPlayers.AddRange(m_battlegroupMembers.Keys);
            return bgPlayers[Util.Random(bgPlayers.Count - 1)] as GamePlayer;
        }

        /// <summary>
        /// Hands the treasurer role over when the current treasurer leaves, is removed, is banned or disconnects.
        /// The leader inherits it, unless the leader is the one departing, in which case a moderator does.
        /// The battlegroup is left without a treasurer if neither is available.
        /// Caller must hold _battlegroupMembersLock, and must not have reassigned the leader yet.
        /// </summary>
        private void HandleTreasurerDeparture(GamePlayer departingPlayer, bool wasLeader)
        {
            GamePlayer successor = null;

            if (!wasLeader && m_battlegroupLeader != null && m_battlegroupMembers.Contains(m_battlegroupLeader))
                successor = m_battlegroupLeader;
            else
            {
                // The departing treasurer was the leader, so fall back to the first moderator still in the battlegroup.
                foreach (GamePlayer moderator in m_battlegroupModerators)
                {
                    if (m_battlegroupMembers.Contains(moderator))
                    {
                        successor = moderator;
                        break;
                    }
                }
            }

            // Assigned directly rather than through SetBGTreasurer so that succession doesn't change the loot mode.
            battlegroupTreasurer = successor;

            if (successor == null)
            {
                string message = $"{departingPlayer.Name} is no longer the battlegroup treasurer.";

                if (battlegroupLootType is eBGLootType.Treasurer)
                {
                    battlegroupLootType = eBGLootType.Normal;
                    message += " Battlegroup looting is back to normal.";
                }

                SendMessageToBattleGroupMembers(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            successor.Out.SendMessage("You are now the battlegroup treasurer.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            SendMessageToBattleGroupMembers($"{successor.Name} is the new battlegroup treasurer.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Removes a player from the group
        /// </summary>
        /// <param name="player">GamePlayer to be removed</param>
        /// <returns>true if removed, false if not</returns>
        public virtual bool RemoveBattlePlayer(GamePlayer player)
		{
			if (player == null) return false;

            // Loot rolls and paused drops can outlive the battlegroup member's world object.
            // Remove the player while the battlegroup reference is still available.
            GroupLootRollService.RemovePlayer(player);

			lock (_battlegroupMembersLock)
			{
				if (!m_battlegroupMembers.Contains(player))
					return false;
				var leader = IsBGLeader(player);
				m_battlegroupMembers.Remove(player);
				m_battlegroupModerators.Remove(player);
				lock (_battlegroupRolls)
					m_battlegroupRolls?.Remove(player);
				player.TempProperties.RemoveProperty(BATTLEGROUP_PROPERTY);
				player.isInBG = false; //Xarik: Player is no more in the BG
                player.Out.SendMessage("You leave the battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				foreach(GamePlayer member in Members.Keys)
				{
                    member.Out.SendMessage(player.Name + " has left the battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}

                // Remove the leader icon from the departing player's minimap.
                if (m_battlegroupLeader != null)
                    RemoveLeaderIconFromPlayer(player, m_battlegroupLeader.Realm);

                // Clean up beam visuals for the departing player and remaining members.
                CleanupBeamsOnLeave(player);

                // Done before the leader is reassigned below, so that a departing leader/treasurer hands the
                // role to a moderator rather than to whoever just inherited the leadership.
                if (battlegroupTreasurer == player)
                    HandleTreasurerDeparture(player, wasLeader: leader);

				if (m_battlegroupMembers.Count == 1)
				{
					// Drop any Raid loot held while paused back to the ground so it isn't lost with the battlegroup.
					GroupLootRollService.ReleaseHeldDropsToGround(this);

					ArrayList lastPlayers = new ArrayList(m_battlegroupMembers.Count);
					lastPlayers.AddRange(m_battlegroupMembers.Keys);
					foreach (GamePlayer plr in lastPlayers)
					{
						RemoveBattlePlayer(plr);
					}
					m_battlegroupLeader = null;
				} else if (leader && m_battlegroupMembers.Count >= 2)
				{
					var newLeader = FindSuccessorLeader();
					if (newLeader == null) return false;
					SetBGLeader(newLeader);
					m_battlegroupMembers[newLeader] = true;
					foreach(GamePlayer member in Members.Keys)
					{
						member.Out.SendMessage(newLeader.Name + " is the new leader of the battle group.", eChatType.CT_BattleGroupLeader, eChatLoc.CL_SystemWindow);
					}
				}

			}
			return true;
		}
	}
}
