using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using DOL.GS.Services;

namespace DOL.GS
{
    public sealed class KeepAppearanceDepositDto
    {
        public int depositId { get; set; }
        public int kind { get; set; }
        public string name { get; set; }
        public int model { get; set; }
    }

    public sealed class KeepAppearancePatternDto
    {
        public string objectId { get; set; }
        public int kind { get; set; }
        public string name { get; set; }
        public int model { get; set; }
    }

    public sealed class KeepAppearanceSkinOptionDto
    {
        public int depositId { get; set; }
        public string name { get; set; }
        public int model { get; set; }
        public bool canApply { get; set; }
        public string failureReason { get; set; }
    }

    public sealed class KeepAppearanceGlowOptionDto
    {
        public int depositId { get; set; }
        public string name { get; set; }
        public List<PatternGlowOptionDto> glows { get; set; } = new();
    }

    public sealed class KeepAppearanceOptions
    {
        public bool success { get; set; }
        public string error { get; set; }
        public bool canApplySkin { get; set; }
        public string skinFailureReason { get; set; }
        public bool canApplyGlow { get; set; }
        public string glowFailureReason { get; set; }
        public List<KeepAppearanceSkinOptionDto> skins { get; set; } = new();
        public List<KeepAppearanceGlowOptionDto> glows { get; set; } = new();
    }

    /// <summary>
    /// The Extraction Crafter half of the keep reforge. An Extraction Crafter hands skin and glow
    /// patterns to a keep lord, building a repertoire for their account and realm at that keep,
    /// and may then put any look in it on an item reforging there. Deposits are never spent.
    ///
    /// Nobody puts a look on someone else's item without leave: the owner says whether they want a
    /// skin, a glow or both, and names the one character trusted to choose them. An owner who is an
    /// Extraction Crafter needs no leave from anyone and may apply from their own repertoire. Each
    /// kind goes on once per reforge and lands on the item when it is claimed.
    /// </summary>
    public static class KeepReforgeAppearanceService
    {
        /// <summary>Of each keep forge resource, Veil Dust included, that one application costs.</summary>
        public const int ApplicationResourceCost = 5;

        /// <summary>
        /// Serialises the writes this service makes to an order. Without it two applies arriving
        /// together would both pass the "not yet applied" check and both be charged, and a request
        /// could save over a look applied a moment earlier. The reforge's own writes, completion
        /// among them, do not take it, so each write here also re-reads the order just before
        /// saving to keep the window against those as small as it can be.
        /// </summary>
        private static readonly object OrderWriteLock = new();

        public static bool HasBonus(GamePlayer player)
        {
            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.ExtractionCrafter, value: out _);
        }

        /// <summary>What a pattern would add to a repertoire, or None for anything a keep lord does not take.</summary>
        public static EExtractionKind GetDepositKind(DbInventoryItem item)
        {
            return item switch
            {
                BlackthornPattern_ExtractedSkin => EExtractionKind.Skin,
                BlackthornPattern_Glow => EExtractionKind.Glow,
                _ => EExtractionKind.None
            };
        }

        #region Deposits

        public static bool TryDeposit(BTPlayer player, AbstractGameKeep keep, DbInventoryItem item, out string message)
        {
            message = null;
            EExtractionKind kind = GetDepositKind(item);

            if (player == null || kind is EExtractionKind.None)
            {
                message = "The keep lord only takes extracted skins and glow patterns for the forge.";
                return false;
            }

            if (QuestItemProtection.IsProtected(item))
            {
                message = "Quest items cannot be deposited into the keep forge.";
                return false;
            }

            if (keep == null || keep.Realm != player.Realm)
            {
                message = "Only a keep held by your realm will take patterns into its forge.";
                return false;
            }

            if (!HasBonus(player))
            {
                message = $"Only an {RealmStandingCatalog.GetBonusName(EStandingBonus.ExtractionCrafter)} may entrust patterns to a keep's forge.";
                return false;
            }

            if (string.IsNullOrEmpty(player.AccountName))
            {
                message = "Your account could not be found.";
                return false;
            }

            DBKeepAppearanceDeposit deposit = kind is EExtractionKind.Skin
                ? BuildSkinDeposit(item)
                : BuildGlowDeposit(item, out message);

            if (deposit == null)
                return false;

            deposit.AccountName = player.AccountName;
            deposit.Realm = (byte) player.Realm;
            deposit.KeepId = keep.KeepID;
            deposit.DepositedBy = player.Name;
            deposit.DepositedAt = DateTime.UtcNow;

            List<DBKeepAppearanceDeposit> existing = GetDeposits(player.AccountName, player.Realm, keep.KeepID);

            for (int index = 0; index < existing.Count; index++)
            {
                if (IsSameLook(existing[index], deposit))
                {
                    message = $"{keep.Name} already holds {deposit.Name} for you.";
                    return false;
                }
            }

            object itemSnapshot = AuditLogService.SnapshotItem(item);

            if (!player.Inventory.RemoveCountFromStack(item, 1))
            {
                message = "The pattern could not be taken from your pack.";
                return false;
            }

            GameServer.Database.AddObject(deposit);

            AuditLogService.Record(player, AuditLogService.KeepReforgeAppearanceDeposited, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                keepId = keep.KeepID,
                keepName = keep.Name,
                pattern = itemSnapshot,
                depositId = deposit.Id,
                kind = kind.ToString(),
            });

            message = $"{keep.Name} now holds {deposit.Name}. You may put it on any item reforging here.";
            return true;
        }

        private static DBKeepAppearanceDeposit BuildSkinDeposit(DbInventoryItem item)
        {
            BlackthornPattern_ExtractedSkin skin = (BlackthornPattern_ExtractedSkin) item;

            return new DBKeepAppearanceDeposit
            {
                Kind = (int) EExtractionKind.Skin,
                Name = skin.Name,
                Model = skin.CapturedModel,
                Extension = skin.CapturedExtension,
                ObjectType = skin.Object_Type,
                ItemType = skin.Item_Type,
                TypeDamage = skin.Type_Damage,
                PatternRealm = skin.Realm,
                AllowedClasses = skin.AllowedClasses ?? string.Empty,
                PatternTemplateId = string.Empty,
            };
        }

        private static DBKeepAppearanceDeposit BuildGlowDeposit(DbInventoryItem item, out string message)
        {
            message = null;

            if (!new EffectNPC().PatternDictionary.ContainsKey(item.Name?.ToLowerInvariant() ?? string.Empty))
            {
                message = $"{item.Name} carries no glows the forge can use.";
                return null;
            }

            return new DBKeepAppearanceDeposit
            {
                Kind = (int) EExtractionKind.Glow,
                Name = item.Name,
                PatternTemplateId = item.Id_nb,
                AllowedClasses = string.Empty,
            };
        }

        private static bool IsSameLook(DBKeepAppearanceDeposit left, DBKeepAppearanceDeposit right)
        {
            if (left.Kind != right.Kind)
                return false;

            if (left.Kind == (int) EExtractionKind.Glow)
                return string.Equals(left.PatternTemplateId, right.PatternTemplateId, StringComparison.OrdinalIgnoreCase);

            return left.Model == right.Model
                && left.Extension == right.Extension
                && left.ObjectType == right.ObjectType
                && left.ItemType == right.ItemType
                && left.TypeDamage == right.TypeDamage
                && left.PatternRealm == right.PatternRealm
                && string.Equals(left.AllowedClasses ?? string.Empty, right.AllowedClasses ?? string.Empty, StringComparison.Ordinal);
        }

        /// <summary>Everything the account has entrusted to the keep for that realm, whether or not it may use it now.</summary>
        public static List<DBKeepAppearanceDeposit> GetDeposits(string accountName, eRealm realm, int keepId)
        {
            if (string.IsNullOrEmpty(accountName) || keepId <= 0)
                return new List<DBKeepAppearanceDeposit>();

            return new List<DBKeepAppearanceDeposit>(GameServer.Database.SelectObjects<DBKeepAppearanceDeposit>(
                DB.Column(nameof(DBKeepAppearanceDeposit.AccountName)).IsEqualTo(accountName)
                    .And(DB.Column(nameof(DBKeepAppearanceDeposit.KeepId)).IsEqualTo(keepId))
                    .And(DB.Column(nameof(DBKeepAppearanceDeposit.Realm)).IsEqualTo((byte) realm))));
        }

        public static List<KeepAppearanceDepositDto> GetRepertoire(GamePlayer player, AbstractGameKeep keep)
        {
            List<KeepAppearanceDepositDto> repertoire = new();

            if (player == null || keep == null)
                return repertoire;

            foreach (DBKeepAppearanceDeposit deposit in GetDeposits(player.AccountName, player.Realm, keep.KeepID))
            {
                repertoire.Add(new KeepAppearanceDepositDto
                {
                    depositId = deposit.Id,
                    kind = deposit.Kind,
                    name = deposit.Name,
                    model = deposit.Model,
                });
            }

            return repertoire;
        }

        /// <summary>The patterns in the player's pack a keep lord would take into the repertoire.</summary>
        public static List<KeepAppearancePatternDto> GetDepositablePatterns(GamePlayer player)
        {
            List<KeepAppearancePatternDto> patterns = new();

            if (player?.Inventory == null || !HasBonus(player))
                return patterns;

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                EExtractionKind kind = GetDepositKind(item);

                if (kind is EExtractionKind.None)
                    continue;

                patterns.Add(new KeepAppearancePatternDto
                {
                    objectId = item.ObjectId,
                    kind = (int) kind,
                    name = item.Name,
                    model = item is BlackthornPattern_ExtractedSkin skin ? skin.CapturedModel : item.Model,
                });
            }

            return patterns;
        }

        public static DbInventoryItem FindBackpackPattern(GamePlayer player, string objectId)
        {
            if (player?.Inventory == null || string.IsNullOrEmpty(objectId))
                return null;

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item?.ObjectId == objectId)
                    return item;
            }

            return null;
        }

        #endregion

        #region Leave to apply

        /// <summary>
        /// Whether the owner has given leave for this look to be applied by this player. An owner
        /// never needs leave; anyone else needs the owner to have asked for the kind and named a
        /// character of their account.
        /// </summary>
        internal static bool HasOwnerConsent(bool isOwner, bool kindRequested, bool isDesignatedApplier)
        {
            return isOwner || (kindRequested && isDesignatedApplier);
        }

        /// <summary>A look can go on while the item sits in the forge and before the reforge completes.</summary>
        internal static bool IsApplicableStatus(KeepReforgeOrderStatus status)
        {
            return status is KeepReforgeOrderStatus.ReadyForCrafter
                or KeepReforgeOrderStatus.Initiating
                or KeepReforgeOrderStatus.InProgress;
        }

        /// <summary>The owner may change what they ask for until the reforge completes.</summary>
        internal static bool IsRequestEditableStatus(KeepReforgeOrderStatus status)
        {
            return status is KeepReforgeOrderStatus.AwaitingMaterials || IsApplicableStatus(status);
        }

        public static bool IsApplied(DbKeepReforgeOrder order, EExtractionKind kind)
        {
            return kind is EExtractionKind.Skin ? order.AppliedSkinModel > 0 : order.AppliedGlowEffect > 0;
        }

        private static bool IsRequested(DbKeepReforgeOrder order, EExtractionKind kind)
        {
            return kind is EExtractionKind.Skin ? order.WantsSkin : order.WantsGlow;
        }

        /// <summary>
        /// The rules that do not depend on where the player stands or what they carry, cheap enough
        /// to ask of every order in a list.
        /// </summary>
        public static bool IsPermittedToApply(GamePlayer player, DbKeepReforgeOrder order, EExtractionKind kind, out string failureReason)
        {
            failureReason = null;

            if (player == null || order == null)
            {
                failureReason = "Reforge order not found.";
                return false;
            }

            if (order.Realm != (int) player.Realm)
            {
                failureReason = "This order belongs to another realm.";
                return false;
            }

            if (!IsApplicableStatus((KeepReforgeOrderStatus) order.Status))
            {
                failureReason = "A look can only be applied while the item is in the forge and before the reforge completes.";
                return false;
            }

            if (IsApplied(order, kind))
            {
                failureReason = kind is EExtractionKind.Skin
                    ? "This reforge already has a new appearance."
                    : "This reforge already has a new glow.";
                return false;
            }

            if (!HasBonus(player))
            {
                failureReason = $"Only an {RealmStandingCatalog.GetBonusName(EStandingBonus.ExtractionCrafter)} may apply a look during a reforge.";
                return false;
            }

            bool isOwner = string.Equals(order.OwnerPlayerId, player.ObjectId, StringComparison.Ordinal);
            bool isDesignated = IsDesignatedAccount(order, player.AccountName);

            if (!HasOwnerConsent(isOwner, IsRequested(order, kind), isDesignated))
            {
                failureReason = !isDesignated
                    ? $"{order.OwnerName} has not named you to apply a look to this item."
                    : kind is EExtractionKind.Skin
                        ? $"{order.OwnerName} has not asked for a new appearance."
                        : $"{order.OwnerName} has not asked for a new glow.";
                return false;
            }

            return true;
        }

        public static bool CanApply(BTPlayer player, DbKeepReforgeOrder order, EExtractionKind kind, out string failureReason)
        {
            if (!IsPermittedToApply(player, order, kind, out failureReason))
                return false;

            if (!KeepReforgeService.CanUseOrderAtCurrentKeep(player, order, requireExposed: true, out failureReason))
                return false;

            if (!KeepReforgeService.HasFrontierResourceSet(player, ApplicationResourceCost))
            {
                failureReason = DescribeCost();
                return false;
            }

            return true;
        }

        /// <summary>
        /// The owner names one character, but the leave is given to that character's account, so the
        /// named player may act on it from whichever of their characters is at the keep.
        /// </summary>
        private static bool IsDesignatedAccount(DbKeepReforgeOrder order, string accountName)
        {
            return !string.IsNullOrEmpty(order.AppearanceApplierAccountName)
                && string.Equals(order.AppearanceApplierAccountName, accountName, StringComparison.OrdinalIgnoreCase);
        }

        private static string DescribeCost()
        {
            return $"Applying a look costs {ApplicationResourceCost} of each frontier resource and {ApplicationResourceCost} {KeepReforgeService.VeilDustName}.";
        }

        #endregion

        #region Owner request

        public static bool SetRequest(BTPlayer player, string orderId, bool wantsSkin, bool wantsGlow, string applierName, out string error)
        {
            lock (OrderWriteLock)
                return SetRequestLocked(player, orderId, wantsSkin, wantsGlow, applierName, out error);
        }

        private static bool SetRequestLocked(BTPlayer player, string orderId, bool wantsSkin, bool wantsGlow, string applierName, out string error)
        {
            error = null;
            DbKeepReforgeOrder order = KeepReforgeService.GetOrder(orderId);

            if (order == null || player == null || !string.Equals(order.OwnerPlayerId, player.ObjectId, StringComparison.Ordinal))
            {
                error = "That is not your reforge order.";
                return false;
            }

            if (!IsRequestEditableStatus((KeepReforgeOrderStatus) order.Status))
            {
                error = "A look can only be asked for before the reforge completes.";
                return false;
            }

            string applierAccount = null;
            string resolvedName = null;
            string trimmedName = applierName?.Trim();

            if (!string.IsNullOrEmpty(trimmedName))
            {
                if (!TryResolveCharacter(trimmedName, out applierAccount, out resolvedName, out eRealm applierRealm))
                {
                    error = $"No character named {trimmedName} could be found.";
                    return false;
                }

                if (applierRealm != (eRealm) order.Realm)
                {
                    error = $"{resolvedName} is not of your realm.";
                    return false;
                }
            }

            string previousApplierName = order.AppearanceApplierName;
            order.WantsSkin = wantsSkin;
            order.WantsGlow = wantsGlow;
            order.AppearanceApplierAccountName = applierAccount;
            order.AppearanceApplierName = resolvedName;
            GameServer.Database.SaveObject(order);

            if (resolvedName != null
                && !string.Equals(resolvedName, previousApplierName, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(applierAccount, player.AccountName, StringComparison.OrdinalIgnoreCase)
                && (wantsSkin || wantsGlow))
            {
                ClientService.Instance.GetPlayerByExactName(resolvedName)?.Out.SendMessage(
                    $"{player.Name} has named you to apply {DescribeRequest(wantsSkin, wantsGlow)} to their {order.ItemName} reforging at {order.KeepName}.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            return true;
        }

        private static string DescribeRequest(bool wantsSkin, bool wantsGlow)
        {
            return wantsSkin && wantsGlow ? "an appearance and a glow" : wantsSkin ? "an appearance" : "a glow";
        }

        private static bool TryResolveCharacter(string name, out string accountName, out string resolvedName, out eRealm realm)
        {
            GamePlayer online = ClientService.Instance.GetPlayerByExactName(name);

            if (online != null)
            {
                accountName = online.AccountName;
                resolvedName = online.Name;
                realm = online.Realm;
                return true;
            }

            DbCoreCharacter character = GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column(nameof(DbCoreCharacter.Name)).IsEqualTo(name));
            accountName = character?.AccountName;
            resolvedName = character?.Name;
            realm = (eRealm) (character?.Realm ?? 0);
            return character != null;
        }

        #endregion

        #region Applying

        public static KeepAppearanceOptions GetOptions(BTPlayer player, string orderId)
        {
            DbKeepReforgeOrder order = KeepReforgeService.GetOrder(orderId);
            DbInventoryItem item = KeepReforgeService.GetStoredItem(order);

            if (player == null || order == null || item == null)
                return new KeepAppearanceOptions { success = false, error = "Reforge order not found." };

            KeepAppearanceOptions options = new()
            {
                success = true,
                canApplySkin = CanApply(player, order, EExtractionKind.Skin, out string skinReason),
                skinFailureReason = skinReason,
                canApplyGlow = CanApply(player, order, EExtractionKind.Glow, out string glowReason),
                glowFailureReason = glowReason,
            };

            if (!HasBonus(player))
                return options;

            foreach (DBKeepAppearanceDeposit deposit in GetDeposits(player.AccountName, player.Realm, order.KeepId))
            {
                if (deposit.Kind == (int) EExtractionKind.Skin)
                {
                    bool fits = CanSkinFit(deposit, order, item, out string failureReason);
                    options.skins.Add(new KeepAppearanceSkinOptionDto
                    {
                        depositId = deposit.Id,
                        name = deposit.Name,
                        model = deposit.Model,
                        canApply = fits,
                        failureReason = failureReason,
                    });
                }
                else if (deposit.Kind == (int) EExtractionKind.Glow)
                {
                    options.glows.Add(new KeepAppearanceGlowOptionDto
                    {
                        depositId = deposit.Id,
                        name = deposit.Name,
                        glows = GetGlowOptions(deposit, item),
                    });
                }
            }

            return options;
        }

        public static bool TryApply(BTPlayer player, string orderId, int depositId, int effectId, out string error)
        {
            lock (OrderWriteLock)
                return TryApplyLocked(player, orderId, depositId, effectId, out error);
        }

        private static bool TryApplyLocked(BTPlayer player, string orderId, int depositId, int effectId, out string error)
        {
            error = null;
            DbKeepReforgeOrder order = KeepReforgeService.GetOrder(orderId);
            DBKeepAppearanceDeposit deposit = depositId > 0 ? GameServer.Database.FindObjectByKey<DBKeepAppearanceDeposit>(depositId) : null;

            if (deposit == null
                || order == null
                || player == null
                || !string.Equals(deposit.AccountName, player.AccountName, StringComparison.OrdinalIgnoreCase)
                || deposit.Realm != (byte) player.Realm
                || deposit.KeepId != order.KeepId)
            {
                error = "That look is not in your repertoire at this keep.";
                return false;
            }

            EExtractionKind kind = (EExtractionKind) deposit.Kind;

            if (!CanApply(player, order, kind, out error))
                return false;

            DbInventoryItem item = KeepReforgeService.GetStoredItem(order);

            if (item == null)
            {
                error = "The stored item could not be found.";
                return false;
            }

            string appliedName;

            if (kind is EExtractionKind.Skin)
            {
                if (!CanSkinFit(deposit, order, item, out error))
                    return false;

                appliedName = deposit.Name;
            }
            else
            {
                PatternGlowOptionDto glow = FindApplicableGlow(GetGlowOptions(deposit, item), effectId);

                if (glow == null)
                {
                    error = "That glow cannot be put on this item.";
                    return false;
                }

                appliedName = glow.name;
            }

            // Validating the look reads the stored item and the glow table, so the order is read
            // again here: whatever the reforge itself saved in the meantime, completion included,
            // is what gets written back, and a reforge that has moved on is not charged for.
            order = KeepReforgeService.GetOrder(orderId);

            if (!IsPermittedToApply(player, order, kind, out error))
                return false;

            if (!KeepReforgeService.TrySpendFrontierResourceSet(player, ApplicationResourceCost))
            {
                error = DescribeCost();
                return false;
            }

            if (kind is EExtractionKind.Skin)
            {
                order.AppliedSkinModel = deposit.Model;
                order.AppliedSkinExtension = deposit.Extension;
                // The owner's class is deliberately not checked against this restriction. The
                // character that placed the item need not be the one who will wear it: it may be
                // meant for another character on the owner's account, so a skin that shuts the
                // placing character out is not necessarily a mistake. Leave is given by the owner
                // naming the applier, and that is the whole of the safeguard.
                order.AppliedSkinAllowedClasses = BuildSkinPattern(deposit).GetResultingAllowedClasses(item);
                order.AppliedSkinName = appliedName;
                order.AppliedSkinBy = player.Name;
            }
            else
            {
                order.AppliedGlowEffect = effectId;
                order.AppliedGlowName = appliedName;
                order.AppliedGlowBy = player.Name;
            }

            GameServer.Database.SaveObject(order);

            AuditLogService.Record(player, AuditLogService.KeepReforgeAppearanceApplied, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                orderId = order.OrderId,
                ownerName = order.OwnerName,
                itemName = order.ItemName,
                keepId = order.KeepId,
                depositId = deposit.Id,
                kind = kind.ToString(),
                model = kind is EExtractionKind.Skin ? deposit.Model : 0,
                effect = kind is EExtractionKind.Glow ? effectId : 0,
            });

            string what = kind is EExtractionKind.Skin ? $"the appearance {appliedName}" : $"the glow {appliedName}";
            player.Out.SendMessage($"You work {what} into {order.ItemName}. It will show when the item is claimed.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            KeepReforgeService.NotifyOwnerExcept(order, $"{player.Name} has worked {what} into your {order.ItemName} at {order.KeepName}.", player.ObjectId);
            return true;
        }

        /// <summary>
        /// Puts the looks applied during the reforge onto the item it produces, and records what the
        /// item looked like before so the appearance restorer can put it back.
        /// </summary>
        public static void ApplyToReforgedItem(DbKeepReforgeOrder order, DbInventoryItem sourceItem, DbInventoryItem reforgedItem)
        {
            if (order == null || reforgedItem == null || (order.AppliedSkinModel <= 0 && order.AppliedGlowEffect <= 0))
                return;

            ItemAppearanceService.RecordOriginalAppearance(sourceItem, reforgedItem);

            if (order.AppliedSkinModel > 0)
            {
                reforgedItem.Model = order.AppliedSkinModel;
                reforgedItem.Extension = order.AppliedSkinExtension;

                if (!string.IsNullOrEmpty(order.AppliedSkinAllowedClasses))
                    reforgedItem.AllowedClasses = order.AppliedSkinAllowedClasses;
            }

            if (order.AppliedGlowEffect > 0)
                reforgedItem.Effect = order.AppliedGlowEffect;
        }

        /// <summary>
        /// A skin deposit rebuilt as the pattern it came from, never saved, so the extracted skin's
        /// own slot, realm and class rules decide what it fits rather than a second copy of them.
        /// </summary>
        private static BlackthornPattern_ExtractedSkin BuildSkinPattern(DBKeepAppearanceDeposit deposit)
        {
            return new BlackthornPattern_ExtractedSkin(new DbItemUnique
            {
                Name = deposit.Name,
                Emblem = deposit.Model,
                Extension = deposit.Extension,
                Object_Type = deposit.ObjectType,
                Item_Type = deposit.ItemType,
                Type_Damage = deposit.TypeDamage,
                Realm = deposit.PatternRealm,
                AllowedClasses = deposit.AllowedClasses ?? string.Empty,
            });
        }

        private static bool CanSkinFit(DBKeepAppearanceDeposit deposit, DbKeepReforgeOrder order, DbInventoryItem item, out string failureReason)
        {
            if (deposit.PatternRealm != 0 && deposit.PatternRealm != order.Realm)
            {
                failureReason = $"This appearance belongs to {(eRealm) deposit.PatternRealm}.";
                return false;
            }

            return BuildSkinPattern(deposit).CanApplyToItem(item, out failureReason);
        }

        private static List<PatternGlowOptionDto> GetGlowOptions(DBKeepAppearanceDeposit deposit, DbInventoryItem item)
        {
            DbItemTemplate template = StartDbCache.GetItemTemplate(deposit.PatternTemplateId);

            return template == null
                ? new List<PatternGlowOptionDto>()
                : PatternPreviewRoute.GetGlowOptions(new BlackthornPattern_Glow(template), item);
        }

        private static PatternGlowOptionDto FindApplicableGlow(List<PatternGlowOptionDto> glows, int effectId)
        {
            if (effectId <= 0)
                return null;

            for (int index = 0; index < glows.Count; index++)
            {
                if (glows[index].effect == effectId && glows[index].canApply)
                    return glows[index];
            }

            return null;
        }

        #endregion
    }
}
