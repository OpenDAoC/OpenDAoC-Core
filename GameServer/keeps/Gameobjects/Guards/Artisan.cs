using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using Quartz;
using System;
using System.Collections;
using System.Threading.Tasks;

namespace DOL.GS.Keeps
{
    public class Artisan : GameKeepGuard
    {
        public override eFlags Flags
        {
            get { return eFlags.PEACE; }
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
            log.Info("Interacting");
            if (!base.Interact(player))
            {
                log.Info("Failed to interact");
                return false;
            }

            if (player.Realm != Realm)
            {
                log.Info("Realm check failed");
                return false;
            }
                

            TurnTo(player, 5000);

            // TODO: Show item processing queues
            log.Info($"Getting jobs at {Component.Keep.Name}");
            var jobs = GameServer.Instance.KeepAcitivitiesService.GetJobsAtKeep(Component.Keep.Name);

            log.Info($"Found {jobs.Count} jobs at {Component.Keep.Name}");
            foreach (var job in jobs)
            {
                log.Info($"{job.Player}: {job.Input} - {job.Output} @ {job.FinishTime}");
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

            var item = receiveArgs.Item;

            var brokenItemRecipe = GameServer.Database.SelectObject<DbBrokenItemRecipe>(DB.Column("Input_id_nb").IsEqualTo(item.ITemplate_Id));

            if (brokenItemRecipe != null)
                ProcessBrokenItemTurnIn(player, (GameInventoryItem)item, brokenItemRecipe);
        }

        private void ProcessBrokenItemTurnIn(GamePlayer player, GameInventoryItem broken, DbBrokenItemRecipe recipe)
        {
            if (recipe.CraftTime == 0)
            {
                player.Out.SendMessage($"The artisan has restored the broken {broken.Name}, yielding {recipe.Output_id_nb}!",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);

                DbItemTemplate outputTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(recipe.Output_id_nb);

                DbInventoryItem output = GameInventoryItem.Create(outputTemplate);
                player.Inventory.RemoveItem(broken);
                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, output);
            }

            else
            {
                player.Out.SendMessage($"The artisan will begin the process of restoring the broken item",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (GameServer.Instance.KeepAcitivitiesService.ScheduleJob(Component.Keep.Name, player.ObjectId, recipe))
                    player.Inventory.RemoveItem(broken);
            }
        }
    }
}
