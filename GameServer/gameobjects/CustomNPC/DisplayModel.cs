using DOL.AI;
using DOL.Database;

namespace DOL.GS
{
    public class DisplayModel : GameNPC
    {
        private GamePlayer m_displayedPlayer;
        private ECSGameTimer _despawnTimer;
        private bool _allowVisibilityOverride = false;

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
            // Allow temporary visibility override during initial creation/setup
            if (_allowVisibilityOverride)
                return base.IsVisibleTo(checkObject);
                
            if (checkObject is GamePlayer player)
            {
                return player == m_displayedPlayer && base.IsVisibleTo(checkObject);
            }
            return false;
        }

        public override bool AddToWorld()
        {
            // Temporarily allow visibility to the intended player for initial creation
            _allowVisibilityOverride = true;
            
            if (!base.AddToWorld())
            {
                _allowVisibilityOverride = false;
                return false;
            }
            
            // Restore visibility restriction after adding to world
            _allowVisibilityOverride = false;
            
            // Explicitly send NPC creation to the player's client
            // This is needed because IsVisibleTo() restricts visibility to one player
            if (m_displayedPlayer != null && m_displayedPlayer.Client != null)
            {
                m_displayedPlayer.Out.SendNPCCreate(this);
                m_displayedPlayer.Out.SendLivingEquipmentUpdate(this);
            }
            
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
            // Stop the despawn timer
            _despawnTimer?.Stop();
            _despawnTimer = null;
            
            // Explicitly remove from player's client
            if (m_displayedPlayer != null && m_displayedPlayer.Client != null)
            {
                m_displayedPlayer.Out.SendObjectRemove(this);
            }
            
            // Don't call GameNPC.RemoveFromWorld() because it tries to call Brain.Stop()
            // Instead, call GameLiving.RemoveFromWorld() directly
            if (ObjectState == eObjectState.Active)
            {
                // Remove from region
                if (CurrentRegion != null)
                {
                    CurrentRegion.RemoveObject(this);
                }
                
                ObjectState = eObjectState.Inactive;
                return true;
            }
            
            return false;
        }

        public override void Delete()
        {
            // Stop the despawn timer
            _despawnTimer?.Stop();
            _despawnTimer = null;
            
            // Remove from world first
            if (ObjectState == eObjectState.Active)
            {
                RemoveFromWorld();
            }
            
            // Don't call Brain.Stop() since we don't have a brain
            // Just call the base GameObject.Delete() to skip GameNPC.Delete()
            StopFollowing();
            TempProperties.RemoveProperty("CHARMED_TICK_PROP");
            
            // Call GameObject.Delete directly instead of base which would be GameNPC.Delete
            ObjectState = eObjectState.Deleted;
        }
    }
}
