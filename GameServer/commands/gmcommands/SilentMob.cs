using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd("&silentmob", //command to handle
        ePrivLevel.GM, //minimum privelege level
        "Mob creation and modification commands.", //command description
        "/silentmob create [amount] - creates [amount] mobs at the player's location",
        "/silentmob create [amount] [radius] - creates [amount] mobs in a [radius] around the player",
        "/silentmob clear [radius] - deletes all spam mobs in a [radius] around the player"
    )]
    public class SilentMobCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length <= 2)
            {
                DisplaySyntax(client);
                return;
            }

            // if (args.Length == 2)
            // {
            //     //create one mob
            //     string theType = "DOL.GS.SpamMob.SpamMobNPC";
            //     byte realm = 0;
            //
            //     //Create a new mob
            //     GameNPC mob = null;
            //
            //     foreach (Assembly script in ScriptMgr.GameServerScripts)
            //     {
            //         try
            //         {
            //             client.Out.SendDebugMessage(script.FullName);
            //             mob = (GameNPC)script.CreateInstance(theType, false);
            //
            //             if (mob != null)
            //                 break;
            //         }
            //         catch (Exception e)
            //         {
            //             client.Out.SendMessage(e.ToString(), eChatType.CT_System, eChatLoc.CL_PopupWindow);
            //         }
            //     }
            //
            //     if (mob == null)
            //     {
            //         client.Out.SendMessage("There was an error creating an instance of " + theType + "!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //         return;
            //     }
            //
            //     //Fill the object variables
            //     mob.X = client.Player.X;
            //     mob.Y = client.Player.Y;
            //     mob.Z = client.Player.Z;
            //     mob.CurrentRegion = client.Player.CurrentRegion;
            //     mob.Heading = client.Player.Heading;
            //     mob.Level = 50;
            //     mob.Realm = (eRealm)realm;
            //     mob.Name = "Spam Mob";
            //     mob.Model = 34;
            //
            //     //Fill the living variables
            //     mob.CurrentSpeed = 0;
            //     mob.MaxSpeedBase = 200;
            //     mob.GuildName = "Burn Baby Burn";
            //     mob.Size = 50;
            //     mob.Flags |= GameNPC.eFlags.PEACE;
            //     mob.Flags ^= GameNPC.eFlags.PEACE;
            //     mob.AddToWorld();
            //     //mob.LoadedFromScript = false; // allow saving
            //     //mob.SaveIntoDatabase();
            //     //client.Out.SendMessage("Mob created: OID=" + mob.ObjectID, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //     //client.Out.SendMessage("The mob has been created with the peace flag, so it can't be attacked, to remove type /mob peace", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            // }

            if (args.Length == 3)
            {
                if (args[1].Equals("clear"))
                {
                    ushort radius;
                    if (ushort.TryParse(args[2], out radius))
                    {
                        if (radius < 0) radius = 0;
                        if (radius > 5000) radius = 5000;

                        foreach (GameNPC npc in client.Player.GetNPCsInRadius(radius))
                            if (npc.Realm == eRealm.None && (npc is SpamMob.SpamMobNPC))
                                remove(npc);
                    }
                    else
                        DisplayMessage(client.Player, "Radius not valid");
                }
                
                if (args[1].Equals("create"))
                {
                    int temp = 0;
                    int.TryParse(args[2], out temp);
                    if (temp == 0)
                    {
                        DisplayMessage(client.Player, "Amount not valid, using default value of 1");
                        temp = 1;
                    }
                    SpawnSpamMob(client, temp);
                }
                //create multiple mobs
            }
            
            if (args.Length == 4)
            {
                if (args[1].Equals("create"))
                {
                    int temp = 0;
                    int.TryParse(args[2], out temp);
                    if (temp == 0)
                    {
                        temp = 1;   
                    }
                    
                    int radius;
                    if (int.TryParse(args[3], out radius))
                    {
                        SpawnSpamMob(client, temp, radius);
                    }
                    else
                    {
                        DisplayMessage(client.Player, "Radius not valid");
                    }
                    
                }
                //create multiple mobs
            }
        }

        public void SpawnSpamMob(GameClient client, int number, int radius = 0)
        {
            for (int i = 0; i < number; i++)
            {
                string theType = "DOL.GS.SpamMob.SilentMob";
                byte realm = 0;

                //Create a new mob
                GameNPC mob = null;

                foreach (Assembly script in ScriptMgr.GameServerScripts)
                {
                    try
                    {
                        client.Out.SendDebugMessage(script.FullName);
                        mob = (GameNPC) script.CreateInstance(theType, false);

                        if (mob != null)
                            break;
                    }
                    catch (Exception e)
                    {
                        client.Out.SendMessage(e.ToString(), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    }
                }

                if (mob == null)
                {
                    client.Out.SendMessage("There was an error creating an instance of " + theType + "!",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                //Fill the object variables
                mob.X = client.Player.X + Util.Random(radius);
                mob.Y = client.Player.Y + Util.Random(radius);
                mob.Z = client.Player.Z;
                mob.CurrentRegion = client.Player.CurrentRegion;
                mob.Heading = client.Player.Heading;
                mob.Level = 50;
                mob.Realm = (eRealm) realm;
                mob.Name = "Spam Mob";
                mob.Model = 34;

                //Fill the living variables
                mob.MaxSpeedBase = 200;
                mob.GuildName = "Burn Baby Burn";
                mob.Size = 50;
                mob.Flags |= GameNPC.eFlags.PEACE;
                mob.Flags ^= GameNPC.eFlags.PEACE;
                mob.AddToWorld();

                //mob.LoadedFromScript = false; // allow saving
                //mob.SaveIntoDatabase();
                //client.Out.SendMessage("Mob created: OID=" + mob.ObjectID, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                //client.Out.SendMessage("The mob has been created with the peace flag, so it can't be attacked, to remove type /mob peace", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }
        
        private void remove(GameNPC targetMob)
        {
            targetMob.StopAttack();
            targetMob.StopCurrentSpellcast();
            targetMob.DeleteFromDatabase();
            targetMob.Delete();
        }
    }
}

namespace DOL.GS.SpamMob
{
    public class SilentMobBrain : StandardMobBrain
    {
        public SilentMobBrain()
            :base()
        {
        }

        public override int ThinkInterval => 30000;

        public override void Think()
        {
        }

        public override int AggroRange { get => 2000; set => base.AggroRange = value; }

        public override bool CanAggroTarget(GameLiving target)
        {
            return GameServer.ServerRules.IsAllowedToAttack(Body, target, true);

        }
        public override int AggroLevel { get => 100; set => base.AggroLevel = value; }
        public override bool CheckSpells(eCheckSpellType type)
        {
            if (Body.IsCasting)
                return true;
             
            return false;
        }


        protected override GameLiving FindTargetForDefensiveSpell(Spell spell)
        {
            if (spell == null) return null;
            if (Body.GetSkillDisabledDuration(spell) > 0) return null;

            bool casted = false;

            // clear current target, set target based on spell type, cast spell, return target to original target
            GameObject lastTarget = Body.TargetObject;

            Body.TargetObject = null;
            switch (spell.SpellType)
            {
                #region Buffs
                case eSpellType.AcuityBuff:
                case eSpellType.AFHitsBuff:
                case eSpellType.AllMagicResistBuff:
                case eSpellType.ArmorAbsorptionBuff:
                case eSpellType.BaseArmorFactorBuff:
                case eSpellType.SpecArmorFactorBuff:
                case eSpellType.BodyResistBuff:
                case eSpellType.BodySpiritEnergyBuff:
                case eSpellType.Buff:
                case eSpellType.CelerityBuff:
                case eSpellType.ColdResistBuff:
                case eSpellType.CombatSpeedBuff:
                case eSpellType.ConstitutionBuff:
                case eSpellType.CourageBuff:
                case eSpellType.CrushSlashTrustBuff:
                case eSpellType.DexterityBuff:
                case eSpellType.DexterityQuicknessBuff:
                case eSpellType.EffectivenessBuff:
                case eSpellType.EnduranceRegenBuff:
                case eSpellType.EnergyResistBuff:
                case eSpellType.FatigueConsumptionBuff:
                case eSpellType.FlexibleSkillBuff:
                case eSpellType.HasteBuff:
                case eSpellType.HealthRegenBuff:
                case eSpellType.HeatColdMatterBuff:
                case eSpellType.HeatResistBuff:
                case eSpellType.HeroismBuff:
                case eSpellType.KeepDamageBuff:
                case eSpellType.MagicResistBuff:
                case eSpellType.MatterResistBuff:
                case eSpellType.MeleeDamageBuff:
                case eSpellType.MesmerizeDurationBuff:
                case eSpellType.MLABSBuff:
                case eSpellType.PaladinArmorFactorBuff:
                case eSpellType.ParryBuff:
                case eSpellType.PowerHealthEnduranceRegenBuff:
                case eSpellType.PowerRegenBuff:
                case eSpellType.SavageCombatSpeedBuff:
                case eSpellType.SavageCrushResistanceBuff:
                case eSpellType.SavageDPSBuff:
                case eSpellType.SavageParryBuff:
                case eSpellType.SavageSlashResistanceBuff:
                case eSpellType.SavageThrustResistanceBuff:
                case eSpellType.SpiritResistBuff:
                case eSpellType.StrengthBuff:
                case eSpellType.StrengthConstitutionBuff:
                case eSpellType.SuperiorCourageBuff:
                case eSpellType.ToHitBuff:
                case eSpellType.WeaponSkillBuff:
                case eSpellType.DamageAdd:
                case eSpellType.OffensiveProc:
                case eSpellType.DefensiveProc:
                case eSpellType.DamageShield:
                case eSpellType.DamageOverTime:
                    {
                        // Buff self, if not in melee, but not each and every mob
                        // at the same time, because it looks silly.
                        if (!LivingHasEffect(Body, spell) && !Body.attackComponent.AttackState && Util.Chance(40) && spell.Target != eSpellTarget.PET)
                        {
                            Body.TargetObject = Body;
                            break;
                        }
                        if (Body.ControlledBrain != null && Body.ControlledBrain.Body != null && Util.Chance(40) && Body.GetDistanceTo(Body.ControlledBrain.Body) <= spell.Range && !LivingHasEffect(Body.ControlledBrain.Body, spell) && spell.Target != eSpellTarget.SELF)
                        {
                            Body.TargetObject = Body.ControlledBrain.Body;
                            break;
                        }
                        break;
                    }
                #endregion Buffs

                #region Disease Cure/Poison Cure/Summon
                case eSpellType.CureDisease:
                    if (Body.IsDiseased)
                    {
                        Body.TargetObject = Body;
                        break;
                    }
                    if (Body.ControlledBrain != null && Body.ControlledBrain.Body != null && Body.ControlledBrain.Body.IsDiseased
                        && Body.GetDistanceTo(Body.ControlledBrain.Body) <= spell.Range && spell.Target != eSpellTarget.SELF)
                    {
                        Body.TargetObject = Body.ControlledBrain.Body;
                        break;
                    }
                    break;
                case eSpellType.CurePoison:
                   /*8 if (LivingIsPoisoned(Body))
                    {
                        Body.TargetObject = Body;
                        break;
                    }*/
                    if (Body.ControlledBrain != null && Body.ControlledBrain.Body != null /*&& LivingIsPoisoned(Body.ControlledBrain.Body)*/
                        && Body.GetDistanceTo(Body.ControlledBrain.Body) <= spell.Range && spell.Target != eSpellTarget.SELF)
                    {
                        Body.TargetObject = Body.ControlledBrain.Body;
                        break;
                    }
                    break;
                case eSpellType.Summon:
                    Body.TargetObject = Body;
                    break;
                case eSpellType.SummonMinion:
                    //If the list is null, lets make sure it gets initialized!
                    if (Body.ControlledNpcList == null)
                        Body.InitControlledBrainArray(2);
                    else
                    {
                        //Let's check to see if the list is full - if it is, we can't cast another minion.
                        //If it isn't, let them cast.
                        IControlledBrain[] icb = Body.ControlledNpcList;
                        int numberofpets = 0;
                        for (int i = 0; i < icb.Length; i++)
                        {
                            if (icb[i] != null)
                                numberofpets++;
                        }
                        if (numberofpets >= icb.Length)
                            break;
                    }
                    Body.TargetObject = Body;
                    break;
                #endregion Disease Cure/Poison Cure/Summon

                #region Heals
                case eSpellType.CombatHeal:
                case eSpellType.Heal:
                case eSpellType.HealOverTime:
                case eSpellType.MercHeal:
                case eSpellType.OmniHeal:
                case eSpellType.PBAoEHeal:
                case eSpellType.SpreadHeal:
                    if (spell.Target == eSpellTarget.SELF)
                    {
                        // if we have a self heal and health is less than 75% then heal, otherwise return false to try another spell or do nothing
                        if (Body.HealthPercent < ServerProperties.Properties.NPC_HEAL_THRESHOLD)
                        {
                            Body.TargetObject = Body;
                        }
                        break;
                    }

                    // Chance to heal self when dropping below 30%, do NOT spam it.
                    if (Body.HealthPercent < (ServerProperties.Properties.NPC_HEAL_THRESHOLD / 2.0)
                        && Util.Chance(10) && spell.Target != eSpellTarget.PET)
                    {
                        Body.TargetObject = Body;
                        break;
                    }

                    if (Body.ControlledBrain != null && Body.ControlledBrain.Body != null
                        && Body.GetDistanceTo(Body.ControlledBrain.Body) <= spell.Range
                        && Body.ControlledBrain.Body.HealthPercent < ServerProperties.Properties.NPC_HEAL_THRESHOLD
                        && spell.Target != eSpellTarget.SELF)
                    {
                        Body.TargetObject = Body.ControlledBrain.Body;
                        break;
                    }
                    break;
                #endregion

                //case "SummonAnimistFnF":
                //case "SummonAnimistPet":
                case eSpellType.SummonCommander:
                case eSpellType.SummonDruidPet:
                case eSpellType.SummonHunterPet:
                case eSpellType.SummonNecroPet:
                case eSpellType.SummonUnderhill:
                case eSpellType.SummonSimulacrum:
                case eSpellType.SummonSpiritFighter:
                    //case "SummonTheurgistPet":
                    if (Body.ControlledBrain != null)
                        break;
                    Body.TargetObject = Body;
                    break;

                default:
                    //log.Warn($"CheckDefensiveSpells() encountered an unknown spell type [{spell.SpellType}]");
                    break;
            }
            if ((spell.Duration == 0 || (Body.TargetObject is GameLiving living && LivingHasEffect(living, spell) == false)))
            {
                if (Body.TargetObject != null)
                {
                    casted = Body.CastSpell(spell, m_mobSpellLine);

                    if (casted && spell.CastTime > 0)
                    {
                        if (Body.IsMoving)
                            Body.StopFollowing();

                        if (Body.TargetObject != Body)
                            Body.TurnTo(Body.TargetObject);
                    }
                }
                else if (spell.Target ==  eSpellTarget.SELF)
                {
                    casted = Body.CastSpell(spell, m_mobSpellLine);

                    if (casted && spell.CastTime > 0)
                    {
                        if (Body.IsMoving)
                            Body.StopFollowing();

                        if (Body.TargetObject != Body)
                            Body.TurnTo(Body.TargetObject);
                    }

                }
            }

            Body.TargetObject = lastTarget;

            return lastTarget as GameLiving ;
        }
    }

    public class SilentMob : GameNPC
    {

        public SilentMob() : base(new SpamMobBrain())
        {

        }
        public override bool IsBeingInterrupted => false;
        public override bool IsBeingInterruptedIgnoreSelfInterrupt => false;
    }
}
