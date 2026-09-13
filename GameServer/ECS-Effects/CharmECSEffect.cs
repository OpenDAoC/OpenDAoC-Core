using DOL.AI.Brain;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using DOL.Language;

namespace DOL.GS
{
    public class CharmECSGameEffect : ECSGameSpellEffect
    {
        public CharmECSGameEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override void OnStartEffect()
        {
            if (IsBeingReplaced)
                return;

            if (Owner is not GameNPC charmNpc)
                return;

            CharmSpellHandler charmSpellHandler = SpellHandler as CharmSpellHandler;
            ControlledMobBrain newBrain = new(SpellHandler.Caster);
            charmNpc.AddBrain(newBrain);
            charmNpc.TargetObject = null;

            if (SpellHandler.Caster is GamePlayer playerCaster)
            {
                // Message: "{0}The slough serpent} is now enthralled!"
                if (!string.IsNullOrEmpty(SpellHandler.Spell.Message1))
                    Message.SystemToArea(charmNpc, Util.MakeSentence(SpellHandler.Spell.Message1, charmNpc.GetName(0, true)), eChatType.CT_System, charmNpc, playerCaster);

                // Message: {0} is now under your control.
                if (!string.IsNullOrEmpty(SpellHandler.Spell.Message2))
                    charmSpellHandler.MessageToCaster(Util.MakeSentence(SpellHandler.Spell.Message2, charmNpc.GetName(0, true)), eChatType.CT_Spell);
                else
                    charmSpellHandler.MessageToCaster(LanguageMgr.GetTranslation(playerCaster.Client, "GamePlayer.GamePet.StartSpell.UnderControl", charmNpc.GetName(0, true)), eChatType.CT_Spell);

                playerCaster.AddControlledBrain(newBrain);
            }

            ClientService.CreateObjectForPlayers(charmNpc);
            charmSpellHandler.SendEffectAnimation(charmNpc, 0, false, 1);
            if (EffectListService.GetEffectOnTarget(charmNpc, eEffect.SeveringTheTether) is AtlasOF_SeveringTheTetherECSEffect severingEffect)
            {
                severingEffect.ApplyBrain(newBrain);
            }
        }

        public override void OnStopEffect()
        {
            if (IsBeingReplaced)
                return;

            if (Owner is not GameNPC charmNpc)
                return;

            // Mentalists clear crowd control effects when releasing pets, Minstrels do not
            if (SpellHandler.Caster is GamePlayer caster && 
                caster.CharacterClass?.ID == (int)eCharacterClass.Mentalist)
            {
                foreach (ECSGameSpellEffect effect in charmNpc.effectListComponent.GetSpellEffects())
                {
                    if (effect.EffectType is eEffect.Stun)
                        continue;

                    if (effect.TriggersImmunity || effect is ECSImmunityEffect)
                        effect.End();
                }
            }

            ControlledMobBrain oldBrain = SpellHandler.Caster.ControlledBrain as ControlledMobBrain;
            SpellHandler.Caster.RemoveControlledBrain(oldBrain);
            bool keepSongAlive = false;

            if (oldBrain != null)
            {
                oldBrain.ClearAggroList();
                charmNpc.StopMoving();
                charmNpc.StopAttack();
                charmNpc.StopCurrentSpellcast();
                charmNpc.RemoveBrain(oldBrain);

                if (charmNpc.Brain == null)
                    charmNpc.AddBrain(new StandardMobBrain());

                IOldAggressiveBrain aggroBrain = charmNpc.Brain as IOldAggressiveBrain;

                if (aggroBrain != null)
                {
                    aggroBrain.ClearAggroList();

                    if (SpellHandler.Spell.Pulse != 0 &&
                        SpellHandler.Caster.ObjectState is GameObject.eObjectState.Active &&
                        SpellHandler.Caster.IsAlive &&
                        !SpellHandler.Caster.IsStealthed)
                    {
                        aggroBrain.AddToAggroList(SpellHandler.Caster, SpellHandler.Caster.LevelToUse * 10);
                        charmNpc.StartAttack(SpellHandler.Caster);
                        charmNpc.LastAttackedByEnemyTickPvE = GameLoop.GameLoopTime;
                    }
                }

                // Remove NPC with new brain from all attackers aggro list.
                foreach (GameLiving attacker in charmNpc.attackComponent.AttackerTracker.Attackers)
                {
                    if (attacker is GameNPC npcAttacker && npcAttacker.Brain is IOldAggressiveBrain attackerAggroBrain)
                    {
                        attackerAggroBrain.RemoveFromAggroList(charmNpc);
                        attackerAggroBrain.AddToAggroList(SpellHandler.Caster, SpellHandler.Caster.Level * 10);
                        npcAttacker.StartAttack(SpellHandler.Caster);
                        npcAttacker.LastAttackedByEnemyTickPvE = GameLoop.GameLoopTime;
                    }
                }

                charmNpc.TempProperties.SetProperty(GameNPC.CHARMED_TICK_PROP, charmNpc.CurrentRegion.Time);

                foreach (GamePlayer playerInRadius in charmNpc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (charmNpc.IsAlive)
                    {
                        playerInRadius.Out.SendNPCCreate(charmNpc);

                        if (charmNpc.Inventory != null)
                            playerInRadius.Out.SendLivingEquipmentUpdate(charmNpc);

                        playerInRadius.Out.SendObjectGuildID(charmNpc, null);
                    }
                }

                keepSongAlive = charmNpc.IsAlive && charmNpc.IsWithinRadius(SpellHandler.Caster, ControlledMobBrain.MAX_OWNER_FOLLOW_DIST);

                if (aggroBrain != null)
                {
                    StandardMobBrain newBrain = aggroBrain as StandardMobBrain;

                    if (EffectListService.GetEffectOnTarget(charmNpc, eEffect.SeveringTheTether) is AtlasOF_SeveringTheTetherECSEffect severingEffect)
                    {
                        newBrain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                        newBrain.AddToAggroList(SpellHandler.Caster, 999999, true);
                        charmNpc.StartAttack(SpellHandler.Caster);
                        charmNpc.LastAttackedByEnemyTickPvE = GameLoop.GameLoopTime;
                    }
                }
            }

            if (!keepSongAlive)
            {
                ECSPulseEffect song = EffectListService.GetPulseEffectOnTarget(SpellHandler.Caster, SpellHandler.Spell);
                song?.End();
            }
        }
    }
}
