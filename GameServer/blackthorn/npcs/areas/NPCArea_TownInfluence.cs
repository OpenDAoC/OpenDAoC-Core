using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class NPCArea_TownInfluence : NPCArea
    {
        private string _name;
        
        public override string Name
        {
            get => _name;
            set
            {
                _name = value;
                
                // Check if a DBEntityInfluence record exists with this name
                if (!string.IsNullOrEmpty(_name))
                {
                    var entityInfluence = GameServer.Database.FindObjectByKey<DBEntityInfluence>(_name);
                    
                    // If it doesn't exist, create it
                    if (entityInfluence == null)
                    {
                        entityInfluence = new DBEntityInfluence
                        {
                            Name = _name
                        };
                        
                        GameServer.Database.AddObject(entityInfluence);
                        Console.WriteLine($"Created new DBEntityInfluence record for '{_name}'");
                    }
                }
            }
        }

        public override string DisplayMessage => $"Town Influence: {Name}";

        public override bool AddToWorld()
        {
            Flags = GameNPC.eFlags.INVISIBLETOPLAYERS | GameNPC.eFlags.PEACE;  // Set flags to make it invisible to players
            return base.AddToWorld();
        }

        public override int RespawnInterval { get => 11; set => base.RespawnInterval = value; }

        public override bool Interact(GamePlayer player)
        {
            if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                SayTo(player, $"This is a Town Influence area for '{Name}'.");
            }
            return base.Interact(player);
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);
            
            // Additional functionality can be added here
            // For example, you might want to update player's influence with this town
            // or trigger other town-related events
        }

        public override ushort Model { get => 10; set => base.Model = value; }
    }
}
