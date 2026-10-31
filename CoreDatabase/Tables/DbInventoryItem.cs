using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// The DbInventoryItem table holds all values from the
	/// DbItemTemplate table and also some more values that
	/// are neccessary to store the inventory position
	/// </summary>
	[DataTable(TableName = "Inventory")]
	public class DbInventoryItem : DataObject
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		public const string BLANK_ITEM = "blank_item";

		protected bool m_hasLoggedError = false;

		#region Inventory fields

		protected string m_ownerID; 		// owner id
		[DataElement(AllowDbNull = false, Index = true)]
		public string OwnerID
		{
			get	{return m_ownerID;}
			set	{Dirty = true;m_ownerID = value;}
		}
		
		protected ushort m_ownerLot; 		// house lot owner id
		[DataElement(AllowDbNull = false)]
		public ushort OwnerLot
		{
			get{return m_ownerLot;}
			set{Dirty = true;m_ownerLot = value;}
		}
		
		protected string m_itemplate_id;		// id for DbItemTemplate
		[DataElement(AllowDbNull = true, Index = true)]
		public string ITemplate_Id
		{
			get{return m_itemplate_id;}
			set{Dirty = true;m_itemplate_id = value;}
		}
		protected string m_utemplate_id;		// id for ItemUnique
		[DataElement(AllowDbNull = true, Index = true)]
		public string UTemplate_Id
		{
			get{return m_utemplate_id;}
			set{Dirty = true;m_utemplate_id = value;}
		}
		
		protected bool m_iscrafted;			// iscrafted or looted ?
		[DataElement(AllowDbNull = false)]
		public virtual bool IsCrafted {
			get { return m_iscrafted; }
			set { Dirty = true; m_iscrafted = value; }
		}
		
		protected bool m_isROG;			// iscrafted or looted ?
		[DataElement(AllowDbNull = false)]
		public virtual bool IsROG {
			get { return m_isROG; }
			set { Dirty = true; m_isROG = value; }
		}
		
		protected bool m_isLocked;			// player locked the item against salvage/sell/drop/destroy/trade/consignment/house vault
		[DataElement(AllowDbNull = false)]
		public virtual bool IsLocked {
			get { return m_isLocked; }
			set { Dirty = true; m_isLocked = value; }
		}

		protected bool m_isQuestItem;			// server-protected quest progression item; unlike IsLocked this cannot be disabled by the player
		[DataElement(AllowDbNull = false)]
		public virtual bool IsQuestItem {
			get { return m_isQuestItem; }
			set { Dirty = true; m_isQuestItem = value; }
		}

		protected string m_creator;			// crafter or mob dropping it, but also quest, etc...
		[DataElement(AllowDbNull = true)]
		public virtual string Creator
		{
			get { return m_creator; }
			set { Dirty = true; m_creator = value; }
		}
		
		protected int m_slot_pos;			// slot in inventory
		[DataElement(AllowDbNull = false, Index = true)]
		public virtual int SlotPosition
		{
			get{return m_slot_pos;}
			set{Dirty = true;m_slot_pos = value;}
		}
		
		protected int m_count; 				// count of items, for stack
		[DataElement(AllowDbNull = false)]
		public virtual int Count
		{
			get{return m_count;}
			set{Dirty = true;m_count = value;}
		}
		
		protected int m_sellPrice;			// sell price in CM
		[DataElement(AllowDbNull = false)]
		public virtual int SellPrice
		{
			get{return m_sellPrice;}
			set{Dirty = true;m_sellPrice = value;}
		}
		
		protected long m_experience;			// artefact experience
		[DataElement(AllowDbNull = false)]
		public virtual long Experience
		{
			get { return m_experience; }
			set{Dirty = true;m_experience = value;}
		}
		
		// DbItemTemplate fields
		// apparence fields
		protected int m_color;
		[DataElement(AllowDbNull = false)]
		public virtual int Color
		{
			get { return m_color; }
			set {Dirty = true; m_color = value; }
		}
		protected int m_emblem;
		[DataElement(AllowDbNull = false)]
		public virtual int Emblem
		{
			get { return m_emblem; }
			set { Dirty = true;m_emblem = value; }
		}
		
		protected byte m_salvageextension;
		[DataElement(AllowDbNull = true)]
		public virtual byte SalvageExtension
		{
			get { return m_salvageextension; }
			set { Dirty = true; m_salvageextension = value; }
		}

		protected byte m_salvagewornpercent;
		[DataElement(AllowDbNull = false)]
		public virtual byte SalvageWornPercent
		{
			get { return m_salvagewornpercent; }
			set { Dirty = true; m_salvagewornpercent = value; }
		}
		
		protected byte m_extension;
		[DataElement(AllowDbNull = false)]
		public virtual byte Extension
		{
			get { return m_extension; }
			set { Dirty = true;m_extension = value; }
		}
		
		// item health
		protected int m_condition;
		[DataElement(AllowDbNull = false)]
		public virtual int Condition
		{
			get { return m_condition; }
			set { Dirty = true;m_condition = value; }
		}
		protected int m_durability;
		[DataElement(AllowDbNull = false)]
		public virtual int Durability
		{
			get { return m_durability; }
			set { Dirty = true;m_durability = value; }
		}
		
		// poison & current charges
		protected int m_poisonSpellID;
		[DataElement(AllowDbNull = false)]
		public virtual int PoisonSpellID
		{
			get { return m_poisonSpellID; }
			set { Dirty = true;m_poisonSpellID = value; }
		}
		protected int m_poisonMaxCharges;
		[DataElement(AllowDbNull = false)]
		public virtual int PoisonMaxCharges
		{
			get { return m_poisonMaxCharges; }
			set { Dirty = true;m_poisonMaxCharges = value; }
		}
		protected int m_poisonCharges;
		[DataElement(AllowDbNull = false)]
		public virtual int PoisonCharges
		{
			get { return m_poisonCharges; }
			set { Dirty = true;m_poisonCharges = value; }
		}
		protected int m_charges;
		[DataElement(AllowDbNull = false)]
		public virtual int Charges
		{
			get { return m_charges; }
			set { Dirty = true;m_charges = value; }
		}
		protected int m_charges1;
		[DataElement(AllowDbNull = false)]
		public virtual int Charges1
		{
			get { return m_charges1; }
			set { Dirty = true;m_charges1 = value; }
		}

        private int m_listedRealm;
        /// <summary>Realm of a launcher market listing that has no housing lot.</summary>
        [DataElement(AllowDbNull = false)]
        public int ListedRealm
        {
            get => m_listedRealm;
            set { Dirty = true; m_listedRealm = value; }
        }

        protected long m_ListedTime;
        [DataElement(AllowDbNull = false)]
        public virtual long ListedTime
        {
            get { return m_ListedTime; }
            set { Dirty = true; m_ListedTime = value; }
        }


        private DateTime m_lastUsedDateTime;	// last used DT
		public virtual int CanUseAgainIn
		{
			get
			{
				try
				{
					TimeSpan elapsed = DateTime.Now.Subtract(m_lastUsedDateTime);
					TimeSpan reuse = new TimeSpan(0, 0, Template.CanUseEvery);
					return (reuse.CompareTo(elapsed) < 0)
						? 0
						: Template.CanUseEvery - elapsed.Seconds - 60 * elapsed.Minutes - 3600 * elapsed.Hours;
				}
				catch (ArgumentOutOfRangeException)
				{
					return 0;
				}
			}
			set
			{
				m_lastUsedDateTime = DateTime.Now.AddSeconds(value - Template.CanUseEvery);
				Dirty = true;
			}
		}
		
		private int m_cooldown;				// item cooldown
		[DataElement(AllowDbNull = false)]
		public virtual int Cooldown
		{
			get { return CanUseAgainIn; }
			set { Dirty =true;m_cooldown = value; }
		}

		[Relation(LocalField = "ITemplate_Id", RemoteField = "Id_nb", AutoLoad = true, AutoDelete = false)]
		public DbItemTemplate ITWrapper
		{
			get => string.IsNullOrEmpty(ITemplate_Id) ? null : Template;
			set
			{
				if (value != null)
					Template = value;
			}
		}

		[Relation(LocalField = "UTemplate_Id", RemoteField = "Id_nb", AutoLoad = true, AutoDelete = true)]
		public DbItemUnique IUWrapper
		{
			get => string.IsNullOrEmpty(UTemplate_Id) ? null : Template as DbItemUnique;
			set
			{
				if (value != null)
					Template = value;
			}
		}

		protected DbItemTemplate m_item;
		public virtual DbItemTemplate Template
		{
			get
			{
				if (m_item == null)
				{
					if (string.IsNullOrEmpty(OwnerID) == false && m_hasLoggedError == false)
					{
						log.ErrorFormat("Template null for player {0} Inventory.  Can't find template {1}{2} for item in slot {3}!", OwnerID, (ITemplate_Id == null ? string.Empty : ITemplate_Id), (UTemplate_Id == null ? string.Empty : UTemplate_Id), m_slot_pos);
						m_hasLoggedError = true;
					}

					m_item = new DbItemTemplate()
					{
						AllowAdd = false
					};
				}

				return m_item;
			}
			set
			{
				Dirty = true;
				m_item = value;
			}
		}
        #endregion



        [Relation(LocalField = "Inventory_ID", RemoteField = "ItemData_ID", AutoLoad = true, AutoDelete = true)]
        public DbItemData ItemData;

        /// <summary>
        /// Without parameter, the DbInventoryItem 'll never be saved
        /// </summary>
        public DbInventoryItem()
		{
			AllowAdd = false;
			m_ownerID = null;
			m_emblem = 0;
			m_count = 1;
			m_sellPrice = 0;
			m_experience = 0;
			m_iscrafted = false;
			m_creator = string.Empty;
			m_itemplate_id = null;
			m_utemplate_id = null;
		}

		/// <summary>
		/// Creates a new DbInventoryItem based on the given DbItemTemplate
		/// DbItemTemplate table will never be affected
		/// An DbInventoryItem created on the basis of a new DbItemTemplate()
		/// or from an Artifact will never be saved too.
		/// </summary>
		/// <param name="itemTemplate"></param>
		public DbInventoryItem(DbItemTemplate template) : base()
		{
			m_itemplate_id = template.Id_nb;
			InitializeFromTemplate(template);
		}
		
		/// <summary>
		/// Creates a new DbInventoryItem based on the given ItemUnique
		/// ItemUnique will always be created in the ItemUnique table
		/// </summary>
		/// <param name="itemTemplate"></param>
		protected DbInventoryItem(DbItemUnique template) : base()
		{
			m_utemplate_id = template.Id_nb;
			InitializeFromTemplate(template);
		}

		private void InitializeFromTemplate(DbItemTemplate template)
		{
			m_item = template;
			m_color = template.Color;
			m_emblem = template.Emblem;
			m_count = template.PackSize < 1 ? 1 : template.PackSize;
			m_extension = template.Extension;
			m_salvageextension = template.SalvageExtension;
			m_salvagewornpercent = 0;
			m_condition = template.MaxCondition;
			m_durability = template.MaxDurability;
			m_charges = template.Charges > 0 ? template.Charges : template.MaxCharges;
			m_charges1 = template.Charges1 > 0 ? template.Charges1 : template.MaxCharges1;
			m_poisonCharges = template.PoisonCharges;
			m_poisonMaxCharges = template.PoisonMaxCharges;
			m_poisonSpellID = template.PoisonSpellID; 
		}

		/// <summary>
		/// Creates a new DbInventoryItem based on the given DbInventoryItem
		/// </summary>
		/// <param name="inventoryItem"></param>
		protected DbInventoryItem(DbInventoryItem dbInventoryItem)
		{
			Template = dbInventoryItem.Template;
			IsPersisted = dbInventoryItem.IsPersisted;
			m_itemplate_id = dbInventoryItem.ITemplate_Id;
			m_utemplate_id = dbInventoryItem.UTemplate_Id;
			m_color = dbInventoryItem.Color;
			m_extension = dbInventoryItem.Extension;
			m_salvageextension = dbInventoryItem.SalvageExtension;
			m_salvagewornpercent = dbInventoryItem.SalvageWornPercent;
			m_slot_pos = dbInventoryItem.SlotPosition;
			m_count = dbInventoryItem.Count;
			m_creator = dbInventoryItem.Creator;
			m_iscrafted = dbInventoryItem.IsCrafted;
			m_isLocked = dbInventoryItem.IsLocked;
			m_isQuestItem = dbInventoryItem.IsQuestItem;
			m_sellPrice = dbInventoryItem.SellPrice;
			m_condition = dbInventoryItem.Condition;
			m_durability = dbInventoryItem.Durability;
			m_emblem = dbInventoryItem.Emblem;
			m_cooldown = dbInventoryItem.Cooldown;
			m_charges = dbInventoryItem.Charges;
			m_charges1 = dbInventoryItem.Charges1;
			m_poisonCharges = dbInventoryItem.PoisonCharges;
			m_poisonMaxCharges = dbInventoryItem.PoisonMaxCharges;
			m_poisonSpellID = dbInventoryItem.PoisonSpellID;
			m_experience = dbInventoryItem.Experience;
			m_ownerLot = dbInventoryItem.OwnerLot;
			m_listedRealm = dbInventoryItem.ListedRealm;
			m_ListedTime = dbInventoryItem.ListedTime; // [BT] Stuff
			ItemData = dbInventoryItem.ItemData;
		}

        public int GetBonusAmount(int bonusID)
        {
            switch ((int)bonusID)
            {
                case 0:
                    return Bonus1;
                case 1:
                    return Bonus2;
                case 2:
                    return Bonus3;
                case 3:
                    return Bonus4;
                case 4:
                    return Bonus5;
                case 5:
                    return Bonus6;
                case 6:
                    return Bonus7;
                case 7:
                    return Bonus8;
                case 8:
                    return Bonus9;
                case 9:
                    return Bonus10;
            }

            return 0;
        }

        public int GetBonusType2(int bonusID)
        {
            switch ((int)bonusID)
            {
                case 0:
                    return Bonus1Type;
                case 1:
                    return Bonus2Type;
                case 2:
                    return Bonus3Type;
                case 3:
                    return Bonus4Type;
                case 4:
                    return Bonus5Type;
                case 5:
                    return Bonus6Type;
                case 6:
                    return Bonus7Type;
                case 7:
                    return Bonus8Type;
                case 8:
                    return Bonus9Type;
                case 9:
                    return Bonus10Type;
                case 10:
                    return SpellID;
                case 11:
                    return SpellID1;
                case 12:
                    return ProcSpellID;
                case 13:
                    return ProcSpellID1;
            }

            return 0;
        }
        public virtual void SetCooldown()
		{
			CanUseAgainIn = m_cooldown;
		}

		/// <summary>
		/// Repair cost for this item in the current state.
		/// </summary>
		public virtual long RepairCost
		{
			get
			{
				return (( Template.MaxCondition -  Condition) * Template.Price) / Template.MaxCondition;
			}
		}
		
		/// <summary>
		/// Whether to save this object or not.
		/// </summary>
		public override bool Dirty
		{
			get
			{
				// null ownerid items are never saved
				if (string.IsNullOrEmpty(m_ownerID))
					return false;
				
				// ghost item
				if (string.IsNullOrEmpty(m_utemplate_id) && string.IsNullOrEmpty(m_itemplate_id))
					return false;
				
				// Items with reuse timers will ALWAYS be saved.
				return ( base.Dirty || Template.CanUseEvery > 0);
			}
			set
			{
				/* Useless check, already doing these in getter accessor
				// null ownerid items are never saved
				if (string.IsNullOrEmpty(m_ownerID))
					base.Dirty =  false;
				
				// ghost item
				if (string.IsNullOrEmpty(m_utemplate_id) && string.IsNullOrEmpty(m_itemplate_id))
					base.Dirty = false;
				else
				*/
				base.Dirty = value;
			}
		}
		
		#region DbItemTemplate wrapper fields
		// DbItemTemplate wrapper, should be removed
		// The proper use in the code must be (inventory).Template.Property, instead of (inventory).Property
		public virtual int Level
		{
			get { return Template.Level; }
			set { Template.Level = value; }
		}

		// dur_con
		public virtual int MaxCondition
		{
			get { return Template.MaxCondition; }
			set { Template.MaxCondition = value; }
		}
		public virtual int MaxDurability
		{
			get { return Template.MaxDurability; }
			set { Template.MaxDurability = value; }
		}

		public virtual int Weight
		{
			get
			{
				// Should find a way to use `eObjectType` instead.
				if (Object_Type is 43 or 44 or 46) // Halved weight for arrows, bolts, and poisons.
					return Template.Weight * m_count / 2;

				int totalWeight = Template.Weight * m_count;

				if (PackageID == "CRAFTING_MATERIAL")
				{
					totalWeight = totalWeight / 10;
				}
				return totalWeight;
			}
			set { Template.Weight = value; }
		}

		// weapon/armor
		public virtual int DPS_AF
		{
			get { return Template.DPS_AF; }
			set { Template.DPS_AF = value; }
		}
		public virtual int SPD_ABS
		{
			get { return Template.SPD_ABS; }
			set { Template.SPD_ABS = value; }
		}
		public virtual int Hand
		{
			get { return Template.Hand; }
			set { Template.Hand = value; }
		}
		public virtual int Type_Damage
		{
			get { return Template.Type_Damage; }
			set { Template.Type_Damage = value; }
		}
		public virtual int Object_Type
		{
			get { return Template.Object_Type; }
			set { Template.Object_Type = value; }
		}
		public virtual int Item_Type
		{
			get { return Template.Item_Type; }
			set { Template.Item_Type = value; }
		}
		
		// properties
		public virtual bool IsDropable
		{
			get { return Template.IsDropable; }
			set { Template.IsDropable = value; }
		}

		public virtual bool IsPickable
		{
			get { return Template.IsPickable; }
			set { Template.IsPickable = value; }
		}
		public virtual bool IsTradable
		{
			get { return Template.IsTradable; }
			set { Template.IsTradable = value; }
		}
		public virtual bool IsIndestructible
		{
			get { return Template.IsIndestructible; }
			set { Template.IsIndestructible = value; }
		}
		public virtual bool IsNotLosingDur
		{
			get { return Template.IsNotLosingDur; }
			set { Template.IsNotLosingDur = value; }
		}
		
		// stack
		public virtual int MaxCount
		{
			get { return Template.MaxCount; }
			set { Template.MaxCount = value; }
		}
		public virtual int PackSize
		{
			get { return Template.PackSize; }
			set { Template.PackSize = value; }
		}
		
		// proc & charges
		public virtual int ProcSpellID
		{
			get { return Template.ProcSpellID; }
			set { Template.ProcSpellID = value; }
		}
		public virtual int MaxCharges
		{
			get { return Template.MaxCharges; }
			set { Template.MaxCharges = value;}
		}
		public virtual int ProcSpellID1
		{
			get { return Template.ProcSpellID1; }
			set { Template.ProcSpellID1 = value; }
		}
		public virtual int SpellID
		{
			get { return Template.SpellID; }
			set { Template.SpellID = value; }
		}
		public virtual int SpellID1
		{
			get { return Template.SpellID1; }
			set { Template.SpellID1 = value; }
		}
		public virtual int MaxCharges1
		{
			get { return Template.MaxCharges1; }
			set { Template.MaxCharges1 = value; }
		}

		public virtual byte ProcChance
		{
			get { return Template.ProcChance; }
			set { Template.ProcChance = value; }
		}

		public virtual int CanUseEvery
		{
			get { return Template.CanUseEvery; }
			set { Template.CanUseEvery = value; }
		}

		public virtual int Realm
		{
			get { return Template.Realm; }
			set { Template.Realm = value; }
		}
		public virtual string AllowedClasses
		{
			get { return Template.AllowedClasses; }
			set { Template.AllowedClasses = value; }
		}
		public virtual string Name
		{
			get { return Template.Name; }
			set { Template.Name = value; }
		}

		public virtual string Id_nb
		{
			get {return Template.Id_nb; }
			set { Template.Id_nb = value;}
		}
		public virtual int Model
		{
			get { return Template.Model; }
			set { Template.Model = value;}
		}
		public virtual int Effect
		{
			get { return Template.Effect; }
			set { Template.Effect = value;}
		}
		public virtual int Quality
		{
			get { return Template.Quality; }
			set { Template.Quality = value; }
		}
		public virtual long Price
		{
			get { return Template.Price; }
			set { Template.Price = value; }
		}

		//[BT]
        public virtual double Utility
        {
            get { return Template.Utility; }
            set { Template.Utility = value; }
        }

        public virtual int ExtraBonus
		{
			get { return Template.ExtraBonus; }
			set { Template.ExtraBonus = value; }
		}
		public virtual int Bonus
        {
			get
			{
				if (Object_Type >= 2 && Object_Type <= 48)
				{
					return (int)Math.Round((35.0 / 50.0) * (Level / 5.0)) * 5;
				}
				return Template.Bonus;
			
			}
            set { Template.Bonus = value; }
		}
		public virtual int Bonus1
		{
			get { return Template.Bonus1; }
			set { Template.Bonus1 = value; }
		}
		public virtual int Bonus2
		{
			get { return Template.Bonus2; }
			set { Template.Bonus2 = value; }
		}
		public virtual int Bonus3
		{
			get { return Template.Bonus3; }
			set { Template.Bonus3 = value; }
		}
		public virtual int Bonus4
		{
			get { return Template.Bonus4; }
			set { Template.Bonus4 = value; }
		}
		public virtual int Bonus5
		{
			get { return Template.Bonus5; }
			set { Template.Bonus5 = value; }
		}
		public virtual int Bonus6
		{
			get { return Template.Bonus6; }
			set { Template.Bonus6 = value; }
		}
		public virtual int Bonus7
		{
			get { return Template.Bonus7; }
			set { Template.Bonus7 = value; }
		}
		public virtual int Bonus8
		{
			get { return Template.Bonus8; }
			set { Template.Bonus8 = value; }
		}
		public virtual int Bonus9
		{
			get { return Template.Bonus9; }
			set { Template.Bonus9 = value; }
		}
		public virtual int Bonus10
		{
			get { return Template.Bonus10; }
			set { Template.Bonus10 = value; }
		}
		public virtual int ExtraBonusType
		{
			get { return Template.ExtraBonusType; }
			set { Template.ExtraBonusType = value; }
		}
		public virtual int Bonus1Type
		{
			get { return Template.Bonus1Type; }
			set { Template.Bonus1Type = value; }
		}
		public virtual int Bonus2Type
		{
			get { return Template.Bonus2Type; }
			set { Template.Bonus2Type = value; }
		}
		public virtual int Bonus3Type
		{
			get { return Template.Bonus3Type; }
			set { Template.Bonus3Type = value; }
		}
		public virtual int Bonus4Type
		{
			get { return Template.Bonus4Type; }
			set { Template.Bonus4Type = value; }
		}
		public virtual int Bonus5Type
		{
			get { return Template.Bonus5Type; }
			set { Template.Bonus5Type = value; }
		}
		public virtual int Bonus6Type
		{
			get { return Template.Bonus6Type; }
			set { Template.Bonus6Type = value; }
		}
		public virtual int Bonus7Type
		{
			get { return Template.Bonus7Type; }
			set { Template.Bonus7Type = value; }
		}
		public virtual int Bonus8Type
		{
			get { return Template.Bonus8Type; }
			set { Template.Bonus8Type = value; }
		}
		public virtual int Bonus9Type
		{
			get { return Template.Bonus9Type; }
			set { Template.Bonus9Type = value; }
		}
		public virtual int Bonus10Type
		{
			get { return Template.Bonus10Type; }
			set { Template.Bonus10Type = value; }
		}
		public virtual string Description
		{
			get { return Template.Description;}
			set { Template.Description = value;}
		}
		public virtual int Flags
		{
			get { return Template.Flags; }
			set { Template.Flags = value; }
		}
		public virtual int BonusLevel
		{
			get { return Template.BonusLevel;}
			set { Template.BonusLevel = value;}
		}
		public virtual int LevelRequirement
		{
			get { return Template.LevelRequirement; }
			set { Template.LevelRequirement = value; }
		}
		public virtual bool CanDropAsLoot
		{
			get { return Template.CanDropAsLoot;}
			set { Template.CanDropAsLoot = value;}
		}
		public virtual string PackageID
		{
			get { return Template.PackageID; }
			set { Template.PackageID = value; }
		}
		public virtual string ClassType
		{
			get { return Template.ClassType; }
			set { Template.ClassType = value; }
		}
		public virtual int SalvageYieldID
		{
			get { return Template.SalvageYieldID; }
			set { Template.SalvageYieldID = value; }
        }
        public virtual bool DropsInGame
        {
            get { return Template.DropsInGame; }
            set { Template.DropsInGame = value; }
        }

		public bool CanBeRefundedForPoints
		{
			get
			{
				return Level >= 45 && !DropsInGame && Item_Type >= 10 && Item_Type <= 37 && !IsCrafted && char.IsUpper(Name.ToCharArray()[0]) && string.IsNullOrEmpty(UTemplate_Id);
			}
		}
 
        // Wrapped methods/accessors from DbItemTemplate
        public virtual byte DurabilityPercent
		{
			get
			{
				return (byte)((Template.MaxDurability > 0) ?Durability * 100 / Template.MaxDurability : 0);
			}
		}

        #endregion

		// We're rounding up so that an item with >0 left still shows as 1%, and to ensure 100% doesn't drop to 99% faster than intended.
		// Prefer using this method over calculating it yourself. This way the displayed value will match game behavior.
		//public virtual byte DurabilityPercent => (byte) (Template.MaxDurability <= 0 ? 0 : Math.Clamp(Math.Ceiling((double) Durability / Template.MaxDurability * 100), 0, 100));
		public virtual byte ConditionPercent => (byte) (Template.MaxCondition <= 0 ? 0 : Math.Clamp(Math.Round((double) Condition / Template.MaxCondition * 100, MidpointRounding.AwayFromZero), 0, 100));

		// Wrapped methods/accessors from ItemTemplate

		public virtual bool IsMagical
		{
			get{ return Template.IsMagical;}
		}

		public virtual bool IsStackable
		{
			get{ return Template.IsStackable;}
		}

		public virtual string GetName(int article, bool firstLetterUppercase)
		{
			return Template.GetName(article,firstLetterUppercase);
		}

		public override string ToString()
		{
			string str = base.ToString();

			str += ", Name{" + Name + "}";
			str += ", OwnerID{" + OwnerID + "}";
			str += ", SlotPosition{" + SlotPosition + "}";
			str += ", Count{" + Count + "}";

			return str;
		}

		List<ItemBreadcrumb> m_Breadcrumbs = new List<ItemBreadcrumb>();
		private Lock breadcrumbsLock = new Lock();
		public List<ItemBreadcrumb> GetBreadcrumbs()
		{
			lock (breadcrumbsLock)
			{
				return m_Breadcrumbs;
			}
		}
		/// <summary>Whether a breadcrumb with this message exists, checked under the lock so a breadcrumb added meanwhile can't break the read.</summary>
		public bool HasBreadcrumb(string message)
		{
			lock (breadcrumbsLock)
			{
				foreach (ItemBreadcrumb breadcrumb in m_Breadcrumbs)
				{
					if (string.Equals(breadcrumb?.message, message, StringComparison.OrdinalIgnoreCase))
						return true;
				}
			}

			return false;
		}
		public void CopyBreadcrumbsFrom(List<ItemBreadcrumb> breadcrumbs)
		{
			m_Breadcrumbs = breadcrumbs;
		}
		public string GetBreadcrumbsString()
		{
			lock (breadcrumbsLock)
			{
				string str = "";
				foreach (var breadcrumb in m_Breadcrumbs)
				{
					str += $"{breadcrumb.date.ToString()}={breadcrumb.message};";
				}
				return str;
			}
		}
		public void AddBreadcrumb(string message)
		{
			lock (breadcrumbsLock)
			{
				m_Breadcrumbs.Add(new ItemBreadcrumb()
				{
					message = message,
					date = DateTime.UtcNow
				});
			}
		}
	}
	public class ItemBreadcrumb
	{
		public DateTime date
		{
			get;
			set;
		}
		public string message
		{
			get;
			set;
		}
	}
}

