using DOL.AI;
using DOL.Database;

namespace DOL.GS
{
    public class DisplayModel : GameNPC
    {
        private GamePlayer m_displayedPlayer;

        public DisplayModel(GamePlayer player, DbInventoryItem item)
        {
            m_displayedPlayer = player;
            //player model contains 5 bits of extra data that causes issues if used
            //for an NPC model. we do this to drop the first 5 bits and fill w/ 0s
            ushort tmpModel =  (ushort) (player.Model << 5);
            tmpModel = (ushort) (tmpModel >> 5);

            //Fill the object variables
            this.Level = player.Level;
            this.Realm = player.Realm;
            this.Model = tmpModel;
            //mob.Model = 8;
            this.Name = player.Name + "'s Reflection";
            this.MaxSpeedBase = 200;
            this.GuildName = "A Faded You";
            this.Size = 50;
            
            var template = new GameNpcInventoryTemplate();
            foreach (var invItem in player.Inventory.EquippedItems)
            {
                template.AddNPCEquipment((eInventorySlot)invItem.Item_Type, invItem.Model, invItem.Color, invItem.Effect, invItem.Extension);
            }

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

        public override bool RemoveFromWorld()
        {
            // Skip brain cleanup since we have no brain
            if (!ObjectState.Equals(eObjectState.Active))
                return false;

            ObjectState = eObjectState.Inactive;
            
            if (CurrentRegion != null)
            {
                CurrentRegion.RemoveObject(this);
            }
            
            return true;
        }

        public override void Delete()
        {
            RemoveFromWorld();
        }

        public override bool Interact(GamePlayer player)
        {
            player.Out.SendLivingEquipmentUpdate(this);
            return true;
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            // Only visible to the player this reflection was created for
            if (checkObject is GamePlayer player)
            {
                return player == m_displayedPlayer && base.IsVisibleTo(checkObject);
            }
            return false;
        }

        public override bool AddToWorld()
        {
            // Set the spawn tick for auto-despawn after 120 seconds
            m_spawnTick = GameLoop.GameLoopTime + 120*1000;
            
            // Actually add to world - the IsVisibleTo override ensures only the intended player sees it
            return base.AddToWorld();
        }
    }
}
