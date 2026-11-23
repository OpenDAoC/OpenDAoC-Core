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
            int oldHealth = Health;
            int newMaxHealth = MaxHealth;
            if (newMaxHealth != _oldMaxHealth)
            {
                Health = ScaleHealthForNewMax(Health, _oldMaxHealth, newMaxHealth);

                _oldMaxHealth = newMaxHealth;
            }

            if (Health != oldHealth)
                BroadcastDoorStatus();

            SaveIntoDatabase();
        }

        internal static int ScaleHealthForNewMax(int health, int oldMaxHealth, int newMaxHealth)
        {
            if (newMaxHealth <= 0)
                return 0;

            // A door loaded without a previous baseline is assumed to be fully repaired.
            // Without this branch, the first keep upgrade only raises MaxHealth and leaves
            // the door at its old absolute HP, making a healthy door look besieged.
            if (oldMaxHealth <= 0 || health >= oldMaxHealth)
                return newMaxHealth;

            return Math.Clamp((int)Math.Ceiling(Math.Max(0, health) * newMaxHealth / (double)oldMaxHealth), 0, newMaxHealth);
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
                lock (_stateLock)
                {
                    base.Health = value;

                    if (HealthPercent > DOOR_CLOSE_THRESHOLD && State == eDoorState.Open)
                        CloseDoor();
                }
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

        }

        public override void ModifyAttack(AttackData attackData)
        {
            if (attackData.DamageType is eDamageType.GM)
                return;

            // Relic doors are toughest, then towers, then regular keeps
            // Thidranki uses its own toughness setting
            int toughness;
            if (CurrentZone is { ID: OldThidranki.ZoneId })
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

        public override bool CanBePassedByPet(GameNPC pet) => IsOwnedByPet(pet);

        public override bool TryPassThrough(GameNPC pet)
        {
            if (!CanBePassedByPet(pet) || State == eDoorState.Open || pet.IsMezzed || pet.IsStunned || Component?.Keep == null)
                return false;

            int keepz = Z;
            int distance = 100;
            bool inFront = IsObjectInFront(pet, 180, 0);

            if (Component.Keep is GameKeepTower && !Component.Keep.IsPortalKeep && inFront)
            {
                if (DoorId == 1)
                    keepz = Z + 83;
                else
                    distance = 150;
            }

            Point2D keepPoint = GetPointFromHeading(Heading, inFront ? -distance : distance);
            return pet.MoveInRegion(CurrentRegionID, keepPoint.X, keepPoint.Y, keepz, pet.Heading);
        }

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

            if (State == eDoorState.Open)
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

                player.MoveTo(CurrentRegionID, keepPoint.X, keepPoint.Y, keepz, player.Heading);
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
            return (firstLetterUppercase ? "The " : "the ") + base.GetName(article, firstLetterUppercase);
        }

        public override void StartHealthRegeneration()
        {
            if (!IsAttackableDoor || m_healthRegenerationTimer.IsAlive || Health >= MaxHealth)
                return;

            m_healthRegenerationTimer.Start(REPAIR_INTERVAL);
        }

        #endregion

        #region Save/load DB

        /// <summary>
        /// save the keep door object in DB
        /// </summary>
        public override void SaveIntoDatabase()
        {
            if (DbDoor == null)
                return;

            lock (_stateLock)
            {
                if (!DbDoor.IsPersisted)
                {
                    base.SaveIntoDatabase();
                    return;
                }

                int health = Health;
                if (DbDoor.Health != health)
                    DbDoor.Health = health;

                byte level = Level;
                if (DbDoor.Level != level)
                    DbDoor.Level = level;

                int state = (int)State;
                if (DbDoor.State != state)
                    DbDoor.State = state;

                GameServer.Database.SaveObject(DbDoor);
            }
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

            if (IsPostern)
            {
                m_health = 0;
                UpdateCachedHealthPercent(MaxHealth);
            }

            _oldMaxHealth = MaxHealth;
            if (IsAttackableDoor && m_health > _oldMaxHealth)
                m_health = _oldMaxHealth;
            UpdateCachedHealthPercent(_oldMaxHealth);
            _oldHealthPercent = HealthPercent;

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
            m_health = IsAttackableDoor ? MaxHealth : 0;
            m_name = "Keep Door";
            DoorId = GenerateDoorID();
            m_model = 0xFFFF;

            DbDoor = DoorMgr.GetOrCreateDbDoor(DoorId);
            bool newDbDoor = !DbDoor.IsPersisted;
            if (DbDoor.IsPersisted)
                InternalID = DbDoor.ObjectId;

            if (newDbDoor)
            {
                DbDoor.Health = IsAttackableDoor ? MaxHealth : 0;
                DbDoor.State = (int)eDoorState.Closed;
            }

            m_health = IsAttackableDoor ? Math.Clamp(DbDoor.Health, 0, MaxHealth) : 0;
            UpdateCachedHealthPercent(MaxHealth);
            _oldHealthPercent = HealthPercent;

            eDoorState state = IsPostern || HealthPercent > DOOR_CLOSE_THRESHOLD
                ? eDoorState.Closed
                : DbDoor.State == (int)eDoorState.Open ? eDoorState.Open : eDoorState.Closed;

            // The door is not in the world yet. Update the persisted state directly
            // so the normal state-change notifications are not raised during loading.
            if (DbDoor.State != (int)state)
                DbDoor.State = (int)state;

            if (AddToWorld())
            {
                StartHealthRegeneration();
                DoorMgr.RegisterDoor(this);

                if (newDbDoor)
                    SaveIntoDatabase();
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
            lock (_stateLock)
            {
                // A capture can repair the door after lethal damage but before Die runs.
                if (Health > 0)
                    return;

                base.Die(killer);

                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
                    player.Out.SendMessage($"The {Name} is broken!", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                State = eDoorState.Open;
                BroadcastDoorStatus();
                SaveIntoDatabase();

                // The keep building's own door (not the outer gate) is what lets a siege replace earlier siege awards.
                if (Component?.Keep is GameKeep && IsAttackableDoor && !IsGatehouseDoor
                    && Component.Skin is (int)GameKeepComponent.eComponentSkin.Keep or (int)GameKeepComponent.eComponentSkin.NewSkinKeep)
                    SiegeAwardService.OnInnerDoorBreached(Component.Keep);
            }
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

        protected const int REPAIR_INTERVAL = 30 * 60 * 1000;

        protected override int HealthRegenerationTimerCallback(ECSGameTimer timer)
        {
            if (Component?.Keep == null || HealthPercent >= 100)
                return 0;

            if (!Component.Keep.InCombat)
                Repair(MaxHealth / 100 * 5);

            return REPAIR_INTERVAL;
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
            lock (_stateLock)
            {
                Realm = realm;
                Health = MaxHealth;
                if (State == eDoorState.Open)
                    CloseDoor();
                else
                    BroadcastDoorStatus();
                _oldHealthPercent = HealthPercent;
                _relicMessage25 = false;
                _relicMessage50 = false;
                _relicMessage75 = false;
                SaveIntoDatabase();
            }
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
