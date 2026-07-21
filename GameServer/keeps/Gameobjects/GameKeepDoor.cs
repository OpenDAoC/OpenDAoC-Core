using System;
using System.Collections;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Keeps
{
    /// <summary>
    /// keep door in world
    /// </summary>
    public class GameKeepDoor : GameDoorBase, IKeepItem
    {
        private const int DOOR_CLOSE_THRESHOLD = 15;
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        #region properties

        private int _oldMaxHealth;
        private byte _oldHealthPercent;

        private bool _relicMessage75;
        private bool _relicMessage50;
        private bool _relicMessage25;

        public int OwnerKeepID => DoorId / 100000 % 1000;
        public int TowerNum => DoorId / 10000 % 10;
        public int KeepID => OwnerKeepID + TowerNum * 256;
        public int ComponentID => DoorId / 100 % 100;
        public int DoorIndex => DoorId % 10;

        /// <summary>
        /// This flag is send in packet(keep door = 4, regular door = 0)
        /// </summary>
        public override uint Flag
        {
            get => 4;
            set { }
        }

        /// <summary>
        /// Get the realm of the keep door from keep owner
        /// </summary>
        public override eRealm Realm => Component == null || Component.Keep == null ? eRealm.None : Component.Keep.Realm;

        /// <summary>
        /// The level of door is keep level now
        /// </summary>
        public override byte Level => Component == null || Component.Keep == null ? (byte) 0 : Component.Keep.Level;

        public bool IsRelic => Component.Keep.IsRelic;

        public bool IsGatehouseDoor => Position?.IsGatehouseDoor == true;

        public override bool IsPostern
        {
            get
            {
                if (Position != null)
                    return Position.IsPosternDoor;

                return base.IsPostern;
            }
            set
            {
                if (Position != null)
                    Position.IsPostern = value ? 1 : 0;
                else
                    base.IsPostern = value;
            }
        }

        public void UpdateLevel()
        {
            if (MaxHealth != _oldMaxHealth)
            {
                if (_oldMaxHealth > 0)
                    Health = (int)Math.Ceiling(Health * MaxHealth / (double)_oldMaxHealth);

                _oldMaxHealth = MaxHealth;
            }

            SaveIntoDatabase();
        }

        public override bool IsAttackableDoor
        {
            get
            {
                if (Component == null || Component.Keep == null)
                    return false;

                if (Component.Keep is GameKeepTower)
                {
                    if (DoorIndex == 1)
                        return true;
                }
                else if (Component.Keep is GameKeep or RelicGameKeep)
                    return !IsPostern;

                return false;
            }
        }

        public override int Health
        {
            get => !IsAttackableDoor ? 0 : base.Health;
            set
            {
                base.Health = value;

                if (HealthPercent > DOOR_CLOSE_THRESHOLD && State == eDoorState.Open)
                    CloseDoor();
            }
        }

        public override int RealmPointsValue => 0;

        public override long ExperienceValue => 0;

        public override string Name
        {
            get
            {
                string name;

                if (IsGatehouseDoor)
                    name = "Gatehouse Door";
                else if (IsAttackableDoor)
                    name = IsRelic ? "Relic Gate" : "Keep Door";
                else
                    name = "Postern Door";

                if (Properties.ENABLE_DEBUG)
                    name += " ( C:" + ComponentID + " T:" + TemplateID + ")";

                return name;
            }
        }

        protected string m_templateID;
        public string TemplateID => m_templateID;

        protected GameKeepComponent m_component;
        public GameKeepComponent Component
        {
            get { return m_component; }
            set { m_component = value; }
        }

        protected DbKeepPosition m_position;
        public DbKeepPosition Position
        {
            get { return m_position; }
            set { m_position = value; }
        }

        #endregion

        #region function override

        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            if (damageAmount > 0 && IsAlive)
            {
                Component.Keep.RecordCombatDamage(this, damageAmount, criticalAmount);
                base.TakeDamage(source, damageType, damageAmount, criticalAmount);

                //only on hp change
                if (_oldHealthPercent != HealthPercent)
                {
                    _oldHealthPercent = HealthPercent;

                    foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        ClientService.UpdateObjectForPlayer(player, this);
                }
            }

            if (!IsRelic)
                return;

            if (HealthPercent == 25)
            {
                if (!_relicMessage25)
                {
                    _relicMessage25 = true;
                    BroadcastRelicGateDamage();
                }
            }

            if (HealthPercent == 50)
            {
                if (!_relicMessage50)
                {
                    _relicMessage50 = true;
                    BroadcastRelicGateDamage();
                }
            }

            if (HealthPercent == 75)
            {
                if (!_relicMessage75)
                {
                    _relicMessage75 = true;
                    BroadcastRelicGateDamage();
                }
            }
        }

        private void BroadcastRelicGateDamage()
        {
            string message = $"{Component.Keep.Name} is under attack!";

            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(Realm))
            {
                player.Out.SendMessage(message, eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            if (Properties.DISCORD_ACTIVE && !string.IsNullOrEmpty(Properties.DISCORD_RVR_WEBHOOK_ID))
                GameRelicPad.BroadcastDiscordRelic(message, Realm, Component.Keep.Name);
        }

        public override void ModifyAttack(AttackData attackData)
        {
            if (attackData.DamageType is eDamageType.GM)
                return;

            // Relic doors are toughest, then towers, then regular keeps
            // Thidranki uses its own toughness setting
            int toughness;
            if (CurrentZone is { ID: 299 })
                toughness = Properties.THIDRANKI_DOOR_TOUGHNESS;
            else if (IsRelic)
                toughness = Properties.SET_RELIC_DOOR_TOUGHNESS;
            else if (Component.Keep is GameKeepTower)
                toughness = Properties.SET_TOWER_DOOR_TOUGHNESS;
            else
                toughness = Properties.SET_KEEP_DOOR_TOUGHNESS;

            GameLiving source = attackData.Attacker;
            int baseDamage = attackData.Damage;
            int styleDamage = attackData.StyleDamage;
            int criticalDamage = attackData.CriticalDamage;

            if (source is GamePlayer)
            {
                baseDamage = GetAdjustedDamage(baseDamage, toughness, Component.Keep.Level);
                styleDamage = GetAdjustedDamage(styleDamage, toughness, Component.Keep.Level);
                criticalDamage = GetAdjustedDamage(criticalDamage, toughness, Component.Keep.Level);
            }
            else if (source is GameNPC npcSource)
            {
                if (!Properties.DOORS_ALLOWPETATTACK)
                {
                    attackData.AttackResult = eAttackResult.NotAllowed_ServerRules;
                    baseDamage = 0;
                    styleDamage = 0;
                    criticalDamage = 0;
                }
                else
                {
                    baseDamage = GetAdjustedDamage(baseDamage, toughness, Component.Keep.Level);
                    styleDamage = GetAdjustedDamage(styleDamage, toughness, Component.Keep.Level);
                    criticalDamage = GetAdjustedDamage(criticalDamage, toughness, Component.Keep.Level);

                    if (npcSource.Brain is AI.Brain.IControlledBrain brain && brain.Owner is GamePlayer player)
                    {
                        double multiplier = (eCharacterClass) player.CharacterClass.ID is eCharacterClass.Theurgist or eCharacterClass.Animist ?
                            Properties.PET_SPAM_DAMAGE_MULTIPLIER :
                            Properties.PET_DAMAGE_MULTIPLIER;

                        baseDamage = (int) (baseDamage * multiplier);
                        styleDamage = (int) (styleDamage * multiplier);
                        criticalDamage = (int) (criticalDamage * multiplier);
                    }
                }
            }

            attackData.Damage = baseDamage;
            attackData.StyleDamage = styleDamage;
            attackData.CriticalDamage = criticalDamage;

            static int GetAdjustedDamage(int damage, int toughness, int level)
            {
                return (damage - damage * 5 * level / 100) * toughness / 100;
            }
        }

        // [BT]
        public override int InteractDistance => 300;

        /// <summary>
        /// This function is called from the ObjectInteractRequestHandler
        /// It teleport player in the keep if player and keep have the same realm
        /// </summary>
        /// <param name="player">GamePlayer that interacts with this object</param>
        /// <returns>false if interaction is prevented</returns>
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (player.IsMezzed)
            {
                player.Out.SendMessage("You are mesmerized!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (player.IsStunned)
            {
                player.Out.SendMessage("You are stunned!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }


            if (!GameServer.KeepManager.IsEnemy(this, player) || player.Client.Account.PrivLevel != 1)
            {
                int keepz = Z, distance = 0;

                // [BT] Extra checks
                //calculate distance
                //normal door
                if (DoorIndex == 1)
                    distance = 150;
                else if (DoorIndex == 3)
                    distance = 200;
                else if (DoorIndex == 4)
                    distance = 200;
                else if (DoorIndex == 5)
                    distance = 150;
                else if (DoorIndex == 6) //inner postern door
                    distance = 250;

                //side or internal door
                else
                    distance = 100;


                // Posterns and main doors mostly have the same DoorIndex so doesnt make sense
                distance = 100; // [BT] dont get it why different distance by Tom

                //calculate Z
                if (Component.Keep is GameKeepTower && !Component.Keep.IsPortalKeep)
                {
                    //when entering a tower, we need to raise Z
                    //portal keeps are considered towers too, so we check component count
                    // Do not use IsObjectInFront's default near-range tolerance here. It treats
                    // players within 32 units as being in front regardless of which side of the
                    // door they are on, which reverses the teleport when a player clicks from
                    // inside while standing against the door.
                    if (IsObjectInFront(player, 180, 0))
                    {
                        if (DoorId == 1)
                            keepz = Z + 83;
                        else
                            distance = 150;
                    }
                }
                else
                {
                    //when entering a keeps inner door, we need to raise Z
                    if (IsObjectInFront(player, 180, 0))
                    {
                        //To find out if a door is the keeps inner door, we compare the distance between
                        //the component for the keep and the component for the gate
                        int keepdistance = int.MaxValue;
                        int gatedistance = int.MaxValue;

                        foreach (GameKeepComponent c in Component.Keep.KeepComponents)
                        {
                            if ((GameKeepComponent.eComponentSkin)c.Skin == GameKeepComponent.eComponentSkin.Keep)
                                keepdistance = GetDistanceTo(c);

                            if ((GameKeepComponent.eComponentSkin)c.Skin == GameKeepComponent.eComponentSkin.Gate)
                                gatedistance = GetDistanceTo(c);

                            //when these are filled we can stop the search
                            if (keepdistance != int.MaxValue && gatedistance != int.MaxValue)
                                break;
                        }

                        // Dont get that, works better without
                        //if (DoorIndex == 1 && keepdistance < gatedistance)
                        //    keepz = Z + 92;//checked in game with lvl 1 keep
                    }
                }

                Point2D keepPoint;

                //calculate x y
                if (IsObjectInFront(player, 180, 0))
                    keepPoint = GetPointFromHeading(Heading, -distance );
                else
                    keepPoint = GetPointFromHeading(Heading, distance );

                // [BT] Debug
                player.Debug($"GameKeepDoor {this.DoorId} doorId, keepZ {Z} keepZModified {keepz}, thisZ {Z}, DoorIndex {DoorIndex} infront?: {IsObjectInFront(player, 180, 0)}");
                player.Debug($"Internal: {this.ObjectID}, PositionID: {this.KeepPositionID}");
                //move player

                // [BT] sad workaround to fix postern doors in thid
                switch (this.KeepPositionID)
                {
                    case "26d9aca6-66d4-4e38-bbb8-0c1616d41858":
                        player.MoveTo(CurrentRegionID, 549663, 621610, 4881, 1272);
                        break;
                    case "dc0ecde2-705e-4d80-afa6-d38cf4fda09d":
                        player.MoveTo(CurrentRegionID, 549852, 621632, 4977, 3325);
                        break;
                    case "c87d18ea-1bba-431d-b3b0-36b97dcd9ad3":
                        player.MoveTo(CurrentRegionID, 548895, 621329, 4881, 3308);
                        break;
                    case "cb1374a2-8e95-49e8-9bf8-df5209733a0f":
                        player.MoveTo(CurrentRegionID, 548730, 621224, 4977, 1219);
                        break;

                    //lower posterns
                    case "46fb91fe-6fb0-4c23-ba89-f87a2d43815d":
                        player.MoveTo(CurrentRegionID, 548889, 621329, 4637, 3281);
                        break;
                    case "fef14cd3-f5ee-4e91-92e3-06463154a1e9":
                        player.MoveTo(CurrentRegionID, 549662, 621611, 4637, 1274);
                        break;
                    case "db1776bb-1eb2-4849-a815-d6e1b744ec12":
                        player.MoveTo(CurrentRegionID, 549950, 621672, 4627, 3315);
                        break;

                    default:
                        player.MoveTo(CurrentRegionID, keepPoint.X, keepPoint.Y, keepz, player.Heading);
                        break;
                }
            }

            return base.Interact(player);
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            /*
             * 
             * You select the Postern Door. It belongs to an enemy realm!
             * You target [the Postern Door]
             */

            IList list = base.GetExamineMessages(player);
            string text = "You select the " + Name + ".";

            if (!GameServer.KeepManager.IsEnemy(this, player))
                text = text + " It belongs to your realm.";
            else
            {
                if (IsAttackableDoor)
                    text = text + " It belongs to an enemy realm and can be attacked!";
                else
                    text = text + " It belongs to an enemy realm!";
            }

            list.Add(text);

            // [BT] Debug
            if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                int zDiff = this.Z - player.Z;
                list.Add($"zDifference is {zDiff}, door: {this.Z}, you: {player.Z}");
                if (Math.Abs(zDiff) > 100)
                {
                    list.Add($"This is potentially a problem");
                }
            }
            ChatUtil.SendDebugMessage(player, "Health = " + Health);

            if (IsAttackableDoor)
            {
                // Attempt to fix issue where some players see door as closed when it should be broken open
                // if you target a door it will re-broadcast it's state

                if (Health <= 0 && State != eDoorState.Open)
                    State = eDoorState.Open;

                ClientService.UpdateObjectForPlayer(player, this);
            }

            return list;
        }

        public override string GetName(int article, bool firstLetterUppercase)
        {
            return "the " + base.GetName(article, firstLetterUppercase);
        }

        public override void StartHealthRegeneration()
        {
            if (!IsAttackableDoor || m_healthRegenerationTimer.IsAlive || Health >= MaxHealth)
                return;

            // [BT] Not using REPAIR_INTERVAL.
            m_healthRegenerationTimer.Start(Properties.SUPPLY_AUTO_REPAIR_INTERVAL * 1000); // Convert seconds to milliseconds);
        }

        #endregion

        #region Save/load DB

        /// <summary>
        /// save the keep door object in DB
        /// </summary>
        public override void SaveIntoDatabase()
        {
            // I guess we're not creating doors automatically.
            if (DbDoor == null)
                return;

            // `DbDoor.Health` isn't updated automatically.
            if (DbDoor.Health != Health)
                DbDoor.Health = Health;

            GameServer.Database.SaveObject(DbDoor);
        }

        /// <summary>
        /// load the keep door object from DB object
        /// </summary>
        /// <param name="obj"></param>
        public override void LoadFromDatabase(DataObject obj)
        {
            if (obj is not DbDoor dbDoor)
                return;

            base.LoadFromDatabase(obj);

            if (ObjectState is not eObjectState.Active)
                return;

            foreach (AbstractArea area in CurrentAreas)
            {
                if (area is KeepArea keepArea)
                {
                    string sKey = dbDoor.InternalID.ToString();

                    if (!keepArea.Keep.Doors.ContainsKey(sKey))
                    {
                        Component = new GameKeepComponent();
                        Component.Keep = keepArea.Keep;
                        keepArea.Keep.Doors.Add(sKey, this);
                    }

                    break;
                }
            }

            // HealthPercent relies on MaxHealth, which returns 0 if used before adding the door to the world and setting Component.Keep
            // Keep doors are always closed if they have more than DOOR_CLOSE_THRESHOLD% health. Otherwise the value is retrieved from the DB.
            // Postern doors are always closed.
            if (IsPostern || HealthPercent > DOOR_CLOSE_THRESHOLD)
                State = eDoorState.Closed;
            else
                State = (eDoorState) dbDoor.State;

            StartHealthRegeneration();
            DoorMgr.RegisterDoor(this);
        }

        public string KeepPositionID { get; set; } // [BT]
        public GameKeepComponent KeepComponent { get; set; } // [BT]

        public virtual void LoadFromPosition(DbKeepPosition pos, GameKeepComponent component)
        {
            KeepComponent = component; // [BT]
            KeepPositionID = pos.ObjectId; // [BT]
            m_templateID = pos.TemplateID;
            m_component = component;

            PositionMgr.LoadKeepItemPosition(pos, this);
            component.Keep.Doors[m_templateID] = this;

            _oldMaxHealth = MaxHealth;
            m_health = MaxHealth;
            m_name = "Keep Door";
            _oldHealthPercent = HealthPercent;
            DoorId = GenerateDoorID();
            m_model = 0xFFFF;
            State = eDoorState.Closed;

            if (AddToWorld())
            {
                StartHealthRegeneration();
                DoorMgr.RegisterDoor(this);
            }
            else
                log.Error("Failed to load keep door from keepposition_id =" + pos.ObjectId + ". Component SkinID=" + component.Skin + ". KeepID=" + component.Keep.KeepID);
        }

        public void MoveToPosition(DbKeepPosition position) { }

        public int GenerateDoorID()
        {
            int doortype = 7;
            int ownerKeepID = 0;
            int towerIndex = 0;

            if (m_component.Keep is GameKeepTower)
            {
                GameKeepTower tower = m_component.Keep as GameKeepTower;

                if (tower.Keep != null)
                    ownerKeepID = tower.Keep.KeepID;
                else
                    ownerKeepID = tower.OwnerKeepID;

                towerIndex = tower.KeepID >> 8;
            }
            else
                ownerKeepID = m_component.Keep.KeepID;

            int componentID = m_component.ID;

            //index not sure yet
            int doorIndex = Position.TemplateType;
            int id = 0;
            //add door type
            id += doortype * 100000000;
            id += ownerKeepID * 100000;
            id += towerIndex * 10000;
            id += componentID * 100;
            id += doorIndex;
            return id;
        }

        #endregion

        /// <summary>
        /// This function is called when door "die" to open door
        /// </summary>
        public override void Die(GameObject killer)
        {
            base.Die(killer);

            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
                player.Out.SendMessage($"The {Name} is broken!", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            State = eDoorState.Open;
            BroadcastDoorStatus();
            SaveIntoDatabase();
        }

        /// <summary>
        /// This method is called when door is repair or keep is reset
        /// </summary>
        public virtual void CloseDoor()
        {
            State = eDoorState.Closed;
            BroadcastDoorStatus();
        }

        /// <summary>
        /// boradcast the door status to all player near the door
        /// </summary>
        public virtual void BroadcastDoorStatus()
        {
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                ClientService.UpdateObjectForPlayer(player, this);
                player.Out.SendDoorState(CurrentRegion, this);
            }
        }

        protected override int HealthRegenerationTimerCallback(ECSGameTimer timer)
        {
            if (Component?.Keep == null || HealthPercent >= 100)
                return 0;

            // [BT] Custom repair amount.
            if (!Component.Keep.InCombat)
            {
                int repairSupplyCost = Properties.SUPPLY_AUTO_REPAIR_COST;
                int repairPercent = Properties.SUPPLY_AUTO_REPAIR_AMOUNT;
                int repairAmount = MaxHealth / 100 * repairPercent;

                if (KeepSupplyStorage.RemoveSupplies(Component.Keep, repairSupplyCost))
                    Repair(repairAmount);
            }

            return Properties.SUPPLY_AUTO_REPAIR_INTERVAL * 1000; // Convert seconds to milliseconds
        }

        /// <summary>
        /// This Function is called when door has been repaired
        /// </summary>
        /// <param name="amount">how many HP is repaired</param>
        public void Repair(int amount)
        {
            Health = Math.Min(Health + amount, MaxHealth);

            if (HealthPercent > 25)
                _relicMessage25 = false;
            if (HealthPercent > 50)
                _relicMessage50 = false;
            if (HealthPercent > 75)
                _relicMessage75 = false;

            BroadcastDoorStatus();
            SaveIntoDatabase();
        }
        /// <summary>
        /// This Function is called when keep is taken to change door realm
        /// </summary>
        /// <param name="realm">new realm of keep taken</param>
        public void Reset(eRealm realm)
        {
            Realm = realm;
            _oldHealthPercent = HealthPercent;
            _relicMessage25 = false;
            _relicMessage50 = false;
            _relicMessage75 = false;
            SaveIntoDatabase();
        }

        /*
         * Note that 'enter' and 'exit' commands will also work at these doors.
         */

        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (!base.WhisperReceive(source, str))
                return false;

            if (source is GamePlayer == false)
                return false;

            str = str.ToLower();

            if (str.Contains("enter") || str.Contains("exit"))
                Interact(source as GamePlayer);
            return true;
        }

        public override bool SayReceive(GameLiving source, string str)
        {
            if (!base.SayReceive(source, str))
                return false;

            if (source is GamePlayer == false)
                return false;

            str = str.ToLower();

            if (str.Contains("enter") || str.Contains("exit"))
                Interact(source as GamePlayer);
            return true;
        }
    }
}
