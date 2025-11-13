using System;
using DOL.Database;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS.RealmAbilities
{
    public class AtlasOF_BattleYell : TimedRealmAbility
    {
        public AtlasOF_BattleYell(DbAbility dba, int level) : base(dba, level) { }

        private const int m_radius = 500;
        private int m_tauntValue = 0;

        public override int MaxLevel { get { return 1; } }
        public override int CostForUpgrade(int level) { return 14; }
        public override int GetReUseDelay(int level) { return 900; } // 15 mins


        public override void Execute(GameLiving living)
        {
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED))
                return;

            if (living is not GamePlayer caster)
                return;

            m_tauntValue = GetTauntValue();
            
            // Send initial feedback to the caster
            caster.Out.SendMessage("You let out a mighty battle yell!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);

            // Send howl animation to all players in visibility distance
            foreach (GamePlayer player in caster.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (!player.IsIgnoring(caster))
                {
                    player.Out.SendEmoteAnimation(caster, eEmote.Howl);
                    // Send Bolstering Roar spell effect (visual/sound)
                    player.Out.SendSpellEffectAnimation(caster, caster, 14376, 0, false, 1);
                }
            }

            // Handle all enemies in radius
            foreach (GameNPC npc in caster.GetNPCsInRadius((ushort)m_radius))
            {
                if (!GameServer.ServerRules.IsAllowedToAttack(caster, npc, true))
                    continue;
                
                // Instantly kill Theurgist pets
                if (npc.Brain is TheurgistPetBrain)
                {
                    foreach (GamePlayer player in caster.GetPlayersInRadius(4000))
                    {
                        player.Out.SendMessage($"{caster.Name}'s battle yell shatters the {npc.Name}!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                    }
                    npc.TakeDamage(null, eDamageType.Natural, npc.Health + 1, 0);
                    continue;
                }
                
                // Instantly kill FnF shroom pets
                if (npc.Brain is TurretFNFBrain)
                {
                    foreach (GamePlayer player in caster.GetPlayersInRadius(4000))
                    {
                        player.Out.SendMessage($"{caster.Name}'s battle yell destroys the {npc.Name}!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                    }
                    npc.TakeDamage(null, eDamageType.Natural, npc.Health + 1, 0);
                    continue;
                }

                // Apply enhanced aggro to other player pets
                if (npc.Brain is ControlledMobBrain petBrain && petBrain is not NecromancerPetBrain)
                {
                    foreach (GamePlayer player in caster.GetPlayersInRadius(4000))
                    {
                        player.Out.SendMessage($"{caster.Name}'s battle yell enrages the {npc.Name}!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                    }
                    
                    // Get the current highest aggro amount and add 10% buffer to place caster at top
                    var orderedAggro = petBrain.GetOrderedAggroList();
                    long highestAggro = orderedAggro.Count > 0 ? orderedAggro[0].AggroAmount : 0;
                    long tauntAmount = Math.Max(m_tauntValue * 2, (long)(highestAggro * 1.1));
                    petBrain.AddToAggroList(caster, (int)tauntAmount);
                }
            
                // Apply normal taunt to regular enemy NPCs
                if (npc.Brain is StandardMobBrain mobBrain)
                {
                    foreach (GamePlayer player in caster.GetPlayersInRadius(4000))
                    {
                        player.Out.SendMessage($"{caster.Name}'s battle yell provokes the {npc.Name}!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                    }
                    mobBrain.AddToAggroList(caster, m_tauntValue);
                }
            }

            // Disable the ability for the reuse delay since we're not casting a spell
            DisableSkill(living);
        }

        private int GetTauntValue()
        {
            switch (Level)
            {
                case 1: return 100;
                case 2: return 200;
                case 3: return 300;
                default: return 100;
            }
        }
        
    }
}
