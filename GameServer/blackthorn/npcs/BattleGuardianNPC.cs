using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Effects;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.Language;
using System.Reflection;
using DOL.Logging;

namespace Blackthorn.GS
{
    /// <summary>
    /// BattleGuardianNPC is a special NPC that spawns on top of enemy monsters and fights them
    /// while maintaining at least 20% HP unless a player is nearby. They now look like realm guards.
    /// </summary>
    public class BattleGuardianNPC : GameNPC
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        // The minimum health percentage this NPC will maintain when no players are nearby
        private const int MIN_HEALTH_PERCENT = 20;
        
        // The range to check for players
        private const int PLAYER_DETECTION_RANGE = 3000;
        
        // Timer for special abilities
        private ECSGameTimer _specialAbilityTimer;
        
        // Visual effect for the guardian
        private GameSpellEffect _guardianEffect;
        
        // The realm for model appearance (may differ from actual Realm property)
        private eRealm _modelRealm = eRealm.None;
        
        // Guardian type enumeration
        public enum GuardianType
        {
            Fighter,
            Archer,
            Caster
        }
        
        // The type of guardian (determines equipment and abilities)
        public GuardianType Type { get; private set; }
        
        /// <summary>
        /// The realm used for the model appearance
        /// </summary>
        public eRealm ModelRealm
        {
            get { return _modelRealm; }
            set { _modelRealm = value; }
        }

        /// <summary>
        /// Creates a new BattleGuardianNPC
        /// </summary>
        public BattleGuardianNPC() : base()
        {
            BattleGuardianBrain brain = new BattleGuardianBrain();
            brain.AggroLevel = 100;
            brain.AggroRange = 1000;
            SetOwnBrain(brain);
            
            // Set default properties
            Size = 50;
            Level = 50;
            Realm = eRealm.None;
            
            // Set up a glowing effect
            RoamingRange = 0; // Don't roam away from target
            
            // Make it stronger than average NPCs
            Strength = 150;
            Constitution = 150;
            Dexterity = 150;
            Quickness = 150;
            Intelligence = 150;
            
            // Randomly choose guardian type
            int typeRoll = Util.Random(0, 2);
            Type = (GuardianType)typeRoll;
            
            // Set up equipment
            Inventory = new GameNPCInventory(GameNpcInventoryTemplate.EmptyTemplate);
            
            // Set up spells for casters
            if (Type == GuardianType.Caster)
            {
                SetupCasterSpells();
            }
            
            SwitchWeapon(eActiveWeaponSlot.Standard);
            
            // Set gender randomly
            if (Util.Chance(50))
                Gender = eGender.Male;
            else
                Gender = eGender.Female;
        }
 
        /// <summary>
        /// Check if there are players within the detection range
        /// </summary>
        /// <returns>True if players are nearby, false otherwise</returns>
        public bool ArePlayersNearby()
        {
            foreach (GamePlayer player in GetPlayersInRadius(PLAYER_DETECTION_RANGE))
            {
                if (player != null && player.IsAlive)
                    return true;
            }
            return false;
        }
         

        /// <summary>
        /// Handles damage taken by this NPC
        /// </summary>
        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            // If no players are nearby and this would reduce health below the minimum threshold, reduce damage
            if (!ArePlayersNearby() && 
                (Health - damageAmount - criticalAmount) < (MaxHealth * MIN_HEALTH_PERCENT / 100))
            {
                // Calculate how much damage we can take before hitting the threshold
                int maxDamageAllowed = Health - (MaxHealth * MIN_HEALTH_PERCENT / 100);
                
                if (maxDamageAllowed <= 0)
                {
                    // Don't take any damage
                    return;
                }
                
                // Take reduced damage
                base.TakeDamage(source, damageType, maxDamageAllowed, 0);
                return;
            }
            
            base.TakeDamage(source, damageType, damageAmount, criticalAmount);
        }

        /// <summary>
        /// Called when this NPC dies
        /// </summary>
        public override void Die(GameObject killer)
        { 
            
            base.Die(killer);  
        } 
 
  
         
        
        
        
        /// <summary>
        /// Sets the name of the guardian based on its realm
        /// </summary>
        protected virtual void SetName()
        {
            switch (ModelRealm)
            {
                case eRealm.None:
                case eRealm.Albion:
                    if (Gender == eGender.Male)
                        Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Armsman");
                    else 
                        Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Armswoman");
                    break;
                case eRealm.Midgard:
                    Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Huscarl");
                    break;
                case eRealm.Hibernia:
                    Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Guardian");
                    break;
            }

            if (Realm == eRealm.None)
            {
                Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Renegade", Name);
            }
            Name = "Guardian " + Name;
        }
        
        /// <summary>
        /// Sets the model of the guardian based on its realm
        /// </summary>
        protected virtual void SetModel()
        {
            switch (ModelRealm)
            {
                case eRealm.None:
                case eRealm.Albion:
                    Model = Gender == eGender.Male ? (ushort)50 : (ushort)51; // Albion fighter models
                    break;
                case eRealm.Midgard:
                    Model = Gender == eGender.Male ? (ushort)156 : (ushort)157; // Midgard fighter models
                    break;
                case eRealm.Hibernia:
                    Model = Gender == eGender.Male ? (ushort)334 : (ushort)335; // Hibernia fighter models
                    break;
            }
        }
        
        /// <summary>
        /// Sets up spells for caster guardians
        /// </summary>
        protected virtual void SetupCasterSpells()
        {
            List<Spell> spellList = new List<Spell>();
            
            // Create different spell types based on realm to simulate Wizard/Runemaster/Eldritch
            switch (ModelRealm)
            {
                case eRealm.None:
                case eRealm.Albion: // Wizard-style spells (Fire/Cold/Matter)
                    spellList.Add(CreateFireboltSpell());
                    spellList.Add(CreateIceboltSpell());
                    spellList.Add(CreateMatterboltSpell());
                    break;
                case eRealm.Midgard: // Runemaster-style spells (Earth/Fire/Cold)
                    spellList.Add(CreateFireboltSpell());
                    spellList.Add(CreateIceboltSpell());
                    spellList.Add(CreateEarthboltSpell());
                    break;
                case eRealm.Hibernia: // Eldritch-style spells (Light/Mana/Void)
                    spellList.Add(CreateLightboltSpell());
                    spellList.Add(CreateManaboltSpell());
                    spellList.Add(CreateVoidboltSpell());
                    break;
            }
            
            Spells = spellList;
        }
        
        /// <summary>
        /// Creates a firebolt spell
        /// </summary>
        private Spell CreateFireboltSpell()
        {
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3.0;
            spell.RecastDelay = 0;
            spell.ClientEffect = 10;
            spell.Icon = 10;
            spell.Damage = 300;
            spell.Name = "Firebolt";
            spell.Range = 1500;
            spell.SpellID = 990001;
            spell.Target = "Enemy";
            spell.Type = "DirectDamage";
            spell.DamageType = (int)eDamageType.Heat;
            return new Spell(spell, Level);
        }
        
        /// <summary>
        /// Creates an icebolt spell
        /// </summary>
        private Spell CreateIceboltSpell()
        {
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3.0;
            spell.RecastDelay = 0;
            spell.ClientEffect = 20;
            spell.Icon = 20;
            spell.Damage = 300;
            spell.Name = "Icebolt";
            spell.Range = 1500;
            spell.SpellID = 990002;
            spell.Target = "Enemy";
            spell.Type = "DirectDamage";
            spell.DamageType = (int)eDamageType.Cold;
            return new Spell(spell, Level);
        }
        
        /// <summary>
        /// Creates a matterbolt spell
        /// </summary>
        private Spell CreateMatterboltSpell()
        {
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3.0;
            spell.RecastDelay = 0;
            spell.ClientEffect = 30;
            spell.Icon = 30;
            spell.Damage = 300;
            spell.Name = "Matterbolt";
            spell.Range = 1500;
            spell.SpellID = 990003;
            spell.Target = "Enemy";
            spell.Type = "DirectDamage";
            spell.DamageType = (int)eDamageType.Matter;
            return new Spell(spell, Level);
        }
        
        /// <summary>
        /// Creates an earthbolt spell
        /// </summary>
        private Spell CreateEarthboltSpell()
        {
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3.0;
            spell.RecastDelay = 0;
            spell.ClientEffect = 40;
            spell.Icon = 40;
            spell.Damage = 300;
            spell.Name = "Earthbolt";
            spell.Range = 1500;
            spell.SpellID = 990004;
            spell.Target = "Enemy";
            spell.Type = "DirectDamage";
            spell.DamageType = (int)eDamageType.Matter;
            return new Spell(spell, Level);
        }
        
        /// <summary>
        /// Creates a lightbolt spell
        /// </summary>
        private Spell CreateLightboltSpell()
        {
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3.0;
            spell.RecastDelay = 0;
            spell.ClientEffect = 50;
            spell.Icon = 50;
            spell.Damage = 300;
            spell.Name = "Lightbolt";
            spell.Range = 1500;
            spell.SpellID = 990005;
            spell.Target = "Enemy";
            spell.Type = "DirectDamage";
            spell.DamageType = (int)eDamageType.Energy;
            return new Spell(spell, Level);
        }
        
        /// <summary>
        /// Creates a manabolt spell
        /// </summary>
        private Spell CreateManaboltSpell()
        {
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3.0;
            spell.RecastDelay = 0;
            spell.ClientEffect = 60;
            spell.Icon = 60;
            spell.Damage = 300;
            spell.Name = "Manabolt";
            spell.Range = 1500;
            spell.SpellID = 990006;
            spell.Target = "Enemy";
            spell.Type = "DirectDamage";
            spell.DamageType = (int)eDamageType.Energy;
            return new Spell(spell, Level);
        }
        
        /// <summary>
        /// Creates a voidbolt spell
        /// </summary>
        private Spell CreateVoidboltSpell()
        {
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3.0;
            spell.RecastDelay = 0;
            spell.ClientEffect = 70;
            spell.Icon = 70;
            spell.Damage = 300;
            spell.Name = "Voidbolt";
            spell.Range = 1500;
            spell.SpellID = 990007;
            spell.Target = "Enemy";
            spell.Type = "DirectDamage";
            spell.DamageType = (int)eDamageType.Body;
            return new Spell(spell, Level);
        }
        
        /// <summary>
        /// Sets the equipment of the guardian based on its realm and type
        /// </summary>
        protected virtual void SetEquipment()
        {
            switch (ModelRealm)
            {
                case eRealm.None:
                case eRealm.Albion:
                    switch (Type)
                    {
                        case GuardianType.Fighter:
                            Inventory = ClothingMgr.Albion_Fighter.CloneTemplate();
                            break;
                        case GuardianType.Archer:
                            Inventory = ClothingMgr.Albion_Archer.CloneTemplate();
                            break;
                        case GuardianType.Caster:
                            Inventory = ClothingMgr.Albion_Caster.CloneTemplate();
                            break;
                    }
                    break;
                case eRealm.Midgard:
                    switch (Type)
                    {
                        case GuardianType.Fighter:
                            Inventory = ClothingMgr.Midgard_Fighter.CloneTemplate();
                            break;
                        case GuardianType.Archer:
                            Inventory = ClothingMgr.Midgard_Archer.CloneTemplate();
                            break;
                        case GuardianType.Caster:
                            Inventory = ClothingMgr.Midgard_Caster.CloneTemplate();
                            break;
                    }
                    break;
                case eRealm.Hibernia:
                    switch (Type)
                    {
                        case GuardianType.Fighter:
                            Inventory = ClothingMgr.Hibernia_Fighter.CloneTemplate();
                            break;
                        case GuardianType.Archer:
                            Inventory = ClothingMgr.Hibernia_Archer.CloneTemplate();
                            break;
                        case GuardianType.Caster:
                            Inventory = ClothingMgr.Hibernia_Caster.CloneTemplate();
                            break;
                    }
                    break;
            }

            InitializeActiveWeaponFromInventory();

            // Apply equipment visually
            BroadcastLivingEquipmentUpdate();
        }
        
        /// <summary>
        /// Called when the NPC is added to the world
        /// </summary>
        /// <param name="e">The event args</param>
        /// <param name="sender">The sender</param>
        /// <param name="args">The args</param>
        public override bool AddToWorld()
        {
            // Set the model realm based on the region's realm
            if (Realm != eRealm.None)
            {
                ModelRealm = Realm;
            }
            else
            {
                ModelRealm = BTUtils.GetRealmFromRegionId(CurrentRegionID);
                if (ModelRealm == eRealm.None)
                    ModelRealm = (eRealm)Util.Random(1, 3); // Random realm if we can't determine
            }
            
            // Set appearance based on realm
            SetName();
            SetModel();
            SetEquipment();
            
            base.AddToWorld();
              
            // Register with the service
            BattleGuardianService.AddGuardian(this);
            
            if (log.IsInfoEnabled)
                log.Info($"Battle Guardian (ID: {ObjectID}) added to world");
            return true;
        }
        
        /// <summary>
        /// Removes the NPC from the world
        /// </summary>
        public override bool RemoveFromWorld()
        { 
              
            
            // Unregister from the service
            BattleGuardianService.RemoveGuardian(this);
            
            if (log.IsInfoEnabled)
                log.Info($"Battle Guardian (ID: {ObjectID}) removed from world");
            
            return base.RemoveFromWorld();
        }
    }
}
