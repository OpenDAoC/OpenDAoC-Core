using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Metadata structure for storing item information
    /// </summary>
    public class ItemMetadata
    {
        public int OriginalQuality { get; set; }
        public int OriginalLevel { get; set; }
        public int CurrentQuality { get; set; }
        public int CurrentLevel { get; set; }
        public DateTime CraftedDate { get; set; }
        public DateTime? EnhancedDate { get; set; }
        public ItemMetadataAdditionalData AdditionalData { get; set; }

        public ItemMetadata()
        {
            AdditionalData = new ItemMetadataAdditionalData();
            CraftedDate = DateTime.UtcNow;
        }
    }

    public class ItemMetadataAdditionalData
    {
        [JsonPropertyName("enhancementAwardsSkillPoints")]
        public bool EnhancementAwardsSkillPoints { get; set; } = true;

        [JsonPropertyName("enhancementAwardsCompletionXp")]
        public bool EnhancementAwardsCompletionXp { get; set; } = true;

        [JsonPropertyName("completedEnhancementTypes")]
        public List<int> CompletedEnhancementTypes { get; set; } = new List<int>();

        [JsonPropertyName("baseEnhancementRewardsApplied")]
        public bool BaseEnhancementRewardsApplied { get; set; }

        [JsonPropertyName("awardedEnhancementSkillPoints")]
        public List<int> AwardedEnhancementSkillPoints { get; set; } = new List<int>();

        [JsonPropertyName("spellcraftEnhancementTier")]
        public int SpellcraftEnhancementTier { get; set; }

        [JsonPropertyName("spellcraftEnhancementSpellSlot")]
        public int? SpellcraftEnhancementSpellSlot { get; set; }

        [JsonPropertyName("spellcraftEnhancementPassive")]
        public string SpellcraftEnhancementPassive { get; set; } = string.Empty;

        [JsonPropertyName("spellcraftEnhancementStatSlot")]
        public int SpellcraftEnhancementStatSlot { get; set; }

        [JsonPropertyName("spellcraftEnhancementStatProperty")]
        public int SpellcraftEnhancementStatProperty { get; set; }

        [JsonPropertyName("spellcraftEnhancementStatValue")]
        public int SpellcraftEnhancementStatValue { get; set; }

        /// <summary>
        /// Awakening steps (0-3) each enhancement has already applied. Null on enhancements made before
        /// awakening steps were tracked: a Forge is seeded from its assessment progress on first use, and
        /// Spellcraft and Alchemy kept their effects at full strength from the start.
        /// </summary>
        [JsonPropertyName("forgeStepsApplied")]
        public int? ForgeStepsApplied { get; set; }

        [JsonPropertyName("spellcraftStepsApplied")]
        public int? SpellcraftStepsApplied { get; set; }

        [JsonPropertyName("alchemyStepsApplied")]
        public int? AlchemyStepsApplied { get; set; }

        /// <summary>The alchemy proc chosen when the item was enhanced, and its full-strength value.</summary>
        [JsonPropertyName("alchemyProcType")]
        public string AlchemyProcType { get; set; } = string.Empty;

        [JsonPropertyName("alchemyProcValue")]
        public int AlchemyProcValue { get; set; }

        /// <summary>
        /// The item's identity before its first enhancement. Every enhancement replaces the item with a new
        /// object, so the Spellcraft and Alchemy picks key on this instead, and stay the same after a Forge.
        /// </summary>
        [JsonPropertyName("infusionSeed")]
        public string InfusionSeed { get; set; } = string.Empty;

        [JsonPropertyName("darknessFallsMerchantDrop")]
        public bool DarknessFallsMerchantDrop { get; set; }

        [JsonPropertyName("darknessFallsMerchantLevelCap")]
        public int DarknessFallsMerchantLevelCap { get; set; }

        [JsonPropertyName("darknessFallsMerchantDropActivated")]
        public bool DarknessFallsMerchantDropActivated { get; set; }

        [JsonPropertyName("darknessFallsMerchantSealId")]
        public string DarknessFallsMerchantSealId { get; set; } = string.Empty;

        [JsonPropertyName("darknessFallsMerchantSourceItemId")]
        public string DarknessFallsMerchantSourceItemId { get; set; } = string.Empty;

        [JsonPropertyName("rareAmplificationProcChanceApplied")]
        public bool RareAmplificationProcChanceApplied { get; set; }

        [JsonPropertyName("rareAmplificationChargeBonusApplied")]
        public bool RareAmplificationChargeBonusApplied { get; set; }

        [JsonPropertyName("procAmplification")]
        public ItemAmplificationProgress ProcAmplification { get; set; } = new ItemAmplificationProgress();

        [JsonPropertyName("proc1Amplification")]
        public ItemAmplificationProgress Proc1Amplification { get; set; } = new ItemAmplificationProgress();

        [JsonPropertyName("chargeAmplification")]
        public ItemAmplificationProgress ChargeAmplification { get; set; } = new ItemAmplificationProgress();

        [JsonPropertyName("charge1Amplification")]
        public ItemAmplificationProgress Charge1Amplification { get; set; } = new ItemAmplificationProgress();

        /// <summary>
        /// How the item looked before its first skin or glow, so the look can be put back without
        /// touching anything else that has been done to it since. Written once, by the first visual
        /// change, and cleared by a restore. Null for an item whose look has never been changed.
        /// </summary>
        [JsonPropertyName("originalAppearance")]
        public ItemOriginalAppearance OriginalAppearance { get; set; }
    }

    /// <summary>
    /// The four fields a skin or glow pattern can change. AllowedClasses is among them because an
    /// extracted skin carries its source item's class lock onto whatever wears it.
    /// </summary>
    public class ItemOriginalAppearance
    {
        [JsonPropertyName("model")]
        public int Model { get; set; }

        [JsonPropertyName("extension")]
        public byte Extension { get; set; }

        [JsonPropertyName("effect")]
        public int Effect { get; set; }

        [JsonPropertyName("allowedClasses")]
        public string AllowedClasses { get; set; } = string.Empty;
    }

    public class ItemAmplificationProgress
    {
        [JsonPropertyName("spellType")]
        public string SpellType { get; set; } = string.Empty;

        [JsonPropertyName("isAoe")]
        public bool IsAoe { get; set; }

        [JsonPropertyName("baselineValue")]
        public double? BaselineValue { get; set; }

        [JsonPropertyName("commonContribution")]
        public double CommonContribution { get; set; }

        [JsonPropertyName("rareContribution")]
        public double RareContribution { get; set; }

        [JsonPropertyName("reforgeContribution")]
        public double ReforgeContribution { get; set; }
    }

    /// <summary>
    /// Database table for item data tracking
    /// </summary>
    [DataTable(TableName = "ItemData")]
    public class DbItemData : DataObject
    {
        private bool m_isCrafted;
        private string m_craftedBy;
        private string m_enhancedBy;
        private int m_baseEnhancementType;
        private bool m_hasAlchemyEnhancement;
        private bool m_hasSpellcraftEnhancement;
        private string m_alchemyEnhancedBy;
        private string m_spellcraftEnhancedBy;
        private long m_qualityAssessmentXP;
        private int m_qualityAssessmentLevel;
        private int m_qualityAssessmentSkillPoints;
        private bool m_qualityAssessmentCompleted;
        private string m_boughtInTown;
        private string m_craftedInTown;
        private bool m_deleted;
        private int m_itemLevelPreEnhancement;
        private ItemMetadata m_metadata;
        private string m_accountEnhancedBy;
        private string m_accountAlchemyEnhancedBy;
        private string m_accountSpellcraftEnhancedBy;
        private string m_accountCraftedBy;
        private long m_primingXP;
        private bool m_primed;
        private string m_primedBy;
        private string m_accountPrimedBy;
        private int m_extractionCount;

        /// <summary>
        /// Create a new DbItemData instance
        /// </summary>
        public DbItemData()
        {
            m_craftedBy = string.Empty;
            m_enhancedBy = string.Empty;
            m_baseEnhancementType = 0;
            m_hasAlchemyEnhancement = false;
            m_hasSpellcraftEnhancement = false;
            m_alchemyEnhancedBy = string.Empty;
            m_spellcraftEnhancedBy = string.Empty;
            m_qualityAssessmentXP = 0;
            m_qualityAssessmentLevel = 0;
            m_qualityAssessmentSkillPoints = 0;
            m_qualityAssessmentCompleted = false;
            m_boughtInTown = string.Empty;
            m_craftedInTown = string.Empty;
            m_deleted = false;
            m_itemLevelPreEnhancement = 0;
            m_metadata = new ItemMetadata();
            m_accountEnhancedBy = string.Empty;
            m_accountAlchemyEnhancedBy = string.Empty;
            m_accountSpellcraftEnhancedBy = string.Empty;
            m_accountCraftedBy = string.Empty;
            m_primingXP = 0;
            m_primed = false;
            m_primedBy = string.Empty;
            m_accountPrimedBy = string.Empty;
            m_extractionCount = 0;
        }


         [DataElement(AllowDbNull = true)]
        public bool IsCrafted
        {
            get { return m_isCrafted; }
            set
            {
                Dirty = true;
                m_isCrafted = value;
            }
        }

        /// <summary>
        /// The name of the player who crafted this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string CraftedBy
        {
            get { return m_craftedBy; }
            set
            {
                Dirty = true;
                m_craftedBy = value;
            }
        }

        /// <summary>
        /// The name of the player who enhanced this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string EnhancedBy
        {
            get { return m_enhancedBy; }
            set
            {
                Dirty = true;
                m_enhancedBy = value;
            }
        }

        [DataElement(AllowDbNull = true)]
        public int BaseEnhancementType
        {
            get { return m_baseEnhancementType; }
            set
            {
                Dirty = true;
                m_baseEnhancementType = value;
            }
        }

        [DataElement(AllowDbNull = true)]
        public bool HasAlchemyEnhancement
        {
            get { return m_hasAlchemyEnhancement; }
            set
            {
                Dirty = true;
                m_hasAlchemyEnhancement = value;
            }
        }

        [DataElement(AllowDbNull = true)]
        public bool HasSpellcraftEnhancement
        {
            get { return m_hasSpellcraftEnhancement; }
            set
            {
                Dirty = true;
                m_hasSpellcraftEnhancement = value;
            }
        }

        [DataElement(AllowDbNull = true)]
        public string AlchemyEnhancedBy
        {
            get { return m_alchemyEnhancedBy; }
            set
            {
                Dirty = true;
                m_alchemyEnhancedBy = value;
            }
        }

        [DataElement(AllowDbNull = true)]
        public string SpellcraftEnhancedBy
        {
            get { return m_spellcraftEnhancedBy; }
            set
            {
                Dirty = true;
                m_spellcraftEnhancedBy = value;
            }
        }

        /// <summary>
        /// The XP gained towards quality assessment crafting skill rewards
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public long QualityAssessmentXP
        {
            get { return m_qualityAssessmentXP; }
            set
            {
                Dirty = true;
                m_qualityAssessmentXP = value;
            }
        }

        /// <summary>
        /// Whether quality assessment has been completed for this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public bool QualityAssessmentCompleted
        {
            get { return m_qualityAssessmentCompleted; }
            set
            {
                Dirty = true;
                m_qualityAssessmentCompleted = value;
            }
        }

        /// <summary>
        /// The name of the town where this item was bought (if applicable)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string BoughtInTown
        {
            get { return m_boughtInTown; }
            set
            {
                Dirty = true;
                m_boughtInTown = value;
            }
        }

        /// <summary>
        /// The name of the town where this item was crafted (if applicable)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string CraftedInTown
        {
            get { return m_craftedInTown; }
            set
            {
                Dirty = true;
                m_craftedInTown = value;
            }
        }

        /// <summary>
        /// Whether this item has been deleted (sold or destroyed)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public bool Deleted
        {
            get { return m_deleted; }
            set
            {
                Dirty = true;
                m_deleted = value;
            }
        }

        /// <summary>
        /// The item level before enhancement was applied (for consistent calculations)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int ItemLevelPreEnhancement
        {
            get { return m_itemLevelPreEnhancement; }
            set
            {
                Dirty = true;
                m_itemLevelPreEnhancement = value;
            }
        }

        /// <summary>
        /// The account name of the player who primary enhanced this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AccountEnhancedBy
        {
            get { return m_accountEnhancedBy; }
            set
            {
                Dirty = true;
                m_accountEnhancedBy = value;
            }
        }

        [DataElement(AllowDbNull = true)]
        public string AccountAlchemyEnhancedBy
        {
            get { return m_accountAlchemyEnhancedBy; }
            set
            {
                Dirty = true;
                m_accountAlchemyEnhancedBy = value;
            }
        }

        [DataElement(AllowDbNull = true)]
        public string AccountSpellcraftEnhancedBy
        {
            get { return m_accountSpellcraftEnhancedBy; }
            set
            {
                Dirty = true;
                m_accountSpellcraftEnhancedBy = value;
            }
        }

        /// <summary>
        /// The account name of the player crafted this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AccountCraftedBy
        {
            get { return m_accountCraftedBy; }
            set
            {
                Dirty = true;
                m_accountCraftedBy = value;
            }
        }

        /// <summary>
        /// Progress towards priming this item for extraction, scaled by 100 the way
        /// <see cref="QualityAssessmentXP"/> is. Runs on its own track, so an item may be primed and
        /// under quality assessment at the same time.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public long PrimingXP
        {
            get { return m_primingXP; }
            set
            {
                Dirty = true;
                m_primingXP = value;
            }
        }

        /// <summary>
        /// Whether priming has been paid for and not yet consumed by an extraction.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public bool Primed
        {
            get { return m_primed; }
            set
            {
                Dirty = true;
                m_primed = value;
            }
        }

        /// <summary>
        /// The name of the player who started the current priming. Recorded for audit only; anyone
        /// holding the item may finish it.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string PrimedBy
        {
            get { return m_primedBy; }
            set
            {
                Dirty = true;
                m_primedBy = value;
            }
        }

        /// <summary>
        /// The account of the player who started the current priming.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AccountPrimedBy
        {
            get { return m_accountPrimedBy; }
            set
            {
                Dirty = true;
                m_accountPrimedBy = value;
            }
        }

        /// <summary>
        /// How many patterns have already been extracted from this item. Each one makes the next
        /// priming take proportionally longer.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int ExtractionCount
        {
            get { return m_extractionCount; }
            set
            {
                Dirty = true;
                m_extractionCount = value;
            }
        }

        /// <summary>
        /// Metadata containing quality, level, and other item information
        /// </summary>
        [DataElement(AllowDbNull = true, Json = true)]
        public ItemMetadata Metadata
        {
            get { return m_metadata ??= new ItemMetadata(); }
            set
            {
                Dirty = true;
                m_metadata = value ?? new ItemMetadata();
            }
        }

        /// <summary>
        /// Gets the metadata as an ItemMetadata object
        /// </summary>
        public ItemMetadata GetMetadata()
        {
            return Metadata;
        }

        /// <summary>
        /// Sets the metadata from an ItemMetadata object
        /// </summary>
        public void SetMetadata(ItemMetadata metadata)
        {
            Metadata = CloneMetadata(metadata);
        }

        private static ItemMetadata CloneMetadata(ItemMetadata metadata)
        {
            if (metadata == null)
                return new ItemMetadata();

            var clone = new ItemMetadata
            {
                OriginalQuality = metadata.OriginalQuality,
                OriginalLevel = metadata.OriginalLevel,
                CurrentQuality = metadata.CurrentQuality,
                CurrentLevel = metadata.CurrentLevel,
                CraftedDate = metadata.CraftedDate,
                EnhancedDate = metadata.EnhancedDate
            };

            clone.AdditionalData = CloneAdditionalData(metadata.AdditionalData);

            return clone;
        }

        private static ItemMetadataAdditionalData CloneAdditionalData(ItemMetadataAdditionalData additionalData)
        {
            if (additionalData == null)
                return new ItemMetadataAdditionalData();

            return new ItemMetadataAdditionalData
            {
                EnhancementAwardsSkillPoints = additionalData.EnhancementAwardsSkillPoints,
                EnhancementAwardsCompletionXp = additionalData.EnhancementAwardsCompletionXp,
                CompletedEnhancementTypes = new List<int>(additionalData.CompletedEnhancementTypes ?? new List<int>()),
                BaseEnhancementRewardsApplied = additionalData.BaseEnhancementRewardsApplied,
                AwardedEnhancementSkillPoints = new List<int>(additionalData.AwardedEnhancementSkillPoints ?? new List<int>()),
                SpellcraftEnhancementTier = additionalData.SpellcraftEnhancementTier,
                SpellcraftEnhancementSpellSlot = additionalData.SpellcraftEnhancementSpellSlot,
                SpellcraftEnhancementPassive = additionalData.SpellcraftEnhancementPassive ?? string.Empty,
                SpellcraftEnhancementStatSlot = additionalData.SpellcraftEnhancementStatSlot,
                SpellcraftEnhancementStatProperty = additionalData.SpellcraftEnhancementStatProperty,
                SpellcraftEnhancementStatValue = additionalData.SpellcraftEnhancementStatValue,
                ForgeStepsApplied = additionalData.ForgeStepsApplied,
                SpellcraftStepsApplied = additionalData.SpellcraftStepsApplied,
                AlchemyStepsApplied = additionalData.AlchemyStepsApplied,
                AlchemyProcType = additionalData.AlchemyProcType ?? string.Empty,
                AlchemyProcValue = additionalData.AlchemyProcValue,
                InfusionSeed = additionalData.InfusionSeed ?? string.Empty,
                DarknessFallsMerchantDrop = additionalData.DarknessFallsMerchantDrop,
                DarknessFallsMerchantLevelCap = additionalData.DarknessFallsMerchantLevelCap,
                DarknessFallsMerchantDropActivated = additionalData.DarknessFallsMerchantDropActivated,
                DarknessFallsMerchantSealId = additionalData.DarknessFallsMerchantSealId ?? string.Empty,
                DarknessFallsMerchantSourceItemId = additionalData.DarknessFallsMerchantSourceItemId ?? string.Empty,
                RareAmplificationProcChanceApplied = additionalData.RareAmplificationProcChanceApplied,
                RareAmplificationChargeBonusApplied = additionalData.RareAmplificationChargeBonusApplied,
                ProcAmplification = CloneAmplificationProgress(additionalData.ProcAmplification),
                Proc1Amplification = CloneAmplificationProgress(additionalData.Proc1Amplification),
                ChargeAmplification = CloneAmplificationProgress(additionalData.ChargeAmplification),
                Charge1Amplification = CloneAmplificationProgress(additionalData.Charge1Amplification),
                OriginalAppearance = additionalData.OriginalAppearance == null
                    ? null
                    : new ItemOriginalAppearance
                    {
                        Model = additionalData.OriginalAppearance.Model,
                        Extension = additionalData.OriginalAppearance.Extension,
                        Effect = additionalData.OriginalAppearance.Effect,
                        AllowedClasses = additionalData.OriginalAppearance.AllowedClasses
                    }
            };
        }

        private static ItemAmplificationProgress CloneAmplificationProgress(ItemAmplificationProgress progress)
        {
            if (progress == null)
                return new ItemAmplificationProgress();

            return new ItemAmplificationProgress
            {
                SpellType = progress.SpellType ?? string.Empty,
                IsAoe = progress.IsAoe,
                BaselineValue = progress.BaselineValue,
                CommonContribution = progress.CommonContribution,
                RareContribution = progress.RareContribution,
                ReforgeContribution = progress.ReforgeContribution
            };
        }
    }
}
