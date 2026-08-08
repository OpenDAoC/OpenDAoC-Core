using System;
using System.Text;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Applies one configured i50 proc or charge to an item.
    /// Interacting with the NPC always starts a new selection.
    /// </summary>
    [NPCGuildScript("i50 Proc Master")]
    public class I50ProcChargeNPC : GameNPC
    {
        private const string PendingSelectionProperty = "i50 proc charge selection";
        private const int NoSelection = -1;
        private const int FirstEffectSelection = 2;
        private const byte ProcChance = 10;
        private const int ChargeCount = 30;

        private enum EffectKind
        {
            Proc,
            Charge
        }

        private static readonly (string Name, int SpellId)[] Effects =
        {
            ("DD Cold", 31136),
            ("DD Energy", 31137),
            ("DD Heat", 31138),
            ("DD Spirit", 31139),
            ("Lifedrain Body", 31125),
            ("Lifedrain Cold", 31126),
            ("DoT Body", 31124),
            ("DoT Energy", 31153),
            ("DoT Heat", 31154),
            ("DoT Matter", 31155),
            ("Damage Shield", 193),
            ("AOE DD", 369),
            ("Damage Add", 31101),
            ("MHB", 31100),
            ("Heal", 332),
            ("Endurance", 350),
            ("Haste", 194),
            ("Power", 192),
            ("Health Regen", 31120),
            ("Dex/Qui Debuff", 31121),
            ("Str/Con Debuff", 31152)
        };

        // These menus never change, so build them once instead of allocating a
        // StringBuilder for every interaction.
        private static readonly string ProcChoices = BuildEffectChoices(EffectKind.Proc);
        private static readonly string ChargeChoices = BuildEffectChoices(EffectKind.Charge);

        public override bool CanTradeAnyItem => true;

        public override bool AddToWorld()
        {
            Name = "i50 Proc Master";
            GuildName = "Merchant";
            Model = 22;
            Level = 50;
            Flags |= eFlags.PEACE;
            return base.AddToWorld();
        }

        public override bool Interact(GamePlayer player)
        {
            if (player == null)
                return false;

            // A new interaction must never continue an old selection.
            ClearSelection(player);

            if (!CanUse(player))
            {
                player.Out.SendMessage("Only characters with i50 mode can use this NPC.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (!base.Interact(player))
                return false;

            TurnTo(player, 5000);
            ShowEffectTypeChoices(player);
            return true;
        }

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source is not GamePlayer player || item == null || !CanUse(player))
                return false;

            if (!TryGetSelectedEffect(player, out EffectKind kind, out int effectIndex))
            {
                SayTo(player, eChatLoc.CL_PopupWindow,
                    "Choose Proc or Charge, then choose an effect before giving me an item.");
                return false;
            }

            if (GetDistanceTo(player) > WorldMgr.GIVE_ITEM_DISTANCE)
                return false;

            if (item.Count != 1 || item.IsStackable)
            {
                SayTo(player, eChatLoc.CL_SystemWindow,
                    "I can only place an effect on one item, not on a stack.");
                return false;
            }

            if (!IsOwnedInventoryItem(player, item))
            {
                SayTo(player, eChatLoc.CL_SystemWindow,
                    "That item is no longer in your inventory.");
                return false;
            }

            ApplyEffect(player, item, kind, effectIndex);
            return false;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source is not GamePlayer player || !CanUse(player) || !base.WhisperReceive(source, text))
                return false;

            string choice = NormalizeChoice(text);
            if (choice.Equals("proc", StringComparison.OrdinalIgnoreCase))
            {
                SetSelectionKind(player, EffectKind.Proc);
                ShowEffectChoices(player, EffectKind.Proc);
                return true;
            }

            if (choice.Equals("charge", StringComparison.OrdinalIgnoreCase))
            {
                SetSelectionKind(player, EffectKind.Charge);
                ShowEffectChoices(player, EffectKind.Charge);
                return true;
            }

            if (!TryGetSelectionKind(player, out EffectKind kind))
            {
                ShowEffectTypeChoices(player);
                return true;
            }

            int effectIndex = FindEffectIndex(choice);
            if (effectIndex < 0)
                return false;

            SetSelectedEffect(player, kind, effectIndex);
            ShowItemRequest(player, kind, effectIndex);
            return true;
        }

        private static bool CanUse(GamePlayer player)
        {
            return player != null
                && (CharacterModeRules.IsI50(player)
                    || player.Client.Account.PrivLevel > (int)ePrivLevel.Player);
        }

        private static void SetSelectionKind(GamePlayer player, EffectKind kind)
        {
            player.TempProperties.SetProperty(PendingSelectionProperty, (int)kind);
        }

        private static void SetSelectedEffect(GamePlayer player, EffectKind kind, int effectIndex)
        {
            // The low bit stores Proc/Charge; the remaining bits store the effect index.
            int selection = FirstEffectSelection + effectIndex * 2 + (int)kind;
            player.TempProperties.SetProperty(PendingSelectionProperty, selection);
        }

        private static void ClearSelection(GamePlayer player)
        {
            player.TempProperties.RemoveProperty(PendingSelectionProperty);
        }

        private static bool TryGetSelectionKind(GamePlayer player, out EffectKind kind)
        {
            int selection = player.TempProperties.GetProperty(PendingSelectionProperty, NoSelection);
            if (selection == (int)EffectKind.Proc || selection == (int)EffectKind.Charge)
            {
                kind = (EffectKind)selection;
                return true;
            }

            kind = default;
            return false;
        }

        private static bool TryGetSelectedEffect(GamePlayer player, out EffectKind kind, out int effectIndex)
        {
            int selection = player.TempProperties.GetProperty(PendingSelectionProperty, NoSelection);
            if (selection < FirstEffectSelection)
            {
                kind = default;
                effectIndex = -1;
                return false;
            }

            int encodedSelection = selection - FirstEffectSelection;
            effectIndex = encodedSelection / 2;
            if ((uint)effectIndex >= (uint)Effects.Length)
            {
                kind = default;
                effectIndex = -1;
                return false;
            }

            kind = (EffectKind)(encodedSelection & 1);
            return true;
        }

        private static int FindEffectIndex(string choice)
        {
            for (int i = 0; i < Effects.Length; i++)
            {
                if (Effects[i].Name.Equals(choice, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return -1;
        }

        private static void ShowEffectTypeChoices(GamePlayer player)
        {
            player.Out.SendMessage(
                "What do you want to add to your item?\n\n[Proc]\n[Charge].",
                eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        private static void ShowEffectChoices(GamePlayer player, EffectKind kind)
        {
            player.Out.SendMessage(kind == EffectKind.Proc ? ProcChoices : ChargeChoices,
                eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        private static string BuildEffectChoices(EffectKind kind)
        {
            StringBuilder choices = new(256);
            choices.Append("Choose a ");
            choices.Append(kind == EffectKind.Proc ? "proc" : "charge");
            choices.AppendLine(" effect:");
            choices.AppendLine();

            for (int i = 0; i < Effects.Length; i++)
                choices.Append('[').Append(Effects[i].Name).AppendLine("]");

            choices.AppendLine();
            return choices.ToString();
        }

        private static void ShowItemRequest(GamePlayer player, EffectKind kind, int effectIndex)
        {
            string effectType = kind == EffectKind.Proc ? "proc" : "charge";
            player.Out.SendMessage(
                $"Selected {Effects[effectIndex].Name} as a {effectType}. Hand me one item and I will replace all existing procs and charges.",
                eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        private static string NormalizeChoice(string text)
        {
            return (text ?? string.Empty).Trim().Trim('[', ']').Trim();
        }

        private static bool IsOwnedInventoryItem(GamePlayer player, DbInventoryItem item)
        {
            if (item.OwnerID != player.InternalID || item.SlotPosition == (int)eInventorySlot.Ground)
                return false;

            return player.Inventory.GetItem((eInventorySlot)item.SlotPosition) == item;
        }

        private static void ApplyEffect(GamePlayer player, DbInventoryItem originalItem, EffectKind kind, int effectIndex)
        {
            if (!TryMakeItemUnique(player, originalItem, out DbInventoryItem item))
                return;

            ClearProcAndChargeFields(item);
            if (kind == EffectKind.Proc)
            {
                item.ProcSpellID = Effects[effectIndex].SpellId;
                item.ProcChance = ProcChance;
            }
            else
            {
                item.SpellID = Effects[effectIndex].SpellId;
                item.Charges = ChargeCount;
                item.MaxCharges = ChargeCount;
            }

            GameInventoryObjectExtensions.SaveItem(item);
            GameServer.Database.SaveObject((DbItemUnique)item.Template);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            player.Out.SendInventoryItemsUpdate([item]);

            if (IsEquipped(item))
                player.BroadcastLivingEquipmentUpdate();

            ClearSelection(player);
            player.Out.SendMessage($"{item.GetName(0, false)} now has {Effects[effectIndex].Name}.",
                eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static bool TryMakeItemUnique(GamePlayer player, DbInventoryItem originalItem, out DbInventoryItem targetItem)
        {
            targetItem = originalItem;
            if (originalItem.Template is DbItemUnique)
                return true;

            eInventorySlot replacementSlot = GetReplacementSlot(player, originalItem);
            if (replacementSlot == eInventorySlot.Invalid)
            {
                player.Out.SendMessage("Make room in your inventory before I work on that item.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            DbItemUnique unique = new(originalItem.Template);
            BlackthornPatternItemCopyHelper.CopyItemProperties(originalItem, unique);

            GameInventoryItem newItem = GameInventoryItem.Create(unique);
            newItem.IsCrafted = originalItem.IsCrafted;
            newItem.Creator = originalItem.Creator;
            newItem.Emblem = originalItem.Emblem;
            newItem.Color = originalItem.Color;
            newItem.Count = 1;
            newItem.CopyBreadcrumbsFrom(originalItem.GetBreadcrumbs());
            BlackthornPatternItemCopyHelper.CopyProgressionData(originalItem, newItem);

            if (!player.Inventory.RemoveItem(originalItem))
            {
                player.Out.SendMessage("The item slipped away before I could begin working on it.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (!player.Inventory.AddItem(replacementSlot, newItem))
            {
                player.Inventory.AddItem(replacementSlot, originalItem);
                player.Out.SendMessage("I could not safely return the worked item to your inventory.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            targetItem = newItem;
            return true;
        }

        private static eInventorySlot GetReplacementSlot(GamePlayer player, DbInventoryItem item)
        {
            if (item.SlotPosition >= (int)eInventorySlot.MinEquipable
                && item.SlotPosition <= (int)eInventorySlot.MaxEquipable)
                return (eInventorySlot)item.SlotPosition;

            if (item.SlotPosition >= (int)eInventorySlot.FirstBackpack
                && item.SlotPosition <= (int)eInventorySlot.LastBackpack)
                return (eInventorySlot)item.SlotPosition;

            return player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
        }

        private static void ClearProcAndChargeFields(DbInventoryItem item)
        {
            item.ProcChance = 0;
            item.ProcSpellID = 0;
            item.ProcSpellID1 = 0;
            item.SpellID = 0;
            item.SpellID1 = 0;
            item.Charges = 0;
            item.MaxCharges = 0;
            item.Charges1 = 0;
            item.MaxCharges1 = 0;
        }

        private static bool IsEquipped(DbInventoryItem item)
        {
            return item.SlotPosition >= (int)eInventorySlot.MinEquipable
                && item.SlotPosition <= (int)eInventorySlot.MaxEquipable;
        }
    }
}
