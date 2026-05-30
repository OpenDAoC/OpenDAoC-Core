using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using System;

namespace DOL.GS
{
    public class KeepReforgeSpoilsChest : GameStaticItem
    {
        public eRealm OwningRealm { get; set; }
        public int AlbionResources { get; set; }
        public int MidgardResources { get; set; }
        public int HiberniaResources { get; set; }
        public string RewardTemplateId { get; set; }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (player == null || player.Realm != OwningRealm)
            {
                player?.Out.SendMessage("The captured spoils reject your claim.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            int resourcesGiven = GiveResource(player, eRealm.Albion, AlbionResources)
                + GiveResource(player, eRealm.Midgard, MidgardResources)
                + GiveResource(player, eRealm.Hibernia, HiberniaResources);

            if (!string.IsNullOrWhiteSpace(RewardTemplateId))
            {
                DbItemTemplate template = StartDbCache.GetItemTemplate(RewardTemplateId)
                    ?? GameServer.Database.FindObjectByKey<DbItemTemplate>(RewardTemplateId);
                if (template != null)
                {
                    GameInventoryItem reward = GameInventoryItem.Create(template);
                    reward.Creator = "Keep Reforge Spoils";
                    player.ReceiveItem(null, reward);
                }
            }

            player.Out.SendMessage($"You claim the keep reforge spoils: {resourcesGiven} resources{(string.IsNullOrWhiteSpace(RewardTemplateId) ? "." : " and a matched item.")}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            Delete();
            return true;
        }

        private static int GiveResource(GamePlayer player, eRealm realm, int amount)
        {
            if (player == null || amount <= 0)
                return 0;

            DbItemTemplate template = KeepReforgeService.EnsureFrontierResourceTemplate(realm);
            if (template == null)
                return 0;

            int remaining = amount;
            int given = 0;
            while (remaining > 0)
            {
                GameInventoryItem item = GameInventoryItem.Create(template);
                item.Count = Math.Min(KeepReforgeService.FrontierResourceCarryCap, remaining);
                if (!player.ReceiveItem(null, item))
                    break;

                given += item.Count;
                remaining -= item.Count;
            }

            return given;
        }
    }
}
