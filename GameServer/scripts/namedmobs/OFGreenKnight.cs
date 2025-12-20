using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Events;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Styles;

namespace DOL.GS
{

/*
Green Knight Epic Boss Script

Fight Mechanics: 
**Note** Have not fully verified this is how it works. 
This is what I have found so far based on online information

Boss has an AOE heat damage attack that triggers on melee hits
The boss will periodically spawn adds (trees) around players in combat
At certain health thresholds, the boss will walk to specific locations to heal himself
While healing, the boss is immune to attacks and will not engage players
The boss should use the tree adds to heal himself
If there are no adds available, the healing phase ends and he clears aggro
If the boss is out of combat for a certain period, he resets to full health and returns to his spawn point

*/

    public class OFGreenKnight : GameEpicBoss
    {
        public OFGreenKnight() : base()
        {
        }
        public static int TauntID = 103;
        public static int TauntClassID = 2; //armsman
        public static Style taunt = SkillBase.GetStyleByID(TauntID, TauntClassID);
        public override int GetResist(eDamageType damageType)
        {
            switch (damageType)
            {
                case eDamageType.Slash: return 40; // dmg reduction for melee dmg
                case eDamageType.Crush: return 40; // dmg reduction for melee dmg
                case eDamageType.Thrust: return 40; // dmg reduction for melee dmg
                default: return 70; // dmg reduction for rest resists
            }
        }
        public override double GetArmorAF(eArmorSlot slot)
        {
            return 350;
        }
        public override double GetArmorAbsorb(eArmorSlot slot)
        {
            // 85% ABS is cap.
            return 0.20;
        }
        public override int MaxHealth
        {
            get { return 100000; }
        }

        public override int MeleeAttackRange => 350;
        public override bool HasAbility(string keyName)
        {
            if (IsAlive && keyName == GS.Abilities.CCImmunity)
                return true;

            return base.HasAbility(keyName);
        }
        public override bool AddToWorld()
        {
            INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60161621);
            LoadTemplate(npcTemplate);
            Faction = FactionMgr.GetFactionByID(236); // fellwoods
            RespawnInterval = ServerProperties.Properties.SET_SI_EPIC_ENCOUNTER_RESPAWNINTERVAL * 60000; //1min is 60000 miliseconds

            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            template.AddNPCEquipment(eInventorySlot.TorsoArmor, 46, 0, 0, 0); //Slot,model,color,effect,extension
            template.AddNPCEquipment(eInventorySlot.ArmsArmor, 48, 0);
            template.AddNPCEquipment(eInventorySlot.LegsArmor, 47, 0);
            template.AddNPCEquipment(eInventorySlot.HandsArmor, 49, 32, 0, 0);
            template.AddNPCEquipment(eInventorySlot.FeetArmor, 50, 32, 0, 0);
            template.AddNPCEquipment(eInventorySlot.Cloak, 57, 32, 0, 0);
            template.AddNPCEquipment(eInventorySlot.TwoHandWeapon, 7, 32, 0, 0);
            Inventory = template.CloseTemplate();
            SwitchWeapon(eActiveWeaponSlot.TwoHanded);
            Styles.Add(taunt);
            MaxSpeedBase = 400;
            OFGreenKnightBrain.Pick_healer = false;
            OFGreenKnightBrain.IsSpawningTrees = false;
            OFGreenKnightBrain.IsWalking = false;

            Flags = eFlags.PEACE;
            VisibleActiveWeaponSlots = 34;
            MeleeDamageType = eDamageType.Slash;
            OFGreenKnightBrain sbrain = new OFGreenKnightBrain();
            SetOwnBrain(sbrain);
            LoadedFromScript = false; //load from database
            SaveIntoDatabase();
            base.AddToWorld();
            return true;
        }
        [ScriptLoadedEvent]
        public static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            GameNPC[] npcs;
            npcs = WorldMgr.GetNPCsByNameFromRegion("Green Knight", 239, (eRealm) 0);
            if (npcs.Length == 0)
            {
                log.Warn("Green Knight not found, creating it...");

                log.Warn("Initializing Green Knight ...");
                OFGreenKnight OF = new OFGreenKnight();
                OF.Name = "Green Knight";
                OF.Model = 334;
                OF.Realm = 0;
                OF.Level = 79;
                OF.Size = 120;
                OF.CurrentRegionID = 239; //albion Forest sauvage
                OF.MeleeDamageType = eDamageType.Slash;
                OF.RespawnInterval = ServerProperties.Properties.SET_SI_EPIC_ENCOUNTER_RESPAWNINTERVAL * 60000; //1min is 60000 miliseconds
                OF.Faction = FactionMgr.GetFactionByID(236);
                OF.BodyType = (ushort) NpcTemplateMgr.eBodyType.Humanoid;
                OF.MaxSpeedBase = 400;

                OF.X = 592990;
                OF.Y = 418687;
                OF.Z = 5012;
                OF.Heading = 3331;
                OFGreenKnightBrain ubrain = new OFGreenKnightBrain();
                OF.SetOwnBrain(ubrain);
                OF.AddToWorld();
                OF.SaveIntoDatabase();
                OF.Brain.Start();
            }
            else
                log.Warn("Green Knight exist ingame, remove it and restart server if you want to add by script code.");
        }
        //This function is the callback function that is called when
        //a player right clicks on the npc
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;
            //Now we turn the npc into the direction of the person it is
            //speaking to.
            TurnTo(player.X, player.Y);
            this.Emote(eEmote.Salute);
            //We send a message to player and make it appear in a popup
            //window. Text inside the [brackets] is clickable in popup
            //windows and will generate a /whis text command!
            player.Out.SendMessage(
                "You are wise to speak with me " + player.CharacterClass.Name +
                "! My forest is a delicate beast that can easily turn against you. " +
                "Should you wake the beast within, I must then rise to [defend it].",
                eChatType.CT_System, eChatLoc.CL_PopupWindow);
            return true;
        }

        //This function is the callback function that is called when
        //someone whispers something to this mob!
        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (!base.WhisperReceive(source, str))
                return false;

            //If the source is no player, we return false
            if (!(source is GamePlayer))
                return false;

            //We cast our source to a GamePlayer object
            GamePlayer t = (GamePlayer) source;

            //Now we turn the npc into the direction of the person it is
            //speaking to.
            TurnTo(t.X, t.Y);

            //We test what the player whispered to the npc and
            //send a reply. The Method SendReply used here is
            //defined later in this class ... read on
            switch (str)
            {
                case "defend it":
                {
                    SendReply(t,
                        "Caution will be your guide through the dark places of Sauvage. " +
                        "Tread lightly " + t.CharacterClass.Name + "! I am ever watchful of my home!");
                    if (t.IsAlive && t.IsAttackable)
                    {
                        Flags = 0;
                        StartAttack(t);
                    }
                }
                    break;
                case "defend":
                {
                    SendReply(t,
                        "Caution will be your guide through the dark places of Sauvage. " +
                        "Tread lightly " + t.CharacterClass.Name + "! I am ever watchful of my home!");
                    if (t.IsAlive && t.IsAttackable)
                    {
                        Flags = 0;
                        StartAttack(t);
                    }
                }
                    break;
                default:
                    break;
            }
            return true;
        }
        public override void OnAttackEnemy(AttackData ad)
        {
            // 30% chance to proc heat dd
            if (Util.Chance(30))
            {
                //Here boss cast very X s aoe heat dmg, we can adjust it in spellrecast delay
                CastSpell(GreenKnightHeatDD, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
            }
            base.OnAttackEnemy(ad);
        }
        //This function sends some text to a player and makes it appear
        //in a popup window. We just define it here so we can use it in
        //the WhisperToMe function instead of writing the long text
        //everytime we want to send some reply!
        public void SendReply(GamePlayer target, string msg)
        {
            target.Out.SendMessage(msg,eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }
        #region Heat DD Spell
        private Spell m_HeatDDSpell;
        /// <summary>
        /// Casts Heat dd
        /// </summary>
        public Spell GreenKnightHeatDD
        {
            get
            {
                if (m_HeatDDSpell == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 0;
                    spell.Power = 0;
                    spell.RecastDelay = 2;
                    spell.ClientEffect = 360;
                    spell.Icon = 360;
                    spell.Damage = 250;
                    spell.DamageType = (int) eDamageType.Heat;
                    spell.Name = "Might of the Forrest";
                    spell.Range = 0;
                    spell.Radius = 350;
                    spell.SpellID = 11755;
                    spell.Target = eSpellTarget.ENEMY.ToString();
                    spell.Type = eSpellType.DirectDamageNoVariance.ToString();
                    spell.Radius = 500;
                    spell.EffectGroup = 0;
                    m_HeatDDSpell = new Spell(spell, 50);
                    SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, m_HeatDDSpell);
                }
                return m_HeatDDSpell;
            }
        }
        #endregion
    }
}

public class HealingPoint
{
    public string Name { get; set; }
    public Point3D Location { get; set; }
}

public class HealingPhase
{
    public int HealthThreshold;
    public HealingPoint SelectedPoint;
    public bool CanHeal = false;
    public bool Walked = false;
}


namespace DOL.AI.Brain
{
    public class OFGreenKnightBrain : EpicBossBrain
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private List<HealingPhase> healingPhases;
        private List<HealingPoint> healingPoints = new List<HealingPoint>
        {
            new HealingPoint { Name = "point1", Location =  new Point3D(593193, 416481, 4833) },
            new HealingPoint { Name = "point2", Location = new Point3D(593256, 420780, 5050) },
            new HealingPoint { Name = "point3", Location = new Point3D(596053, 420171, 4918) },
            new HealingPoint { Name = "point4", Location = new Point3D(590876, 418052, 4942) }
        };

        public OFGreenKnightBrain() : base()
        {
            AggroLevel = 100;
            AggroRange = 600;

             healingPhases = new List<HealingPhase>
            {
                new HealingPhase { HealthThreshold = 90 },
                new HealingPhase { HealthThreshold = 80 },
                new HealingPhase { HealthThreshold = 70 },
                new HealingPhase { HealthThreshold = 60 },
                new HealingPhase { HealthThreshold = 50 },
                new HealingPhase { HealthThreshold = 40 },
                new HealingPhase { HealthThreshold = 30 },
                new HealingPhase { HealthThreshold = 20 },
                new HealingPhase { HealthThreshold = 10 }
            };
        }
        public override void AttackMostWanted() // mob doesnt attack
        {
            if (IsWalking)
                return;
            else
                base.AttackMostWanted();
        }
        public override void OnAttackedByEnemy(AttackData ad) //another check to not attack enemys
        {
            if (IsWalking)
                return;
            else
                base.OnAttackedByEnemy(ad);
        }
        #region GK pick random healer
        public static GamePlayer randomtarget = null;
        public static GamePlayer RandomTarget
        {
            get { return randomtarget; }
            set { randomtarget = value; }
        }
        List<GamePlayer> healer = new List<GamePlayer>();
        public int PickHeal(ECSGameTimer timer)
        {
            //reset healer list, we dont want to keep it forever.
            healer.Clear();

            if (Body.IsAlive)
            {
                if (Body.InCombat && Body.IsAlive && HasAggro)
                {
                    if (Body.TargetObject != null)
                    {
                        foreach (GamePlayer ppl in Body.GetPlayersInRadius(2500))
                        {
                            if (ppl != null)
                            {
                                if (ppl.IsAlive && ppl.Client.Account.PrivLevel == 1)
                                {
                                    //cleric, bard, healer, warden, friar, druid, mentalist, shaman
                                    if (ppl.CharacterClass.ID is 6 or 48 or 26 or 46 or 10 or 47 or 42 or 28)
                                    {
                                        if (!healer.Contains(ppl))
                                            healer.Add(ppl);
                                    }
                                }
                            }
                        }
                        if (healer.Count > 0)
                        {
                            while (RandomTarget == null)
                            {
                                var candidate = healer[Util.Random(0, healer.Count - 1)]; //pick random target from list
                                if (candidate != null && candidate.IsAlive && candidate.IsWithinRadius(Body, 2500))
                                {
                                    RandomTarget = candidate; //set random target to static RandomTarget
                                    break;
                                }
                                healer.Remove(candidate); //remove candidate from list so we dont pick it again
                                if (healer.Count == 0)
                                    break; //break if list is empty
                            }
                            if (RandomTarget != null)
                            {
                                ClearAggroList(); //clear aggro list or it may still stick to current target
                                AddToAggroList(RandomTarget, 550); //set that target big aggro so boss will attack him
                                Body.Yell(RandomTarget.Name + "! You will not be allowed to interfere!");
                                Body.StartAttack(RandomTarget); //attack target
                            }
                            RandomTarget = null; //reset static ranmdomtarget to null
                            Pick_healer = false; //reset flag
                        }
                    }
                }
            }
            return 0;
        }
        #endregion
        #region GK check flags & strings & PortPoints list
        public static bool Pick_healer = false;
        public static bool IsSpawningTrees = false;

        public static bool IsWalking = false;
        #endregion
        #region GK Teleport/Walk method

        public int GkTeleport(ECSGameTimer timer, HealingPhase phase)
        {
            if (Body.IsAlive)
            {
                if (!Body.IsWithinRadius(phase.SelectedPoint.Location, 50))
                {
                    Body.StopAttack();
                    Body.WalkTo(phase.SelectedPoint.Location, 400);
                    IsWalking = true;
                }
            }
            return 0;
        }
        #endregion

        public int StartHeal(ECSGameTimer timer)
        {
            IsWalking = false;
            return 0;
        }

        public void HealSelf(List<GameNPC> npcs)
        {
            Body.TargetObject = Body;
            Body.Yell("The forest heals me!");
            GameNPC npc = npcs[Util.Random(0, npcs.Count - 1)]; //pick random tree from list
            if (Util.Chance(100))
                Body.CastSpell(GreenKnightHeal, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);

            npc.RemoveFromWorld(); //remove tree after heal
            npcs.Remove(npc); //remove tree from list so it wont count/heal for that one again.
        }

        public override void Think()
        {
            if (Body.IsAlive)
            {
                #region GK walking and healing

                // Find the next healing phase to trigger (closest threshold <= current health, not yet walked)
                HealingPhase phaseToTrigger = null;
                foreach (var phase in healingPhases)
                {
                    if (Body.HealthPercent <= phase.HealthThreshold && !phase.Walked && HasAggro)
                    {
                        if (phaseToTrigger == null || phase.HealthThreshold > phaseToTrigger.HealthThreshold)
                            phaseToTrigger = phase;
                    }
                }

                // Only trigger one phase per Think
                if (phaseToTrigger != null)
                {
                    phaseToTrigger.SelectedPoint = healingPoints[Util.Random(0, healingPoints.Count - 1)];
                    phaseToTrigger.CanHeal = false;
                    SpawnTrees(new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(SpawnTrees), 1000));
                    new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback((timer) => GkTeleport(timer, phaseToTrigger)), 1000);
                    phaseToTrigger.Walked = true;
                }

                // Handle healing at the selected point
                foreach (var phase in healingPhases)
                {
                    if (phase.SelectedPoint != null && Body.IsWithinRadius(phase.SelectedPoint.Location, 40) && !phase.CanHeal)
                    {
                        List<GameNPC> npcs = new List<GameNPC>();
                        Body.GetNPCsInRadius(4000).ForEach(npc =>
                        {
                            if (npc.Brain is GKTreesBrain)
                                npcs.Add(npc);
                        });

                        while (npcs.Count > 0)
                        {
                            new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(StartHeal), 4000);
                            HealSelf(npcs);
                        }

                        phase.CanHeal = true;
                    }
                }

                #endregion
                if (Pick_healer == false && HasAggro)
                {
                    new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(PickHeal), Util.Random(40000, 60000)); //40s-60s will try pick heal class
                    Pick_healer = true;
                }
                if (Body.TargetObject is GamePlayer targetPlayer && !targetPlayer.IsAlive)
                {
                    AttackMostWanted();
                }
                if (Body.TargetObject != null && HasAggro)
                    Body.styleComponent.NextCombatStyle = OFGreenKnight.taunt;
            }
            //we reset him so he return to his orginal peace flag and max health and reseting pickheal phases
            if (Body.InCombatInLast(60 * 1000) == false && Body.InCombatInLast(65 * 1000))
            {
                Body.Flags = GameNPC.eFlags.PEACE;
                Body.Health = Body.MaxHealth;
                Body.ReturnToSpawnPoint(400); //move boss back to his spawn point
                foreach (GameNPC npc in Body.GetNPCsInRadius(6500))
                {
                    if (npc.Brain is GKTreesBrain)
                        npc.RemoveFromWorld();//remove all trees
                }
                foreach(HealingPhase phase in healingPhases)
                {
                    phase.Walked = false;
                    phase.CanHeal = false;
                    phase.SelectedPoint = null;
                }
                Pick_healer = false;
                IsSpawningTrees = false;
                IsWalking = false;
                //clear healer list on reset as well.
                healer.Clear();
            }
            base.Think();
        }

        public int SpawnTrees(ECSGameTimer timer) // We define here adds
        {
            if (Body.IsAlive && Body.InCombat && HasAggro)
            {
                Body.Yell("The forest will not fall!");
                foreach (GamePlayer ppl in Body.GetPlayersInRadius(4000))
                {
                    if (ppl.IsAlive)
                    {
                        GKTrees add = new GKTrees();
                        add.X = ppl.X;
                        add.Y = ppl.Y;
                        add.Z = ppl.Z;
                        add.CurrentRegion = Body.CurrentRegion;
                        add.Heading = ppl.Heading;
                        add.AddToWorld();
                    }
                }
                IsSpawningTrees = false;
            }
            return 0;
        }
        private Spell m_GreenKnightHeal;
        private Spell GreenKnightHeal
        {
            get
            {
                if (m_GreenKnightHeal == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 3;
                    spell.RecastDelay = 0;
                    spell.ClientEffect = 4811;
                    spell.Icon = 4811;
                    spell.TooltipId = 4811;
                    spell.Value = 400;
                    spell.Name = "Heal";
                    spell.Range = 1500;
                    spell.SpellID = 11889;
                    spell.Target = eSpellTarget.SELF.ToString();
                    spell.Type = "Heal";
                    m_GreenKnightHeal = new Spell(spell, 70);
                    spell.Uninterruptible = true;
                    spell.MoveCast = true;
                    SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, m_GreenKnightHeal);
                }
                return m_GreenKnightHeal;
            }
        }
    }
}

namespace DOL.AI.Brain
{
    public class GKTreesBrain : StandardMobBrain
    {
        public GKTreesBrain()
            : base()
        {
            AggroLevel = 100;
            AggroRange = 1500;
        }
        public override void Think()
        {
            if (!CheckProximityAggro())
                FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);

            base.Think();
        }
    }
}
namespace DOL.GS
{
    public class GKTrees : GameNPC
    {

        public override int MaxHealth
        {
            //trees got low hp, because they spawn preaty often. Modify here to adjust hp
            get { return 800; }
        }
        public override short Strength { get => base.Strength; set => base.Strength = 150; }
        public override short Quickness { get => base.Quickness; set => base.Quickness = 80; }
        public override bool CanDropLoot => false;
        public override long ExperienceValue => 0;
        public override bool AddToWorld()
        {
            Model = 97;
            RoamingRange = 250;
            RespawnInterval = -1;
            Size = (byte) Util.Random(90, 135);
            Level = (byte) Util.Random(47, 49); // Trees level
            Name = "rotting downy felwood";
            Faction = FactionMgr.GetFactionByID(236); // fellwoods
            PackageID = "GreenKnightAdd";
            MaxSpeedBase = 225;
            GKTreesBrain treesbrain = new GKTreesBrain();
            SetOwnBrain(treesbrain);
            treesbrain.AggroLevel = 100;
            treesbrain.AggroRange = 800;
            base.AddToWorld();
            return true;
        }
    }
}
