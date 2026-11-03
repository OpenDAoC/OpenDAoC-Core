using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Services;

namespace DOL.GS
{
    /// <summary>
    /// What a player wants out of a primed item.
    /// </summary>
    public enum EExtractionKind
    {
        None = 0,
        Skin = 1,
        Glow = 2
    }

    /// <summary>
    /// Item extraction: priming an item at a keep, feeding it experience the way quality assessment
    /// is fed, and cutting the item's model or its glow out into a pattern anyone can trade and use.
    ///
    /// Priming runs on its own track from quality assessment, so an item may be under both at once,
    /// and the state lives on <see cref="DbItemData"/> rather than on the player, which is what lets
    /// a primed item change hands. The source item is never consumed: an extraction clears the
    /// priming and the item can be primed again, each round costing proportionally more experience.
    /// </summary>
    public static class ItemExtractionService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>Frontier resources of each realm a priming costs.</summary>
        public const int PrimingResourceCost = 1;

        /// <summary>Frontier resources of each realm an extraction costs.</summary>
        public const int ExtractionResourceCost = 5;

        /// <summary>Tradeskill needed in the craft that makes the item being worked on.</summary>
        public const int RequiredCraftingSkill = 1000;

        /// <summary>
        /// Charge a first priming takes, for an item of any level. A point is what one kill of even
        /// con is worth, so this is 200 yellow cons of work; a player kill pays 5.
        /// </summary>
        public const int PrimingBasePoints = 200;

        private const string PatternPackageId = "BTPatterns";
        private const string ExtractedSkinClassType = "DOL.GS.BlackthornPattern_ExtractedSkin";
        private const int PatternPrice = 10000;

        /// <summary>The icon every pattern in the game shares, so an Essence reads as a pattern.</summary>
        private const int PatternIconModel = 498;
        private const int PatternLevel = 55;

        #region Eligibility

        /// <summary>
        /// The craft whose skill governs this item's appearance, or <see cref="eCraftingSkill.NoCrafting"/>
        /// for an item no craft makes. Jewellery falls in the latter group and cannot be worked on
        /// at all, which is why this is the first gate every other check is built on.
        /// </summary>
        public static eCraftingSkill GetGoverningCraft(DbInventoryItem item)
        {
            if (item == null)
                return eCraftingSkill.NoCrafting;

            // A cloak is a Magical item, the same object type as jewellery, so nothing but the slot
            // says a tailor made it.
            if (item.Object_Type == (int) eObjectType.Magical)
                return item.Item_Type == (int) eInventorySlot.Cloak ? eCraftingSkill.Tailoring : eCraftingSkill.NoCrafting;

            eCraftingSkill skill = CraftingMgr.GetCraftingSkill(item.Object_Type);

            return skill switch
            {
                eCraftingSkill.ArmorCrafting or eCraftingSkill.Tailoring or eCraftingSkill.WeaponCrafting or eCraftingSkill.Fletching => skill,
                _ => eCraftingSkill.NoCrafting
            };
        }

        /// <summary>
        /// The crafts that can cut a glow out. A glow is enchantment rather than construction, so it
        /// answers to these whatever made the item it sits on, and either one at
        /// <see cref="RequiredCraftingSkill"/> opens it.
        /// </summary>
        private static readonly eCraftingSkill[] GlowCrafts = { eCraftingSkill.SpellCrafting, eCraftingSkill.Alchemy };

        /// <summary>Whether the item is the sort of thing extraction works on at all.</summary>
        public static bool IsExtractableItem(DbInventoryItem item)
        {
            if (item == null || PatternInventoryHelper.IsPatternItem(item))
                return false;

            if (item.Item_Type < (int) eInventorySlot.MinEquipable || item.Item_Type > (int) eInventorySlot.MaxEquipable)
                return false;

            return GetGoverningCraft(item) != eCraftingSkill.NoCrafting;
        }

        /// <summary>
        /// Whether the player holds the extraction bonus, which covers both kinds, so priming and
        /// either extraction ask the same question.
        /// </summary>
        public static bool HasExtractionBonus(GamePlayer player)
        {
            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.SkinGlowExtraction, value: out _);
        }

        /// <summary>
        /// Whether the player is somewhere extractions may be done, resolved once. Finding the
        /// nearest keep walks the region's keeps, and the extraction window asks about every item
        /// the player is carrying, so the answer is worked out once per request and carried.
        /// </summary>
        public readonly struct KeepState
        {
            private KeepState(bool atKeep, string failureReason)
            {
                AtKeep = atKeep;
                FailureReason = failureReason;
            }

            public bool AtKeep { get; }
            public string FailureReason { get; }

            public static KeepState Resolve(GamePlayer player)
            {
                bool atKeep = IsAtWorkableKeep(player, out string failureReason);
                return new KeepState(atKeep, failureReason);
            }
        }

        /// <summary>
        /// Both steps happen at a keep, under the same conditions the keep reforge works under.
        /// </summary>
        public static bool IsAtWorkableKeep(GamePlayer player, out string failureReason)
        {
            failureReason = null;
            AbstractGameKeep keep = KeepReforgeService.GetNearbyFriendlyKeep(player);

            if (keep == null)
            {
                failureReason = "You must be at a keep held by your realm to do this.";
                return false;
            }

            if (!ExposedKeepService.Instance.IsExposed(keep, player.Realm))
            {
                failureReason = $"{keep.Name} is not Exposed. You cannot work on extractions here.";
                return false;
            }

            return true;
        }

        private static bool MeetsSkinCraftRequirement(GamePlayer player, DbInventoryItem item, out string failureReason)
        {
            failureReason = null;
            eCraftingSkill craft = GetGoverningCraft(item);

            if (craft == eCraftingSkill.NoCrafting)
            {
                failureReason = "This kind of item cannot be primed.";
                return false;
            }

            if (player.GetCraftingSkillValue(craft) < RequiredCraftingSkill)
            {
                failureReason = $"You need {RequiredCraftingSkill} {GetCraftName(craft)} to work on this item's appearance.";
                return false;
            }

            return true;
        }

        private static bool MeetsGlowCraftRequirement(GamePlayer player, out string failureReason)
        {
            failureReason = null;

            for (int index = 0; index < GlowCrafts.Length; index++)
            {
                if (player.GetCraftingSkillValue(GlowCrafts[index]) >= RequiredCraftingSkill)
                    return true;
            }

            failureReason = $"You need {RequiredCraftingSkill} {GetCraftName(GlowCrafts[0])} or {GetCraftName(GlowCrafts[1])} to work on a glow.";
            return false;
        }

        /// <summary>
        /// Whether the player could extract anything at all from this item once it is primed. The
        /// kind is chosen after priming, so either way in opens it and the extraction itself asks
        /// for the craft the kind being cut answers to.
        /// </summary>
        private static bool MeetsAnyExtractionCraftRequirement(GamePlayer player, DbInventoryItem item, out string failureReason)
        {
            if (MeetsSkinCraftRequirement(player, item, out failureReason))
                return true;

            if (HasExtractableGlow(item) && MeetsGlowCraftRequirement(player, out _))
            {
                failureReason = null;
                return true;
            }

            return false;
        }

        private static string GetCraftName(eCraftingSkill craft)
        {
            return CraftingMgr.getSkillbyEnum(craft)?.Name ?? craft.ToString();
        }

        #endregion

        #region Priming

        /// <summary>
        /// Experience a priming takes. Each extraction already cut from the item multiplies it, so a
        /// second pattern off the same item costs twice the play time of the first.
        /// </summary>
        public static int GetPrimingPointsNeeded(DbInventoryItem item)
        {
            return GetPrimingBasePoints(item) * ((item?.ItemData?.ExtractionCount ?? 0) + 1);
        }

        /// <summary>
        /// What a first priming of this item costs, before the multiplier for extractions already
        /// taken. Extraction keeps its own figure rather than borrowing quality assessment's level
        /// bands: the cost of a pattern is the same whatever the item is worth, because what is
        /// being cut out is its appearance, which a level 20 item has as much of as a level 50 one.
        /// </summary>
        public static int GetPrimingBasePoints(DbInventoryItem item)
        {
            return item == null ? 0 : PrimingBasePoints;
        }

        public static bool IsPrimed(DbInventoryItem item)
        {
            return item?.ItemData?.Primed == true;
        }

        public static bool IsPrimingComplete(DbInventoryItem item)
        {
            return IsPrimed(item) && GetPrimingProgress(item) >= GetPrimingPointsNeeded(item);
        }

        /// <summary>Priming progress in whole points, as the player sees it.</summary>
        public static double GetPrimingProgress(DbInventoryItem item)
        {
            return (item?.ItemData?.PrimingXP ?? 0) / 100.0;
        }

        public static bool CanPrime(GamePlayer player, DbInventoryItem item, out string failureReason)
        {
            return CanPrime(player, item, KeepState.Resolve(player), out failureReason);
        }

        public static bool CanPrime(GamePlayer player, DbInventoryItem item, in KeepState keepState, out string failureReason)
        {
            failureReason = null;

            if (player == null || item == null)
            {
                failureReason = "Item not found.";
                return false;
            }

            if (QuestItemProtection.IsProtected(item))
            {
                failureReason = "Quest items cannot be modified for extraction.";
                return false;
            }

            if (!IsExtractableItem(item))
            {
                failureReason = "This item cannot be primed.";
                return false;
            }

            if (IsPrimed(item))
            {
                failureReason = "This item is already primed.";
                return false;
            }

            if (!HasExtractionBonus(player))
            {
                failureReason = "You do not have the realm standing to prime items.";
                return false;
            }

            if (!MeetsAnyExtractionCraftRequirement(player, item, out failureReason))
                return false;

            if (!keepState.AtKeep)
            {
                failureReason = keepState.FailureReason;
                return false;
            }

            if (!KeepReforgeService.HasFrontierResourceSet(player, PrimingResourceCost))
            {
                failureReason = $"Priming costs {PrimingResourceCost} of each frontier resource and {PrimingResourceCost} {KeepReforgeService.VeilDustName}.";
                return false;
            }

            return true;
        }

        public static bool TryPrime(GamePlayer player, DbInventoryItem item, out string failureReason)
        {
            if (!CanPrime(player, item, out failureReason))
                return false;

            if (!KeepReforgeService.TrySpendFrontierResourceSet(player, PrimingResourceCost))
            {
                failureReason = $"Priming costs {PrimingResourceCost} of each frontier resource and {PrimingResourceCost} {KeepReforgeService.VeilDustName}.";
                return false;
            }

            DbItemData itemData = ItemAppearanceService.EnsureItemData(item);
            itemData.Primed = true;
            itemData.PrimingXP = 0;
            itemData.PrimedBy = player.Name;
            itemData.AccountPrimedBy = player.AccountName;
            itemData.Dirty = true;

            player.Out.SendMessage($"You prime {item.Name} for extraction. Wear it in battle to charge it.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            AuditLogService.Record(player, AuditLogService.ItemPrimedForExtraction, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                item = AuditLogService.SnapshotItem(item),
                pointsNeeded = GetPrimingPointsNeeded(item),
                extractionCount = itemData.ExtractionCount,
            });

            return true;
        }

        #endregion

        #region Experience

        /// <summary>
        /// Feeds priming experience into every primed item the player is wearing. Called from the
        /// same kill paths quality assessment hangs off, and reuses its rules: nothing below con -2
        /// pays, and an item red or purple to the wearer does not charge.
        /// </summary>
        public static void HandleMobKill(BTPlayer player, GameLiving killedLiving)
        {
            if (player?.Inventory == null || killedLiving == null)
                return;

            if (player.GetConLevel(killedLiving) < -2)
                return;

            double xpValue = -1;

            foreach (DbInventoryItem item in player.Inventory.EquippedItems)
            {
                if (!IsChargeable(item))
                    continue;

                if (ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(player.Level, item.Level)) >= ConColor.Red)
                    continue;

                if (xpValue < 0)
                    xpValue = QualityAssessmentService.CalculateQualityAssessmentXP(player, killedLiving);

                AddPrimingXP(player, item, xpValue);
            }
        }

        /// <summary>
        /// Charges every primed item the player is wearing by a flat amount, skipping the con checks
        /// a kill goes through. This is what <c>/player xp</c> feeds, the same way it feeds quality
        /// assessment, so a full amount here is worth far more than a kill's share: 120 fully primes
        /// a level 50 item on its first round.
        /// </summary>
        public static void TestPrimingXPDirectly(BTPlayer player, double xpValue)
        {
            if (player?.Inventory == null)
                return;

            foreach (DbInventoryItem item in player.Inventory.EquippedItems)
            {
                if (IsChargeable(item))
                    AddPrimingXP(player, item, xpValue);
            }
        }

        /// <summary>An item that is primed and not yet fully charged.</summary>
        private static bool IsChargeable(DbInventoryItem item)
        {
            return item?.ItemData != null
                && item.ItemData.Primed
                && item.ItemData.PrimingXP < GetPrimingPointsNeeded(item) * 100L;
        }

        private static void AddPrimingXP(GamePlayer player, DbInventoryItem item, double xpValue)
        {
            long pointsNeeded = GetPrimingPointsNeeded(item) * 100L;
            item.ItemData.PrimingXP = Math.Min(pointsNeeded, item.ItemData.PrimingXP + (long) (xpValue * 100));
            item.ItemData.Dirty = true;

            // Callers only charge an item that was unfinished, so crossing the line here is the one
            // tick that completes it.
            if (item.ItemData.PrimingXP >= pointsNeeded)
            {
                player.Out.SendMessage($"{item.Name} is fully primed and ready for extraction at a keep.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }

        #endregion

        #region Extraction

        /// <summary>The appearance an extraction would capture, or 0 when there is nothing to take.</summary>
        public static int GetCapturedModel(DbInventoryItem item)
        {
            return item?.Model ?? 0;
        }

        /// <summary>The glow an extraction would capture, or 0 when the item does not glow.</summary>
        public static int GetCapturedGlow(DbInventoryItem item)
        {
            return item?.Effect ?? 0;
        }

        /// <summary>Whether the item carries a glow a pattern can be cut from.</summary>
        private static bool HasExtractableGlow(DbInventoryItem item)
        {
            int glow = GetCapturedGlow(item);
            return glow > 0 && GlowPatternCatalog.FindPatternForGlow(glow) != null;
        }

        public static bool CanExtract(GamePlayer player, DbInventoryItem item, EExtractionKind kind, out string failureReason)
        {
            return CanExtract(player, item, kind, KeepState.Resolve(player), out failureReason);
        }

        public static bool CanExtract(GamePlayer player, DbInventoryItem item, EExtractionKind kind, in KeepState keepState, out string failureReason)
        {
            failureReason = null;

            if (player == null || item == null)
            {
                failureReason = "Item not found.";
                return false;
            }

            if (QuestItemProtection.IsProtected(item))
            {
                failureReason = "Quest items cannot be modified for extraction.";
                return false;
            }

            if (kind is EExtractionKind.None)
            {
                failureReason = "Choose a glow or a skin to extract.";
                return false;
            }

            if (!IsExtractableItem(item))
            {
                failureReason = "This item cannot be extracted from.";
                return false;
            }

            if (!IsPrimed(item))
            {
                failureReason = "This item is not primed.";
                return false;
            }

            if (!IsPrimingComplete(item))
            {
                failureReason = "This item is not fully primed yet.";
                return false;
            }

            if (!HasExtractionBonus(player))
            {
                failureReason = "You do not have the Skin and Glow Extraction realm standing bonus.";
                return false;
            }

            if (kind is EExtractionKind.Glow)
            {
                if (GetCapturedGlow(item) <= 0)
                {
                    failureReason = "This item has no glow to extract.";
                    return false;
                }

                if (GlowPatternCatalog.FindPatternForGlow(GetCapturedGlow(item)) == null)
                {
                    failureReason = "This glow cannot be captured in a pattern.";
                    return false;
                }

                if (!MeetsGlowCraftRequirement(player, out failureReason))
                    return false;
            }
            else
            {
                if (GetCapturedModel(item) <= 0)
                {
                    failureReason = "This item has no appearance to extract.";
                    return false;
                }

                if (!MeetsSkinCraftRequirement(player, item, out failureReason))
                    return false;
            }

            if (!keepState.AtKeep)
            {
                failureReason = keepState.FailureReason;
                return false;
            }

            if (!KeepReforgeService.HasFrontierResourceSet(player, ExtractionResourceCost))
            {
                failureReason = $"Extraction costs {ExtractionResourceCost} of each frontier resource and {ExtractionResourceCost} {KeepReforgeService.VeilDustName}.";
                return false;
            }

            if (player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == eInventorySlot.Invalid)
            {
                failureReason = "You need an empty backpack slot for the pattern.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Cuts the pattern, spends the resources and clears the priming. The source item survives
        /// untouched other than its priming state.
        /// </summary>
        public static bool TryExtract(GamePlayer player, DbInventoryItem item, EExtractionKind kind, out DbInventoryItem pattern, out string failureReason)
        {
            pattern = null;

            if (!CanExtract(player, item, kind, out failureReason))
                return false;

            // Build and hand over the pattern before the resources are spent, so a failure at any
            // point leaves the player holding what they started with rather than short of both.
            pattern = kind is EExtractionKind.Glow
                ? CreateGlowPattern(GetCapturedGlow(item))
                : CreateSkinPattern(item);

            if (pattern == null)
            {
                failureReason = "The extraction failed.";
                return false;
            }

            if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, pattern))
            {
                DiscardPattern(pattern);
                failureReason = "You need an empty backpack slot for the pattern.";
                pattern = null;
                return false;
            }

            if (!KeepReforgeService.TrySpendFrontierResourceSet(player, ExtractionResourceCost))
            {
                player.Inventory.RemoveItem(pattern);
                DiscardPattern(pattern);
                failureReason = $"Extraction costs {ExtractionResourceCost} of each frontier resource and {ExtractionResourceCost} {KeepReforgeService.VeilDustName}.";
                pattern = null;
                return false;
            }

            DbItemData itemData = ItemAppearanceService.EnsureItemData(item);
            itemData.Primed = false;
            itemData.PrimingXP = 0;
            itemData.PrimedBy = string.Empty;
            itemData.AccountPrimedBy = string.Empty;
            itemData.ExtractionCount++;
            itemData.Dirty = true;

            player.Out.SendMessage($"You extract {pattern.Name} from {item.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.SaveIntoDatabase();

            AuditLogService.Record(player, AuditLogService.PatternExtractedFromItem, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                item = AuditLogService.SnapshotItem(item),
                pattern = AuditLogService.SnapshotItem(pattern),
                kind = kind.ToString(),
                extractionCount = itemData.ExtractionCount,
            });

            return true;
        }

        /// <summary>
        /// A glow extraction hands over the existing pattern that already carries that glow, rather
        /// than minting a new item that would do the same job under a different name.
        /// </summary>
        private static DbInventoryItem CreateGlowPattern(int glowId)
        {
            DbItemTemplate template = GlowPatternCatalog.FindPatternForGlow(glowId);
            return template == null ? null : GameInventoryItem.Create(template);
        }

        /// <summary>
        /// A skin extraction has no existing item to hand over: every stock skin pattern unlocks a
        /// slice of the reskin vendor's catalog rather than one appearance, and most item models are
        /// not in that catalog at all. So the captured model becomes a unique pattern of its own,
        /// carrying the source item's realm and class restrictions with it.
        /// </summary>
        private static DbInventoryItem CreateSkinPattern(DbInventoryItem sourceItem)
        {
            DbItemUnique unique = new()
            {
                Name = BlackthornPattern_ExtractedSkin.NamePrefix + sourceItem.Name,
                Model = PatternIconModel,
                Emblem = sourceItem.Model,
                Object_Type = sourceItem.Object_Type,
                Item_Type = NormalizeSlot(sourceItem),
                Type_Damage = sourceItem.Type_Damage,
                Realm = sourceItem.Realm,
                // "0" is how the item database spells "anyone"; the pattern spells it as no list.
                AllowedClasses = string.Join(";", BlackthornPattern_ExtractedSkin.ParseAllowedClasses(sourceItem.AllowedClasses)),
                Extension = sourceItem.Extension,
                ClassType = ExtractedSkinClassType,
                PackageID = PatternPackageId,
                Description = $"The captured appearance of {sourceItem.Name}, ready to be worn by another item.",
                Level = PatternLevel,
                Price = PatternPrice,
                MaxCount = 1,
                PackSize = 1,
                IsDropable = true,
                IsPickable = true,
                IsTradable = true,
                Weight = 0,
            };

            GameServer.Database.AddObject(unique);
            return GameInventoryItem.Create(unique);
        }

        /// <summary>
        /// Drops a minted pattern's own template row when the extraction it was cut for did not go
        /// through. A glow pattern hands over a shared template and so has nothing to drop, and
        /// removing the item from the inventory only deletes the inventory row, never the template.
        /// </summary>
        private static void DiscardPattern(DbInventoryItem pattern)
        {
            if (pattern.Template is DbItemUnique unique)
                GameServer.Database.DeleteObject(unique);
        }

        /// <summary>
        /// Which slot the pattern claims to be for. One handed weapons are all recorded as right
        /// hand, the way the reskin catalog records them, so a left hand weapon's appearance is not
        /// stranded; everything else keeps the slot it came from.
        /// </summary>
        private static int NormalizeSlot(DbInventoryItem item)
        {
            bool isWeapon = item.Object_Type is >= (int) eObjectType._FirstWeapon and <= (int) eObjectType._LastWeapon;
            bool isShield = item.Object_Type == (int) eObjectType.Shield;

            if (isWeapon && !isShield && item.Item_Type == (int) eInventorySlot.LeftHandWeapon)
                return (int) eInventorySlot.RightHandWeapon;

            return item.Item_Type;
        }

        #endregion
    }

    /// <summary>
    /// Maps a glow effect id back to the glow pattern that can apply it. Every pattern covers a
    /// family of effects — one theme rendered for each weapon class — so the lookup is built once
    /// from the same table the effect NPC applies glows from, and the whole 1 to 94 range is covered.
    /// </summary>
    public static class GlowPatternCatalog
    {
        private static readonly object BuildLock = new();
        private static volatile Dictionary<int, DbItemTemplate> PatternByGlowId;

        /// <summary>
        /// The pattern that carries this glow, preferring the one the glow is the headline effect of
        /// and otherwise the most specific family containing it. Null when no pattern covers it.
        /// </summary>
        public static DbItemTemplate FindPatternForGlow(int glowId)
        {
            if (glowId <= 0)
                return null;

            return EnsureBuilt().TryGetValue(glowId, out DbItemTemplate template) ? template : null;
        }

        /// <summary>Rebuilds the lookup, for tests and for a live item template reload.</summary>
        public static void Invalidate()
        {
            lock (BuildLock)
            {
                PatternByGlowId = null;
            }
        }

        /// <summary>
        /// The lookup, built on first use. Returned rather than read back off the field, so an
        /// <see cref="Invalidate"/> racing a caller leaves that caller on the map it already had.
        /// </summary>
        private static Dictionary<int, DbItemTemplate> EnsureBuilt()
        {
            Dictionary<int, DbItemTemplate> built = PatternByGlowId;

            if (built != null)
                return built;

            lock (BuildLock)
            {
                if (PatternByGlowId != null)
                    return PatternByGlowId;

                Dictionary<int, DbItemTemplate> byGlowId = new();
                Dictionary<int, int> familySizeByGlowId = new();
                EffectNPC glowSource = new();

                foreach (DbItemTemplate template in GameServer.Database.SelectObjects<DbItemTemplate>(
                    DB.Column("PackageID").IsEqualTo("BTPatterns").And(DB.Column("ClassType").IsEqualTo("DOL.GS.BlackthornPattern_Glow"))))
                {
                    if (template?.Name == null)
                        continue;

                    if (!glowSource.PatternDictionary.TryGetValue(template.Name.ToLowerInvariant(), out int[] glowIds))
                    {
                        // A pattern the effect NPC has no family for can still apply its own headline
                        // glow, so it is worth exactly that one effect here.
                        glowIds = template.SpellID > 0 ? new[] { template.SpellID } : Array.Empty<int>();
                    }

                    foreach (int glowId in glowIds)
                    {
                        if (glowId <= 0)
                            continue;

                        // The headline glow wins outright; otherwise the narrowest family does, so a
                        // capture yields the pattern that is closest to the effect taken.
                        bool isHeadline = template.SpellID == glowId;
                        if (byGlowId.TryGetValue(glowId, out DbItemTemplate existing))
                        {
                            bool existingIsHeadline = existing.SpellID == glowId;
                            if (existingIsHeadline || (!isHeadline && familySizeByGlowId[glowId] <= glowIds.Length))
                                continue;
                        }

                        byGlowId[glowId] = template;
                        familySizeByGlowId[glowId] = glowIds.Length;
                    }
                }

                PatternByGlowId = byGlowId;
                return byGlowId;
            }
        }
    }
}
