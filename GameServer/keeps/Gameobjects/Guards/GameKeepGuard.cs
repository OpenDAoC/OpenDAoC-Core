using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Finance;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS.Keeps
{
	/// <summary>
	/// Keep guard is gamemob with just different brain and load from other DB table
	/// </summary>
	public class GameKeepGuard : GameNPC, IKeepItem
	{
		private static new readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const ushort THIDRANKI_ZONE_ID = 299;
        private const int THIDRANKI_RESPAWN_MINUTES = 8;
        private const int THIDRANKI_RESPAWN_VARIANCE_MINUTES = 2;
        private const int GUARD_RESPAWN_RESOURCE_COST = 1;
        private const int GUARD_RESPAWN_RESOURCE_RECHECK_MS = 60 * 1000;
        private readonly HashSet<eInventorySlot> m_suppliedCraftedSlots = new();
        private static readonly string[] GuardSupplyWeaponPraiseMessages =
        {
            "Now this has a proper weight to it. I love it.",
            "A fine edge and a steady grip. I could get used to this.",
            "That is beautiful work. The next troublemaker will notice.",
            "This feels like it was made for my hand. I love it.",
            "You have given me something I can trust in a fight.",
            "Look at that balance. That is a weapon worth carrying.",
            "I have held worse blades from royal stores. This is excellent.",
            "That will keep the walls safer. I love the feel of it.",
            "A keep guard could stand taller with work like this in hand.",
            "Fine craft, friend. I will carry it proudly."
        };

        public IReadOnlyCollection<eInventorySlot> SuppliedCraftedSlots => m_suppliedCraftedSlots;

        private Patrol m_Patrol = null;
        public Patrol PatrolGroup
        {
            get { return m_Patrol; }
            set { m_Patrol = value; }
        }

        private string m_templateID = string.Empty;
        public string TemplateID
        {
            get { return m_templateID; }
            set { m_templateID = value; }
        }

        private GameKeepComponent m_component;
        public GameKeepComponent Component
        {
            get { return m_component; }
            set { m_component = value; }
        }

        private DbKeepPosition m_position;
        public DbKeepPosition Position
        {
            get { return m_position; }
            set { m_position = value; }
        }

        private GameKeepHookPoint m_hookPoint;
        public GameKeepHookPoint HookPoint
        {
            get { return m_hookPoint; }
            set { m_hookPoint = value; }
        }

        private eRealm m_modelRealm = eRealm.None;
        public eRealm ModelRealm
        {
            get { return m_modelRealm; }
            set { m_modelRealm = value; }
        }

        public override void ProcessDeath(GameObject killer, PerformanceMeasurer measurer = null)
        {
            if(CurrentZone is {ID: 299})
                foreach (var player in XPGainers.Keys.OfType<BTPlayer>().ToList())
                {
                    ThidrankiParticipationService.PlayerKillsGuard(player); //register participation
                }
            else if (CurrentZone.IsRvR && !CurrentZone.IsBG)
                foreach (var player in XPGainers.Keys.OfType<BTPlayer>().ToList())
                {
                    FrontierParticipationService.PlayerKillsGuard(player); //register participation
                }
            base.ProcessDeath(killer, measurer);
        }

        public bool IsTowerGuard
        {
            get
            {
                if (Component != null && Component.Keep != null)
                {
                    return Component.Keep is GameKeepTower;
                }
                return false;
            }
        }

        public bool IsPortalKeepGuard
        {
            get
            {
                if (Component == null || Component.Keep == null)
                    return false;
                return Component.Keep.IsPortalKeep;
            }
        }

        /// <summary>
        /// Gets or sets whether this guard is one of the roaming relic guards.
        /// </summary>
        public bool IsRoamingRelicGuard { get; set; }

        public override bool IsVisibleToPlayers => IsRoamingRelicGuard || base.IsVisibleToPlayers;

        public override int RespawnInterval
        {
            get
            {
                if (CurrentZone?.ID == THIDRANKI_ZONE_ID)
                    return m_respawnInterval;

                int interval = Component != null && Component.Keep.Guild != null
                    ? base.RespawnInterval * 3
                    : base.RespawnInterval * 6;

                if (Component?.Keep != null)
                    interval = (int)(interval * ScoutingPostService.Instance.GetGuardRespawnMultiplier(Component.Keep));

                return interval;
            }
            set { base.RespawnInterval = value; }
        }

        /// <summary>
        /// We do this because if we set level when a guard is waiting to respawn,
        /// the guard will never respawn because the guard is given full health and
        /// is then considered alive
        /// </summary>
        public override byte Level
        {
            get
            {
                if (IsPortalKeepGuard)
                    return 255;

                return base.Level;
            }
            set
            {
                if (this.IsRespawning)
                    m_level = value;
                else
                    base.Level = value;
            }
        }

        /// <summary>
        /// Guards always have Mana to cast spells
        /// </summary>
        public override int Mana
        {
            get { return 50000; }
        }

		private bool m_changingPositions = false;

        /// <summary>
        /// The keep lord is under attack, go help them
        /// </summary>
        /// <param name="lord"></param>
        /// <returns>Whether or not we are responding</returns>
        public virtual bool AssistLord(GuardLord lord)
        {
            Follow(lord, StickMinimumRange, int.MaxValue);
            return true;
        }

        #region Combat

		private static Spell GetGuardHealSmallSpell(eRealm realm)
		{
			switch (realm)
			{
				case eRealm.None:
				case eRealm.Albion:
					return GuardSpellDB.AlbGuardHealSmallSpell;
				case eRealm.Midgard:
					return GuardSpellDB.MidGuardHealSmallSpell;
				case eRealm.Hibernia:
					return GuardSpellDB.HibGuardHealSmallSpell;
			}
			return null;
		}

		public bool CheckAreaForHeals()
		{
			GameLiving target = null;

			foreach (GamePlayer player in GetPlayersInRadius(2000))
			{
				if (!player.IsAlive)
					continue;

				if (GameServer.ServerRules.IsSameRealm(player, this, true))
				{
					if (player.HealthPercent < Properties.KEEP_HEAL_THRESHOLD)
					{
						target = player;
						break;
					}
				}
			}

			if (target == null)
			{
				foreach (GameNPC npc in GetNPCsInRadius(2000))
				{
					if (npc is GameSiegeWeapon || !npc.IsAlive)
						continue;

					if (GameServer.ServerRules.IsSameRealm(npc, this, true))
					{
						if (npc.HealthPercent < Properties.KEEP_HEAL_THRESHOLD)
						{
							target = npc;
							break;
						}
					}
				}
			}

			if (target == null)
				return false;

			GameObject oldTarget = TargetObject;
			TargetObject = target;
			bool cast = CastSpell(GetGuardHealSmallSpell(Realm), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), true);
			TargetObject = oldTarget;
			return cast;
		}

		/// <summary>
		/// Method to see if the Guard has been left alone long enough to use Ranged attacks
		/// </summary>
		/// <returns></returns>
		public bool CanUseRanged
		{
			get
			{
				if (ObjectState != eObjectState.Active) return false;
				if (this is GuardFighter) return false;
				if (this is GuardArcher || this is GuardLord)
				{
					if (Inventory == null) return false;
					if (Inventory.GetItem(eInventorySlot.DistanceWeapon) == null) return false;
					if (ActiveWeaponSlot == eActiveWeaponSlot.Distance) return false;
				}
				if (this is GuardCaster || this is GuardHealer)
				{
					if (CurrentSpellHandler != null) return false;
				}
				return !BeenAttackedRecently;
			}
		}

		/// <summary>
		/// Static archers attack with melee the closest if being engaged in melee
		/// </summary>
		/// <param name="ad"></param>
		public override void OnAttackedByEnemy(AttackData ad)
		{
			//this is for static archers only
			if (MaxSpeedBase == 0)
			{
				//if we are currently fighting in melee
				if (ActiveWeaponSlot == eActiveWeaponSlot.Standard || ActiveWeaponSlot == eActiveWeaponSlot.TwoHanded)
				{
					//if we are targeting something, and the distance to the target object is greater than the attack range
					if (TargetObject != null && !IsWithinRadius(TargetObject, attackComponent.AttackRange))
					{
						//stop the attack
						attackComponent.StopAttack();
						//if the distance to the attacker is less than the attack range
						if (IsWithinRadius(ad.Attacker, attackComponent.AttackRange))
						{
							//attack it
							StartAttack(ad.Attacker);
						}
					}
				}
			}
			base.OnAttackedByEnemy(ad);
		}

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source is BTPlayer btPlayer)
            {
                if (text.ToLower() == "cash in bounty")
                {
                    if (TaskmasterService.IsTaskmasterActive)
                    {
                        SayTo(btPlayer, "Bounty points must be cashed in with the Taskmaster while they are present in the frontiers.");
                        return true;
                    }
                    if (IsValidCashInGuard(btPlayer))
                    {
                        Taskmaster_BT.CashInBountyForPlayer(btPlayer, this);
                        return true;
                    }
                    else
                    {
                        // Optional: Message if IsValidCashInGuard is false but Taskmaster isn't active
                        SayTo(btPlayer, "You cannot cash in bounty points with me at this time or location.");
                        return true;
                    }
                }
            }
            return base.WhisperReceive(source, text);
        }

        public sealed override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source is GamePlayer resourcePlayer
                && resourcePlayer.Realm == Realm
                && FrontierResourceStore.IsResource(item)
                && FrontierResourceStore.IsStorageKeep(Component?.Keep))
            {
                return HandleFrontierResourceDeposit(resourcePlayer, item);
            }

            return ReceiveGuardItem(source, item);
        }

        protected virtual bool ReceiveGuardItem(GameLiving source, DbInventoryItem item)
        {
            if (GuardSupplyService.IsEnabled && HandleCraftedKeepGuardSupplyTurnIn(source, item))
                return true;

            return base.ReceiveItem(source, item);
        }

        private bool HandleFrontierResourceDeposit(GamePlayer player, DbInventoryItem item)
        {
            AbstractGameKeep keep = Component.Keep;
            eRealm resourceRealm = KeepReforgeService.GetFrontierResourceRealm(item);
            int carriedBefore = KeepReforgeService.GetCarriedFrontierResourceCount(player, KeepReforgeService.GetFrontierResourceKind(resourceRealm));
            int accepted = FrontierResourceStore.DepositToKeep(player, item, keep);

            if (accepted <= 0)
            {
                player.Out.SendMessage($"{keep.Name} cannot hold any more resources.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            player.Out.SendMessage($"You hand over {accepted} resources. The keep now holds {FrontierResourceStore.GetKeepTotal(keep)}/{FrontierResourceStore.GetKeepCapacity()} resources.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            int unrewarded = KeepReforgeService.TakeUnrewardedCampTurnIn(player, resourceRealm, carriedBefore, accepted, keep, null);
            KeepReforgeService.RecordStorageTurnIn(player, resourceRealm, accepted, unrewarded, keep, null);
            return true;
        }

        private bool HandleCraftedKeepGuardSupplyTurnIn(GameLiving source, DbInventoryItem item)
        {
            if (source is not GamePlayer player || !GuardSupplyService.IsPlayerCraftedItem(item))
                return false;

            if (Component?.Keep == null)
            {
                SayTo(player, "I cannot take guard supplies away from a keep.");
                return true;
            }

            if (player.Realm != Realm || Component.Keep.Realm != player.Realm)
            {
                SayTo(player, "I can only accept supplies from this keep's realm.");
                return true;
            }

            DbCraftedItem recipe = GuardSupplyService.GetCraftedRecipe(item);
            if (recipe == null || recipe.CraftingLevel < GuardSupplyService.KeepCraftRequirement)
            {
                SayTo(player, $"That is good work, but keep guards need crafted gear of at least {GuardSupplyService.KeepCraftRequirement} craft.");
                return true;
            }

            List<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds = GuardSupplyService.GetEquipmentNeedsForNpc(this);
            if (!GuardSupplyService.MatchesEquipmentNeed(item, equipmentNeeds))
            {
                SayTo(player, $"I cannot use {item.Name}. I only need replacements for equipment I already wear or carry.");
                return true;
            }

            eInventorySlot slot = (eInventorySlot)item.Item_Type;
            if (m_suppliedCraftedSlots.Contains(slot))
            {
                SayTo(player, $"I already have crafted gear for {GetGuardSupplySlotName(slot)}. Help me fill another guard slot.");
                return true;
            }

            if (!TryEquipCraftedKeepGuardSupply(item, out string equipMessage))
            {
                SayTo(player, equipMessage);
                return true;
            }

            RemoveTurnInItem(player, item);
            m_suppliedCraftedSlots.Add(slot);
            GuardSupplyService.ApplySuppliedGuardState(this);
            player.AddMoney(EMoneySource.QuestReward, GuardSupplyService.GetKeepReward(recipe));
            AwardGuardSupplyCraftPoint(player, (eCraftingSkill)recipe.CraftingSkillType, 1);
            ReactToCraftedKeepGuardSupply(player, slot, item.Name);
            SayTo(player, $"For the keep, {player.Name}. I will put {item.Name} to use. {equipMessage} {GetGuardSupplyKitProgressText()}");
            return true;
        }

        private bool TryEquipCraftedKeepGuardSupply(DbInventoryItem item, out string message)
        {
            eInventorySlot slot = (eInventorySlot)item.Item_Type;
            BlackthornNpcInventory newInventory = new BlackthornNpcInventory();

            if (Inventory != null)
            {
                foreach (DbInventoryItem equippedItem in Inventory.AllItems)
                {
                    if (equippedItem == null || equippedItem.SlotPosition == (int)slot)
                        continue;

                    newInventory.AddNPCEquipment((eInventorySlot)equippedItem.SlotPosition, equippedItem.Model, equippedItem.Color, equippedItem.Effect, equippedItem.Extension, equippedItem.Emblem, equippedItem.Object_Type);
                }
            }

            if (!newInventory.AddNPCEquipment(slot, item.Model, item.Color, item.Effect, item.Extension, item.Emblem, item.Object_Type))
            {
                message = "I can use that crafted work, but I cannot equip it where the keep guard can display it.";
                return false;
            }

            Inventory = newInventory;
            InitializeActiveWeaponFromInventory();
            BroadcastLivingEquipmentUpdate();
            message = "You can see it on me now.";
            return true;
        }

        private void ReactToCraftedKeepGuardSupply(GamePlayer player, eInventorySlot slot, string itemName)
        {
            TurnTo(player.X, player.Y, 10000);

            if (!TryGetActiveWeaponSlotForGuardSupply(slot, out eActiveWeaponSlot activeWeaponSlot))
            {
                Emote(eEmote.Hug);
                return;
            }

            byte previousVisibleWeaponSlots = VisibleActiveWeaponSlots;
            eActiveWeaponSlot previousActiveWeaponSlot = ActiveWeaponSlot;

            SwitchWeapon(activeWeaponSlot);
            Say(GetGuardSupplyWeaponPraiseMessage(itemName));

            new ECSGameTimer(this, timer =>
            {
                if (ObjectState == eObjectState.Active)
                {
                    VisibleActiveWeaponSlots = previousVisibleWeaponSlots;
                    SwitchWeapon(previousActiveWeaponSlot);
                    VisibleActiveWeaponSlots = previousVisibleWeaponSlots;
                    BroadcastLivingEquipmentUpdate();
                }

                return 0;
            }, 4000);
        }

        private string GetGuardSupplyKitProgressText()
        {
            List<eInventorySlot> suppliedSlots = GuardSupplyService.GuardSupplyKitSlots
                .Where(slot => m_suppliedCraftedSlots.Contains(slot))
                .ToList();

            List<eInventorySlot> missingSlots = GuardSupplyService.GuardSupplyKitSlots
                .Where(slot => !m_suppliedCraftedSlots.Contains(slot))
                .ToList();

            if (suppliedSlots.Count == 0)
                return $"My kit is empty. I still need {FormatGuardSupplySlotList(missingSlots)}.";

            if (missingSlots.Count == 0)
                return $"My kit is complete: {FormatGuardSupplySlotList(suppliedSlots)}.";

            return $"My kit has {FormatGuardSupplySlotList(suppliedSlots)}. I still need {FormatGuardSupplySlotList(missingSlots)}.";
        }

        private static string FormatGuardSupplySlotList(IReadOnlyList<eInventorySlot> slots)
        {
            if (slots == null || slots.Count == 0)
                return "nothing";

            List<string> names = slots.Select(GetGuardSupplySlotName).ToList();
            if (names.Count == 1)
                return names[0];

            if (names.Count == 2)
                return $"{names[0]} and {names[1]}";

            return $"{string.Join(", ", names.Take(names.Count - 1))}, and {names.Last()}";
        }

        private static bool TryGetActiveWeaponSlotForGuardSupply(eInventorySlot slot, out eActiveWeaponSlot activeWeaponSlot)
        {
            switch (slot)
            {
                case eInventorySlot.RightHandWeapon:
                case eInventorySlot.LeftHandWeapon:
                    activeWeaponSlot = eActiveWeaponSlot.Standard;
                    return true;
                case eInventorySlot.TwoHandWeapon:
                    activeWeaponSlot = eActiveWeaponSlot.TwoHanded;
                    return true;
                case eInventorySlot.DistanceWeapon:
                    activeWeaponSlot = eActiveWeaponSlot.Distance;
                    return true;
                default:
                    activeWeaponSlot = eActiveWeaponSlot.Standard;
                    return false;
            }
        }

        private static string GetGuardSupplyWeaponPraiseMessage(string itemName)
        {
            string message = GuardSupplyWeaponPraiseMessages[Util.Random(GuardSupplyWeaponPraiseMessages.Length - 1)];
            return string.IsNullOrWhiteSpace(itemName) ? message : $"{message} This {itemName} will serve well.";
        }

        private static string GetGuardSupplySlotName(eInventorySlot slot)
        {
            switch (slot)
            {
                case eInventorySlot.RightHandWeapon:
                    return "right hand weapon";
                case eInventorySlot.LeftHandWeapon:
                    return "shield or off-hand";
                case eInventorySlot.TwoHandWeapon:
                    return "two-handed weapon";
                case eInventorySlot.DistanceWeapon:
                    return "ranged weapon";
                case eInventorySlot.HeadArmor:
                    return "helm";
                case eInventorySlot.TorsoArmor:
                    return "chest armor";
                case eInventorySlot.ArmsArmor:
                    return "sleeves";
                case eInventorySlot.HandsArmor:
                    return "gloves";
                case eInventorySlot.LegsArmor:
                    return "leggings";
                case eInventorySlot.FeetArmor:
                    return "boots";
                case eInventorySlot.Cloak:
                    return "cloak";
                default:
                    return slot.ToString();
            }
        }

        private static void RemoveTurnInItem(GamePlayer player, DbInventoryItem item)
        {
            if (item.Count > 1)
                player.Inventory.RemoveCountFromStack(item, 1);
            else
                player.Inventory.RemoveItem(item);
        }

        private static void AwardGuardSupplyCraftPoint(GamePlayer player, eCraftingSkill skill, int count)
        {
            if (skill == eCraftingSkill.NoCrafting || skill == eCraftingSkill.BasicCrafting)
                return;

            player.GainCraftingSkill(skill, count);
            player.Out.SendUpdateCraftingSkills();
        }

        public override bool Interact(GamePlayer player)
        {
            if (GuardSupplyService.IsEnabled && player.Realm == Realm && Component?.Keep?.Realm == player.Realm)
            {
                List<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds = GuardSupplyService.GetEquipmentNeedsForNpc(this);
                List<GuardSupplyService.GuardCraftNeed> craftNeeds = GuardSupplyService.GetCraftNeedsForPlayer(player, int.MaxValue, GuardSupplyService.KeepCraftRequirement, m_suppliedCraftedSlots, equipmentNeeds, 2);
 
                if (craftNeeds.Count > 0)
                {
                    string needText = string.Join(" or ", craftNeeds.Select(need => $"{GuardSupplyService.GetCraftNeedDisplayName(need)} (level {need.MinimumItemLevel}+)"));
                    SayTo(player, $"I could use your craft for {Component.Keep.Name}. Bring me a player-crafted {needText}, like the equipment I already use.");
                }
                else if (GuardSupplyService.GetLowKeepCraftSkillMessage(player, equipmentNeeds, out string lowSkillMessage))
                {
                    SayTo(player, lowSkillMessage);
                }

                if (m_suppliedCraftedSlots.Count > 0)
                    SayTo(player, GetGuardSupplyKitProgressText());
            }

            if (player is BTPlayer btplayer
                && Brain is not PortalGuardBrain
                && this is not FrontierHastener
                && player.Realm == Realm
                && Component.Keep.Realm == player.Realm
                && Component.Keep.Name != null)
            {
                if (TaskmasterService.IsTaskmasterActive)
                {
                    SayTo(player, "The Taskmaster is currently managing all bounty point exchanges. Seek them out in the frontiers.");
                }
                else if (IsValidCashInGuard(player))
                    SayTo(player, $"You currently have {btplayer.FrontierParticipant.PersonalBountyPool} bounty points. To cash in your bounty, whisper me [cash in bounty].");
            }

            return base.Interact(player);
        }
        
        Dictionary<eRealm, List<string>> KeepNames = new Dictionary<eRealm, List<string>>
        {
            { eRealm.Albion, new List<string> { "Caer Benowyc","Caer Erasleigh", "Caer Renaris", "Caer Hurbury" } },
            { eRealm.Hibernia, new List<string> {"Dun Crauchon", "Dun Crimthain",  "Dun Ailline", "Dun Scathaig" } },
            { eRealm.Midgard, new List<string> { "Bledmeer Faste", "Nottmoor Faste", "Fensalir Faste", "Arvakr Faste" } }
        };

        private bool IsValidCashInGuard(GamePlayer player)
        {
            if (player.Realm != this.Realm) return false;
            
            // If taskmaster is active, he is the only cash-in point.
            if (TaskmasterService.IsTaskmasterActive) return false;

            // Must be in a primary zone keep
            if(KeepNames.TryGetValue(player.Realm, out var keepNames))
            {
                if(keepNames.Contains(this.Component.Keep.Name))
                {
                    // Only active if no secondary zones are open
                    return !(FrontierPortalService.AlbSecondaryActive || FrontierPortalService.MidSecondaryActive || FrontierPortalService.HibSecondaryActive);
                }
            }
            return false;
        }

        /// <summary>
        /// When guards Die and it isnt a keep reset (this killer) we call GuardSpam function
        /// </summary>
        /// <param name="killer"></param>
        public override void Die(GameObject killer)
        {
            if (killer != this)
            {
                GuardSpam(this);
                Component?.Keep?.OnGuardKilled();
            }

            base.Die(killer);
            if (RespawnInterval == -1)
                Delete();
        }

        #region Guard Spam
        /// <summary>
        /// Sends message to guild for guard death with enemy count in area
        /// </summary>
        /// <param name="guard">The guard object</param>
        public static void GuardSpam(GameKeepGuard guard)
        {
            if (guard.Component == null) return;
            if (guard.Component.Keep == null) return;
            if (guard.Component.Keep.Guild == null) return;

            int inArea = guard.GetEnemyCountInArea();
            string message = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "GameKeepGuard.GuardSpam.Killed", guard.Name, guard.Component.Keep.Name, inArea);
            KeepGuildMgr.SendMessageToGuild(message, guard.Component.Keep.Guild);
        }

        /// <summary>
        /// Gets the count of enemies in the Area
        /// </summary>
        /// <returns></returns>
        public int GetEnemyCountInArea()
        {
            int inArea = 0;
            foreach (GamePlayer NearbyPlayers in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (Component != null)
                {
                    if (GameServer.KeepManager.IsEnemy(Component.Keep, NearbyPlayers))
                        inArea++;
                }
                else
                {
                    if (GameServer.ServerRules.IsAllowedToAttack(this, NearbyPlayers, true))
                        inArea++;
                }
            }
            return inArea;
        }


        #endregion

        /// <summary>
        /// Has the NPC been attacked recently.. currently 10 seconds
        /// </summary>
        public bool BeenAttackedRecently
        {
            get
            {
                return GameLoop.GameLoopTime - LastAttackedByEnemyTick < 10 * 1000;
            }
        }
        #endregion

        /// <summary>
        /// When we add a guard to the world, we also attach an AttackFinished handler
        /// We use this to check LOS and range issues for our ranged guards
        /// </summary>
        /// <returns></returns>
        public override bool AddToWorld()
        {
            RoamingRange = 0;
            TetherRange = 10000;

            if (m_skipAddToWorld || Component?.Keep == null)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Skipping AddToWorld for keep guard {Name} because no loaded keep could be resolved for it.");

                return false;
            }

            if (!base.AddToWorld())
                return false;

            if (PatrolGroup != null && !m_changingPositions)
            {
                bool foundGuard = false;

				foreach (GameKeepGuard guard in PatrolGroup.PatrolGuards)
				{
					if (guard.IsAlive && guard.CurrentPathPoint != null)
					{
						CurrentPathPoint = guard.CurrentPathPoint;
						m_changingPositions = true;
						MoveTo(guard.CurrentRegionID, guard.X, guard.Y, guard.Z, guard.Heading);
						m_changingPositions = false;
						foundGuard = true;
						break;
					}
				}

				if (!foundGuard)
					CurrentPathPoint = PatrolGroup.PatrolPath;

                MoveOnPath(Patrol.PATROL_SPEED);
            }

            return true;
        }

        /// <summary>
        /// Method to stop a guards respawn
        /// </summary>
        public void StopRespawn()
        {
            if (IsRespawning)
                m_respawnTimer.Stop();
        }

        public bool IsResourceRespawnExempt => this is GuardLord || this is FrontierHastener || this is GateKeeperIn || this is GateKeeperOut || this is MissionMaster;

        /// <summary>
        /// When guards respawn we refresh them, if a patrol guard respawns we
        /// call a special function to update leadership
        /// </summary>
        /// <param name="respawnTimer"></param>
        /// <returns></returns>
        public override int RespawnTimerCallback(ECSGameTimer respawnTimer)
        {
            AbstractGameKeep keep = Component?.Keep;
            FrontierResourceReceipt receipt = null;

            if (keep != null && FrontierResourceStore.IsStorageKeep(keep) && !IsAlive && ObjectState != eObjectState.Active
                && !IsResourceRespawnExempt
                && !FrontierResourceStore.TryConsume(keep, keep.Realm, GUARD_RESPAWN_RESOURCE_COST, out receipt))
            {
                KeepResourceAlertService.ReportWaiting(this, keep);
                return GUARD_RESPAWN_RESOURCE_RECHECK_MS;
            }

            int temp = base.RespawnTimerCallback(respawnTimer);

            if (receipt != null)
            {
                if (ObjectState == eObjectState.Active)
                    KeepResourceAlertService.ReportRespawned(this, keep);
                else
                    FrontierResourceStore.Refund(receipt);
            }

            RefreshTemplate();
            return temp;
        }

        /// <summary>
        /// Gets the messages when you click on a guard
        /// </summary>
        /// <param name="player">The player that has done the clicking</param>
        /// <returns></returns>
        public override IList GetExamineMessages(GamePlayer player)
        {
            //You target [Armwoman]
            //You examine the Armswoman. She is friendly and is a realm guard.
            //She has upgraded equipment (5).
            IList list = new ArrayList(4);
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameKeepGuard.GetExamineMessages.YouTarget", GetName(0, false)));

            if (Realm != eRealm.None)
            {
                list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameKeepGuard.GetExamineMessages.YouExamine", GetName(0, false), GetPronoun(0, true), GetAggroLevelString(player, false)));
                if (this.Component != null)
                {
                    string text = string.Empty;
                    if (Component.Keep.Level > 1 && Component.Keep.Level < 250 && GameServer.ServerRules.IsSameRealm(player, this, true))
                        text = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameKeepGuard.GetExamineMessages.Upgraded", GetPronoun(0, true), Component.Keep.Level);
                    if (Properties.USE_KEEP_BALANCING && Component.Keep.Region == 163 && !(Component.Keep is GameKeepTower))
                        text += LanguageMgr.GetTranslation(player.Client.Account.Language, "GameKeepGuard.GetExamineMessages.Balancing", GetPronoun(0, true), (Component.Keep.BaseLevel - 50).ToString());
                    if (text != string.Empty)
                        list.Add(text);
                }
            }
            return list;
        }

        /// <summary>
        /// Gets the pronoun for the guards gender
        /// </summary>
        /// <param name="form">Form of the pronoun</param>
        /// <param name="firstLetterUppercase">Weather or not we want the first letter uppercase</param>
        /// <returns></returns>
        public override string GetPronoun(int form, bool firstLetterUppercase)
        {
            string s = string.Empty;
            switch (form)
            {
                default:
                {
                    // Subjective
                    if (Gender == GS.eGender.Male)
                        s = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "GameKeepGuard.GetPronoun.He");
                    else s = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "GameKeepGuard.GetPronoun.She");
                    if (!firstLetterUppercase)
                        s = s.ToLower();
                    break;
                }
                case 1:
                {
                    // Possessive
                    if (Gender == eGender.Male)
                        s = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "GameKeepGuard.GetPronoun.His");
                    else s = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "GameKeepGuard.GetPronoun.Hers");
                    if (!firstLetterUppercase)
                        s = s.ToLower();
                    break;
                }
                case 2:
                {
                    // Objective
                    if (Gender == eGender.Male)
                        s = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "GameKeepGuard.GetPronoun.Him");
                    else s = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "GameKeepGuard.GetPronoun.Her");
                    if (!firstLetterUppercase)
                        s = s.ToLower();
                    break;
                }
            }
            return s;
        }
		
        string m_dataObjectID = string.Empty;
        private bool m_skipAddToWorld;

        #region Database
        /// <summary>
        /// Load the guard from the database
        /// </summary>
        /// <param name="mobobject">The database mobobject</param>
        public override void LoadFromDatabase(DataObject mobobject)
		{
			base.LoadFromDatabase(mobobject);
			movementComponent.ForceUpdatePosition(); // Ensures `CurrentAreas` returns something.
            Component = null;
            m_skipAddToWorld = false;

			foreach (AbstractArea area in CurrentAreas)
			{
				if (area is KeepArea keepArea && keepArea.Keep != null)
				{
					Component = new GameKeepComponent();
					Component.Keep = keepArea.Keep;
					m_dataObjectID = mobobject.ObjectId;

                    // mob reload command might be reloading guard, so check to make sure it isn't already added
                    lock (Component.Keep.Guards)
                    {
                        Component.Keep.Guards[m_dataObjectID] = this;
                    }

					break;
				}
			}

            if (Component?.Keep == null)
            {
                m_skipAddToWorld = true;

                if (log.IsWarnEnabled)
                    log.Warn($"Skipping keep guard load for {Name} ({GetType().Name}) because no loaded keep area was found at region {CurrentRegionID}, x {X}, y {Y}, z {Z}.");

                return;
            }

			RefreshTemplate();

			// Guards are immune to confusion effects.
			AddAbility(SkillBase.GetAbility(GS.Abilities.ConfusionImmunity));
		}

        public void DeleteObject()
        {
            if (Component != null)
            {
                if (Component.Keep != null)
                {
                    if (!Component.Keep.Guards.Remove(m_dataObjectID))
                    {
                        if (log.IsWarnEnabled)
                            log.Warn($"Can't find {Position.ClassType} with dataObjectId {m_dataObjectID} in Component InternalID {Component.InternalID} Guard list.");
                    }
                }
                else if (log.IsWarnEnabled)
                    log.Warn($"Keep is null on delete of guard {Name} with dataObjectId {m_dataObjectID}");

                Component.Delete();
            }
            else if (log.IsWarnEnabled)
                log.Warn($"Component is null on delete of guard {Name} with dataObjectId {m_dataObjectID}");

            HookPoint = null;
            Component = null;
            if (Inventory != null)
                Inventory.ClearInventory();
            Inventory = null;
            Position = null;
            TempProperties.RemoveAllProperties();

            base.Delete();

            SetOwnBrain(null);
            CurrentRegion = null;

            GameEventMgr.RemoveAllHandlersForObject(this);
        }

        public override void Delete()
        {
            if (HookPoint != null && Component != null)
                Component.Keep.Guards.Remove(m_templateID); //Remove(this.ObjectID); LoadFromPosition() uses position.TemplateID as the insertion key

            TempProperties.RemoveAllProperties();

            base.Delete();
        }

        public override void DeleteFromDatabase()
        {
            foreach (AbstractArea area in this.CurrentAreas)
            {
                if (area is KeepArea && Component != null)
                {
                    Component.Keep.Guards.Remove(m_dataObjectID); //Remove(this.InternalID); LoadFromDatabase() adds using m_dataObjectID
                    // break; This is a bad idea.  If there are multiple KeepAreas, we could end up with instantiated keep items that are no longer in the DB
                }
            }
            base.DeleteFromDatabase();
        }

        public void LoadFromPosition(DbKeepPosition pos, GameKeepComponent component)
        {
            m_templateID = pos.TemplateID;
            m_component = component;
            component.Keep.Guards.Add(m_templateID + component.ID, this);
            PositionMgr.LoadGuardPosition(pos, this);
            RefreshTemplate();
            this.AddToWorld();
        }

        /// <summary>
        /// Move a guard to a position
        /// </summary>
        /// <param name="position">The new position for the guard</param>
        public void MoveToPosition(DbKeepPosition position)
        {
            PositionMgr.LoadGuardPosition(position, this);
            if (!InCombat)
                MoveTo(CurrentRegionID, X, Y, Z, Heading);
        }
        #endregion

        /// <summary>
        /// Change guild of guard (emblem on equipment) when keep is claimed
        /// </summary>
        public void ChangeGuild()
        {
            ClothingMgr.EquipGuard(this);

            if (this is GuardMerchant)
            {
                if (IsAlive)
                {
                    BroadcastLivingEquipmentUpdate();
                }

                GuildName = "Merchant";
                return;
            }
            else if (this is GuardCurrencyMerchant)
            {
                if (IsAlive)
                {
                    BroadcastLivingEquipmentUpdate();
                }

                GuildName = "Orb Merchant";
                return;
            }
            if (this is GuardOrbConjurer)
            {
                if (IsAlive)
                {
                    BroadcastLivingEquipmentUpdate();
                }

                GuildName = "Orb Conjurer";
                return;
            }
            Guild guild = Component.Keep.Guild;
            string guildname = string.Empty;
            if (guild != null)
                guildname = guild.Name;

            GuildName = guildname;

            if (Inventory == null)
                return;

            int emblem = 0;
            if (guild != null)
                emblem = guild.Emblem;
            DbInventoryItem lefthand = ActiveLeftWeapon;
            if (lefthand != null)
                lefthand.Emblem = emblem;

            DbInventoryItem cloak = Inventory.GetItem(eInventorySlot.Cloak);
            if (cloak != null)
            {
                cloak.Emblem = emblem;

                if (cloak.Emblem != 0)
                    cloak.Model = 558; // change to a model that looks ok with an emblem

            }
            if (IsAlive)
            {
                BroadcastLivingEquipmentUpdate();
            }
        }

		/// <summary>
		/// Adding special handling for walking to a point for patrol guards to be in a formation
		/// </summary>
		public override void WalkTo(Vector3 target, short speed)
		{
			int offX = 0;
			int offY = 0;

            if (IsMovingOnPath && PatrolGroup != null)
                PatrolGroup.GetMovementOffset(this, out offX, out offY);

			base.WalkTo(new Vector3(target.X - offX, target.Y - offY, target.Z), speed);
		}

        public override void ReturnToSpawnPoint(short speed)
        {
            if (PatrolGroup != null)
            {
                attackComponent.StopAttack();
                StopFollowing();

                StandardMobBrain brain = Brain as StandardMobBrain;
                if (brain != null && brain.HasAggro)
                {
                    brain.ClearAggroList();
                }

                PatrolGroup.StartPatrol();
                return;
            }

			base.ReturnToSpawnPoint(MaxSpeedBase);
		}

		public void RefreshTemplate()
		{
			SetRealm();
			SetGuild();
			SetRespawnTime();
			SetGender();
			SetModel();
			SetName();
			SetBlockEvadeParryChance();
			SetBrain();
			SetSpeed();
			SetLevel();
			SetSpells();
			SetResists();
			SetStats();
			SetAggression();
			ClothingMgr.EquipGuard(this);
			ClothingMgr.SetEmblem(this);
		}

        protected virtual void SetName()
        {
            if (Realm == eRealm.None)
            {
                Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Renegade", Name);
            }
        }

        protected virtual void SetBlockEvadeParryChance()
        {
            BlockChance = 0;
            EvadeChance = 0;
            ParryChance = 0;
        }

        protected virtual KeepGuardBrain GetBrain() => new KeepGuardBrain();

        protected virtual void SetBrain()
        {
            if (Brain is KeepGuardBrain == false)
            {
                KeepGuardBrain brain = GetBrain();
                AddBrain(brain);
                brain.Body = this;
            }
        }

        protected virtual void SetSpeed()
        {
            if (IsPortalKeepGuard)
            {
                MaxSpeedBase = 575;
            }
            if (Level < 250)
            {
                if (Realm == eRealm.None)
                {
                    MaxSpeedBase = 250;
                }
                else if (Level < 50)
                {
                    MaxSpeedBase = 270;
                }
                else
                {
                    MaxSpeedBase = 350;
                }
            }
            else
            {
                MaxSpeedBase = 575;
            }
        }

		public virtual void SetSpells() { }

		private void SetResists()
		{
			for (eProperty property = eProperty.Resist_First; property <= eProperty.Resist_Last; property++)
			{
				if (this is GuardLord)
				{
					BaseBuffBonusCategory[property] = 40;
				}
				else if (Level < 50)
				{
					BaseBuffBonusCategory[property] = Level / 2 + 1;
				}
				else
				{
					BaseBuffBonusCategory[property] = 26;
				}
			}
		}

		public override void SetStats(DbMob dbMob = null)
		{
			Strength = (short) Math.Max(1, Properties.GUARD_AUTOSET_STR_BASE + Level * Properties.GUARD_AUTOSET_STR_MULTIPLIER);
			Constitution = (short) Math.Max(1, Properties.GUARD_AUTOSET_CON_BASE + Level * Properties.GUARD_AUTOSET_CON_MULTIPLIER);
			Dexterity = (short) Math.Max(1, Properties.GUARD_AUTOSET_DEX_BASE + Level * Properties.GUARD_AUTOSET_DEX_MULTIPLIER);
			Quickness = (short) Math.Max(1, Properties.GUARD_AUTOSET_QUI_BASE + Level * Properties.GUARD_AUTOSET_QUI_MULTIPLIER);
			Intelligence = (short) Math.Max(1, Properties.GUARD_AUTOSET_INT_BASE + Level * Properties.GUARD_AUTOSET_INT_MULTIPLIER);
		}

        private void SetRealm()
        {
            if (Component?.Keep != null)
            {
                Realm = Component.Keep.Realm;
            }
            else if (CurrentZone != null)
            {
                Realm = CurrentZone.Realm;
            }

            if (Realm != eRealm.None)
            {
                ModelRealm = Realm;
            }
            else
            {
                ModelRealm = (eRealm)Util.Random(1, 3);
            }
        }

        private void SetGuild()
        {
            if (Component == null)
            {
                GuildName = string.Empty;
            }
            else if (Component.Keep.Guild == null)
            {
                GuildName = string.Empty;
            }
            else if ((Component.Keep.Guild == null || Component.Keep.Guild != null)&& this is GuardMerchant)
            {
                GuildName = "Merchant";
            }
            else if ((Component.Keep.Guild == null || Component.Keep.Guild != null) && this is GuardCurrencyMerchant)
            {
                GuildName = "Orb Merchant";
            }
            else if ((Component.Keep.Guild == null || Component.Keep.Guild != null)&& this is GuardOrbConjurer)
            {
                GuildName = "Orb Conjurer";
            }
            else
            {
                GuildName = Component.Keep.Guild.Name;
            }
        }

        protected virtual void SetRespawnTime()
        {
            // Thidranki (zone 299) has a shorter respawn time than other keeps
            int baseRespawnMinutes;
            int varianceMinutes;

            if (CurrentZone?.ID == THIDRANKI_ZONE_ID)
            {
                // Thidranki-specific respawn times
                baseRespawnMinutes = THIDRANKI_RESPAWN_MINUTES;
                varianceMinutes = THIDRANKI_RESPAWN_VARIANCE_MINUTES;
            }
            else
            {
                // Use server properties for other zones
                baseRespawnMinutes = Properties.GUARD_RESPAWN;
                varianceMinutes = Properties.GUARD_RESPAWN_VARIANCE;
            }

            // Calculate respawn time in milliseconds
            int baseRespawnMs = baseRespawnMinutes * 60 * 1000;
            int varianceMs = varianceMinutes * 60 * 1000;
            int calculatedRespawnMs = baseRespawnMs + Util.Random(-varianceMs, varianceMs);

            // Calculate minimum acceptable respawn time
            int minRespawnMs = (baseRespawnMinutes - varianceMinutes) * 60 * 1000;

            // Warn if database had a respawn time below our minimum
            if (RespawnInterval > 0 && RespawnInterval < minRespawnMs && log.IsWarnEnabled)
            {
                log.Warn($"Guard {Name} ({GetType().Name}) loaded from database with respawn interval {RespawnInterval/1000/60.0:F1} minutes, " +
                         $"which is below server minimum {minRespawnMs/1000/60.0:F1} minutes. Overriding to server property-based respawn.");
            }

            RespawnInterval = Math.Max(calculatedRespawnMs, 1000); // Ensure at least 1 second minimum
        }

        protected virtual void SetAggression()
        {
            SetAggression(99, IsPortalKeepGuard ? 2000 : 1000);
        }

        protected void SetAggression(int aggroLevel, int aggroRange)
        {
            (Brain as KeepGuardBrain).SetAggression(aggroLevel, aggroRange);
        }

        public void SetLevel()
        {
            if (Component != null)
            {
                Component.Keep.SetGuardLevel(this);
            }
        }

        private void SetGender()
        {
            //portal keep guards are always male
            if (IsPortalKeepGuard)
            {
                Gender = eGender.Male;
            }
            else
            {
                if (Util.Chance(50))
                {
                    Gender = eGender.Male;
                }
                else
                {
                    Gender = eGender.Female;
                }
            }
        }

        protected virtual ICharacterClass GetClass()
        {
            return new DefaultCharacterClass();
        }

        protected virtual void SetModel()
        {
            if (!Properties.AUTOMODEL_GUARDS_LOADED_FROM_DB && !LoadedFromScript)
            {
                return;
            }
			
            var possibleRaces = GetClass().EligibleRaces.FindAll(s => s.GetModel(Gender) != eLivingModel.None);
            if (possibleRaces.Count > 0)
            {
                var indexPick = Util.Random(0, possibleRaces.Count - 1);
                Model = (ushort)possibleRaces[indexPick].GetModel(Gender);
            }
        }

        private static SpellLine GuardSpellLine { get; } = new SpellLine("GuardSpellLine", "Guard Spells", "unknown", false);
    }

    public class GuardSpellDB
    {
        private static Spell m_albLordHealSpell;
        private static Spell m_midLordHealSpell;
        private static Spell m_hibLordHealSpell;

        private static DbSpell BaseHealSpell
        {
            get
            {
                DbSpell spell = new DbSpell();
                spell.AllowAdd = false;
                spell.CastTime = 2;
                spell.Name = "Guard Heal";
                spell.Range = WorldMgr.VISIBILITY_DISTANCE;
                spell.Type = eSpellType.Heal.ToString();
                return spell;
            }
        }

		private static DbSpell LordBaseHealSpell
		{
			get
			{
				DbSpell spell = BaseHealSpell;
				spell.CastTime = 2;
				spell.Target = eSpellTarget.SELF.ToString();
				spell.Value = 225;
				if (GameServer.Instance.Configuration.ServerType != EGameServerType.GST_PvE)
					spell.Uninterruptible = true;
				return spell;
			}
		}

		private static DbSpell GuardBaseHealSpell
		{
			get
			{
				DbSpell spell = BaseHealSpell;
				spell.CastTime = 2;
				spell.Value = 200;
				spell.Target = eSpellTarget.REALM.ToString();
				return spell;
			}
		}

        public static Spell AlbLordHealSpell
        {
            get
            {
                if (m_albLordHealSpell == null)
                {
                    DbSpell spell = LordBaseHealSpell;
                    spell.ClientEffect = 1340;
                    spell.SpellID = 90001;
                    m_albLordHealSpell = new Spell(spell, 50);
                }
                return m_albLordHealSpell;
            }
        }

        public static Spell MidLordHealSpell
        {
            get
            {
                if (m_midLordHealSpell == null)
                {
                    DbSpell spell = LordBaseHealSpell;
                    spell.ClientEffect = 3011;
                    spell.SpellID = 90002;
                    m_midLordHealSpell = new Spell(spell, 50);
                }
                return m_midLordHealSpell;
            }
        }

        public static Spell HibLordHealSpell
        {
            get
            {
                if (m_hibLordHealSpell == null)
                {
                    DbSpell spell = LordBaseHealSpell;
                    spell.ClientEffect = 3030;
                    spell.SpellID = 90003;
                    m_hibLordHealSpell = new Spell(spell, 50);
                }
                return m_hibLordHealSpell;
            }
        }

        private static Spell m_albGuardHealSmallSpell;
        private static Spell m_midGuardHealSmallSpell;
        private static Spell m_hibGuardHealSmallSpell;

        public static Spell AlbGuardHealSmallSpell
        {
            get
            {
                if (m_albGuardHealSmallSpell == null)
                {
                    DbSpell spell = GuardBaseHealSpell;
                    spell.ClientEffect = 1340;
                    spell.SpellID = 90004;
                    m_albGuardHealSmallSpell = new Spell(spell, 50);
                }
                return m_albGuardHealSmallSpell;
            }
        }

        public static Spell MidGuardHealSmallSpell
        {
            get
            {
                if (m_midGuardHealSmallSpell == null)
                {
                    DbSpell spell = GuardBaseHealSpell;
                    spell.ClientEffect = 3011;
                    spell.SpellID = 90005;
                    m_midGuardHealSmallSpell = new Spell(spell, 50);
                }
                return m_midGuardHealSmallSpell;
            }
        }

        public static Spell HibGuardHealSmallSpell
        {
            get
            {
                if (m_hibGuardHealSmallSpell == null)
                {
                    DbSpell spell = GuardBaseHealSpell;
                    spell.ClientEffect = 3030;
                    spell.SpellID = 90006;
                    m_hibGuardHealSmallSpell = new Spell(spell, 50);
                }
                return m_hibGuardHealSmallSpell;
            }
        }
    }
}
