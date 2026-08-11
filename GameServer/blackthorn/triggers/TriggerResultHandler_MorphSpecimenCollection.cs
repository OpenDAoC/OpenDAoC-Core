using System;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace DOL.GS
{
    public class TriggerResultHandler_MorphSpecimenCollection : TriggerResultHandler
    {
        private const string ActiveTimerKey = "MorphSpecimenCollectionTimer";

        public override void Handle(BTPlayer player, Trigger trigger, EventArgs args, string data)
        {
            if (player == null || trigger?.DBTrigger == null)
                return;

            if (player.TempProperties.GetProperty<int>("InfiltrationDisguise") <= 0)
            {
                player.Out.SendMessage("The fiend recoils. You need to hold the right shape before it will let you close enough.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.TempProperties.GetProperty<ECSGameTimer>(ActiveTimerKey) is { IsAlive: true })
            {
                player.Out.SendMessage("You are already drawing a specimen. Stay still.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            GameNPC target = (args as InteractWithEventArgs)?.Target as GameNPC;
            if (target == null)
                return;

            MorphSpecimenConfig config = MorphSpecimenConfig.Parse(data);
            if (config == null)
            {
                player.Out.SendMessage("Something went wrong with the specimen collection.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            target.Emote(eEmote.PlayerListen);
            player.Emote(eEmote.PlayerPickup);
            player.Out.SendTimerWindow("Collecting specimen", config.Seconds);
            player.Out.SendMessage("You settle beside the fiend and begin drawing a specimen. Do not move.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            ECSGameTimer timer = new(player, t => FinishCollection(t, trigger.DBTrigger.OwnerID, config), config.Seconds * 1000);
            timer.Properties.SetProperty("startX", player.X);
            timer.Properties.SetProperty("startY", player.Y);
            timer.Properties.SetProperty("startZ", player.Z);
            player.TempProperties.SetProperty(ActiveTimerKey, timer);
        }

        private int FinishCollection(ECSGameTimer timer, string ownerId, MorphSpecimenConfig config)
        {
            if (timer.Owner is not BTPlayer player)
                return 0;

            player.TempProperties.RemoveProperty(ActiveTimerKey);

            int startX = timer.Properties.GetProperty<int>("startX");
            int startY = timer.Properties.GetProperty<int>("startY");
            int startZ = timer.Properties.GetProperty<int>("startZ");

            if (player.X != startX || player.Y != startY || player.Z != startZ)
            {
                player.Out.SendMessage("The specimen spoils as you move.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return 0;
            }

            DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(config.ItemId);
            if (itemTemplate == null)
            {
                player.Out.SendMessage("Something went wrong creating the specimen.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return 0;
            }

            if (!player.Inventory.AddTemplate(GameInventoryItem.Create(itemTemplate), 1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                player.Out.SendMessage("Your backpack is full. Clear space before collecting another specimen.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return 0;
            }

            player.Inventory.CommitChanges();
            player.Out.SendMessage($"You collect {itemTemplate.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            AdvanceQuestStep(player, ownerId);
            return 0;
        }

        private static void AdvanceQuestStep(BTPlayer player, string ownerId)
        {
            if (!int.TryParse(ownerId, out int questStepId))
                return;

            foreach (PlayerRewardQuestProgress quest in player.QuestList.Keys.OfType<PlayerRewardQuestProgress>().ToList())
            {
                if (quest.CurrentGoal?.ID == questStepId)
                    quest.AdvanceQuestStep(null);
            }
        }

        private sealed class MorphSpecimenConfig
        {
            public string ItemId { get; init; }
            public int Seconds { get; init; }

            public static MorphSpecimenConfig Parse(string data)
            {
                string[] parts = (data ?? string.Empty).Split('|');
                if (parts.Length == 0 || string.IsNullOrWhiteSpace(parts[0]))
                    return null;

                int seconds = 10;
                if (parts.Length > 1 && int.TryParse(parts[1], out int parsedSeconds))
                    seconds = Math.Max(1, parsedSeconds);

                return new MorphSpecimenConfig
                {
                    ItemId = parts[0].Trim(),
                    Seconds = seconds,
                };
            }
        }
    }
}
