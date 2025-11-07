using System;
using System.Reflection;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "ItemTemplate", PreCache = true)]
	public class DbItemTemplate : DataObject
	{
		/// <summary>
		/// Dirty flag is normally not working for DbItemTemplate
		/// but out of the scope of Dawn of Light, we could need to change it
		/// in example for CreatorSuite
		/// </summary>
		public static bool UnlockDirty = false;


		protected bool m_allowUpdate = false;

		/// <summary>
		/// Allow this item to be updated.  This allows the dirty flag to work just for this item.
		/// Primarily used when editing items in game via /item
		/// </summary>
		public bool AllowUpdate
		{
			get { return (m_allowUpdate || UnlockDirty); }
			set { m_allowUpdate = value; }
		}


		public override bool Dirty
		{
			get { return base.Dirty; }
			set { base.Dirty = (UnlockDirty || AllowUpdate) && value; }
		}

		
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
		
		#region members
		
		public const string m_blankItem = "Item_Template";
		
		protected string m_id_nb;
        protected string m_translationId;
		protected string m_name;
        protected string m_examineArticle;
        protected string m_messageArticle;
		protected int m_level;
		
		// dur_con
		protected int m_durability;
		protected int m_condition;
		protected int m_maxdurability;
		protected int m_maxcondition;
		protected int m_quality;
		protected int m_weight;
		protected bool m_isIndestructible;
		protected bool m_isNotLosingDur;

		// weapon/armor
		protected int m_dps_af;
		protected int m_spd_abs;
		protected int m_hand;
		protected int m_type_damage;
		protected int m_object_type;
		protected int m_item_type;
		
		// apparence
		protected int m_color;
		protected int m_emblem;
		protected int m_effect;
		protected int m_model;
		protected byte m_extension;
		protected byte m_salvageextension;
		
		// bonuses
		protected int m_bonus;
		protected int m_bonus1;
		protected int m_bonus2;
		protected int m_bonus3;
		protected int m_bonus4;
		protected int m_bonus5;
		protected int m_bonus6;
		protected int m_bonus7;
		protected int m_bonus8;
		protected int m_bonus9;
		protected int m_bonus10;
		protected int m_extrabonus;
		protected int m_bonusType;
		protected int m_bonus1Type;
		protected int m_bonus2Type;
		protected int m_bonus3Type;
		protected int m_bonus4Type;
		protected int m_bonus5Type;
		protected int m_bonus6Type;
		protected int m_bonus7Type;
		protected int m_bonus8Type;
		protected int m_bonus9Type;
		protected int m_bonus10Type;
		protected int m_extrabonusType;
		
		// money
		protected long m_Price;
		
		// properties
		protected bool m_isDropable;
		protected bool m_isPickable;
		protected bool m_isTradable;
		protected bool m_canDropAsLoot;
		
		// stack
		protected int m_maxCount;
		protected int m_packSize;
		
		// proc & charges
		protected int m_spellID;
		protected int m_procSpellID;
		protected int m_maxCharges;
		protected int m_charges;
		protected int m_spellID1;
		protected int m_procSpellID1;
		protected int m_charges1;
		protected int m_maxCharges1;
		protected byte m_procChance;
		protected int m_poisonSpellID;
		protected int m_poisonMaxCharges;
		protected int m_poisonCharges;
		
		protected int m_realm;
		protected string m_allowedClasses;
		protected int m_canUseEvery;
		protected int m_flags;
		protected int m_bonusLevel;
		protected int m_levelRequirement;
		protected string m_description;
		
		protected string m_packageID;
		protected string m_classType;

		protected int m_salvageYieldID;
		protected bool m_DropsInGame;

        protected double m_utility;
		#endregion

		#region constructors
		public DbItemTemplate()
		{
			AllowUpdate = false;

			m_id_nb = m_blankItem;
			m_translationId = string.Empty;
			m_name = "(blank item)";
			m_examineArticle = string.Empty;
			m_messageArticle = string.Empty;
			m_level = 0;
			m_durability = m_maxdurability = 1;
			m_condition  = m_maxcondition = 1;
			m_quality = 1;
			m_dps_af = 0;
			m_spd_abs = 0;
			m_hand = 0;
			m_type_damage = 0;
			m_object_type = 0;
			m_item_type = 0;
			m_color = 0;
			m_emblem = 0;
			m_effect = 0;
			m_weight = 0;
			m_model = 488; //bag
			m_extension = 0;
			m_bonus = 0;
			m_bonus1 = 0;
			m_bonus2 = 0;
			m_bonus3 = 0;
			m_bonus4 = 0;
			m_bonus5 = 0;
			m_bonus6 = 0;
			m_bonus7 = 0;
			m_bonus8 = 0;
			m_bonus9 = 0;
			m_bonus10 = 0;
			m_extrabonus = 0;
			m_bonusType = 0;
			m_bonus1Type = 0;
			m_bonus2Type = 0;
			m_bonus3Type = 0;
			m_bonus4Type = 0;
			m_bonus5Type = 0;
			m_bonus6Type = 0;
			m_bonus7Type = 0;
			m_bonus8Type = 0;
			m_bonus9Type = 0;
			m_bonus10Type = 0;
			m_extrabonusType = 0;
			m_isDropable = true;
			m_isPickable = true;
			m_isTradable = true;
			m_canDropAsLoot = true;
			m_maxCount = 1;
			m_packSize = 1;
			m_charges = 0;
			m_maxCharges = 0;
			m_spellID = 0;//when no spell link to item
			m_spellID1 = 0;
			m_procSpellID = 0;
			m_procSpellID1 = 0;
			m_procChance = 0;
			m_charges1 = 0;
			m_maxCharges1 = 0;
			m_poisonCharges = 0;
			m_poisonMaxCharges = 0;
			m_poisonSpellID = 0;
			m_realm = 0;
			m_allowedClasses = "";
			m_flags = 0;
			m_bonusLevel = 0;
			m_levelRequirement = 0;
			m_description = string.Empty;
			m_packageID = string.Empty;
			m_classType = string.Empty;
			m_salvageYieldID = 0;
		}

		public DbItemTemplate(DbItemTemplate template)
		{
			AllowUpdate = false;

			m_id_nb = template.Id_nb;
            TranslationId = template.TranslationId;
			Name = template.Name;
            ExamineArticle = template.ExamineArticle;
            MessageArticle = template.MessageArticle;
			Bonus = template.Bonus;
			Bonus1 = template.Bonus1;
			Bonus2 = template.Bonus2;
			Bonus3 = template.Bonus3;
			Bonus4 = template.Bonus4;
			Bonus5 = template.Bonus5;
			Bonus6 = template.Bonus6;
			Bonus7 = template.Bonus7;
			Bonus8 = template.Bonus8;
			Bonus9 = template.Bonus9;
			Bonus10 = template.Bonus10;
			Color = template.Color;
			Condition = template.Condition;
			DPS_AF = template.DPS_AF;
			Durability = template.Durability;
			Effect = template.Effect;
			Emblem = template.Emblem;
			ExtraBonus = template.ExtraBonus;
			Hand = template.Hand;
			IsDropable = template.IsDropable;
			IsPickable = template.IsPickable;
			IsTradable = template.IsTradable;
			CanDropAsLoot = template.CanDropAsLoot;
			MaxCount = template.MaxCount;
			PackSize = template.PackSize;
			Item_Type = template.Item_Type;
			Level = template.Level;
			MaxCondition = template.MaxCondition;
			MaxDurability = template.MaxDurability;
			Model = template.Model;
			Extension = template.Extension;
			Object_Type = template.Object_Type;
			Quality = template.Quality;
			SPD_ABS = template.SPD_ABS;
			Type_Damage = template.Type_Damage;
			Weight = template.Weight;
			Price = template.Price;
			Bonus1Type = template.Bonus1Type;
			Bonus2Type = template.Bonus2Type;
			Bonus3Type = template.Bonus3Type;
			Bonus4Type = template.Bonus4Type;
			Bonus5Type = template.Bonus5Type;
			Bonus6Type = template.Bonus6Type;
			Bonus7Type = template.Bonus7Type;
			Bonus8Type = template.Bonus8Type;
			Bonus9Type = template.Bonus9Type;
			Bonus10Type = template.Bonus10Type;
			ExtraBonusType = template.ExtraBonusType;
			Charges = template.Charges;
			MaxCharges = template.MaxCharges;
			Charges1 = template.Charges1;
			MaxCharges1 = template.MaxCharges1;
			SpellID = template.SpellID;
			SpellID1 = template.SpellID1;
			ProcSpellID = template.ProcSpellID;
			ProcSpellID1 = template.ProcSpellID1;
			ProcChance = template.ProcChance;
			PoisonSpellID = template.PoisonSpellID;
			PoisonCharges = template.PoisonCharges;
			PoisonMaxCharges = template.PoisonMaxCharges;
			Realm = template.Realm;
			AllowedClasses = template.AllowedClasses;
			CanUseEvery = template.CanUseEvery;
			Flags = template.Flags;
			BonusLevel = template.BonusLevel;
			LevelRequirement = template.LevelRequirement;
			Description = template.Description;
			IsIndestructible = template.IsIndestructible;
			IsNotLosingDur = template.IsNotLosingDur;
			PackageID = template.PackageID;
			ClassType = template.ClassType;
			SalvageYieldID = template.SalvageYieldID;
			CanDropAsLoot = template.CanDropAsLoot;
		}
		#endregion

		#region Data Fields
		[PrimaryKey]
		public virtual string Id_nb
		{
			get { return m_id_nb; }
			set { m_id_nb = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string TranslationId
		{
			get { return m_translationId; }
			set { Dirty = true; m_translationId = value; }
		}

		[DataElement(AllowDbNull = false)]
		public string Name
		{
			get { return m_name; }
			set { Dirty = true; m_name = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string ExamineArticle
		{
			get { return m_examineArticle; }
			set { Dirty = true; m_examineArticle = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string MessageArticle
		{
			get { return m_messageArticle; }
			set { Dirty = true; m_messageArticle = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Level
		{
			get { return m_level; }
			set { Dirty = true; m_level = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Durability
		{
			get { return MaxDurability; }
			set { Dirty = true; m_durability = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int MaxDurability
		{
			get { return 50000; }
			set { Dirty = true; m_maxdurability = value; }
		}

		/// <summary>
		/// Your item will not lose dur over repairs
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsNotLosingDur
		{
			get { return m_isNotLosingDur; }
			set { Dirty = true; m_isNotLosingDur = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Condition
		{
			get { return MaxCondition; }
			set { Dirty = true; m_condition = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int MaxCondition
		{
			get { return 50000; }
			set { Dirty = true; m_maxcondition = value; }
		}
		
		[DataElement(AllowDbNull = false)]
		public int Quality
		{
			get { return m_quality; }
			set { Dirty = true; m_quality = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int DPS_AF
		{
			get { 
				if (Item_Type >= 10 && Item_Type <= 13 && Object_Type != 45) //45 is instruments
				{
					int cap = 12 + 3 * Level;
					return cap;
				}

				// Cloth AF = Level
				if (Object_Type == 32) {
					return Level;
				}
				//Other armor types = level * 2
				if (Object_Type >= 31 && Object_Type <= 38)
				{
					return Level * 2;
				}
				return m_dps_af;
			}
			set { Dirty = true; m_dps_af = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int SPD_ABS
		{
			get 
			{
				//armor
                if (Object_Type >= 31 && Object_Type <= 38)
                {
					switch (Object_Type)
					{
						case 32: return 0; //cloth
						case 33: return 10; //leather
						case 34: return 19; //stuidded
						case 37: return 19; //reinforced
						case 35: return 27; //chain
						case 38: return 27; //scale
						case 36: return 34; //plate
						default: return 0;
					}
                }

                return m_spd_abs;
			}
			set { Dirty = true; m_spd_abs = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Hand
		{
			get 
			{
				if (Item_Type == 11)
				{
					switch (Object_Type)
					{
						case 3: //slash
						case 2: //crush
						case 4: //thrust
						case 21: // piercing
						case 20: // blunt
						case 19: //blades
						case 17: //leftaxe
						case 42: //shield
                        case 25: //h2h
                            return 2;
					}
				}
                return m_hand;
            }
			set { Dirty = true; m_hand = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Type_Damage
		{
			get { return m_type_damage; }
			set { Dirty = true; m_type_damage = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Object_Type
		{
			get { return m_object_type; }
			set { Dirty = true; m_object_type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Item_Type
		{
			get { return m_item_type; }
			set { Dirty = true; m_item_type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Color
		{
			get { return m_color; }
			set { Dirty = true; m_color = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Emblem
		{
			get { return m_emblem; }
			set { Dirty = true; m_emblem = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Effect
		{
			get { return m_effect; }
			set { Dirty = true; m_effect = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Weight
		{
			get { return m_weight; }
			set { Dirty = true; m_weight = value; }
		}
		
		[DataElement(AllowDbNull = true)]
		public byte SalvageExtension
		{
			get { return m_salvageextension; }
			set
			{
				Dirty = true;
				m_salvageextension = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int Model
		{
			get { return m_model; }
			set { Dirty = true; m_model = value; }
		}

		[DataElement(AllowDbNull = false)]
		public byte Extension
		{
			get { return m_extension; }
			set { Dirty = true; m_extension = value; }
		}

		 
		#region Bonuses

		[DataElement(AllowDbNull = false)]
		public int Bonus
        {
			get {
				//bool isArmor = Object_Type >= 31 && Object_Type <= 38;
				//bool isWeapon = Object_Type >= 31 && Object_Type <= 38;

                if (Object_Type >= 2 && Object_Type <= 48)
				{
					return (int)Math.Round((35.0 / 50.0) * (Level / 5.0)) * 5;
				}
				return m_bonus;
			}
			set { Dirty = true; m_bonus = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus1
		{
			get { return m_bonus1; }
			set { Dirty = true; m_bonus1 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus2
		{
			get { return m_bonus2; }
			set { Dirty = true; m_bonus2 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus3
		{
			get { return m_bonus3; }
			set { Dirty = true; m_bonus3 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus4
		{
			get { return m_bonus4; }
			set { Dirty = true; m_bonus4 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus5
		{
			get { return m_bonus5; }
			set { Dirty = true; m_bonus5 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus6
		{
			get { return m_bonus6; }
			set { Dirty = true; m_bonus6 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus7
		{
			get { return m_bonus7; }
			set { Dirty = true; m_bonus7 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus8
		{
			get { return m_bonus8; }
			set { Dirty = true; m_bonus8 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus9
		{
			get { return m_bonus9; }
			set { Dirty = true; m_bonus9 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus10
		{
			get { return m_bonus10; }
			set { Dirty = true; m_bonus10 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int ExtraBonus
		{
			get { return m_extrabonus; }
			set { Dirty = true; m_extrabonus = value; }
		}

		#endregion

		#region BonusTypes

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus1Type
		{
			get { return m_bonus1Type; }
			set { Dirty = true; m_bonus1Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus2Type
		{
			get { return m_bonus2Type; }
			set { Dirty = true; m_bonus2Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus3Type
		{
			get { return m_bonus3Type; }
			set { Dirty = true; m_bonus3Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus4Type
		{
			get { return m_bonus4Type; }
			set { Dirty = true; m_bonus4Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus5Type
		{
			get { return m_bonus5Type; }
			set { Dirty = true; m_bonus5Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus6Type
		{
			get { return m_bonus6Type; }
			set { Dirty = true; m_bonus6Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus7Type
		{
			get { return m_bonus7Type; }
			set { Dirty = true; m_bonus7Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus8Type
		{
			get { return m_bonus8Type; }
			set { Dirty = true; m_bonus8Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus9Type
		{
			get { return m_bonus9Type; }
			set { Dirty = true; m_bonus9Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public virtual int Bonus10Type
		{
			get { return m_bonus10Type; }
			set { Dirty = true; m_bonus10Type = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int ExtraBonusType
		{
			get { return m_extrabonusType; }
			set { Dirty = true; m_extrabonusType = value; }
		}

		#endregion

		#region Charges

		[DataElement(AllowDbNull = false)]
		public int CanUseEvery
		{
			get { return m_canUseEvery; }
			set { Dirty = true; m_canUseEvery = value; }
		}

		#region first charges

		/// <summary>
		/// Spell id for items with charge
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public virtual int SpellID
		{
			get { return m_spellID; }
			set { Dirty = true; m_spellID = value; }
		}

		/// <summary>
		/// Charge of item when he have some charge of a spell
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Charges
		{
			get { return m_charges; }
			set { Dirty = true; m_charges = value; }
		}

		/// <summary>
		/// Max charge of item when he have some charge of a spell
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int MaxCharges
		{
			get { return m_maxCharges; }
			set { Dirty = true; m_maxCharges = value; }
		}

		#endregion
		#region second charges

		/// <summary>
		/// Spell id for items with charge
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public virtual int SpellID1
		{
			get { return m_spellID1; }
			set { Dirty = true; m_spellID1 = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Charges1
		{
			get { return m_charges1; }
			set { Dirty = true; m_charges1 = value; }
		}

		/// <summary>
		/// Max charge of item when he have some charge of a spell
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int MaxCharges1
		{
			get { return m_maxCharges1; }
			set { Dirty = true; m_maxCharges1 = value; }
		}

		#endregion

		#endregion

		#region Procs

		[DataElement(AllowDbNull = false)]
		public virtual byte ProcChance
		{
			get { return m_procChance; }
			set { Dirty = true; m_procChance = value; }
		}

		#region first proc

		/// <summary>
		/// ProcSpell id for items
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public virtual int ProcSpellID
		{
			get { return m_procSpellID; }
			set { Dirty = true; m_procSpellID = value; }
		}

		#endregion
		#region second proc

		[DataElement(AllowDbNull = false)]
		public virtual int ProcSpellID1
		{
			get { return m_procSpellID1; }
			set { Dirty = true; m_procSpellID1 = value; }
		}

		#endregion

		#endregion

		#region Poison

		[DataElement(AllowDbNull = false)]
		public int PoisonSpellID
		{
			get { return m_poisonSpellID; }
			set { Dirty = true; m_poisonSpellID = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int PoisonCharges
		{
			get { return m_poisonCharges; }
			set { Dirty = true; m_poisonCharges = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int PoisonMaxCharges
		{
			get { return m_poisonMaxCharges; }
			set { Dirty = true; m_poisonMaxCharges = value; }
		}

		#endregion

		[DataElement(AllowDbNull = false)]
		public bool IsPickable
		{
			get { return m_isPickable; }
			set { Dirty = true; m_isPickable = value; }
		}

		[DataElement(AllowDbNull = false)]
		public bool IsDropable
		{
			get { return m_isDropable; }
			set { Dirty = true; m_isDropable = value; }
		}

		[DataElement(AllowDbNull = false)]
		public bool CanDropAsLoot
		{
			get { return m_canDropAsLoot; }
			set { Dirty = true; m_canDropAsLoot = value; }
		}

		[DataElement(AllowDbNull = false)]
		public bool IsTradable
		{
			get { return m_isTradable; }
			set { Dirty = true; m_isTradable = value; }
		}

		[DataElement(AllowDbNull = false)]
		public long Price
		{
			get { return m_Price; }
			set { Dirty = true; m_Price = value; }
		}

		/// <summary>
		/// Max amount allowed in one stack
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int MaxCount
		{
			get { return m_maxCount; }
			set { Dirty = true; m_maxCount = value; }
		}

		public bool IsStackable
		{
			get { return m_maxCount > 1; }
		}

		/// <summary>
		/// Your item cannot be shift + d
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsIndestructible {
			get { return m_isIndestructible; }
			set { Dirty = true; m_isIndestructible = value; }
		}
		
		/// <summary>
		/// Amount of items sold at once
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int PackSize
		{
			get { return m_packSize; }
			set	{ Dirty = true; m_packSize = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int Realm
		{
			get { return m_realm; }
			set { Dirty = true; m_realm = value; }
		}

		/// <summary>
		/// the serialized allowed classes of item
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public string AllowedClasses
		{
			get { return m_allowedClasses; }
			set { Dirty = true; m_allowedClasses = value == "0" ? "" : value; } // For DB backward compatibility.
		}

		[DataElement(AllowDbNull = false)]
		public int Flags
		{
			get { return m_flags; }
			set { Dirty = true; m_flags = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int BonusLevel
		{
			get { return m_bonusLevel; }
			set { Dirty = true; m_bonusLevel = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int LevelRequirement
		{
			get { return m_levelRequirement; }
			set { Dirty = true; m_levelRequirement = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string PackageID
		{
			get { return m_packageID; }
			set { Dirty = true; m_packageID = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string Description
		{
			get { return m_description; }
			set { Dirty = true; m_description = value; }
		}


		[DataElement(AllowDbNull = true, Varchar = 255)]
		public string ClassType
		{
			get { return m_classType; }
			set { Dirty = true; m_classType = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int SalvageYieldID
		{
			get { return m_salvageYieldID; }
			set { Dirty = true; m_salvageYieldID = value; }
        }
        [DataElement(AllowDbNull = false)]
        public bool DropsInGame
        {
            get { return m_DropsInGame; }
            set { Dirty = true; m_DropsInGame = value; }
        }

        #endregion

        #region various Methods
        public virtual byte BaseDurabilityPercent
		{
			get
			{
				return (byte)((MaxDurability > 0) ?Durability * 100 / MaxDurability : 0);
			}
		}

		public virtual byte BaseConditionPercent
		{
			get	{
				return (byte)Math.Round((MaxCondition > 0) ? (double)Condition / MaxCondition * 100 : 0);
			}
		}

 		[DataElement(AllowDbNull = false)]
        public double Utility
        {
            get { return m_utility; }
            set { Dirty = true; m_utility = value; }
        }

		public virtual bool IsMagical
		{
			get
			{
				return
					(Bonus1 != 0 && Bonus1Type != 0) ||
					(Bonus2 != 0 && Bonus2Type != 0) ||
					(Bonus3 != 0 && Bonus3Type != 0) ||
					(Bonus4 != 0 && Bonus4Type != 0) ||
					(Bonus5 != 0 && Bonus5Type != 0) ||
					(Bonus6 != 0 && Bonus6Type != 0) ||
					(Bonus7 != 0 && Bonus7Type != 0) ||
					(Bonus8 != 0 && Bonus8Type != 0) ||
					(Bonus9 != 0 && Bonus9Type != 0) ||
					(Bonus10 != 0 && Bonus10Type != 0) ||
					(ExtraBonus != 0 && ExtraBonusType != 0);
			}
		}

		private const string m_vowels = "aeuio";
		/// <summary>
		/// Returns name with article for nouns
		/// </summary>
		/// <param name="article">0=definite, 1=indefinite</param>
		/// <param name="firstLetterUppercase">Forces the first letter of the returned string to be uppercase</param>
		/// <returns>name of this object (includes article if needed)</returns>
		public virtual string GetName(int article, bool firstLetterUppercase)
		{
			if (article == 0)
			{
				if (firstLetterUppercase)
					return "The " + Name;
				else
					return "the " + Name;
			}
			else
			{
				// if first letter is a vowel
				if (m_vowels.IndexOf(Name[0]) != -1)
				{
					if (firstLetterUppercase)
						return "An " + Name;
					else
						return "an " + Name;
				}
				else
				{
					if (firstLetterUppercase)
						return "A " + Name;
					else
						return "a " + Name;
				}
			}
		}

		/// <summary>
		/// Get the bonus amount.
		/// </summary>
		/// <param name="bonusID"></param>
		/// <returns></returns>
		public int GetBonusAmount(DbArtifactBonus.ID bonusID)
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

        /// <summary>
        /// Get the bonus type.
        /// </summary>
        /// <param name="bonusID"></param>
        /// <returns></returns>
        public int GetBonusType(DbArtifactBonus.ID bonusID)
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

        /// <summary>
        /// Set the bonus amount.
        /// </summary>
        /// <param name="bonusID"></param>
        /// <returns></returns>
        public void SetBonusAmount(DbArtifactBonus.ID bonusID, int bonusAmount)
		{
			switch ((int)bonusID)
			{
				case 0:
					Bonus1 = bonusAmount;
					break;
				case 1:
					Bonus2 = bonusAmount;
					break;
				case 2:
					Bonus3 = bonusAmount;
					break;
				case 3:
					Bonus4 = bonusAmount;
					break;
				case 4:
					Bonus5 = bonusAmount;
					break;
				case 5:
					Bonus6 = bonusAmount;
					break;
				case 6:
					Bonus7 = bonusAmount;
					break;
				case 7:
					Bonus8 = bonusAmount;
					break;
				case 8:
					Bonus9 = bonusAmount;
					break;
				case 9:
					Bonus10 = bonusAmount;
					break;
			}
		}

        public void SetBonusAmount2(int bonusID, int bonusAmount)
        {
            switch ((int)bonusID)
            {
                case 0:
                    Bonus1 = bonusAmount;
                    break;
                case 1:
                    Bonus2 = bonusAmount;
                    break;
                case 2:
                    Bonus3 = bonusAmount;
                    break;
                case 3:
                    Bonus4 = bonusAmount;
                    break;
                case 4:
                    Bonus5 = bonusAmount;
                    break;
                case 5:
                    Bonus6 = bonusAmount;
                    break;
                case 6:
                    Bonus7 = bonusAmount;
                    break;
                case 7:
                    Bonus8 = bonusAmount;
                    break;
                case 8:
                    Bonus9 = bonusAmount;
                    break;
                case 9:
                    Bonus10 = bonusAmount;
                    break;
            }
        }


        /// <summary>
        /// Set the bonus type.
        /// </summary>
        /// <param name="bonusID"></param>
        /// <returns></returns>
        public void SetBonusType(int bonusID, int bonusType)
		{
			switch ((int)bonusID)
			{
				case 0:
					Bonus1Type = bonusType;
					break;
				case 1:
					Bonus2Type = bonusType;
					break;
				case 2:
					Bonus3Type = bonusType;
					break;
				case 3:
					Bonus4Type = bonusType;
					break;
				case 4:
					Bonus5Type = bonusType;
					break;
				case 5:
					Bonus6Type = bonusType;
					break;
				case 6:
					Bonus7Type = bonusType;
					break;
				case 7:
					Bonus8Type = bonusType;
					break;
				case 8:
					Bonus9Type = bonusType;
					break;
				case 9:
					Bonus10Type = bonusType;
					break;
				case 10:
					SpellID = bonusType;
					break;
				case 11:
					SpellID1 = bonusType;
					break;
				case 12:
					ProcSpellID = bonusType;
					break;
				case 13:
					ProcSpellID1 = bonusType;
					break;
			}
		}
		#endregion

		public double GetTotalUtility()
			{
				double totalUti = 0;

				//based off of eProperty
				//1-8 == stats = *.6667
				//9 == power cap = *2
				//10 == maxHP =  *.25
				//11-19 == resists = *2
				//20-115 == skill = *5
				//163 == all magic = *5
				//164 == all melee = *5
				//167 == all dual weild = *5
				//168 == all archery = *5
				if (Bonus1Type != 0 &&
					Bonus1 != 0)
				{
					if (Bonus1Type < 9 || Bonus1Type == 156)
					{
						totalUti += Bonus1 * .6667;
					}
					else if (Bonus1Type == 9)
					{
						totalUti += Bonus1;
					}
					else if (Bonus1Type == 10)
					{
						totalUti += Bonus1 * .25;
					}
					else if (Bonus1Type < 20)
					{
						totalUti += Bonus1 * 2;
					}
					else if (Bonus1Type < 115)
					{
						totalUti += Bonus1 * 5;
					}
					else if (Bonus1Type == 163
					|| Bonus1Type == 164
					|| Bonus1Type == 167
					|| Bonus1Type == 168
					|| Bonus1Type == 213)
					{
						totalUti += Bonus1 * 5;
					}
				}

				if (Bonus2Type != 0 &&
					Bonus2 != 0)
				{
					if (Bonus2Type < 9 || Bonus2Type == 156)
					{
						totalUti += Bonus2 * .6667;
					}
					else if (Bonus2Type == 9)
					{
						totalUti += Bonus2;
					}
					else if (Bonus2Type == 10)
					{
						totalUti += Bonus2 * .25;
					}
					else if (Bonus2Type < 20)
					{
						totalUti += Bonus2 * 2;
					}
					else if (Bonus2Type < 115)
					{
						totalUti += Bonus2 * 5;
					}
					else if (Bonus2Type == 163
					|| Bonus2Type == 164
					|| Bonus2Type == 167
					|| Bonus2Type == 168
					|| Bonus2Type == 213)
					{
						totalUti += Bonus2 * 5;
					}
				}

				if (Bonus3Type != 0 &&
					Bonus3 != 0)
				{
					if (Bonus3Type < 9 || Bonus3Type == 156)
					{
						totalUti += Bonus3 * .6667;
					}
					else if (Bonus3Type == 9)
					{
						totalUti += Bonus3;
					}
					else if (Bonus3Type == 10)
					{
						totalUti += Bonus3 * .25;
					}
					else if (Bonus3Type < 20)
					{
						totalUti += Bonus3 * 2;
					}
					else if (Bonus3Type < 115)
					{
						totalUti += Bonus3 * 5;
					}
					else if (Bonus3Type == 163
					|| Bonus3Type == 164
					|| Bonus3Type == 167
					|| Bonus3Type == 168
					|| Bonus3Type == 213)
					{
						totalUti += Bonus3 * 5;
					}
				}

				if (Bonus4Type != 0 &&
					Bonus4 != 0)
				{
					if (Bonus4Type < 9 || Bonus4Type == 156)
					{
						totalUti += Bonus4 * .6667;
					}
					else if (Bonus4Type == 9)
					{
						totalUti += Bonus4;
					}
					else if (Bonus4Type == 10)
					{
						totalUti += Bonus4 * .25;
					}
					else if (Bonus4Type < 20)
					{
						totalUti += Bonus4 * 2;
					}
					else if (Bonus4Type < 115)
					{
						totalUti += Bonus4 * 5;
					}
					else if (Bonus4Type == 163
					|| Bonus4Type == 164
					|| Bonus4Type == 167
					|| Bonus4Type == 168
					|| Bonus4Type == 213)
					{
						totalUti += Bonus4 * 5;
					}
				}

				if (Bonus5Type != 0 &&
					Bonus5 != 0)
				{
					if (Bonus5Type < 9 || Bonus1Type == 156)
					{
						totalUti += Bonus5 * .6667;
					}
					else if (Bonus5Type == 9)
					{
						totalUti += Bonus5;
					}
					else if (Bonus5Type == 10)
					{
						totalUti += Bonus5 * .25;
					}
					else if (Bonus5Type < 20)
					{
						totalUti += Bonus5 * 2;
					}
					else if (Bonus5Type < 115)
					{
						totalUti += Bonus5 * 5;
					}
					else if (Bonus5Type == 163
					|| Bonus5Type == 164
					|| Bonus5Type == 167
					|| Bonus5Type == 168
					|| Bonus5Type == 213)
					{
						totalUti += Bonus5 * 5;
					}
				}

				if (Bonus6Type != 0 &&
					Bonus6 != 0)
				{
					if (Bonus6Type < 9 || Bonus1Type == 156)
					{
						totalUti += Bonus6 * .6667;
					}
					else if (Bonus6Type == 9)
					{
						totalUti += Bonus6;
					}
					else if (Bonus6Type == 10)
					{
						totalUti += Bonus6 * .25;
					}
					else if (Bonus6Type < 20)
					{
						totalUti += Bonus6 * 2;
					}
					else if (Bonus6Type < 115)
					{
						totalUti += Bonus6 * 5;
					}
					else if (Bonus6Type == 163
					|| Bonus6Type == 164
					|| Bonus6Type == 167
					|| Bonus6Type == 168
					|| Bonus6Type == 213)
					{
						totalUti += Bonus6 * 5;
					}
				}

				if (Bonus7Type != 0 &&
					Bonus7 != 0)
				{
					if (Bonus7Type < 9 || Bonus1Type == 156)
					{
						totalUti += Bonus7 * .6667;
					}
					else if (Bonus7Type == 9)
					{
						totalUti += Bonus7;
					}
					else if (Bonus7Type == 10)
					{
						totalUti += Bonus7 * .25;
					}
					else if (Bonus7Type < 20)
					{
						totalUti += Bonus7 * 2;
					}
					else if (Bonus7Type < 115)
					{
						totalUti += Bonus7 * 5;
					}
					else if (Bonus7Type == 163
					|| Bonus7Type == 164
					|| Bonus7Type == 167
					|| Bonus7Type == 168
					|| Bonus7Type == 213)
					{
						totalUti += Bonus7 * 5;
					}
				}
				if (Bonus8Type != 0 &&
					Bonus8 != 0)
				{
					if (Bonus8Type < 9 || Bonus1Type == 156)
					{
						totalUti += Bonus8 * .6667;
					}
					else if (Bonus8Type == 9)
					{
						totalUti += Bonus8;
					}
					else if (Bonus8Type == 10)
					{
						totalUti += Bonus8 * .25;
					}
					else if (Bonus8Type < 20)
					{
						totalUti += Bonus8 * 2;
					}
					else if (Bonus8Type < 115)
					{
						totalUti += Bonus8 * 5;
					}
					else if (Bonus8Type == 163
					|| Bonus8Type == 164
					|| Bonus8Type == 167
					|| Bonus8Type == 168
					|| Bonus8Type == 213)
					{
						totalUti += Bonus8 * 5;
					}
				}
				if (Bonus9Type != 0 &&
					Bonus9 != 0)
				{
					if (Bonus9Type < 9 || Bonus1Type == 156)
					{
						totalUti += Bonus9 * .6667;
					}
					else if (Bonus9Type == 9)
					{
						totalUti += Bonus9;
					}
					else if (Bonus9Type == 10)
					{
						totalUti += Bonus9 * .25;
					}
					else if (Bonus9Type < 20)
					{
						totalUti += Bonus9 * 2;
					}
					else if (Bonus9Type < 115)
					{
						totalUti += Bonus9 * 5;
					}
					else if (Bonus9Type == 163
					|| Bonus9Type == 164
					|| Bonus9Type == 167
					|| Bonus9Type == 168
					|| Bonus9Type == 213)
					{
						totalUti += Bonus9 * 5;
					}
				}
				if (Bonus10Type != 0 &&
					Bonus10 != 0)
				{
					if (Bonus10Type < 9 || Bonus1Type == 156)
					{
						totalUti += Bonus10 * .6667;
					}
					else if (Bonus10Type == 9)
					{
						totalUti += Bonus10;
					}
					else if (Bonus10Type == 10)
					{
						totalUti += Bonus10 * .25;
					}
					else if (Bonus10Type < 20)
					{
						totalUti += Bonus10 * 2;
					}
					else if (Bonus10Type < 115)
					{
						totalUti += Bonus10 * 5;
					}
					else if (Bonus10Type == 163
					|| Bonus10Type == 164
					|| Bonus10Type == 167
					|| Bonus10Type == 168
					|| Bonus10Type == 213)
					{
						totalUti += Bonus10 * 5;
					}
				}
				if (ExtraBonusType != 0 &&
					ExtraBonus != 0)
				{
					if (ExtraBonusType < 9 || Bonus1Type == 156)
					{
						totalUti += ExtraBonus * .6667;
					}
					else if (ExtraBonusType == 9)
					{
						totalUti += ExtraBonus;
					}
					else if (ExtraBonusType == 10)
					{
						totalUti += ExtraBonus * .25;
					}
					else if (ExtraBonusType < 20)
					{
						totalUti += ExtraBonus * 2;
					}
					else if (ExtraBonusType < 115)
					{
						totalUti += ExtraBonus * 5;
					}
					else if (ExtraBonusType == 163
					|| ExtraBonusType == 164
					|| ExtraBonusType == 167
					|| ExtraBonusType == 168
					|| ExtraBonusType == 213)
					{
						totalUti += ExtraBonus * 5;
					}
				}

				return totalUti;
			}


	}
}
