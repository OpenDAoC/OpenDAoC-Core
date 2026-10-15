using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/craft/create-station", "Create a crafting station")]
    public class CreateCraftingStation : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // Required materials for crafting station creation
        private static readonly Dictionary<string, int> RequiredMaterials = new Dictionary<string, int>
        {
            { "wooden boards", 10 },
            { "metal bars", 5 },
            { "leather square", 3 }
        };

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            CreateCraftingStationDto dto = null;
            if (!string.IsNullOrEmpty(body))
            {
                try
                {
                    dto = JsonConvert.DeserializeObject<CreateCraftingStationDto>(body);
                }
                catch
                {
                    dto = new CreateCraftingStationDto();
                }
            }
            else
            {
                dto = new CreateCraftingStationDto();
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, responseCompletionSource, dto) = state;

                try
                {
                    // Check if player is in combat
                    if (player.InCombat)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Cannot create crafting station while in combat"
                        });
                        return;
                    }

                    // Check if player is moving
                    if (player.IsMoving)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "You must stop moving to create a crafting station"
                        });
                        return;
                    }

                    // Check for required materials
                    var missingMaterials = new List<string>();
                    lock (player.Inventory.Lock)
                    {
                        foreach (var material in RequiredMaterials)
                        {
                            int requiredCount = material.Value;
                            int availableCount = 0;

                            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                            {
                                if (item != null && !QuestItemProtection.IsProtected(item) &&
                                    item.Name.ToLower().Contains(material.Key.ToLower()))
                                {
                                    availableCount += item.Count;
                                }
                            }

                            if (availableCount < requiredCount)
                            {
                                missingMaterials.Add($"{material.Key} ({availableCount}/{requiredCount})");
                            }
                        }
                    }

                    if (missingMaterials.Count > 0)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Missing required materials",
                            missing_materials = missingMaterials
                        });
                        return;
                    }

                    // Start the crafting process (10 seconds)
                    var craftAction = new CraftingStationAction(player, dto.stationType ?? "general");
                    
                    if (player.craftComponent.CraftAction != null || player.craftComponent.CustomCraftAction != null)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Already crafting something"
                        });
                        return;
                    }

                    player.craftComponent.CustomCraftAction = craftAction;
                    player.craftComponent.CraftState = true;

                    // Remove materials from inventory
                    lock (player.Inventory.Lock)
                    {
                        foreach (var material in RequiredMaterials)
                        {
                            int remainingToRemove = material.Value;
                            var itemsToRemove = new List<DbInventoryItem>();

                            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                            {
                                if (item != null && !QuestItemProtection.IsProtected(item) &&
                                    item.Name.ToLower().Contains(material.Key.ToLower()) && remainingToRemove > 0)
                                {
                                    if (item.Count <= remainingToRemove)
                                    {
                                        remainingToRemove -= item.Count;
                                        itemsToRemove.Add(item);
                                    }
                                    else
                                    {
                                        item.Count -= remainingToRemove;
                                        remainingToRemove = 0;
                                    }
                                }
                            }

                            foreach (var item in itemsToRemove)
                            {
                                player.Inventory.RemoveItem(item);
                            }
                        }
                    }

                    player.Out.SendMessage("You begin constructing a crafting station...", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    responseCompletionSource.SetResult(new
                    {
                        success = true,
                        message = "Started crafting station construction",
                        crafting_time = 10
                    });
                }
                catch (Exception ex)
                {
                    log.Error($"Error creating crafting station: {ex}");
                    responseCompletionSource.SetResult(new
                    {
                        success = false,
                        error = "Internal server error"
                    });
                }

            }, (player, responseCompletionSource, dto));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
            await taskCompletionSource.Task;
        }
    }

    public class CreateCraftingStationDto
    {
        public string stationType { get; set; } = "general";
    }

    /// <summary>
    /// Action for creating a crafting station
    /// </summary>
    public class CraftingStationAction
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        private GamePlayer _owner;
        private string _stationType;
        private int _craftTime;
        private long _startTick;
        private bool _finishedCraft;

        private long EndTime => _startTick + _craftTime;

        public CraftingStationAction(GamePlayer owner, string stationType)
        {
            _owner = owner;
            _stationType = stationType;
            _startTick = GameLoop.GameLoopTime;
            _craftTime = 10 * 1000; // 10 seconds
            owner.craftComponent.CraftState = true;
            
            // Show crafting timer to player
            owner.Out.SendTimerWindow("Constructing crafting station...", 10);
        }

        public void Tick()
        {
            if (_owner.IsMezzed || _owner.IsStunned)
            {
                CleanupCraftAction();
                return;
            }

            if (_owner.CurrentSpellHandler?.Spell.Uninterruptible == false)
            {
                CleanupCraftAction();
                return;
            }

            if (_owner.IsMoving)
            {
                CleanupCraftAction();
                _owner.Out.SendMessage("You stop constructing the crafting station because you moved.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (GameServiceUtils.ShouldTick(EndTime))
                MakeItem();

            if (_finishedCraft)
                CleanupCraftAction();
        }

        public void CleanupCraftAction()
        {
            _owner.craftComponent.CustomCraftAction = null;
            _owner.craftComponent.CraftState = false;
            _finishedCraft = false;
            _owner.Out.SendCloseTimerWindow();
        }

        private void MakeItem()
        {
            try
            {
                // Create the crafting station
                var craftingStation = new CraftingStation();
                craftingStation.Creator = _owner;
                craftingStation.X = _owner.X;
                craftingStation.Y = _owner.Y;
                craftingStation.Z = _owner.Z;
                craftingStation.CurrentRegionID = _owner.CurrentRegionID;
                craftingStation.Heading = _owner.Heading;
                craftingStation.Realm = _owner.Realm;

                // Set name and model based on station type
                switch (_stationType?.ToLower())
                {
                    case "forge":
                        craftingStation.Name = "Forge";
                        craftingStation.Model = 478; // Forge model
                        break;
                    case "lathe":
                        craftingStation.Name = "Lathe";
                        craftingStation.Model = 481; // Lathe model
                        break;
                    case "alchemy":
                        craftingStation.Name = "Alchemy Table";
                        craftingStation.Model = 820; // Alchemy table model
                        break;
                    default:
                        craftingStation.Name = "Crafting Station";
                        craftingStation.Model = 481; // Default to lathe
                        break;
                }

                craftingStation.AddToWorld();

                _owner.Out.SendMessage($"You have successfully constructed a {craftingStation.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                _owner.Out.SendMessage("The crafting station will slowly decay over time, losing 1% durability every 10 seconds.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                _finishedCraft = true;
            }
            catch (Exception ex)
            {
                log.Error($"Error creating crafting station: {ex}");
                _owner.Out.SendMessage("Failed to create crafting station.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                _finishedCraft = true;
            }
        }
    }
}
