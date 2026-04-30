using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.Language;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class NPCArea_TownInfluence : ExplorationAreaControllerNPC
    {
        public static List<NPCArea_TownInfluence> Towns
        {
            get;
            set;
        } = new List<NPCArea_TownInfluence>();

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

        public override void OnAfterAddToWorld()
        {
            base.OnAfterAddToWorld();

            /*
            bool hasEchoesNpc = false;
            bool hasLootRecNpc = false;

            var nearbyNpcs = this.GetNPCsInRadius(10000).Where(a => a.Realm != eRealm.None && !a.Flags.HasFlag(eFlags.CANTTARGET) && !a.Flags.HasFlag(eFlags.DONTSHOWNAME)).ToList();
            if (nearbyNpcs.Count > 2)
            {
                log.Info($"{this.Name} has {nearbyNpcs.Count} npcs nearby for town");
                GameNPC echoesNpc = nearbyNpcs[Util.Random(0, nearbyNpcs.Count - 1)];
                GameNPC lootRecNPC = nearbyNpcs[Util.Random(0, nearbyNpcs.Count - 1)];
                for (int i = 1; i <= 10; i++)
                {
                    if (echoesNpc.Name != lootRecNPC.Name)
                    {
                        break;
                    }
                    lootRecNPC = nearbyNpcs[Util.Random(0, nearbyNpcs.Count - 1)];
                }
                log.Info($"{this.Name} picked {echoesNpc.Name} for echoes, {lootRecNPC.Name} for loot recs");

                var gameQuests = GameObject.DataQuestCache.ToList();
                DQRewardQ quest = gameQuests.FirstOrDefault(a => a.Name == $"Echoes of {this.Name}");
                if (quest == null)
                {
                    log.Info($"echoes quest missing for {Name}, creating");
                    DBRewardQuest dbQuest = new DBRewardQuest()
                    {
                        ClassType = $"Blackthorn.GS.Quests.EchoesZoneQuest",
                        Name = $"Echoes of {this.Name}",
                        Creator = $"town",
                        StartTime = DateTime.UtcNow,
                        StartObject = new Dictionary<string, string>()
                        {
                            {"InternalID", echoesNpc.InternalID },
                        },
                        Dirty = true,
                        AllowAdd = true
                    };
                    GameServer.Database.AddObject(dbQuest);
                    GameObject.DataQuestCache.Add(new DQRewardQ(dbQuest, new List<DBRewardQuestStep>()));
                }
            }*/
            var nearbyNpcs = this.GetNPCsInRadius(10000).Where(a => a.Realm != eRealm.None && !a.Flags.HasFlag(eFlags.CANTTARGET) && !a.Flags.HasFlag(eFlags.DONTSHOWNAME)).ToList();

            /*
            foreach (GameNPC npc in nearbyNpcs)
            {
                if (npc.Realm == eRealm.None) continue;
                if (npc.Flags.HasFlag(eFlags.CANTTARGET)) continue;
                if (npc.Flags.HasFlag(eFlags.DONTSHOWNAME)) continue;

                Trigger trigger = new Trigger(
                    new DBTrigger()
                    {
                        ObjectId = $"temp_town_{npc.InternalID}",
                        Type = EPlayerAction.InteractWithNPC.GetStringValue(),
                        CustomActionPredicate = null,
                        OwnerType = ETriggerOwnerType.NPC.GetStringValue(),
                        OwnerID = npc.InternalID,
                    },
                    new List<DBTriggerResult>()
                    {
                        new DBTriggerResult() {
                            Type = ETriggerResult.CustomClass.GetStringValue(),
                            Data = typeof(TriggerResult_TownInteractionHandler).FullName,
                            TriggerID = $"temp_town_{npc.InternalID}",
                        }
                    }
                );
                trigger.Load();
                TriggerManager.AddTrigger(trigger);
            }*/
        }

        public override string DisplayMessage => $"Town Influence: {Name}";

        public override bool AddToWorld()
        {
            Flags = GameNPC.eFlags.INVISIBLETOPLAYERS | GameNPC.eFlags.PEACE;  // Set flags to make it invisible to players

            if (!Towns.Contains(this))
            {
                Towns.Add(this);
            }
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
