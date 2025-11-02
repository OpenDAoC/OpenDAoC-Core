using DOL.AI;
using DOL.Database;

namespace DOL.GS
{
    public class DisplayModel : GameNPC
    {
        private GamePlayer m_displayedPlayer;
        private ECSGameTimer _despawnTimer;

        public DisplayModel(GamePlayer player, DbInventoryItem item)
        {
            m_displayedPlayer = player;
            
            // Player model contains 5 bits of extra data that causes issues for NPCs
            // Drop the first 5 bits and fill with 0s
            ushort tmpModel = (ushort)(player.Model << 5);
            tmpModel = (ushort)(tmpModel >> 5);
            
            // Copy player appearance
            this.Level = player.Level;
            this.Realm = player.Realm;
            this.Model = tmpModel;
            this.Size = (byte)player.Size;
            this.Name = player.Name + "'s Reflection";
            this.MaxSpeedBase = 0;
            this.GuildName = "A Faded You";
            this.Flags = eFlags.PEACE;
            
            // Copy player equipment with colors/effects
            var template = new GameNpcInventoryTemplate();
            foreach (var invItem in player.Inventory.EquippedItems)
            {
                template.AddNPCEquipment((eInventorySlot)invItem.Item_Type, invItem.Model, invItem.Color, invItem.Effect, invItem.Extension);
            }

            // Replace with pattern item if provided
            if (item != null)
            {
                if(template.GetItem((eInventorySlot)item.Item_Type) != null)
                    template.RemoveNPCEquipment((eInventorySlot)item.Item_Type);
                template.AddNPCEquipment((eInventorySlot)item.Item_Type, item.Model, item.Color, item.Effect, item.Extension);
            }
            
            this.Inventory = template.CloseTemplate();
        }

        public override ABrain SetOwnBrain(ABrain brain)
        {
            // Every created NPC receives a default brain trough this method.
            return null;
        }

        public override bool Interact(GamePlayer player)
        {
            player.Out.SendLivingEquipmentUpdate(this);
            return true;
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            if (checkObject is GamePlayer player)
            {
                return player == m_displayedPlayer && base.IsVisibleTo(checkObject);
            }
            return false;
        }

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;
            
            // Auto-despawn after 120 seconds
            _despawnTimer = new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(DespawnCallback), 120000);
            return true;
        }

        private int DespawnCallback(ECSGameTimer timer)
        {
            Delete();
            return 0;
        }

        public override bool RemoveFromWorld()
        {
            _despawnTimer?.Stop();
            _despawnTimer = null;
            return base.RemoveFromWorld();
        }
    }
}
