using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using System;
using System.Collections;
using System.Linq;

namespace DOL.GS.Keeps
{
    public class Artisan : GameKeepGuard
    {
        public override eFlags Flags
        {
            get { return eFlags.PEACE; }
        }

        protected override void SetName()
        {
            Name = "Keep Artisan";
        }

        protected override void SetModel()
        {
            if (!ServerProperties.Properties.AUTOMODEL_GUARDS_LOADED_FROM_DB && !LoadedFromScript)
            {
                return;
            }
            switch (Realm)
            {
                case eRealm.None:
                case eRealm.Albion:
                    {
                        Model = (ushort)eLivingModel.HalfOgreMale;
                        Size = 45;
                        break;
                    }
                case eRealm.Midgard:
                    {
                        Model = (ushort)eLivingModel.FrostalfFemale;
                        Size = 50;
                        break;
                    }
                case eRealm.Hibernia:
                    {
                        Model = (ushort)eLivingModel.SharMale;
                        Size = 45;
                        break;
                    }
            }
            return;
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            IList list = new ArrayList();
            list.Add("You examine " + GetName(0, false) + ".  " + GetPronoun(0, true) + " is " + GetAggroLevelString(player, false) + " and is an artisan.");
            return list;
        }

        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                // Register for item receive events
                GameEventMgr.AddHandler(this, GameLivingEvent.ReceiveItem, new DOLEventHandler(OnReceiveItem));

                return true;
            }

            return false;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!RealmMatches(player))
                return false;
                

            TurnTo(player, 5000);

            var jobs = GameServer.Instance.KeepActivitiesService.GetJobsAtKeep(Component.Keep.Name);

            foreach (var job in jobs)
            {
                var owningCharacter = GameServer.Instance.IDatabase.FindObjectByKey<DbCoreCharacter>(job.OwningPlayerId);
                var recipe = GameServer.Instance.IDatabase.FindObjectByKey<DbBrokenItemRecipe>(job.ParentRecipeId);

                if(owningCharacter.ObjectId == player.ObjectId)
                {
                    string outputName = GameServer.Instance.IDatabase.SelectObject<DbItemTemplate>(DB.Column("Id_nb").IsEqualTo(recipe.Output_id_nb)).Name;
                    if (job.CompletionTime <= DateTime.Now)
                    {
                        player.SendSystemMessage($"Great news! I have completed crafting the {outputName} for you!");
                        // TODO: add item to player and set job inactive
                        DbItemTemplate outputTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(recipe.Output_id_nb);

                        DbInventoryItem output = GameInventoryItem.Create(outputTemplate);
                        if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, output))
                        {
                            if (!GameServer.Instance.IDatabase.DeleteObject(job))
                            {
                                log.Error($"Failed to delete BrokenItemCraft entry for {job.ObjectId}! This could result in a dupe!");
                            }
                        }
                        else
                            player.SendSystemMessage("An error occurred placing the reward in your backpack.");
                    }
                    else
                    {
                        String inputName = GameServer.Instance.IDatabase.SelectObject<DbItemTemplate>(DB.Column("Id_nb").IsEqualTo(recipe.Input_id_nb)).Name;
                        player.SendSystemMessage($"Job {inputName} -> {outputName} @ {job.CompletionTime} is processing for you at this keep");
                    }
                }
            }

            return true;
        }

        protected override void SetRespawnTime()
        {
            RespawnInterval = 5000;
        }

        private void OnReceiveItem(DOLEvent e, object sender, EventArgs args)
        {
            if (!(args is ReceiveItemEventArgs receiveArgs))
                return;

            if (!(receiveArgs.Source is GamePlayer player))
                return;

            if (!RealmMatches(receiveArgs.Source))
                return;

            var item = receiveArgs.Item;

            var brokenItemRecipe = GameServer.Database.SelectObject<DbBrokenItemRecipe>(DB.Column("Input_id_nb").IsEqualTo(item.ITemplate_Id));

            if (brokenItemRecipe != null)
                ProcessBrokenItemTurnIn(player, (GameInventoryItem)item, brokenItemRecipe);
        }

        /* PSEUDOCODE / PLAN:
         * - When a player turns in a broken item to the artisan:
         *   - If recipe.CraftTime == 0:
         *     - Restore immediately: determine output name/template, notify player, create output item,
         *       remove broken from player inventory, add output to player's backpack.
         *   - Else (requires scheduling):
         *     - Check if the player already has a scheduled job for this recipe; if so, notify and return.
         *     - Notify the player that the artisan will begin restoring the item.
         *     - Attempt to schedule the job (await ScheduleJob).
         *       - On success: remove the broken item from player's inventory.
         *       - Determine the outputTier by inspecting the input template's Object_Type.
         *       - ONLY broadcast messages to online players if outputTier is NOT "common".
         *         - Build base/friendly/hostile messages and send them to online players.
         *
         * - Implementation details:
         *   - Keep method signature async void as existing code.
         *   - Preserve existing database lookups and inventory operations.
         *   - Add a conditional around the broadcasting logic to skip it when outputTier == "common".
         */
        private async void ProcessBrokenItemTurnIn(GamePlayer player, GameInventoryItem broken, DbBrokenItemRecipe recipe)
        {
            if (recipe.CraftTime == 0)
            {
                string outputName = GameServer.Instance.IDatabase.SelectObject<DbItemTemplate>(DB.Column("Id_nb").IsEqualTo(recipe.Output_id_nb)).Name;
                player.SendSystemMessage($"The artisan has restored the broken {broken.Name}, yielding {outputName}!");

                DbItemTemplate outputTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(recipe.Output_id_nb);

                DbInventoryItem output = GameInventoryItem.Create(outputTemplate);
                player.Inventory.RemoveItem(broken);
                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, output);
            }
            else
            {
                if (GameServer.Instance.KeepActivitiesService.GetJobsAtKeepForPlayer(Component.Keep.Name, player.ObjectId)
                    .Any(j => j.ParentRecipeId.Equals(recipe.ObjectId)))
                {
                    player.SendSystemMessage("The artisan is already restoring this type of item for you");
                    return;
                }

                player.SendSystemMessage($"The artisan will begin the process of restoring the broken item");
                if (await GameServer.Instance.KeepActivitiesService.ScheduleJob(Component.Keep.Name, player.ObjectId, recipe))
                {
                    player.Inventory.RemoveItem(broken);

                    DbItemTemplate inputTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(recipe.Input_id_nb);
                    string outputTier = inputTemplate.Object_Type == 85 ? "common" : "fabled";

                    // Do not broadcast any message if the output tier is common
                    if (outputTier != "common")
                    {
                        string baseMessage = $"{player.Name} has begun the process of restoring a {outputTier} relic at {Component.Keep.Name}!";

                        string friendlyMessage = $"{baseMessage} If an enemy realm captures the keep before the work is completed, they will claim the spoils of war!";
                        string hostileMessage = $"{baseMessage} Capture the keep to foil their plans and be rewarded!";

                        foreach (GamePlayer onlinePlayer in ClientService.Instance.GetPlayers())
                        {
                            if (onlinePlayer.Realm == player.Realm)
                            {
                                onlinePlayer.Out.SendMessage(friendlyMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                            else
                            {
                                onlinePlayer.Out.SendMessage(hostileMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                    }
                }
            }
        }

        private bool RealmMatches(GameLiving player)
        {
            if (player.Realm == Realm)
            {
                return true;
            }

            log.Debug("Realm check failed");
            return false;
        }
    }
}
