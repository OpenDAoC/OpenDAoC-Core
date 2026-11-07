using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.SalvageCalc;
using DOL.GS.Scripts;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/inventory", "Get items in player's inventory and optionally vault")]
    [APIRoute(APIMethod.GET, "/inventory/vault", "Get items in a specific player vault (?type=personal|account1|account2|house|consignment)")]
    public class GetInventoryItems : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            base.HandleRequest(c, taskCompletionSource);
            BTPlayer player = Player;
            if (player == null)
            {
                return;
            }

            // Determine which inventory source to return.
            // ?type=personal|account1|account2|house|consignment. Legacy ?includeVault=true maps to personal.
            InventorySource source = InventorySource.Backpack;
            if (c.Request.Query.TryGetValue("type", out var typeParam))
            {
                source = typeParam.ToString().ToLowerInvariant() switch
                {
                    "personal" => InventorySource.PersonalVault,
                    "account1" => InventorySource.AccountVault1,
                    "account2" => InventorySource.AccountVault2,
                    "house" => InventorySource.HouseVault,
                    "consignment" => InventorySource.Consignment,
                    "saddlebags" => InventorySource.Saddlebags,
                    _ => InventorySource.Backpack
                };
            }
            else if (c.Request.Query.TryGetValue("includeVault", out var vaultParam)
                     && bool.TryParse(vaultParam, out bool includeVault) && includeVault)
            {
                source = InventorySource.PersonalVault;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, source, completionSource) = state;

                try
                {
                    SalvageCalculator calc = new SalvageCalculator();
                    TrashLootSalvageCalculator trashCalc = new TrashLootSalvageCalculator();
                    List<AppInventoryItem> items = new List<AppInventoryItem>();

                    // Read on the game loop alongside the items so the client anchors on the revision that
                    // actually produced this snapshot. Backpack and personal vault share one revision because
                    // they share one PartialInventoryUpdated stream. The house/consignment sources aren't
                    // populated here, so they report 0 rather than a revision that describes something else;
                    // their real contents come from the dedicated house-vault and consignment routes.
                    InventoryContainerKey? containerKey = source switch
                    {
                        InventorySource.Backpack or InventorySource.PersonalVault or InventorySource.Saddlebags => InventoryContainerKey.CharacterInventory,
                        InventorySource.AccountVault1 => InventoryContainerKey.ForAccountVault(pageIndex: 0),
                        InventorySource.AccountVault2 => InventoryContainerKey.ForAccountVault(pageIndex: 1),
                        _ => null
                    };
                    int revision = containerKey.HasValue
                        ? player.WebSocket?.Revisions.Current(containerKey.Value) ?? 0
                        : 0;

                    bool isVaultSource = source != InventorySource.Backpack;
                    IEnumerable<DbInventoryItem> itemsToProcess = source switch
                    {
                        InventorySource.PersonalVault => player.Inventory.GetItemRange(eInventorySlot.FirstVault, eInventorySlot.LastVault),
                        // The horse's four saddlebags (80-95); moving into them is checked by GamePlayer.CanUseHorseInventorySlot.
                        InventorySource.Saddlebags => player.Inventory.GetItemRange(eInventorySlot.FirstBagHorse, eInventorySlot.LastBagHorse),
                        // Account vaults are owned by "{account}_{realm}", not the character, so pull them
                        // through the vault cache. Page 1 is index 0 (slots 2500-2599), page 2 is index 1 (2600-2699).
                        InventorySource.AccountVault1 => player.AccountVault.GetClientInventory(player).Values,
                        InventorySource.AccountVault2 => new AccountVault(player, 1, AccountVaultKeeper.GetDummyVaultItem(player)).GetClientInventory(player).Values,
                        // Accepted but not yet populated.
                        InventorySource.HouseVault or InventorySource.Consignment => Array.Empty<DbInventoryItem>(),
                        _ => player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                    };

                    foreach (var item in itemsToProcess)
                    {
                        AppInventoryItem appItem = new AppInventoryItem(item);
                        appItem.slot = item.SlotPosition;
                        DbInventoryItem salvageBasis = item;

                        // Mark vault items for UI badges/logic.
                        if (isVaultSource)
                        {
                            appItem.isVaultItem = true;
                        }

                        SalvageReturn salvageReturn = appItem.isTrash
                            ? trashCalc.GetSalvage(player, item)
                            : calc.GetSalvage(player, salvageBasis, false);

                        if (!string.IsNullOrEmpty(salvageReturn.ID) && salvageReturn.Count >= 1)
                        {
                            DbItemTemplate materialItem = StartDbCache.GetItemTemplate(salvageReturn.ID);
                            if (materialItem != null)
                            {
                                appItem.salvage = new AppInventoryItemSalvageReturn()
                                {
                                    count = salvageReturn.Count * appItem.count,
                                    id_nb = salvageReturn.ID,
                                    model = materialItem.Model,
                                    name = materialItem.Name,
                                    craftSkill = CraftingMgr.GetSkillFriendlyName(appItem.isTrash
                                        ? TrashLootSalvageCalculator.GetCraftSkillForLoot(item)
                                        : CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(salvageBasis))
                                };
                            }
                        }

                        items.Add(appItem);
                    }

                    completionSource.SetResult(new
                    {
                        success = true,
                        revision,
                        items
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, source, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        private enum InventorySource
        {
            Backpack,
            PersonalVault,
            AccountVault1,
            AccountVault2,
            HouseVault,
            Consignment,
            Saddlebags
        }
    }
}
