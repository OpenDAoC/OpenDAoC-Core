using System;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class AccountVaultKeeper : GameNPC
    {
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (player.HCFlag)
            {
                SayTo(player,$"I'm sorry {player.Name}, my vault is not Hardcore enough for you.");
                return false;
            }

            if (!CharacterModeRules.CanUseSharedEconomy(player))
                return false;

            string message = $"Greetings {player.Name}, nice meeting you.\n";
            message += "I am happy to offer you my services.\n\n";
            message += "You can browse the [first] or [second] page of your Account Vault.";

            if (!AccountVaultPolicy.IsPageUnlocked(player, 1))
            {
                message += AccountVaultPolicy.HasItems(player, 1)
                    ? $"\n\nThe second page is closed to you, so I can only hand back what is already in it. {AccountVaultPolicy.Requirement}"
                    : $"\n\nThe second page is closed to you. {AccountVaultPolicy.Requirement}";
            }

            player.Out.SendMessage(message, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
            player.ActiveInventoryObject = player.AccountVault;
            player.Out.SendInventoryItemsUpdate(player.ActiveInventoryObject.GetClientInventory(player), eInventoryWindowType.HouseVault);
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (source is not GamePlayer player)
                return false;

            if (!CharacterModeRules.CanUseSharedEconomy(player))
                return false;

            if (text.Equals("first", StringComparison.OrdinalIgnoreCase))
            {
                AccountVault vault = new(player, 0, GetDummyVaultItem(player));
                player.ActiveInventoryObject = vault;
                player.Out.SendInventoryItemsUpdate(vault.GetClientInventory(player), eInventoryWindowType.HouseVault);
            }

            if (text.Equals("second", StringComparison.OrdinalIgnoreCase))
            {
                string denial = AccountVaultPolicy.GetOpenDenial(player, 1);

                if (denial != null)
                {
                    SayTo(player, denial);
                    return false;
                }

                AccountVault vault = new(player, 1, GetDummyVaultItem(player));
                player.ActiveInventoryObject = vault;
                player.Out.SendInventoryItemsUpdate(vault.GetClientInventory(player), eInventoryWindowType.HouseVault);

                // A page kept open only so its contents can be taken back says so on the way in,
                // rather than letting the player discover it when a deposit is refused.
                if (!AccountVaultPolicy.IsPageUnlocked(player, 1))
                    SayTo(player, $"I can't take any new possessions into this page, but feel free to take back whatever you want. {AccountVaultPolicy.Requirement}");
            }

            return true;
        }

        public static DbItemTemplate GetDummyVaultItem(GamePlayer player)
        {
            DbItemTemplate vaultItem = new()
            {
                Object_Type = (int) eObjectType.HouseVault,
                Name = "Vault",
                ObjectId = $"{player.Client.Account.Name}_{player.Realm}"
            };

            switch (player.Realm)
            {
                case eRealm.Albion:
                    vaultItem.Id_nb = "housing_alb_vault";
                    vaultItem.Model = 1489;
                    break;
                case eRealm.Hibernia:
                    vaultItem.Id_nb = "housing_hib_vault";
                    vaultItem.Model = 1491;
                    break;
                case eRealm.Midgard:
                    vaultItem.Id_nb = "housing_mid_vault";
                    vaultItem.Model = 1493;
                    break;
            }

            return vaultItem;
        }
    }

    public class AccountVault : GameHouseVault
    {
        private string _vaultOwner;

        public AccountVault(GamePlayer player, int vaultIndex, DbItemTemplate dummyTemplate) : base(dummyTemplate, vaultIndex)
        {
            if (vaultIndex is < 0 or > 1)
                throw new ArgumentOutOfRangeException(nameof(vaultIndex), $"{nameof(vaultIndex)} must be either 0 or 1.");

            _vaultOwner = BuildOwnerId(player);
            CurrentHouse = new NullHouse(_vaultOwner, false);
        }

        public override bool RejectsLockedItems => false;

        public override bool CanView(GamePlayer player)
        {
            return CharacterModeRules.CanUseSharedEconomy(player, true) && BuildOwnerId(player) == _vaultOwner;
        }

        /// <summary>
        /// A page the player has lost the standing for keeps its items and hands them back, but
        /// takes nothing new, exactly as a recovered house vault does.
        /// </summary>
        public override bool CanAddItems(GamePlayer player)
        {
            return CharacterModeRules.CanUseSharedEconomy(player, true)
                && BuildOwnerId(player) == _vaultOwner
                && AccountVaultPolicy.IsPageUnlocked(player, Index);
        }

        public override bool CanRemoveItems(GamePlayer player)
        {
            return CharacterModeRules.CanUseSharedEconomy(player, true) && BuildOwnerId(player) == _vaultOwner;
        }

        public override string GetOwner(GamePlayer player)
        {
            return _vaultOwner;
        }

        public override int FirstDbSlot => (int) eInventorySlot.AccountVault_First + VaultSize * Index;

        public override int LastDbSlot => FirstDbSlot + (VaultSize - 1);

        /// <summary>
        /// Returns the account vault for the given page (0 or 1). Page 0 reuses the player's cached instance.
        /// </summary>
        public static AccountVault ForPage(GamePlayer player, int index)
        {
            return index == 0
                ? player.AccountVault
                : new AccountVault(player, index, AccountVaultKeeper.GetDummyVaultItem(player));
        }

        public override bool OnAddItem(GamePlayer player, DbInventoryItem item, int previousSlot)
        {
            bool result = base.OnAddItem(player, item, previousSlot);

            if (result && item != null && player is BTPlayer btp)
                btp.WebSocket.SendAccountVaultUpdate(this, new[] { item.SlotPosition });

            return result;
        }

        public override bool OnRemoveItem(GamePlayer player, DbInventoryItem item, int previousSlot)
        {
            bool result = base.OnRemoveItem(player, item, previousSlot);

            if (result && player is BTPlayer btp)
                btp.WebSocket.SendAccountVaultUpdate(this, new[] { previousSlot });

            return result;
        }

        public override bool OnMoveItem(GamePlayer player, DbInventoryItem firstItem, int previousFirstSlot, DbInventoryItem secondItem, int previousSecondSlot)
        {
            bool result = base.OnMoveItem(player, firstItem, previousFirstSlot, secondItem, previousSecondSlot);

            if (result && player is BTPlayer btp)
                btp.WebSocket.SendAccountVaultUpdate(this, new[] { previousFirstSlot, previousSecondSlot });

            return result;
        }

        private static string BuildOwnerId(GamePlayer player)
        {
            return $"{player.Client.Account.Name}_{player.Realm}";
        }
    }
}
