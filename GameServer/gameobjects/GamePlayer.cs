using System;
using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Blackthorn.GS;
using Blackthorn.GS.Tasks;
using Core.Database;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Appeal;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.PlayerClass;
using DOL.GS.PlayerTitles;
using DOL.GS.Quests;
using DOL.GS.RealmAbilities;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.GS.SkillHandler;
using DOL.GS.Spells;
using DOL.GS.Styles;
using DOL.Language;
using DOL.Logging;
using ECS.Debug;
using Newtonsoft.Json;
using JsonException = System.Text.Json.JsonException;

namespace DOL.GS
{
    /// <summary>
    /// This class represents a player inside the game
    /// </summary>
    public class GamePlayer : GameLiving, IGameStaticItemOwner, ITickPooledList<GamePlayer>
    {
        public const string SUPPRESS_NEWS_PROPERTY = "SUPPRESS_PLAYER_NEWS";

        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private bool _lowPowerRvrEpisodeActive;
        private bool _lowEnduranceRvrEpisodeActive;

        // Living objects keep players here while they are eligible for XP/combat credit.
        // The inverse index makes disconnect cleanup proportional to the player's actual
        // combat relationships instead of scanning every NPC in the world.
        private readonly Lock _xpGainerSourcesLock = new();
        private readonly HashSet<GameLiving> _xpGainerSources = new();
        private bool _xpGainerCleanupStarted;

        private const int SECONDS_TO_QUIT_ON_LINKDEATH = 30; 
        public ePlayerSimType PlayerSimType
        {
            get;
            set;
        } = ePlayerSimType.NONE;

        public bool IsSimulatedPlayer
        {
            get
            { 
                return PlayerSimType != ePlayerSimType.NONE;
            }
        }

        internal void ObserveRvrPowerLevel(int current, int maximum)
        {
            bool isRvR = CurrentRegion?.IsRvR == true;
            if (RvrResourceDepletionTracker.ShouldRecord(ref _lowPowerRvrEpisodeActive, current, maximum, isRvR))
                RvrResourceDepletionTracker.RecordMana(this, current, maximum);
        }

        internal void ObserveRvrEnduranceLevel(int current, int maximum)
        {
            bool isRvR = CurrentRegion?.IsRvR == true;
            if (RvrResourceDepletionTracker.ShouldRecord(ref _lowEnduranceRvrEpisodeActive, current, maximum, isRvR))
                RvrResourceDepletionTracker.RecordEndurance(this, current, maximum);
        }

        internal bool TryAddXPGainer(GameLiving source, double damageAmount)
        {
            lock (_xpGainerSourcesLock)
            {
                if (_xpGainerCleanupStarted)
                    return false;

                source.AddXPGainerEntry(this, damageAmount);
                _xpGainerSources.Add(source);
                return true;
            }
        }

        internal void RemoveXPGainerSource(GameLiving source)
        {
            lock (_xpGainerSourcesLock)
                _xpGainerSources.Remove(source);
        }

        private void RemoveFromXPGainers()
        {
            GameLiving[] sources;
            lock (_xpGainerSourcesLock)
            {
                _xpGainerCleanupStarted = true;
                sources = _xpGainerSources.ToArray();
                _xpGainerSources.Clear();
            }

            foreach (GameLiving source in sources)
                source.RemoveXPGainer(this);
        }

        public bool HasMeleeStyles()
        {
            return attackComponent?.attackAction is PlayerAttackAction playerAttackAction && playerAttackAction.HasMeleeStyles();
        }

        public byte DownLevelTo = 0;
        public bool HasActiveDownLevel => DownLevelTo > 0 && EffectListService.GetEffectOnTarget(this, eEffect.DownLevel) != null;
        public bool IsActivelyDownleveled => DownLevelTo > 0 && DownLevelTo < Level;
        private readonly Dictionary<string, byte> _staticEncounterLevels = new();

        public byte StaticEncounterLevel
        {
            get
            {
                // Read for every level check (LevelToUse); almost always empty, so skip the lock then.
                if (_staticEncounterLevels.Count == 0)
                    return 0;
                lock (_staticEncounterLevels)
                {
                    return _staticEncounterLevels.Count == 0 ? (byte)0 : _staticEncounterLevels.Values.Max();
                }
            }
        }

        public virtual void ApplyStaticEncounterLevel(GameNPC source, byte level)
        {
            if (source == null || level <= 0)
                return;

            lock (_staticEncounterLevels)
            {
                _staticEncounterLevels[GetStaticEncounterLevelSourceKey(source)] = level;
            }
        }

        public virtual void RemoveStaticEncounterLevel(GameNPC source)
        {
            if (source == null)
                return;

            lock (_staticEncounterLevels)
            {
                _staticEncounterLevels.Remove(GetStaticEncounterLevelSourceKey(source));
            }
        }

        public virtual void ClearStaticEncounterLevels()
        {
            lock (_staticEncounterLevels)
            {
                _staticEncounterLevels.Clear();
            }
        }

        private static string GetStaticEncounterLevelSourceKey(GameNPC source)
        {
            return !string.IsNullOrEmpty(source.InternalID)
                ? source.InternalID
                : $"{source.GetType().FullName}:{source.ObjectID}";
        }

        public virtual byte BolsterLevel
        {
            get
            {
                byte staticEncounterLevel = StaticEncounterLevel;
                if (staticEncounterLevel > 0) return staticEncounterLevel;

                if (CurrentRegionID == OldThidranki.RegionId) return 35; //thidranki

                if (ShouldApplyOFBolster()) return 50; //old frontiers

                if (HasActiveDownLevel)
                {
                    return DownLevelTo;
                }
                return Level;
            }
        }

        public virtual bool ShouldApplyOFBolster()
        {
            // Check if player is in level range for OF bolster
            if (Level < 10 || Level >= 50)
                return false;

            // Check if in Old Frontiers zone
            if (CurrentZone == null || !CurrentZone.IsOF)
                return false;

            // Check if in mainland regions (Albion, Midgard, Hibernia)
            if (CurrentRegionID != 239 && CurrentRegionID != 240 && CurrentRegionID != 241)
                return false;

            // Check if player has OF bolster enabled (BTPlayer specific)
            if (this is BTPlayer btPlayer && btPlayer.Settings != null)
            {
                return btPlayer.Settings.OFBolsterEnabled;
            }

            return false;
        }

        public void GMDebug(string msg)
        {
            if (Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                Debug(msg);
            }
        }
        public virtual void Debug(string msg)
        { 
            Out.SendMessage($"[TESTING]: {msg}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
        }

        public override eGameObjectType GameObjectType => eGameObjectType.PLAYER;

        private readonly object _tradeLock = new();
        public new PlayerMovementComponent movementComponent;
        public new PlayerStyleComponent styleComponent;

        public double SpecLock { get; set; }
        public long NextWorldUpdate { get; set; }
        public Lock AwardLock { get; private set; } = new(); // Used by `AbstractServerRules` exclusively.

        #region Client/Character/VariousFlags

        /// <summary>
        /// This is our gameclient!
        /// </summary>
        protected readonly GameClient m_client;

        /// <summary>
        /// This holds the character this player is
        /// based on!
        /// (renamed and private, cause if derive is needed overwrite PlayerCharacter)
        /// </summary>
        protected DbCoreCharacter m_dbCharacter;

        /// <summary>
        /// The guild id this character belong to
        /// </summary>
        protected string m_guildId;

        /// <summary>
        /// Char spec points checked on load
        /// </summary>
        protected bool SpecPointsOk = true;

        /// <summary>
        /// Has this player entered the game, will be
        /// true after the first time the char enters
        /// the world
        /// </summary>
        protected bool m_enteredGame;

        /// <summary>
        /// Is this player being 'jumped' to a new location?
        /// </summary>
        public bool IsJumping { get; set; }

        /// <summary>
        /// true if the targetObject is visible
        /// </summary>
        protected bool m_targetInView;

        /// <summary>
        /// Property for the optional away from keyboard message.
        /// </summary>
        public static readonly string AFK_MESSAGE = "afk_message";

        /// <summary>
        /// Property for the optional away from keyboard message.
        /// </summary>
        public static readonly string QUICK_CAST_CHANGE_TICK = "quick_cast_change_tick";

        /// <summary>
        /// Last spell cast from a used item
        /// </summary>
        public static readonly string LAST_USED_ITEM_SPELL = "last_used_item_spell";

        /// <summary>
        /// Effectiveness of the rez sick that should be applied. This is set by rez spells just before rezzing.
        /// </summary>
        public static readonly string RESURRECT_REZ_SICK_EFFECTIVENESS = "RES_SICK_EFFECTIVENESS";

        /// <summary>
        /// Array that stores ML step completition
        /// </summary>
        private ArrayList m_mlSteps = new ArrayList();

        /// <summary>
        /// Can this living accept any item regardless of tradable or droppable?
        /// </summary>
        public override bool CanTradeAnyItem { get { return Client.Account.PrivLevel > (int)ePrivLevel.Player; }}

        /// <summary>
        /// Gets or sets the targetObject's visibility
        /// </summary>
        public override bool TargetInView
        {
            get
            {
                if (ServerLineOfSight.IsAuthoritative(this, TargetObject))
                    return ServerLineOfSight.HasLineOfSight(this, TargetObject);

                if (GetDistanceTo(TargetObject) <= TargetInViewAlwaysTrueMinRange)
                    return true;

                return m_targetInView;
            }
            set => m_targetInView = value; // Client report, used where server LoS isn't authoritative.
        }

        public override int TargetInViewAlwaysTrueMinRange => (TargetObject is GamePlayer targetPlayer && targetPlayer.IsMoving) ? 100 : 64;

        public override IRandomProvider RandomProvider { get; } = RandomProviderFactory.GetDeckRandomProvider();

        /// <summary>
        /// Gets or sets the GroundTargetObject's visibility
        /// </summary>
        public override bool GroundTargetInView
        {
            get => ServerLineOfSight.IsAuthoritative(this, GroundTarget) ? ServerLineOfSight.HasLineOfSight(this, GroundTarget) : GroundTarget.InView;
            set => GroundTarget.InView = value; // Client report, used where server LoS isn't authoritative.
        }

        protected int m_OutOfClassROGPercent = 0;

        public int OutOfClassROGPercent
        {
            get { return m_OutOfClassROGPercent; }
            set { m_OutOfClassROGPercent = value; }
        }

        /// <summary>
        /// Player is in BG ?
        /// </summary>
        protected bool m_isInBG;
        public bool isInBG
        {
            get { return m_isInBG; }
            set { m_isInBG = value; }
        }

        protected bool m_usedetailedcombatlog = false;

        public bool UseDetailedCombatLog
        {
            get { return m_usedetailedcombatlog; }
            set { m_usedetailedcombatlog = value;}
        }

        public eXPLogState XPLogState
        {
            get { return m_xplogstate; }
            set { m_xplogstate = value; }
        }

        private eXPLogState m_xplogstate = 0;
        
        private DbRestedExperience _restedExperience;
        
        public DbRestedExperience RestedExperience
        {
            get
            {
                if (_restedExperience == null)
                {
                    // Try to load the rested experience object from the database for this character
                    _restedExperience = GameServer.Database.SelectObject<DbRestedExperience>(
                        DB.Column("CharacterId").IsEqualTo(this.InternalID)
                    );

                    // If it's not found in the database, create a new one
                    if (_restedExperience == null)
                    {
                        _restedExperience = new DbRestedExperience
                        {
                            CharacterId = this.InternalID,
                            LastLogoutTime = DateTime.Now, // Initialize with a default value
                            RestedBuffer = 0,                   // Initialize with zero buffer
                        };
                        GameServer.Database.AddObject(_restedExperience); // Add the new object to the database
                    }
                }
                return _restedExperience;
            }
        }

        public bool ReplaceTurret = false;

        /// <summary>
        /// Updates the rested effect when the buffer changes
        /// </summary>
        public void UpdateRestedEffect()
        {
            var restedEffect = effectListComponent.GetAbilityEffects(eEffect.Rested)
                .FirstOrDefault(effect => effect is RestedECSAbilityEffect) as RestedECSAbilityEffect;

            if (restedEffect != null)
            {
                restedEffect.UpdateRestedStatus();
            }
        }

        /// <summary>
        /// Current warmap page
        /// </summary>
        private volatile byte m_warmapPage = 1;
        public byte WarMapPage
        {
            get { return m_warmapPage; }
            set { m_warmapPage = value; }
        }

        /// <summary>
        /// Returns the GameClient of this Player
        /// </summary>
        public virtual GameClient Client
        {
            get { return m_client; }
        }

        /// <summary>
        /// Returns the PacketSender for this player
        /// </summary>
        public virtual IPacketLib Out
        {
            get { return Client.Out; }
        }

        /// <summary>
        /// The character the player is based on
        /// </summary>
        public DbCoreCharacter DBCharacter
        {
            get { return m_dbCharacter; }
        }

        /// <summary>
        /// Has this player entered the game for the first
        /// time after logging on (not Zoning!)
        /// </summary>
        public bool EnteredGame
        {
            get { return m_enteredGame; }
            set
            {
                if (value && !m_enteredGame)
                    EnteredGameTime = GameLoop.GameLoopTime;

                m_enteredGame = value;
            }
        }

        internal long EnteredGameTime { get; private set; }

        protected DateTime m_previousLoginDate = DateTime.MinValue;
        /// <summary>
        /// What was the last time this player logged in?
        /// </summary>
        public DateTime PreviousLoginDate
        {
            get { return m_previousLoginDate; }
            set { m_previousLoginDate = value; }
        }

        /// <summary>
        /// Gets or sets how far this player's anonymity reaches.
        /// Keeps <see cref="IsAnonymous"/> in sync on the character row.
        /// </summary>
        public eAnonymousMode AnonymousMode
        {
            get
            {
                DbCoreCharacter character = DBCharacter;

                if (character == null || ServerProperties.Properties.ANON_MODIFIER == -1)
                    return eAnonymousMode.Off;

                byte raw = character.AnonymousMode;

                if (raw != (byte) eAnonymousMode.Off)
                    return (eAnonymousMode) raw;

                // Characters anonymous from before the mode column existed default to full.
                return character.IsAnonymous ? eAnonymousMode.Full : eAnonymousMode.Off;
            }
            set
            {
                bool old = IsAnonymous;
                DbCoreCharacter character = DBCharacter;

                if (character != null)
                {
                    // The getter reads both fields, so order the writes to never expose a
                    // combination that resolves to the wrong mode. Clearing writes the legacy
                    // flag first; setting writes the mode first.
                    if (value == eAnonymousMode.Off)
                    {
                        character.IsAnonymous = false;
                        character.AnonymousMode = (byte) eAnonymousMode.Off;
                    }
                    else
                    {
                        character.AnonymousMode = (byte) value;
                        character.IsAnonymous = true;
                    }
                }

                if (old != IsAnonymous)
                    GameEventMgr.Notify(GamePlayerEvent.ChangeAnonymous, this);
            }
        }

        /// <summary>
        /// Gets or sets the anonymous flag for this player.
        /// Reports whether the player is hidden from players in general; use
        /// <see cref="IsAnonymousTo"/> when a specific observer may be exempt, and
        /// <see cref="HidesLocationFrom"/> for the weaker mode that withholds the zone alone.
        /// </summary>
        public bool IsAnonymous
        {
            get { return IsAnonymityActive(AnonymousMode); }
            set { AnonymousMode = value ? eAnonymousMode.Full : eAnonymousMode.Off; }
        }

        /// <summary>
        /// Whether <paramref name="mode"/> hides the player from players in general,
        /// before any per-observer exemption is applied.
        /// </summary>
        private static bool IsAnonymityActive(eAnonymousMode mode)
        {
            switch (mode)
            {
                case eAnonymousMode.Off:
                // Location mode still lists the player; only the zone is withheld.
                case eAnonymousMode.Location:
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Whether this player should be hidden from <paramref name="observer"/> entirely.
        /// Friends mode stays hidden from everyone else but lets that audience through.
        /// </summary>
        public bool IsAnonymousTo(GamePlayer observer)
        {
            // Read the mode once; it can be changed from another thread mid-check.
            eAnonymousMode mode = AnonymousMode;

            if (!IsAnonymityActive(mode))
                return false;

            if (observer == this)
                return false;

            // No observer means no one to grant an exemption to, so stay hidden.
            if (observer == null)
                return true;

            if (mode == eAnonymousMode.Friends)
                return !IsFriendOf(observer);

            return true;
        }

        /// <summary>
        /// Whether this player has <paramref name="observer"/> on their own friends list.
        /// Deliberately one-way so nobody can see through friend anonymity just by adding you.
        /// </summary>
        private bool IsFriendOf(GamePlayer observer)
        {
            // The manager hands back an immutable snapshot, so this is safe to walk while
            // the owner edits their list, and avoids re-parsing the serialized column.
            string[] friends = GameServer.Instance.PlayerManager.Friends[this];

            if (friends == null)
                return false;

            string observerName = observer.Name;

            for (int i = 0; i < friends.Length; i++)
            {
                if (string.Equals(friends[i], observerName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Whether the zone should be withheld from <paramref name="observer"/> in player searches.
        /// Applies when the player opted in with '/anon loc', and unconditionally while they
        /// are standing in an RvR zone so searches can't be used to scout the frontiers.
        /// Callers are responsible for exempting staff.
        /// </summary>
        public bool HidesLocationFrom(GamePlayer observer)
        {
            // A null observer is treated as untrusted rather than exempt.
            if (observer == this)
                return false;

            return HidesLocationFromOthers;
        }

        /// <summary>
        /// The observer-independent half of <see cref="HidesLocationFrom"/>, for shared
        /// views that are built once and shown to many players.
        /// </summary>
        public bool HidesLocationFromOthers
        {
            get
            {
                if (AnonymousMode == eAnonymousMode.Location)
                    return true;

                Zone zone = CurrentZone;
                return zone != null && zone.IsRvR;
            }
        }

        /// <summary>
        /// Zone name to show <paramref name="observer"/> in rosters, or an empty string
        /// when the location is withheld.
        /// </summary>
        public string GetVisibleZoneName(GamePlayer observer)
        {
            if (HidesLocationFrom(observer))
                return string.Empty;

            return CurrentZone?.Description ?? string.Empty;
        }

        private GMPowers m_gmPowers;

        /// <summary>
        /// Gets this player's enabled GM powers, or a shared null object when none are enabled.
        /// </summary>
        public GMPowers GMPowers
        {
            get { return m_gmPowers ?? DOL.GS.GMPowers.None; }
            internal set { m_gmPowers = ReferenceEquals(value, DOL.GS.GMPowers.None) ? null : value; }
        }

        /// <summary>
        /// Whether or not the player can be attacked.
        /// </summary>
        public override bool IsAttackable
        {
            get
            {
                bool privilegeAllowsAttacks = Client.Account.PrivLevel <= (uint)ePrivLevel.Player || GMPowers.AttackableEnabled;
                return privilegeAllowsAttacks && base.IsAttackable;
            }
        }

        /// <summary>
        /// Can this player use cross realm items
        /// </summary>
        public virtual bool CanUseCrossRealmItems { get { return ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS; }}

        protected bool m_canUseSlashLevel = false;
        public bool CanUseSlashLevel { get { return m_canUseSlashLevel; }}

        /// <summary>
        /// if player uses debug before (to prevent hack client fly mode for players using debug and then turning it off)
        /// </summary>
        protected bool m_canFly;

        /// <summary>
        /// Is this player allowed to fly?
        /// This should only be set in debug command handler.  If player is flying but this flag is false then fly hack is detected
        /// </summary>
        public bool IsAllowedToFly
        {
            get { return m_canFly; }
            set { m_canFly = value; }
        }

        protected bool m_lastDeathPvP;

        public bool LastDeathPvP
        {
            get { return m_lastDeathPvP; }
            set { m_lastDeathPvP = value; }
        }

        protected bool m_wasmovedbycorpsesummoner;

        public bool WasMovedByCorpseSummoner
        {
            get { return m_wasmovedbycorpsesummoner; }
            set { m_wasmovedbycorpsesummoner = value; }
        }

        public LosCheckHandler LosCheckHandler { get; }

        // Used by the client service exclusively.
        public PlayerObjectCache PlayerObjectCache { get; } = new();

        #region Database Accessor

        /// <summary>
        /// Gets or sets the Database ObjectId for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public string ObjectId
        {
            get { return DBCharacter != null ? DBCharacter.ObjectId : InternalID; }
            set { if (DBCharacter != null) DBCharacter.ObjectId = value; }
        }

        /// <summary>
        /// Gets or sets the show guild logins flag for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool ShowGuildLogins
        {
            get { return DBCharacter != null ? DBCharacter.ShowGuildLogins : false; }
            set { if (DBCharacter != null) DBCharacter.ShowGuildLogins = value; }
        }

        /// <summary>
        /// Gets or sets whether tips are shown to this player
        /// (delegate to property on the account)
        /// </summary>
        public bool HideTips
        {
            get { return Client?.Account == null || Client.Account.HideTips; }
            set { if (Client?.Account != null) Client.Account.HideTips = value; }
        }

        /// <summary>
        /// Gets or sets whether the Blackthorn UI menu is hidden on login for this player
        /// (delegate to property on the account)
        /// </summary>
        public bool HideBtuiMenu
        {
            get { return Client?.Account != null && Client.Account.HideBtuiMenu; }
            set { if (Client?.Account != null) Client.Account.HideBtuiMenu = value; }
        }

        /// <summary>
        /// Gets or sets whether game effect icons are suppressed on the game client for this player
        /// (delegate to property on the account)
        /// </summary>
        public bool HideGameEffectIcons
        {
            get { return Client?.Account != null && Client.Account.HideGameEffectIcons; }
            set { if (Client?.Account != null) Client.Account.HideGameEffectIcons = value; }
        }

        /// <summary>
        /// Gets or sets whether the scouting report window stays closed when new intel arrives
        /// (delegate to property on the account)
        /// </summary>
        public bool HideScoutReportWindow
        {
            get { return Client?.Account != null && Client.Account.HideScoutReportWindow; }
            set { if (Client?.Account != null) Client.Account.HideScoutReportWindow = value; }
        }

        /// <summary>
        /// Gets or sets the gain XP flag for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool GainXPPreference => DBCharacter == null || DBCharacter.GainXP;

        public bool GainXP
        {
            get { return GainXPPreference || IsActivelyDownleveled || Group?.HasActiveDownlevelMember() == true; }
            set { if (DBCharacter != null) DBCharacter.GainXP = value; }
        }

        /// <summary>
        /// Gets or sets the gain RP flag for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool GainRP
        {
            get { return (DBCharacter != null ? DBCharacter.GainRP : true); }
            set { if (DBCharacter != null) DBCharacter.GainRP = value; }
        }

        /// <summary>
        /// Gets or sets the roleplay flag for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool RPFlag
        {
            get { return (DBCharacter != null ? DBCharacter.RPFlag : true); }
            set { if (DBCharacter != null) DBCharacter.RPFlag = value; }
        }


        /// <summary>
        /// Gets or sets the hardcore flag for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool HCFlag
        {
            get { return (DBCharacter != null ? DBCharacter.HCFlag || HasCharacterMode(CharacterMode.Hardcore) : false); }
            set
            {
                if (DBCharacter == null)
                    return;

                if (value && HasCharacterMode(CharacterMode.RaceTo50))
                    return;

                DBCharacter.HCFlag = value;
                SetCharacterMode(CharacterMode.Hardcore, value);
            }
        }

        /// <summary>
        /// Gets or sets the HideSpecializationAPI for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool HideSpecializationAPI
        {
            get { return (DBCharacter != null ? DBCharacter.HideSpecializationAPI : false); }
            set { if (DBCharacter != null) DBCharacter.HideSpecializationAPI = value; }
        }

        /// <summary>
        /// Gets or sets the hardcore completed flag for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool HCCompleted
        {
            get { return (DBCharacter != null ? DBCharacter.HCCompleted : false); }
            set { if (DBCharacter != null) DBCharacter.HCCompleted = value; }
        }

        /// <summary>
        /// Gets or sets all active character mode flags.
        /// </summary>
        public CharacterMode CharacterModes
        {
            get { return DBCharacter != null ? (CharacterMode)DBCharacter.CharacterModes : CharacterMode.None; }
            set
            {
                if (DBCharacter != null)
                    DBCharacter.CharacterModes = (int)value;
            }
        }

        public bool HasCharacterMode(CharacterMode mode)
        {
            return (CharacterModes & mode) == mode;
        }

        public void SetCharacterMode(CharacterMode mode, bool enabled)
        {
            CharacterMode modes = CharacterModes;

            if (mode == CharacterMode.RaceTo50 && !enabled && (modes & CharacterMode.RaceTo50) != CharacterMode.None)
                return;

            if (enabled && mode == CharacterMode.RaceTo50 && (modes & ~CharacterMode.RaceTo50) != CharacterMode.None)
                return;

            if (enabled && mode != CharacterMode.RaceTo50 && (modes & CharacterMode.RaceTo50) != CharacterMode.None)
                return;

            if (enabled)
                modes |= mode;
            else
                modes &= ~mode;

            CharacterModes = modes;
        }

        internal bool CompleteRaceTo50Mode()
        {
            if (Level != 50 || !HasCharacterMode(CharacterMode.RaceTo50))
                return false;

            CharacterModes &= ~CharacterMode.RaceTo50;
            ClearRaceTo50Title();
            return true;
        }

        private void ClearRaceTo50Title()
        {
            IPlayerTitle racerTitle = PlayerTitleMgr.GetTitleByTypeName(typeof(RacerTitle).FullName);
            string racerTitleType = racerTitle?.GetType().FullName ?? typeof(RacerTitle).FullName;

            if (CurrentTitle == racerTitle || string.Equals(DBCharacter?.CurrentTitleType, racerTitleType, StringComparison.Ordinal))
                CurrentTitle = PlayerTitleMgr.ClearTitle;

            if (racerTitle != null)
                RemoveTitle(racerTitle);
        }

        public bool HasPermanentDeathMode
        {
            get { return HasCharacterMode(CharacterMode.Permadeath) || (HCFlag && !HCCompleted); }
        }

        /// <summary>
        /// Hardcore without Permadeath: death resets the character to a new level 1 character instead of sealing it.
        /// </summary>
        public bool HardcoreDeathResets
        {
            get { return HCFlag && !HCCompleted && !HasCharacterMode(CharacterMode.Permadeath); }
        }

        /// <summary>
        /// gets or sets the guildnote for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public string GuildNote
        {
            get { return DBCharacter != null ? DBCharacter.GuildNote : String.Empty; }
            set { if (DBCharacter != null) DBCharacter.GuildNote = value; }
        }

        /// <summary>
        /// Gets or sets the autoloot flag for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool Autoloot
        {
            get { return DBCharacter != null ? DBCharacter.Autoloot : true; }
            set { if (DBCharacter != null) DBCharacter.Autoloot = value; }
        }

        /// <summary>
        /// Gets or sets the advisor flag for this player
        /// (delegate to property in PlayerCharacter)
        /// </summary>
        public bool Advisor
        {
            get { return DBCharacter != null ? DBCharacter.Advisor : false; }
            set { if (DBCharacter != null) DBCharacter.Advisor = value; }
        }

        /// <summary>
        /// Gets or sets the SerializedFriendsList for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public string[] SerializedFriendsList
        {
            get { return DBCharacter != null ? DBCharacter.SerializedFriendsList.Split(',').Select(name => name.Trim()).Where(name => !string.IsNullOrEmpty(name)).ToArray() : new string[0]; }
            set { if (DBCharacter != null) DBCharacter.SerializedFriendsList = string.Join(",", value.Select(name => name.Trim()).Where(name => !string.IsNullOrEmpty(name))); }
        }

        /// <summary>
        /// Gets or sets the NotDisplayedInHerald for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public byte NotDisplayedInHerald
        {
            get { return DBCharacter != null ? DBCharacter.NotDisplayedInHerald : (byte)0; }
            set { if (DBCharacter != null) DBCharacter.NotDisplayedInHerald = value; }
        }

        /// <summary>
        /// Gets or sets the LastFreeLevel for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int LastFreeLevel
        {
            get { return DBCharacter != null ? DBCharacter.LastFreeLevel : 0; }
            set { if (DBCharacter != null) DBCharacter.LastFreeLevel = value; }
        }

        /// <summary>
        /// Gets or sets the LastFreeLeveled for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public DateTime LastFreeLeveled
        {
            get { return DBCharacter != null ? DBCharacter.LastFreeLeveled : DateTime.MinValue; }
            set { if (DBCharacter != null) DBCharacter.LastFreeLeveled = value; }
        }

        /// <summary>
        /// Gets or sets the SerializedIgnoreList for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public string[] SerializedIgnoreList
        {
            get { return DBCharacter != null ? DBCharacter.SerializedIgnoreList.Split(',').Select(name => name.Trim()).Where(name => !string.IsNullOrEmpty(name)).ToArray() : new string[0]; }
            set { if (DBCharacter != null) DBCharacter.SerializedIgnoreList = string.Join(",", value.Select(name => name.Trim()).Where(name => !string.IsNullOrEmpty(name))); }
        }

        /// <summary>
        /// Gets or sets the UsedLevelCommand for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool UsedLevelCommand
        {
            get { return DBCharacter != null ? DBCharacter.UsedLevelCommand : false; }
            set { if (DBCharacter != null) DBCharacter.UsedLevelCommand = value; }
        }

        /// <summary>
        /// Gets or sets the BindHouseRegion for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindHouseRegion
        {
            get { return DBCharacter != null ? DBCharacter.BindHouseRegion : 0; }
            set { if (DBCharacter != null) DBCharacter.BindHouseRegion = value; }
        }

        /// <summary>
        /// Gets or sets the BindHouseXpos for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindHouseXpos
        {
            get { return DBCharacter != null ? DBCharacter.BindHouseXpos : 0; }
            set { if (DBCharacter != null) DBCharacter.BindHouseXpos = value; }
        }

        /// <summary>
        /// Gets or sets the BindHouseYpos for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindHouseYpos
        {
            get { return DBCharacter != null ? DBCharacter.BindHouseYpos : 0; }
            set { if (DBCharacter != null) DBCharacter.BindHouseYpos = value; }
        }

        /// <summary>
        /// Gets or sets BindHouseZpos for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindHouseZpos
        {
            get { return DBCharacter != null ? DBCharacter.BindHouseZpos : 0; }
            set { if (DBCharacter != null) DBCharacter.BindHouseZpos = value; }
        }

        /// <summary>
        /// Gets or sets the BindHouseHeading for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindHouseHeading
        {
            get { return DBCharacter != null ? DBCharacter.BindHouseHeading : 0; }
            set { if (DBCharacter != null) DBCharacter.BindHouseHeading = value; }
        }

        /// <summary>
        /// Gets or sets the CustomisationStep for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public byte CustomisationStep
        {
            get { return DBCharacter != null ? DBCharacter.CustomisationStep : (byte)0; }
            set { if (DBCharacter != null) DBCharacter.CustomisationStep = value; }
        }

        /// <summary>
        /// Gets or sets the IgnoreStatistics for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool IgnoreStatistics
        {
            get { return DBCharacter != null ? DBCharacter.IgnoreStatistics : false; }
            set { if (DBCharacter != null) DBCharacter.IgnoreStatistics = value; }
        }

        /// <summary>
        /// Gets or sets the DeathTime for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public long DeathTime
        {
            get { return DBCharacter != null ? DBCharacter.DeathTime : 0; }
            set { if (DBCharacter != null) DBCharacter.DeathTime = value; }
        }

        /// <summary>
        /// Gets or sets the ShowXFireInfo for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public bool ShowXFireInfo
        {
            get { return DBCharacter != null ? DBCharacter.ShowXFireInfo : false; }
            set { if (DBCharacter != null) DBCharacter.ShowXFireInfo = value; }
        }

        /// <summary>
        /// Gets or sets the BindRegion for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindRegion
        {
            get { return DBCharacter != null ? DBCharacter.BindRegion : 0; }
            set { if (DBCharacter != null) DBCharacter.BindRegion = value; }
        }

        /// <summary>
        /// Gets or sets the BindXpos for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindXpos
        {
            get { return DBCharacter != null ? DBCharacter.BindXpos : 0; }
            set { if (DBCharacter != null) DBCharacter.BindXpos = value; }
        }

        /// <summary>
        /// Gets or sets the BindYpos for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindYpos
        {
            get { return DBCharacter != null ? DBCharacter.BindYpos : 0; }
            set { if (DBCharacter != null) DBCharacter.BindYpos = value; }
        }

        /// <summary>
        /// Gets or sets the BindZpos for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindZpos
        {
            get { return DBCharacter != null ? DBCharacter.BindZpos : 0; }
            set { if (DBCharacter != null) DBCharacter.BindZpos = value; }
        }

        /// <summary>
        /// Gets or sets the BindHeading for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int BindHeading
        {
            get { return DBCharacter != null ? DBCharacter.BindHeading : 0; }
            set { if (DBCharacter != null) DBCharacter.BindHeading = value; }
        }

        /// <summary>
        /// Gets or sets the Database MaxEndurance for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public int DBMaxEndurance
        {
            get { return DBCharacter != null ? DBCharacter.MaxEndurance : 100; }
            set { if (DBCharacter != null) DBCharacter.MaxEndurance = value; }
        }

        /// <summary>
        /// Gets AccountName for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public string AccountName
        {
            get { return DBCharacter != null ? DBCharacter.AccountName : string.Empty; }
        }

        /// <summary>
        /// Gets CreationDate for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public DateTime CreationDate
        {
            get { return DBCharacter != null ? DBCharacter.CreationDate : DateTime.MinValue; }
        }

        /// <summary>
        /// Gets LastPlayed for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public DateTime LastPlayed
        {
            get { return DBCharacter != null ? DBCharacter.LastPlayed : DateTime.MinValue; }
        }

        /// <summary>
        /// Gets or sets the BindYpos for this player
        /// (delegate to property in DBCharacter)
        /// </summary>
        public byte DeathCount
        {
            get { return DBCharacter != null ? DBCharacter.DeathCount : (byte)0; }
            set { if (DBCharacter != null) DBCharacter.DeathCount = value; }
        }

        //public long PlayedTimeSinceLevel
        //{
        //    get { return DBCharacter != null ? DBCharacter.PlayedTimeSinceLevel : 0; }
        //    set { if (DBCharacter != null) DBCharacter.PlayedTimeSinceLevel = PlayedTimeSinceLevel; }
        //}

        /// <summary>
        /// Gets the last time this player leveled up
        /// </summary>
        public DateTime LastLevelUp
        {
            get { return DBCharacter != null ? DBCharacter.LastLevelUp : DateTime.MinValue; }
            set { if (DBCharacter != null) DBCharacter.LastLevelUp = value; }
        }
        #endregion

        #endregion

        #region Player Quitting

        public class QuitTimer : ECSGameTimerWrapperBase
        {
            private const int MAX_DURATION = 60000; // In milliseconds.
            private const int MIN_DURATION = 20000; // Must be inferior to MAX_DURATION.
            private static readonly int[] REMAINING_DURATIONS = [20, 15, 10, 5]; // Must be in descending order and not empty.

            private GamePlayer _owner;
            private Func<int> _onQuitTimerEnd;
            private int _remainingDurationsIndex = 1;
            private long _lastCombatTick;

            public QuitTimer(GamePlayer owner, Func<int> onQuitTimerEnd) : base(owner)
            {
                _owner = owner;
                _onQuitTimerEnd = onQuitTimerEnd;

                // Players can only quit instantaneously if they aren't in combat.
                // Don't bother starting the timer if we can quit instantaneously. A capital used to
                // carry this for everyone; it is the Home Turf realm standing bonus that carries it
                // now, in a town as well as a capital.
                if (_owner.Client.Account.PrivLevel > 1 ||
                    (ServerProperties.Properties.DISABLE_QUIT_TIMER && !_owner.Client.Player.InCombat) ||
                    (HomeTurfPolicy.AllowsInstantQuit(_owner) && !_owner.Client.Player.InCombat))
                {
                    Quit();
                    return;
                }

                _lastCombatTick = GetLastCombatTick();
                int quitDuration = CalculateQuitDuration(_lastCombatTick);

                if (quitDuration > MIN_DURATION)
                    owner.Out.SendMessage(LanguageMgr.GetTranslation(owner.Client.Account.Language, "GamePlayer.Quit.RecentlyInCombat"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                owner.Out.SendMessage(LanguageMgr.GetTranslation(owner.Client.Account.Language, "GamePlayer.Quit.YouWillQuit2", quitDuration), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                Start(CalculateFirstInterval(quitDuration));
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                if (!_owner.IsAlive || _owner.ObjectState is not eObjectState.Active || _owner.Client.ClientState is not GameClient.eClientState.Playing)
                    return _onQuitTimerEnd();

                if (_owner.CraftTimer != null && _owner.CraftTimer.IsAlive)
                {
                    _owner.Out.SendMessage(LanguageMgr.GetTranslation(_owner.Client.Account.Language, "GamePlayer.Quit.CantQuitCrafting"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return _onQuitTimerEnd();
                }

                long newLastCombatTick = GetLastCombatTick();

                if (newLastCombatTick > _lastCombatTick)
                {
                    _remainingDurationsIndex = 1;
                    _lastCombatTick = newLastCombatTick;
                    return CalculateFirstInterval(CalculateQuitDuration(_lastCombatTick));
                }

                if (_remainingDurationsIndex == REMAINING_DURATIONS.Length)
                {
                    Quit();
                    return 0;
                }

                int currentRemainingDuration = REMAINING_DURATIONS[_remainingDurationsIndex];
                _owner.Out.SendMessage(LanguageMgr.GetTranslation(_owner.Client.Account.Language, "GamePlayer.Quit.YouWillQuit1", currentRemainingDuration), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return CalculateNextInterval(currentRemainingDuration);
            }

            private int CalculateNextInterval(int currentRemainingDuration)
            {
                _remainingDurationsIndex++;

                if (_remainingDurationsIndex < REMAINING_DURATIONS.Length)
                    currentRemainingDuration -= REMAINING_DURATIONS[_remainingDurationsIndex];

                return currentRemainingDuration * 1000;
            }

            private long GetLastCombatTick()
            {
                return Math.Max(_owner.LastAttackedByEnemyTick, _owner.LastAttackTick);
            }

            private static int CalculateQuitDuration(long lastCombatTick)
            {
                int lastCombatTickOffset = MAX_DURATION - MIN_DURATION;

                if (GameLoop.GameLoopTime - lastCombatTick > lastCombatTickOffset)
                    lastCombatTick = GameLoop.GameLoopTime - lastCombatTickOffset;

                return Math.Max(0, (int) Math.Ceiling((MAX_DURATION - (GameLoop.GameLoopTime - lastCombatTick)) / 1000.0));
            }

            private static int CalculateFirstInterval(int quitDuration)
            {
                int result = REMAINING_DURATIONS[0];
                result = quitDuration - result;

                if (REMAINING_DURATIONS.Length > 1)
                {
                    result += REMAINING_DURATIONS[0];
                    result -= REMAINING_DURATIONS[1];
                }

                return result * 1000;
            }

            private void Quit()
            {
                using SlowOperationTrace trace = SlowOperationTrace.Start(
                    "timer.trace",
                    "QuitTimer.OnTick",
                    $"{_owner.Name}({_owner.ObjectID}) account={_owner.Client?.Account?.Name}");

                if (_owner.CharacterClass is ClassDisciple && _owner.HasShadeModel)
                    _owner.Shade(false);
                trace?.Mark("remove-shade");

                _owner.Out.SendPlayerQuit(false);
                trace?.Mark("send-player-quit");
                _owner.Quit(true);
                trace?.Mark("player-quit-cleanup");
                // [BT] Disabled I guess?
                // CraftingProgressMgr.FlushAndSaveInstance(_owner);
                AccountFriendService.NotifyFriendPresenceChanged(_owner.Client.Account.Name, _owner, false);
                trace?.Mark("notify-friends");
                _owner.SaveIntoDatabase();
                trace?.Mark("save-player");

                // Unload ELO cache
                if (ServerProperties.Properties.ENABLE_ELO_RATING_SYSTEM)
                {
                    EloRatingService.Instance.UnloadPlayerElo(_owner);
                }
                trace?.Mark("unload-elo");

                if(ContenderHuntState.PlayerIsActive(_owner) || ContenderHuntState.IsPlayerQueued(_owner))
                {
                    //cooldown penalty for logging out mid-hunt
                    var contenderUnit = ContenderHuntState.GetBountyForContender(_owner);

                    if (contenderUnit != null)
                        ContenderRoster.RemoveMemberFromUnit(contenderUnit, _owner, true);
                    else
                        ContenderRoster.DisqualifyPlayer(_owner);
                }
                trace?.Mark("contender-cleanup");

                _onQuitTimerEnd();
                trace?.Mark("quit-event");
            }
        }

        protected QuitTimer _quitTimer;
        private int _quitLifecycleNotified;
        public event EventHandler<GamePlayerEvent> GamePlayerQuit;
        public event EventHandler<EventArgs> GamePlayerQuitCancelled;

        /// <summary>
        /// Runs the same player-removal notifications as an immediate logout without invoking
        /// the client-facing quit path. Bot clients use this before Delete so global and per-player
        /// cleanup handlers cannot retain a bot after it leaves the world.
        /// </summary>
        internal void NotifyQuitLifecycle()
        {
            if (Interlocked.Exchange(ref _quitLifecycleNotified, 1) != 0)
                return;

            MoneyAuditService.RecordBalance(this, "Logout");
            RaidEncounter.OnPlayerQuit(this);
            Notify(GamePlayerEvent.Quit, this);
            OnGamePlayerQuit();
        }

        private int OnQuitTimerEnd()
        {
            _quitTimer = null;
            OnGamePlayerQuit();
            return 0;
        }

        private void OnGamePlayerQuit()
        {
            GamePlayerQuit?.Invoke(this, GamePlayerEvent.Quit);
        }

        private void OnGamePlayerQuitCancelled()
        {
            GamePlayerQuitCancelled?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Player Linking Dead

        private LinkDeathTimer _linkDeathTimer;

        public bool IsLinkDeathTimerRunning => _linkDeathTimer?.IsAlive == true;

        public long LastPositionUpdatePacketReceivedTime
        {
            get => movementComponent.LastPositionUpdatePacketReceivedTime;
            set => movementComponent.LastPositionUpdatePacketReceivedTime = value;
        }

        public bool IsPositionUpdateFromPacketAllowed()
        {
            if (_linkDeathTimer == null)
                return true;

            LastPositionUpdatePacketReceivedTime = GameLoop.GameLoopTime;
            _linkDeathTimer.Stop();

            // Same reasoning as releasing: the MoveTo below ends the salvage run, and coming back from
            // a link death is not a moment to hand the player a pile of trinkets they did not ask for.
            Salvage.StopWork(this, runAutoTrinket: false);
            MoveTo(_linkDeathTimer.LocationAtLinkDeath);
            _linkDeathTimer = null;
            return false;
        }

        public void OnPositionUpdateFromPacket(Vector3 newPosition)
        {
            movementComponent.UpdatePosition(newPosition);
        }

        public void OnHeadingPacketReceived()
        {
            movementComponent.OnHeadingUpdate();
        }

        public void OnLinkDeath()
        {
            CurrentSpeed = 0; // Stop player if he's running.
            LeaveHouse();
            
            if(this is BTPlayer btp)
                FrontierCashoutService.AddParticipant(this.Name, btp.FrontierParticipant);

            if (_quitTimer != null)
            {
                _quitTimer.Stop();
                _quitTimer = null;
            }

            if (log.IsInfoEnabled)
                log.InfoFormat("Linkdead player {0}({1}) will quit in {2} seconds", Name, Client.Account.Name, SECONDS_TO_QUIT_ON_LINKDEATH);

            _linkDeathTimer = new(this); // Keep link-dead characters in game.
            TradeWindow?.CloseTrade();
            GroupMgr.RemovePlayerLooking(this);
            Group?.UpdateMember(this, false);

            // Hard LD only.
            if (Client.ClientState is GameClient.eClientState.Linkdead)
            {
                foreach (GamePlayer playerInRadius in GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
                {
                    if (playerInRadius != this && GameServer.ServerRules.IsAllowedToUnderstand(this, playerInRadius))
                        playerInRadius.Out.SendMessage(LanguageMgr.GetTranslation(playerInRadius.Client.Account.Language, "GamePlayer.OnLinkdeath.Linkdead", Name), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }

                Notify(GamePlayerEvent.Linkdeath, this);
            }
        }

        /// <summary>
        /// Stop all timers, events and remove player from everywhere (group/guild/chat)
        /// </summary>
        protected virtual void CleanupOnDisconnect()
        {
            if (movementComponent.UseSafePosition)
            {
                if (movementComponent.TryGetSafePosition(out Vector3 safePosition))
                {
                    X = (int) safePosition.X;
                    Y = (int) safePosition.Y;
                    Z = (int) safePosition.Z;
                }

                movementComponent.UseSafePosition = false;
            }

            RemoveFromXPGainers();
            PlayerObjectCache.Clear();
            ClearStaticEncounterLevels();

            // These shared services normally expire their state eventually, but their entries
            // strongly reference the player. Remove the player immediately on every disconnect,
            // including ordinary players and not only autonomous bots.
            if (this is BTPlayer btPlayer)
            {
                EnhancementRequestService.CancelForPlayer(btPlayer);
                ObjectiveDownlevel.RemovePlayer(btPlayer);
            }
            ContenderRoster.RemovePlayer(this);
            GroupLootRollService.RemovePlayer(this);
            MarkEnemyPolicy.RemovePlayer(this);

            // Inventory windows keep their viewers in NPC/vault observer maps. A
            // disconnect normally clears the window from the client, but bots use
            // the same player teardown without sending that client-side close
            // packet. Remove the observer explicitly so the inventory object does
            // not retain the player graph after logout/despawn.
            IGameInventoryObject activeInventoryObject = ActiveInventoryObject;
            if (activeInventoryObject != null)
            {
                try
                {
                    activeInventoryObject.RemoveObserver(this);
                }
                catch (Exception e)
                {
                    log.Warn($"Could not remove {Name} from the active inventory observer list: {e.Message}");
                }
                finally
                {
                    ActiveInventoryObject = null;
                }
            }

            attackComponent.StopAttack();
            Stealth(false);
            
            if (this is BTPlayer btp)
            {
                FrontierCashoutService.AddParticipant(Name, btp.FrontierParticipant);
                btp.FrontierParticipant?.UpdateParticipator(null);
            }


            if (IsOnHorse)
                IsOnHorse = false;

            GameEventMgr.RemoveAllHandlersForObject(m_inventory);

            if (_linkDeathTimer != null)
            {
                _linkDeathTimer.Stop();
                _linkDeathTimer = null;
            }

            ECSGameTimer craftTimer = CraftTimer;
            if (craftTimer != null)
            {
                EnhanceComplete.TryCancelScheduledEnhancement(this);
                if (ReferenceEquals(CraftTimer, craftTimer))
                {
                    craftTimer.Stop();
                    CraftTimer = null;
                }
            }

            craftComponent?.StopCraft();

            if (QuestActionTimer != null)
            {
                QuestActionTimer.Stop();
                QuestActionTimer = null;
            }

			SpellCrafting.StopSpellcraftEnhancementRangeMonitor(this);

            TradeWindow?.CloseTrade();
            Mission?.ExpireMission();
            TempProperties.GetProperty<ChatGroup>(ChatGroup.CHATGROUP_PROPERTY)?.RemovePlayer(this);

            if (ControlledBrain != null)
                CommandNpcRelease(true);

            SiegeWeapon?.ReleaseControl();

            if (InHouse)
                LeaveHouse();

            Group?.RemoveMember(this);
            TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY)?.RemoveBattlePlayer(this);
            m_guild?.RemoveOnlineMember(this);
            GroupMgr.RemovePlayerLooking(this);

            // Dinberg: this will eventually need to be changed so that it moves them to the location they TP'ed in.
            // DamienOphyr: Overwrite current position with Bind position in database, MoveTo() is inoperant
            if (CurrentRegion?.IsInstance == true)
            {
                DBCharacter.Region = BindRegion;
                DBCharacter.Xpos = BindXpos;
                DBCharacter.Ypos =  BindYpos;
                DBCharacter.Zpos = BindZpos;
                DBCharacter.Direction = BindHeading;
            }

            // Check for battleground caps.
            DbBattleground battleground = GameServer.KeepManager.GetBattleground(CurrentRegionID);
            // A logout override may have already persisted a safe destination (for example,
            // an over-cap Thidranki player being sent to their bind point). Do not send a
            // live region-change packet while the client is being disconnected.
            if (battleground != null && DBCharacter.Region == CurrentRegionID && (ePrivLevel) Client.Account.PrivLevel is ePrivLevel.Player)
            {
                if (Level > battleground.MaxLevel || RealmLevel > battleground.MaxRealmLevel)
                    GameServer.KeepManager.ExitBattleground(this);
            }

            // Cancel all effects until saving of running effects is done.
            try
            {
                EffectHelper.SaveAllEffects(this);
                CancelAllConcentrationEffects();
                EffectList.CancelAll();
            }
            catch (Exception e)
            {
                log.ErrorFormat("Cannot cancel all effects - {0}", e);
            }

            if (Properties.ACTIVATE_TEMP_PROPERTIES_MANAGER_CHECKUP)
            {
                try
                {
                    List<string> registeredTempProp = Util.SplitCSV(Properties.TEMPPROPERTIES_TO_REGISTER).ToList();

                    foreach (string property in TempProperties.GetAllProperties())
                    {
                        if (property == string.Empty)
                            continue;

                        bool isRegistered = false;
                        foreach (string registeredProperty in registeredTempProp)
                        {
                            if (property.Contains(registeredProperty))
                            {
                                isRegistered = true;
                                break;
                            }
                        }

                        if (!isRegistered)
                            continue;

                        object propertyValue = TempProperties.GetProperty<object>(property);

                        if (propertyValue == null)
                            continue;

                        if (long.TryParse(propertyValue.ToString(), out long longresult))
                        {
                            if (Properties.ACTIVATE_TEMP_PROPERTIES_MANAGER_CHECKUP_DEBUG)
                                log.Debug("On Disconnection found and was saved: " + property + " with value: " + propertyValue.ToString() + " for player: " + Name);

                            TempPropertiesManager.TempPropContainerList.Add(new TempPropertiesManager.TempPropContainer(DBCharacter.ObjectId, property, propertyValue.ToString()));
                            TempProperties.RemoveProperty(property);
                        }
                        else if (Properties.ACTIVATE_TEMP_PROPERTIES_MANAGER_CHECKUP_DEBUG)
                            log.Debug("On Disconnection found but was not saved (not a long value): " + property + " with value: " + propertyValue.ToString() + " for player: " + Name);
                    }
                }
                catch (Exception e)
                {
                    log.Debug("Error in TempProproperties Manager when saving TempProp: " + e.ToString());
                }
            }

            if (log.IsDebugEnabled)
                log.DebugFormat("({0}) player.Delete()", Name);
        }

        /// <summary>
        /// This function saves the character and sends a message to all others
        /// that the player has quit the game!
        /// </summary>
        /// <param name="forced">true if Quit can not be prevented!</param>
        public virtual bool Quit(bool forced)
        {
            if (!forced)
            {
                if (!IsAlive)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Quit.CantQuitDead"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
                if (Steed != null || IsOnHorse)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Quit.CantQuitMount"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
                if (IsMoving && !Properties.DISABLE_QUIT_TIMER)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Quit.CantQuitStanding"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
                if (CraftTimer != null && CraftTimer.IsAlive)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Quit.CantQuitCrafting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                if (CurrentRegion.IsInstance)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Quit.CantQuitInInstance"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                if (Statistics != null)
                {
                    string stats = Statistics.GetStatisticsMessage();
                    if (stats != string.Empty)
                    {
                        Out.SendMessage(stats, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }

                if (!IsSitting)
                    Sit(true);

                _quitTimer ??= new(this, OnQuitTimerEnd);
            }
            else
            {
                NotifyQuitLifecycle();
                AuditMgr.AddAuditEntry(Client, AuditType.Character, AuditSubtype.CharacterLogout, "", Name);
                Delete();
            }

            return true;
        }

        public class LinkDeathTimer : ECSGameTimerWrapperBase
        {
            private GamePlayer _playerOwner;
            public GameLocation LocationAtLinkDeath { get; }

            public LinkDeathTimer(GameObject owner) : base(owner)
            {
                _playerOwner = owner as GamePlayer;
                LocationAtLinkDeath = new(string.Empty, _playerOwner.CurrentRegionID, _playerOwner.X, _playerOwner.Y, _playerOwner.Z, _playerOwner.Heading);
                Start(1000);
                OnTick(this);
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                if (_playerOwner.ObjectState is eObjectState.Active)
                    _playerOwner.movementComponent.BroadcastPosition();

                if (!GameServiceUtils.ShouldTick(_playerOwner.Client.LinkDeathTime + SECONDS_TO_QUIT_ON_LINKDEATH * 1000))
                    return Interval;

                if (!_playerOwner.IsAlive)
                {
                    _playerOwner.Release(_playerOwner.ReleaseType, true);

                    if (log.IsInfoEnabled)
                        log.InfoFormat($"Linkdead player {_playerOwner.Name}({_playerOwner.Client.Account.Name}) was auto-released from death!");
                }

                // Capture account name before LinkDeathQuit() in case Client is modified during disconnect.
                string linkDeathAccountName = _playerOwner.Client.Account.Name;

                try
                {
                    _playerOwner.SaveIntoDatabase();
                }
                finally
                {
                    _playerOwner.Client.LinkDeathQuit();
                    // Notify after LinkDeathQuit so the player is already removed from ClientService
                    // when the presence delta is built and sent to friends.
                    AccountFriendService.NotifyFriendPresenceChanged(linkDeathAccountName, _playerOwner, false);
                }

                return 0;
            }
        }

        #endregion

        #region Combat timer

        public override long LastAttackTickPvE
        {
            set
            {
                bool wasInCombat = InCombat;
                base.LastAttackTickPvE = value;

                if (!wasInCombat && InCombat)
                    Out.SendUpdateMaxSpeed();

                ResetInCombatTimer();
            }
        }

        public override long LastAttackTickPvP
        {
            set
            {
                bool wasInCombat = InCombat;
                base.LastAttackTickPvP = value;

                if (!wasInCombat && InCombat)
                    Out.SendUpdateMaxSpeed();

                ResetInCombatTimer();
            }
        }

        public override long LastAttackedByEnemyTickPvE
        {
            set
            {
                bool wasInCombat = InCombat;
                base.LastAttackedByEnemyTickPvE = value;

                if (!wasInCombat && InCombat)
                    Out.SendUpdateMaxSpeed();

                ResetInCombatTimer();
            }
        }

        public override long LastAttackedByEnemyTickPvP
        {
            set
            {
                bool wasInCombat = InCombat;
                base.LastAttackedByEnemyTickPvP = value;

                if (!wasInCombat && InCombat)
                    Out.SendUpdateMaxSpeed();

                ResetInCombatTimer();
            }
        }

        /// <summary>
        /// Expire Combat Timer Interval
        /// </summary>
        private static int COMBAT_TIMER_INTERVAL => 11000;

        /// <summary>
        /// Combat Timer
        /// </summary>
        private ECSGameTimer m_combatTimer;

        /// <summary>
        /// Reset and Restart Combat Timer
        /// </summary>
        protected virtual void ResetInCombatTimer()
        {
            m_combatTimer.Start(COMBAT_TIMER_INTERVAL);
        }
        #endregion

        #region release/bind/pray
        #region Binding
        /// <summary>
        /// Property that holds tick when the player bind last time
        /// </summary>
        public const string LAST_BIND_TICK = "LastBindTick";

        /// <summary>
        /// Min Allowed Interval Between Player Bind
        /// </summary>
        public virtual int BindAllowInterval { get { return 60000; }}

        /// <summary>
        /// Binds this player to the current location
        /// </summary>
        public void Bind()
        {
            if (CurrentRegion.IsInstance)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Bind.CantHere"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!IsAlive)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Bind.CantBindDead"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            //60 second rebind timer
            long lastBindTick = TempProperties.GetProperty<long>(LAST_BIND_TICK);
            long changeTime = CurrentRegion.Time - lastBindTick;
            if (Client.Account.PrivLevel <= (uint)ePrivLevel.Player && changeTime < BindAllowInterval)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Bind.MustWait", (1 + (BindAllowInterval - changeTime) / 1000)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string description = string.Format("in {0}", this.GetBindSpotDescription());
            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Bind.LastBindPoint", description), eChatType.CT_System, eChatLoc.CL_SystemWindow);

            bool bound = false;

            var bindarea = CurrentAreas.OfType<Area.BindArea>().FirstOrDefault(ar => GameServer.ServerRules.IsAllowedToBind(this, ar.BindPoint));
            if (bindarea != null)
            {
                bound = true;
                BindRegion = CurrentRegionID;
                BindHeading = Heading;
                BindXpos = X;
                BindYpos = Y;
                BindZpos = Z;
                if (DBCharacter != null)
                    GameServer.Database.SaveObject(DBCharacter);
            }

            //if we are not bound yet lets check if we are in a house where we can bind
            if (!bound && InHouse && CurrentHouse != null)
            {
                var house = CurrentHouse;
                bool canbindhere;
                try
                {
                    canbindhere = house.HousePointItems.Any(kv => ((GameObject)kv.Value.GameObject).GetName(0, false).EndsWith("bindstone", StringComparison.OrdinalIgnoreCase));
                }
                catch
                {
                    canbindhere = false;
                }

                if (canbindhere)
                {
                    // make sure we can actually use the bindstone
                    if(!house.CanBindInHouse(this))
                    {
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Bind.CantHere"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    else
                    {
                        bound = true;
                        double angle = house.Heading * ((Math.PI * 2) / 360); // angle*2pi/360;
                        int outsideX = (int)(house.X + (0 * Math.Cos(angle) + 500 * Math.Sin(angle)));
                        int outsideY = (int)(house.Y - (500 * Math.Cos(angle) - 0 * Math.Sin(angle)));
                        ushort outsideHeading = (ushort)((house.Heading < 180 ? house.Heading + 180 : house.Heading - 180) / 0.08789);
                        BindHouseRegion = CurrentRegionID;
                        BindHouseHeading = outsideHeading;
                        BindHouseXpos = outsideX;
                        BindHouseYpos = outsideY;
                        BindHouseZpos = house.Z;
                        if (DBCharacter != null)
                            GameServer.Database.SaveObject(DBCharacter);
                    }
                }
            }

            if (bound)
            {
                if (!IsMoving)
                {
                    eEmote bindEmote = eEmote.Bind;
                    switch (Realm)
                    {
                        case eRealm.Albion: bindEmote = eEmote.BindAlb; break;
                        case eRealm.Midgard: bindEmote = eEmote.BindMid; break;
                        case eRealm.Hibernia: bindEmote = eEmote.BindHib; break;
                    }

                    foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        if (player == null)
                            return;

                        if ((int)player.Client.Version < (int)GameClient.eClientVersion.Version187)
                            player.Out.SendEmoteAnimation(this, eEmote.Bind);
                        else
                            player.Out.SendEmoteAnimation(this, bindEmote);
                    }
                }

                TempProperties.SetProperty(LAST_BIND_TICK, CurrentRegion.Time);
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Bind.Bound"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Bind.CantHere"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
        #endregion

        #region Releasing
        /// <summary>
        /// tick when player is died
        /// </summary>
        public long DeathTick { get; private set; }

        /// <summary>
        /// choosed the player to release as soon as possible?
        /// </summary>
        protected bool m_automaticRelease = false;

        /// <summary>
        /// The release timer for this player
        /// </summary>
        protected ECSGameTimer m_releaseTimer;

        /// <summary>
        /// Stops release timer and closes timer window
        /// </summary>
        public void StopReleaseTimer()
        {
            Out.SendCloseTimerWindow();
            if (m_releaseTimer != null)
            {
                m_releaseTimer.Stop();
                m_releaseTimer = null;
            }
        }

        /// <summary>
        /// minimum time to wait before release is possible in seconds
        /// </summary>
        protected const int RELEASE_MINIMUM_WAIT = 10;

        /// <summary>
        /// Time before a permanent-death character is returned to character select.
        /// </summary>
        protected const int PERMANENT_DEATH_RELEASE_TIME = RELEASE_MINIMUM_WAIT;

        /// <summary>
        /// max time before auto release in seconds
        /// </summary>
        protected const int RELEASE_TIME = 900;

        /// <summary>
        /// The property name that is set when relea
        /// sing to another region
        /// </summary>
        public const string RELEASING_PROPERTY = "releasing";

        /// <summary>
        /// The current release type
        /// </summary>
        protected eReleaseType m_releaseType = eReleaseType.Normal;

        /// <summary>
        /// Gets the player's current release type.
        /// </summary>
        public eReleaseType ReleaseType
        {
            get { return m_releaseType; }
        }

        /// <summary>
        /// Releases this player after death ... subtracts xp etc etc...
        /// </summary>
        /// <param name="releaseCommand">The type of release used for this player</param>
        /// <param name="forced">if true, will skip duel check and timer</param>
        public virtual void Release(eReleaseType releaseCommand, bool forced)
        {
            DbCoreCharacter character = DBCharacter;

            if (character == null)
                return;

            if (IsAlive)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.NotDead"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Releasing moves the player, and MoveTo ends a salvage run. Drop it here instead so the
            // auto-trinket pass does not fire off the back of a death, which is not travel the player
            // chose and not a moment they are thinking about salvaging.
            Salvage.StopWork(this, runAutoTrinket: false);

            if (releaseCommand is eReleaseType.House)
            {
                if (character.BindHouseRegion < 1)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.NoValidBindpoint"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    releaseCommand = eReleaseType.Bind;
                }
            }
            else if (releaseCommand is eReleaseType.Normal)
            {
                // Check for NF or battleground (RvR release).
                if (CurrentRegionID is 163)
                    releaseCommand = eReleaseType.NewFrontiers;
                // The old frontiers are their own regions rather than 163, so a death in one has
                // always fallen through to bind. Frontier Mobility is what carries a holder to the
                // strongpoint their realm keeps there instead.
                else if (FrontierMobilityPolicy.GetEnemyFrontierStrongpoint(this) != null)
                    releaseCommand = eReleaseType.NewFrontiers;
                else
                {
                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(CurrentZone?.ID == OldThidranki.ZoneId ? OldThidranki.ZoneId : CurrentRegionID);

                    // Battlegrounds caps.
                    if (Properties.BG_RELEASE_TO_PORTAL_KEEP && battleground != null && Level <= battleground.MaxLevel && RealmLevel <= battleground.MaxRealmLevel)
                        releaseCommand = eReleaseType.Battleground;
                    else
                        releaseCommand = eReleaseType.Bind;
                }
            }

            if (!forced)
            {
                if (m_releaseType is eReleaseType.Duel)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.CantReleaseDuel"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                m_releaseType = releaseCommand;
                long diff = DeathTick - GameLoop.GameLoopTime + RELEASE_MINIMUM_WAIT * 1000;

                if (diff >= 1000)
                {
                    if (m_automaticRelease)
                    {
                        m_automaticRelease = false;
                        m_releaseType = eReleaseType.Normal;
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.NoLongerReleaseAuto", diff / 1000), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    m_automaticRelease = true;

                    switch (releaseCommand)
                    {
                        default:
                        {
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.WillReleaseAuto", diff / 1000), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        case eReleaseType.City:
                        {
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.WillReleaseAutoCity", diff / 1000), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        case eReleaseType.NewFrontiers:
                        case eReleaseType.Battleground:
                        {
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.ReleaseToPortalKeep", diff / 1000), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        case eReleaseType.House:
                        {
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.ReleaseToHouse", diff / 1000), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                    }
                }
            }
            else
                m_releaseType = releaseCommand;

            // Downlevel persists while dead so resurrection calculations continue to use the
            // player's effective level. A completed release is the point at which that state ends.
            ECSGameEffect downLevelEffect = EffectListService.GetEffectOnTarget(this, eEffect.DownLevel);
            downLevelEffect?.End();
            DownLevelTo = 0;

            int relX = 0;
            int relY = 0;
            int relZ = 0;
            ushort relRegion = 0;
            ushort relHeading = 0;

            switch (m_releaseType)
            {
                case eReleaseType.Duel:
                {
                    relRegion = (ushort) character.Region;
                    relX = character.Xpos;
                    relY = character.Ypos;
                    relZ = character.Zpos;
                    relHeading = 2048;
                    break;
                }
                case eReleaseType.House:
                {
                    relRegion = (ushort) BindHouseRegion;
                    relX = BindHouseXpos;
                    relY = BindHouseYpos;
                    relZ = BindHouseZpos;
                    relHeading = (ushort) BindHouseHeading;
                    break;
                }
                case eReleaseType.City:
                {
                    switch (Realm)
                    {
                        case eRealm.Albion:
                        {
                            relRegion = 10; // City of Camelot.
                            relX = 36240;
                            relY = 29695;
                            relZ = 7985;
                            relHeading = 4095;
                            break;
                        }
                        case eRealm.Midgard:
                        {
                            relRegion = 101; // Jordheim.
                            relX = 30094;
                            relY = 27589;
                            relZ = 8763;
                            relHeading = 3468;
                            break;
                        }
                        case eRealm.Hibernia:
                        {
                            relRegion = 201; // Tir Na Nog.
                            relX = 34149;
                            relY = 32063;
                            relZ = 8047;
                            relHeading = 1025;
                            break;
                        }
                        default:
                        {
                            ValidateAndGetBind(out relRegion, out relX, out relY, out relZ, out relHeading);
                            break;
                        }
                    }

                    break;
                }
                case eReleaseType.NewFrontiers:
                {
                    // Frontier Mobility falls back to the realm's own strongpoint in the frontier
                    // that was being fought over, rather than all the way home.
                    GameLocation strongpoint = FrontierMobilityPolicy.GetEnemyFrontierStrongpoint(this);

                    if (strongpoint != null)
                    {
                        relRegion = (ushort) strongpoint.RegionID;
                        relX = strongpoint.X;
                        relY = strongpoint.Y;
                        relZ = strongpoint.Z;
                        relHeading = (ushort) strongpoint.Heading;
                        break;
                    }

                    // `GetBorderKeepLocation` works with NF only.
                    if (GameServer.KeepManager.GetBorderKeepLocation((byte) Realm * 2 - 1, out relX, out relY, out relZ, out relHeading))
                    {
                        relRegion = CurrentRegion.ID;
                        break;
                    }

                    // Fall back to bind.
                    ValidateAndGetBind(out relRegion, out relX, out relY, out relZ, out relHeading);
                    break;
                }
                case eReleaseType.Battleground:
                {
                    bool foundPortalKeep = false;
                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(CurrentZone?.ID == OldThidranki.ZoneId ? OldThidranki.ZoneId : CurrentRegionID);

                    if (battleground != null && Properties.BG_RELEASE_TO_PORTAL_KEEP)
                    {
                        // Use the friendly portal keep in the current region. There should be only one.
                        foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(CurrentRegionID))
                        {
                            if (!keep.IsPortalKeep || keep.OriginalRealm != Realm)
                                continue;

                            relRegion = keep.CurrentRegion.ID;
                            relX = keep.X;
                            relY = keep.Y;
                            relZ = keep.Z;
                            foundPortalKeep = true;
                            break;
                        }
                    }

                    // Fall back to bind.
                    if (!foundPortalKeep)
                        ValidateAndGetBind(out relRegion, out relX, out relY, out relZ, out relHeading);

                    break;
                }
                default:
                {
                    // Tutorial.
                    if (!Properties.DISABLE_TUTORIAL && BindRegion == 27)
                    {
                        switch (Realm)
                        {
                            case eRealm.Albion:
                            {
                                relRegion = 1; // Cotswold.
                                relX = 8192 + 553251;
                                relY = 8192 + 502936;
                                relZ = 2280;
                                break;
                            }
                            case eRealm.Midgard:
                            {
                                relRegion = 100; // Mularn.
                                relX = 8192 + 795621;
                                relY = 8192 + 719590;
                                relZ = 4680;
                                break;
                            }
                            case eRealm.Hibernia:
                            {
                                relRegion = 200; // Mag Mell.
                                relX = 8192 + 338652;
                                relY = 8192 + 482335;
                                relZ = 5200;
                                break;
                            }
                            default:
                            {
                                ValidateAndGetBind(out relRegion, out relX, out relY, out relZ, out relHeading);
                                break;
                            }
                        }
                    }
                    else
                        ValidateAndGetBind(out relRegion, out relX, out relY, out relZ, out relHeading);

                    break;
                }
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.YouRelease"), eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);
            Out.SendCloseTimerWindow();

            if (m_releaseTimer != null)
            {
                m_releaseTimer.Stop();
                m_releaseTimer = null;
            }

            if (Level >= Properties.PVE_EXP_LOSS_LEVEL && !HCFlag)
            {
                // Actual lost exp, needed for 2nd stage deaths.
                long lostExp = Experience;
                long lastDeathExpLoss = TempProperties.GetProperty<long>(DEATH_EXP_LOSS_PROPERTY);
                TempProperties.RemoveProperty(DEATH_EXP_LOSS_PROPERTY);

                GainExperience(eXPSource.Other, -lastDeathExpLoss);
                lostExp -= Experience;

                if (lostExp > 0)
                {
                    GameGravestone.Create(this, lostExp);
                    (this as BTPlayer)?.WebSocket?.SendAllMapObjects();
                }
            }

            if (LevelToUse >= Properties.PVE_CON_LOSS_LEVEL)
            {
                int deathConLoss = TempProperties.GetProperty<int>(DEATH_CONSTITUTION_LOSS_PROPERTY);

                if (deathConLoss > 0)
                {
                    TotalConstitutionLostAtDeath += deathConLoss;
                    Out.SendCharStatsUpdate();
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.LostConstitution"), eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);
                }
            } 
            Health = MaxHealth;
            Endurance = MaxEndurance;
            Mana = MaxMana;
            StartPowerRegeneration();
            StartEnduranceRegeneration(); 
            LastDeathPvP = false;

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.SurroundingChange"), eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);

            int oldRegion = CurrentRegionID;

            // If region is 0, assume no valid release location was found.
            if (relRegion == 0)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Could not find valid release location for player {this})");
            }
            else
                MoveTo(relRegion, relX, relY, relZ, relHeading);

            Out.SendPlayerRevive(this);
            Out.SendUpdatePoints();

            if (oldRegion != CurrentRegionID)
                TempProperties.SetProperty(RELEASING_PROPERTY, true);
            else
            {
                Notify(GamePlayerEvent.Revive, this);
                Notify(GamePlayerEvent.Released, this);
            }

            TempProperties.RemoveProperty(DEATH_CONSTITUTION_LOSS_PROPERTY);

            void ValidateAndGetBind(out ushort relRegion, out int relX, out int relY, out int relZ, out ushort relHeading)
            {
                ValidateBind();
                relRegion = (ushort) BindRegion;
                relX = BindXpos;
                relY = BindYpos;
                relZ = BindZpos;
                relHeading = (ushort) BindHeading;
            }
        }

        /// <summary>
        /// helper state var for different release phases
        /// </summary>
        private byte m_releasePhase = 0;

        /// <summary>
        /// callback every second to control realtime release
        /// </summary>
        /// <param name="callingTimer"></param>
        /// <returns></returns>
        protected virtual int ReleaseTimerCallback(ECSGameTimer callingTimer)
        {
            if (IsAlive)
                return 0;

            long diffToRelease = GameLoop.GameLoopTime - DeathTick;

            if (HasPermanentDeathMode)
                return PermanentDeathReleaseTimerCallback(diffToRelease);

            if (m_automaticRelease && diffToRelease > RELEASE_MINIMUM_WAIT * 1000)
            {
                Release(m_releaseType, true);
                return 0;
            }
            diffToRelease = (RELEASE_TIME * 1000 - diffToRelease) / 1000;
            if (diffToRelease <= 0)
            {
                Release(m_releaseType, true);
                return 0;
            }
            if (m_releasePhase <= 1 && diffToRelease <= 10 && diffToRelease >= 8)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.WillReleaseIn", 10), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                m_releasePhase = 2;
            }
            if (m_releasePhase == 0 && diffToRelease <= 30 && diffToRelease >= 28)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Release.WillReleaseIn", 30), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                m_releasePhase = 1;
            }
            return 1000;
        }

        private int PermanentDeathReleaseTimerCallback(long diffToRelease)
        {
            diffToRelease = (PERMANENT_DEATH_RELEASE_TIME * 1000 - diffToRelease) / 1000;

            if (diffToRelease <= 0)
                return CompletePermanentDeathRelease();

            if (m_releasePhase <= 1 && diffToRelease <= 5 && diffToRelease >= 3)
            {
                Out.SendMessage("The last light fades. You will be returned to character selection in moments.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                m_releasePhase = 2;
            }

            return 1000;
        }

        private int CompletePermanentDeathRelease()
        {
            StopReleaseTimer();
            HardCoreLogin.HandleDeath(this, false);
            Out.SendMessage("Your " + GetPermanentDeathModeName() + " run is over. You are being returned to character selection.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            if (log.IsInfoEnabled)
                log.InfoFormat("[CHARACTER MODE] permanent-death release complete for {0}({1}); returning to character selection from state {2}.", Name, Client.Account.Name, Client.ClientState);

            Client.ClientState = GameClient.eClientState.CharScreen;

            if (CharacterClass is ClassDisciple && HasShadeModel)
                Shade(false);

            Out.SendPlayerQuit(false);
            Quit(true);
            SaveIntoDatabase();

            // Hardcore (without Permadeath) is not sealed: the character comes back as a new level 1 character.
            if (DBCharacter.NeedsHardcoreReset())
                HardcoreCharacterReset.Reset(Client, DBCharacter);

            return 0;
        }

        private string GetPermanentDeathModeName()
        {
            return HardcoreDeathResets ? "Hardcore" : "Permadeath";
        }

        /// <summary>
        /// The current death type
        /// </summary>
        protected eDeathType m_deathtype;

        /// <summary>
        /// Gets the player's current death type.
        /// </summary>
        public eDeathType DeathType
        {
            get { return m_deathtype; }
            set { m_deathtype = value; }
        }
        /// <summary>
        /// Called when player revive
        /// </summary>
        public virtual void OnRevive(DOLEvent e, object sender, EventArgs args)
        {
            GamePlayer player = sender as GamePlayer;
            bool applyRezSick = true;

            // Used by spells like Perfect Recovery
            if (TempProperties.GetAllProperties().Contains(RESURRECT_REZ_SICK_EFFECTIVENESS) && TempProperties.GetProperty<double>(RESURRECT_REZ_SICK_EFFECTIVENESS) == 0)
            {
                applyRezSick = false;
                TempProperties.RemoveProperty(RESURRECT_REZ_SICK_EFFECTIVENESS);
            }
            // Sputin's Legacy resurrection doesn't apply sickness
            else if (effectListComponent != null && effectListComponent.GetEffects(eEffect.SputinsLegacyRezz).Any())
            {
                applyRezSick = false;
            }
            else if (player.Level < ServerProperties.Properties.RESS_SICKNESS_LEVEL)
            {
                applyRezSick = false;
            }

            if (player.IsUnderwater && player.CanBreathUnderWater == false)
                player.UpdateWaterBreathState(eWaterBreath.Holding);
            //We need two different sickness spells because RvR sickness is not curable by Healer NPC -Unty
            if (applyRezSick)
                switch (DeathType)
                {
                    case eDeathType.RvR:
                        SpellLine rvrsick = SkillBase.GetSpellLine(GlobalSpellsLines.Realm_Spells);
                        if (rvrsick == null) return;
                        Spell rvrillness = SkillBase.FindSpell(8181, rvrsick);
                        //player.CastSpell(rvrillness, rvrsick);
                        CastSpell(rvrillness, rvrsick);
                        break;
                    case eDeathType.PvP: //PvP sickness is the same as PvE sickness - Curable
                    case eDeathType.PvE:
                        SpellLine pvesick = SkillBase.GetSpellLine(GlobalSpellsLines.Realm_Spells);
                        if (pvesick == null) return;
                        Spell pveillness = SkillBase.FindSpell(2435, pvesick);
                        //player.CastSpell(pveillness, pvesick);
                        CastSpell(pveillness, pvesick);
                        break;
                }

            GameEventMgr.RemoveHandler(this, GamePlayerEvent.Revive, new DOLEventHandler(OnRevive));
            m_deathtype = eDeathType.None;
            LastDeathPvP = false;
            Out.SendPlayerRevive(this);
        }

        /// <summary>
        /// Property that saves experience lost on last death
        /// </summary>
        public const string DEATH_EXP_LOSS_PROPERTY = "death_exp_loss";
        /// <summary>
        /// Property that saves condition lost on last death
        /// </summary>
        public const string DEATH_CONSTITUTION_LOSS_PROPERTY = "death_con_loss";
        #endregion

        #region Praying
        /// <summary>
        /// The timer that will be started when the player wants to pray
        /// </summary>
        private ECSGameTimer m_prayAction;

        /// <summary>
        /// Gets the praying-state of this living
        /// </summary>
        public virtual bool IsPraying => m_prayAction?.IsAlive == true;

        /// <summary>
        /// Prays on a gravestone for XP!
        /// </summary>
        public virtual void Pray()
        {
            string cantPrayMessage = null;
            GameGravestone gravestone = TargetObject as GameGravestone;

            if (!IsAlive)
                cantPrayMessage = "GamePlayer.Pray.CantPrayNow";
            else if (IsRiding)
                cantPrayMessage = "GamePlayer.Pray.CantPrayRiding";
            else if (gravestone == null)
                cantPrayMessage = "GamePlayer.Pray.NeedTarget";
            else if (!gravestone.OwnerID.Equals(InternalID))
                cantPrayMessage = "GamePlayer.Pray.SelectGrave";
            else if (!IsWithinRadius(gravestone, 2000))
                cantPrayMessage = "GamePlayer.Pray.MustGetCloser";
            else if (IsMoving)
                cantPrayMessage = "GamePlayer.Pray.MustStandingStill";
            else if (IsPraying)
                cantPrayMessage = "GamePlayer.Pray.AlreadyPraying";

            if (cantPrayMessage != null)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, cantPrayMessage), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            m_prayAction = new(this, new(_ =>
            {
                long xpValue = gravestone.Consume(); // Consume() handles the btmap notification internally.

                if (xpValue > 0)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Pray.GainBack"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    GainExperience(eXPSource.Praying, xpValue);
                }

                m_prayAction = null;
                return 0;
            }), 5000);

            Sit(true);
            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Pray.Begin"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player == null)
                    continue;

                player.Out.SendEmoteAnimation(this, eEmote.Pray);
            }
        }

        /// <summary>
        /// Stop praying; used when player changes target
        /// </summary>
        public void PrayTimerStop()
        {
            if (!IsPraying)
                return;
            m_prayAction.Stop();
            m_prayAction = null;
        }
        #endregion

        #endregion

        #region Name/LastName/GuildName/Model

        /// <summary>
        /// The lastname of this player
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual string LastName
        {
            get => DBCharacter != null ? DBCharacter.LastName : string.Empty;
            set
            {
                if (DBCharacter == null)
                    return;

                DBCharacter.LastName = value;

                // Update last name for all players if client is playing.
                if (ObjectState == eObjectState.Active)
                {
                    Out.SendUpdatePlayer();

                    foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        if (player != this)
                        {
                            player.Out.SendObjectRemove(this);
                            player.Out.SendPlayerCreate(this);
                            player.Out.SendLivingEquipmentUpdate(this);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Gets or sets the guildname of this player
        /// (delegate to PlayerCharacter)
        /// </summary>
        public override string GuildName
        {
            get => m_guild == null ? string.Empty : m_guild.Name;
            set { }
        }

        /// <summary>
        /// Gets or sets the name of the player
        /// (delegate to PlayerCharacter)
        /// </summary>
        public override string Name
        {
            get => DBCharacter != null ? DBCharacter.Name : base.Name;
            set
            {
                string oldname = base.Name;
                base.Name = value;

                if (DBCharacter != null)
                    DBCharacter.Name = value;

                if (oldname != value)
                {
                    // Update name for all players if client is playing.
                    if (ObjectState == eObjectState.Active)
                    {
                        Out.SendUpdatePlayer();

                        if (Group != null)
                            Out.SendGroupWindowUpdate();

                        foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        {
                            if (player != this)
                            {
                                player.Out.SendObjectRemove(this);
                                player.Out.SendPlayerCreate(this);
                                player.Out.SendLivingEquipmentUpdate(this);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Sets or gets the model of the player. If the player is
        /// active in the world, the modelchange will be visible
        /// (delegate to PlayerCharacter)
        /// </summary>
        /// <remarks>
        /// The model of a GamePlayer is a 16-bit unsigned integer.
        /// The leftmost 3 bits are related to hair color.
        /// The next 2 bits are for the size: 01 = short, 10 = average, 11 = tall (00 appears to be average as well)
        /// The remaining 11 bits are for the model (see monsters.csv in gamedata.mpk)
        /// </remarks>
        public override ushort Model
        {
            get
            {
                return base.Model;
            }
            set
            {
                if (base.Model != value)
                {
                    base.Model = value;

                    // Only GM's can persist model changes - Tolakram
                    if (Client.Account.PrivLevel > (int)ePrivLevel.Player && DBCharacter != null && DBCharacter.CurrentModel != base.Model)
                    {
                        DBCharacter.CurrentModel = base.Model;
                    }

                    if (ObjectState == eObjectState.Active)
                    {
                        Notify(GamePlayerEvent.ModelChanged, this);

                        foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        {
                            if (player == null) continue;
                            player.Out.SendModelChange(this, Model);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Male or Female (from DBCharacter)
        /// Note: DB Gender is 0=male, 1=female while enum is 0=neutral, 1=male, 2=female
        /// </summary>
        public override eGender Gender
        {
            get
            {
                if (DBCharacter.Gender == 0)
                {
                    return eGender.Male;
                }

                return eGender.Female;
            }
            set
            {
            }
        }

        public eSize Size
        {
            get
            {
                ushort size = (ushort)( Model & (ushort)eSize.Tall );

                switch ( size )
                {
                    case 0x800: return eSize.Short;
                    case 0x1800: return eSize.Tall;
                    default: return eSize.Average;
                }
            }

            set
            {
                if ( value != Size )
                {
                    ushort modelID = (ushort)( Model & 0x7FF );

                    Model = (ushort)( modelID | (ushort)value );
                }
            }
        }

        #endregion

        #region Stats


        /// <summary>
        /// Holds if the player can gain a FreeLevel
        /// </summary>
        public virtual byte FreeLevelState
        {
            get
            {
                return 1;
                /*
                int freelevel_days = 7;
                switch (Realm)
                {
                    case eRealm.Albion:
                        if (ServerProperties.Properties.FREELEVEL_DAYS_ALBION == -1)
                            return 1;
                        else
                            freelevel_days = ServerProperties.Properties.FREELEVEL_DAYS_ALBION;
                        break;
                    case eRealm.Midgard:
                        if (ServerProperties.Properties.FREELEVEL_DAYS_MIDGARD == -1)
                            return 1;
                        else
                            freelevel_days = ServerProperties.Properties.FREELEVEL_DAYS_MIDGARD;
                        break;
                    case eRealm.Hibernia:
                        if (ServerProperties.Properties.FREELEVEL_DAYS_HIBERNIA == -1)
                            return 1;
                        else
                            freelevel_days = ServerProperties.Properties.FREELEVEL_DAYS_HIBERNIA;
                        break;
                }

                //flag 1 = above level, 2 = elligable, 3= time until, 4 = level and time until, 5 = level until
                if (Level >= 48)
                    return 1;

                TimeSpan t = new TimeSpan((long)(DateTime.Now.Ticks - LastFreeLeveled.Ticks));
                if (t.Days >= freelevel_days)
                {
                    if (Level >= LastFreeLevel + 2)
                        return 2;
                    else return 5;
                }
                else
                {
                    if (Level >= LastFreeLevel + 2)
                        return 3;
                    else return 4;
                }*/
            }
        }

        /// <summary>
        /// Gets/sets the player efficacy percent
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual int TotalConstitutionLostAtDeath
        {
            get { return DBCharacter != null ? DBCharacter.ConLostAtDeath : 0; }
            set { if (DBCharacter != null) DBCharacter.ConLostAtDeath = value; }
        }

        /// <summary>
        /// Change a stat value
        /// (delegate to PlayerCharacter)
        /// </summary>
        /// <param name="stat">The stat to change</param>
        /// <param name="val">The new value</param>
        public override void ChangeBaseStat(eStat stat, short val)
        {
            int oldstat = GetBaseStat(stat);
            base.ChangeBaseStat(stat, val);
            int newstat = GetBaseStat(stat);
            DbCoreCharacter character = DBCharacter; // to call it only once, if in future there will be some special code to get the character
            // Graveen: always positive and not null. This allows /player stats to substract values safely
            if (newstat < 1) newstat = 1;
            if (character != null && oldstat != newstat)
            {
                switch (stat)
                {
                    case eStat.STR: character.Strength = newstat; break;
                    case eStat.DEX: character.Dexterity = newstat; break;
                    case eStat.CON: character.Constitution = newstat; break;
                    case eStat.QUI: character.Quickness = newstat; break;
                    case eStat.INT: character.Intelligence = newstat; break;
                    case eStat.PIE: character.Piety = newstat; break;
                    case eStat.EMP: character.Empathy = newstat; break;
                    case eStat.CHR: character.Charisma = newstat; break;
                }
            }
        }

        /// <summary>
        /// Gets player's constitution
        /// </summary>
        public int Constitution
        {
            get { return GetModified(eProperty.Constitution); }
        }

        /// <summary>
        /// Gets player's dexterity
        /// </summary>
        public int Dexterity
        {
            get { return GetModified(eProperty.Dexterity); }
        }

        /// <summary>
        /// Gets player's strength
        /// </summary>
        public int Strength
        {
            get { return GetModified(eProperty.Strength); }
        }

        /// <summary>
        /// Gets player's quickness
        /// </summary>
        public int Quickness
        {
            get { return GetModified(eProperty.Quickness); }
        }

        /// <summary>
        /// Gets player's intelligence
        /// </summary>
        public int Intelligence
        {
            get { return GetModified(eProperty.Intelligence); }
        }

        /// <summary>
        /// Gets player's piety
        /// </summary>
        public int Piety
        {
            get { return GetModified(eProperty.Piety); }
        }

        /// <summary>
        /// Gets player's empathy
        /// </summary>
        public int Empathy
        {
            get { return GetModified(eProperty.Empathy); }
        }

        /// <summary>
        /// Gets player's charisma
        /// </summary>
        public int Charisma
        {
            get { return GetModified(eProperty.Charisma); }
        }

        protected PlayerStatistics m_statistics = null;

        /// <summary>
        /// Get the statistics for this player
        /// </summary>
        public virtual PlayerStatistics Statistics
        {
            get { return m_statistics; }
        }

        /// <summary>
        /// Create played statistics for this player
        /// </summary>
        public virtual void CreateStatistics()
        {
            m_statistics = new PlayerStatistics(this);
        }

        /// <summary>
        /// Formats this players statistics.
        /// </summary>
        /// <returns>List of strings.</returns>
        public virtual IList<string> FormatStatistics()
        {
            return GameServer.ServerRules.FormatPlayerStatistics(this);
        }

        #endregion

        #region Health/Mana/Endurance/Regeneration

        private byte _cachedHealthPercentGroupWindow;

        public void RefreshCachedHealthPercentGroupWindow()
        {
            _cachedHealthPercentGroupWindow = CharacterClass.HealthPercentGroupWindow;
        }

        public bool RefreshCachedHealthPercentGroupWindowAndNotifyGroup()
        {
            byte old = _cachedHealthPercentGroupWindow;
            RefreshCachedHealthPercentGroupWindow();

            if (old == _cachedHealthPercentGroupWindow)
                return false;

            Group?.UpdateMember(this, false);
            return true;
        }

        protected override void OnCachedHealthPercentChanged(byte oldPercent, byte newPercent)
        {
            RefreshCachedHealthPercentGroupWindow();
            RequestResourceStatusUpdate(true);
        }

        protected override void OnCachedManaPercentChanged(byte oldPercent, byte newPercent)
        {
            RequestResourceStatusUpdate(true);
        }

        protected override void OnCachedEndurancePercentChanged(byte oldPercent, byte newPercent)
        {
            RequestResourceStatusUpdate(true);
        }

        protected override void OnCachedConcentrationPercentChanged(byte oldPercent, byte newPercent)
        {
            // Concentration isn't sent to group members.
            RequestResourceStatusUpdate(false);
        }

        public override void OnUsedConcentrationChanged()
        {
            int maxConcentration = MaxConcentration;
            byte oldPercent = _cachedConcentrationPercent;
            UpdateCachedConcentrationPercent(maxConcentration, Concentration);

            if (oldPercent != _cachedConcentrationPercent)
                OnCachedConcentrationPercentChanged(oldPercent, _cachedConcentrationPercent);
        }

        public override void StartPowerRegeneration()
        {
            if (m_health == 0 || ObjectState is not eObjectState.Active || m_powerRegenerationTimer.IsAlive)
                return;

            m_powerRegenerationTimer.Start(Properties.POWER_REGEN_TIMER);
        }

        public override void StartEnduranceRegeneration()
        {
            if (m_health == 0 || ObjectState is not eObjectState.Active || m_enduRegenerationTimer.IsAlive)
                return;

            m_enduRegenerationTimer.Start(m_enduranceRegenerationPeriod);
        }

        protected override int HealthRegenerationTimerCallback(ECSGameTimer callingTimer)
        {
            int maxHealth = MaxHealth;

            if (Health >= maxHealth)
            {
                Health = maxHealth;
                ClearXPGainers();
                m_AoEDotDamageReceived = 0;

                return 0;
            }

            int healthBefore = Health;
            bool showCampfireHealthMessage = TinderboxCampfireEffect.TryGetActiveRestRegenAmount(this, eProperty.HealthRegenerationAmount, out int campfireHealthRegen);
            ChangeHealth(this, eHealthChangeType.Regenerate, GetModified(eProperty.HealthRegenerationAmount));

            if (showCampfireHealthMessage)
                TinderboxCampfireEffect.SendRestRegenMessage(this, eProperty.HealthRegenerationAmount, campfireHealthRegen, Health - healthBefore);

            if (InCombat)
                return HealthRegenerationPeriod * 2;

            if (IsSitting)
                return HealthRegenerationPeriod / 2;

            return HealthRegenerationPeriod;
        }

        protected override int EnduranceRegenerationTimerCallback(ECSGameTimer selfRegenerationTimer)
        {
            int maxEndurance = MaxEndurance;
            bool sprinting = IsSprinting;

            if (Endurance >= maxEndurance)
            {
                Endurance = maxEndurance;

                if (!sprinting)
                    return 0;
            }

            int regen = GetModified(eProperty.EnduranceRegenerationAmount);
            int endChant = GetModified(eProperty.FatigueConsumption);
            ECSGameEffect charge = EffectListService.GetEffectOnTarget(this, eEffect.Charge);
            int sprintCost = 5; // [BT] Renamed.

            if (sprinting && IsMoving)
            {
                if (charge is null)
                {
                    AtlasOF_LongWindAbility raLongWind = GetAbility<AtlasOF_LongWindAbility>();

                    // [BT] Handle endu pot.
                    ECSGameEffect enduPot = EffectListService.GetEffectOnTarget(this, eEffect.EnduranceRegenBuff, eSpellType.EnduranceRegenBuff);

                    if (enduPot?.IsDisabled == false)
                        sprintCost -= (int)enduPot.SpellHandler.Spell.Damage;

                    if (raLongWind != null)
                        sprintCost -= raLongWind.GetAmountForLevel(CalculateSkillLevel(raLongWind)) * 5 / 100;

                    regen -= sprintCost;

                    if (endChant > 1)
                        regen = (int) Math.Ceiling(regen * endChant * 0.01);

                    if (Endurance + regen > maxEndurance - sprintCost)
                        regen -= Endurance + regen - (maxEndurance - sprintCost);
                }
            }

            int enduranceBefore = Endurance;
            bool showCampfireEnduranceMessage = TinderboxCampfireEffect.TryGetActiveRestRegenAmount(this, eProperty.EnduranceRegenerationAmount, out int campfireEnduranceRegen);

            if (regen != 0)
                ChangeEndurance(this, eEnduranceChangeType.Regenerate, regen);

            if (showCampfireEnduranceMessage)
                TinderboxCampfireEffect.SendRestRegenMessage(this, eProperty.EnduranceRegenerationAmount, campfireEnduranceRegen, Endurance - enduranceBefore);

            if (sprinting)
            {
                if (Endurance - 5 <= 0)
                    Sprint(false);
            }

            ushort rate = EnduranceRegenerationPeriod;

            if (IsSitting)
                rate /= 2;

            return rate;
        }

        /// <summary>
        /// Gets/sets the object health
        /// </summary>
        public override int Health
        {
            get => DBCharacter != null ? DBCharacter.Health : base.Health;
            set
            {
                byte oldPercent = HealthPercent;
                base.Health = value;

                if (DBCharacter != null)
                    DBCharacter.Health = base.Health; // Base clamps between 0 and max value.

                if (oldPercent != HealthPercent)
                {
                    RefreshCachedHealthPercentGroupWindow();
                    RequestResourceStatusUpdate(true);
                }
            }
        }

        /// <summary>
        /// Calculates the maximum health for a specific playerlevel and constitution
        /// </summary>
        /// <param name="level">The level of the player</param>
        /// <param name="constitution">The constitution of the player</param>
        /// <returns></returns>
        public virtual int CalculateMaxHealth(int level, int constitution)
        {
            constitution -= 50;
            if (constitution < 0) constitution *= 2;

            // hp1 : from level
            // hp2 : from constitution
            // hp3 : from champions level
            // hp4 : from artifacts such Spear of Kings charge
            int hp1 = CharacterClass.BaseHP * level;
            int hp2 = hp1 * constitution / 10000;
            int hp3 = 0;
            if (ChampionLevel >= 1)
                hp3 = ServerProperties.Properties.HPS_PER_CHAMPIONLEVEL * ChampionLevel;
            double hp4 = 20 + hp1 / 50 + hp2 + hp3;
            if (GetModified(eProperty.ExtraHP) > 0)
                hp4 += Math.Round(hp4 * (double)GetModified(eProperty.ExtraHP) / 100);

            return Math.Max(1, (int)hp4);
        }

        public override byte HealthPercentGroupWindow => _cachedHealthPercentGroupWindow;

        /// <summary>
        /// Calculate max mana for this player based on level and mana stat level
        /// </summary>
        public virtual int CalculateMaxMana(int level, int manaStat)
        {
            int maxPower = 0;

            // Special handling for Vampiirs:
            /* There is no stat that affects the Vampiir's power pool or the damage done by its power based spells.
             * The Vampiir is not a focus based class like, say, an Enchanter.
             * The Vampiir is a lot more cut and dried than the typical casting class.
             * EDIT, 12/13/04 - I was told today that this answer is not entirely accurate.
             * While there is no stat that affects the damage dealt (in the way that intelligence or piety affects how much damage a more traditional caster can do),
             * the Vampiir's power pool capacity is intended to be increased as the Vampiir's strength increases.
             *
             * This means that strength ONLY affects a Vampiir's mana pool
             * 
             * http://www.camelotherald.com/more/1913.shtml
             * Strength affects the amount of damage done by spells in all of the Vampiir's spell lines.
             * The amount of said affecting was recently increased slightly (fixing a bug), and that minor increase will go live in 1.74 next week.
             * 
             * Strength ALSO affects the size of the power pool for a Vampiir sort of.
             * Your INNATE strength (the number of attribute points your character has for strength) has no effect at all.
             * Extra points added through ITEMS, however, does increase the size of your power pool.
             */

            // Since 1.62, Augmented Acuity is supposed to increase Nightshade's power pool, but without increasing their actual stat.
            // This isn't implemented currently.

            /*
             * Current formula is within -1 to +1 mana (ignoring a few outliers) of the values displayed on Pendragon when leveling up or training.
             * Tested between level 1 and 50, and with a mana stat between 60 and 233.
             * This included Augmented Acuity, but no buffs as they didn't affect the feedback values.
             * No difference between Sorcerer, Mentalist and Cleric (implying there is no power table).
             * (Feb 2026).
             */

            if (CharacterClass.ManaStat is not eStat.UNDEFINED || (eCharacterClass) CharacterClass.ID is eCharacterClass.Vampiir)
                maxPower = (int) (level * (manaStat + 145) / 41.0) + 5;
            else if (Champion && ChampionLevel > 0)
                maxPower = 100; // This is a guess, need feedback.

            return Math.Max(0, maxPower);
        }

        public override int Mana
        {
            get => DBCharacter != null ? DBCharacter.Mana : base.Mana;
            set
            {
                byte oldPercent = ManaPercent;
                base.Mana = value;

                if (DBCharacter != null)
                    DBCharacter.Mana = base.Mana; // Base clamps between 0 and max value.

                if (oldPercent != ManaPercent)
                    RequestResourceStatusUpdate(true);
            }
        }

        public override int Endurance
        {
            get => DBCharacter != null ? DBCharacter.Endurance : base.Endurance;
            set
            {
                byte oldPercent = EndurancePercent;
                base.Endurance = value;

                if (DBCharacter != null)
                    DBCharacter.Endurance = base.Endurance; // Base clamps between 0 and max value.

                if (oldPercent != EndurancePercent)
                    RequestResourceStatusUpdate(true);
            }
        }

        public override int Concentration => MaxConcentration - effectListComponent.UsedConcentration;

        #region Calculate Fall Damage

        /// <summary>
        /// Calculates fall damage taking fall damage reduction bonuses into account
        /// </summary>
        /// <returns></returns>
        public virtual double CalcFallDamage(int fallDamagePercent)
        {
            if (fallDamagePercent <= 0)
                return 0;

            int safeFallLevel = GetAbilityLevel(Abilities.SafeFall);
            int mythSafeFall = GetModified(eProperty.MythicalSafeFall);

            if (mythSafeFall > 0 & mythSafeFall < fallDamagePercent)
            {
                Client.Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "PlayerPositionUpdateHandler.MythSafeFall"), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
                fallDamagePercent = mythSafeFall;
            }
            if (safeFallLevel > 0 & mythSafeFall == 0)
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "PlayerPositionUpdateHandler.SafeFall"), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);

            Endurance -= MaxEndurance * fallDamagePercent / 100;
            double damage = (0.01 * fallDamagePercent * (MaxHealth - 1));

            // [Freya] Nidel: CloudSong falling damage reduction
            GameSpellEffect cloudSongFall = SpellHandler.FindEffectOnTarget(this, "CloudsongFall");
            if (cloudSongFall != null)
                damage -= (damage * cloudSongFall.Spell.Value) * 0.01;

            //Mattress: SafeFall property for Mythirians, the value of the MythicalSafeFall property represents the percent damage taken in a fall.
            if (mythSafeFall != 0 && damage > mythSafeFall)
                damage = ((MaxHealth - 1) * (mythSafeFall * 0.01));

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "PlayerPositionUpdateHandler.FallingDamage"), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "PlayerPositionUpdateHandler.FallPercent", fallDamagePercent), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
            Out.SendMessage("You lose endurance.", eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
            TakeDamage(null, eDamageType.Falling, (int)damage, 0);

            //Update the player's health to all other players around
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                Out.SendCombatAnimation(null, Client.Player, 0, 0, 0, 0, 0, HealthPercent);


            return damage;
        }

        #endregion

        #endregion

        #region Class/Race

        /// <summary>
        /// Gets/sets the player's race name
        /// </summary>
        public virtual string RaceName
        {
            get { return this.RaceToTranslatedName(Race, Gender); }
        }

        /// <summary>
        /// Gets or sets this player's race id
        /// (delegate to DBCharacter)
        /// </summary>
        public override short Race
        {
            get { return (short)(DBCharacter != null ? DBCharacter.Race : 0); }
            set { if (DBCharacter != null) DBCharacter.Race = value; }
        }

        /// <summary>
        /// Players class
        /// </summary>
        protected ICharacterClass m_characterClass;

        /// <summary>
        /// Gets the player's character class
        /// </summary>
        public virtual ICharacterClass CharacterClass
        {
            get { return m_characterClass; }
        }

        /// <summary>
        /// Set the character class to a specific one
        /// </summary>
        /// <param name="id">id of the character class</param>
        /// <returns>success</returns>
        public virtual bool SetCharacterClass(int id)
        {
            ICharacterClass cl = ScriptMgr.FindCharacterClass(id);

            if (cl == null)
            {
                if (log.IsErrorEnabled)
                    log.ErrorFormat("No CharacterClass with ID {0} found", id);
                return false;
            }

            m_characterClass = cl;
            m_characterClass.Init(this);

            DBCharacter.Class = m_characterClass.ID;

            if (Group != null)
            {
                Group.UpdateMember(this, true);
            }
            return true;
        }

        /// <summary>
        /// Hold all player face custom attibutes
        /// </summary>
        protected byte[] m_customFaceAttributes = new byte[(int)eCharFacePart._Last + 1];

        /// <summary>
        /// Get the character face attribute you want
        /// </summary>
        /// <param name="part">face part</param>
        /// <returns>attribute</returns>
        public byte GetFaceAttribute(eCharFacePart part)
        {
            return m_customFaceAttributes[(int)part];
        }

        #endregion

        #region Spells/Skills/Abilities/Effects

        /// <summary>
        /// Holds the player choosen list of Realm Abilities.
        /// </summary>
        protected readonly ReaderWriterList<RealmAbility> m_realmAbilities = new ReaderWriterList<RealmAbility>();

        /// <summary>
        /// Holds the player specializable skills and style lines
        /// (KeyName -> Specialization)
        /// </summary>
        protected readonly Dictionary<string, Specialization> m_specialization = new Dictionary<string, Specialization>();
        protected readonly Lock _specializationLock = new();

        /// <summary>
        /// Holds the Spell lines the player can use
        /// </summary>
        protected readonly List<SpellLine> m_spellLines = new List<SpellLine>();

        /// <summary>
        /// Object to use when locking the SpellLines list
        /// </summary>
        protected readonly Lock _spellLinesListLock = new();

        /// <summary>
        /// Temporary Stats Boni
        /// </summary>
        protected readonly int[] m_statBonus = new int[8];

        /// <summary>
        /// Temporary Stats Boni in percent
        /// </summary>
        protected readonly int[] m_statBonusPercent = new int[8];

        /// <summary>
        /// Gets/Sets amount of full skill respecs
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual int RespecAmountAllSkill
        {
            get { return DBCharacter != null ? DBCharacter.RespecAmountAllSkill : 0; }
            set { if (DBCharacter != null) DBCharacter.RespecAmountAllSkill = value; }
        }

        /// <summary>
        /// Gets/Sets amount of single-line respecs
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual int RespecAmountSingleSkill
        {
            get { return DBCharacter != null ? DBCharacter.RespecAmountSingleSkill : 0; }
            set { if (DBCharacter != null) DBCharacter.RespecAmountSingleSkill = value; }
        }

        /// <summary>
        /// Gets/Sets amount of realm skill respecs
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual int RespecAmountRealmSkill
        {
            get { return DBCharacter != null ? DBCharacter.RespecAmountRealmSkill : 0; }
            set { if (DBCharacter != null) DBCharacter.RespecAmountRealmSkill = value; }
        }

        /// <summary>
        /// Gets/Sets level respec usage flag
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual bool IsLevelRespecUsed
        {
            get { return DBCharacter != null ? DBCharacter.IsLevelRespecUsed : true; }
            set { if (DBCharacter != null) DBCharacter.IsLevelRespecUsed = value; }
        }


        protected static readonly int[] m_numRespecsCanBuyOnLevel =
        {
            1,1,1,1,1, //1-5
            2,2,2,2,2,2,2, //6-12
            3,3,3,3, //13-16
            4,4,4,4,4,4, //17-22
            5,5,5,5,5, //23-27
            6,6,6,6,6,6, //28-33
            7,7,7,7,7, //34-38
            8,8,8,8,8,8, //39-44
            9,9,9,9,9, //45-49
            10 //50
        };


        /// <summary>
        /// Can this player buy a respec?
        /// </summary>
        public virtual bool CanBuyRespec
        {
            get
            {
                return (RespecBought < m_numRespecsCanBuyOnLevel[Level - 1]);
            }
        }

        /// <summary>
        /// Gets/Sets amount of bought respecs
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual int RespecBought
        {
            get { return DBCharacter != null ? DBCharacter.RespecBought : 0; }
            set { if (DBCharacter != null) DBCharacter.RespecBought = value; }
        }


        protected static readonly int[] m_respecCost =
        {
            1,2,3, //13
            2,5,9, //14
            3,9,17, //15
            6,16,30, //16
            10,26,48,75, //17
            16,40,72,112, //18
            22,56,102,159, //19
            31,78,140,218, //20
            41,103,187,291, //21
            54,135,243,378, //22
            68,171,308,480,652, //23
            85,214,385,600,814, //24
            105,263,474,738,1001, //25
            128,320,576,896,1216, //26
            153,383,690,1074,1458, //27
            182,455,820,1275,1731,2278, //28
            214,535,964,1500,2036,2679, //29
            250,625,1125,1750,2375,3125, //30
            289,723,1302,2025,2749,3617, //31
            332,831,1497,2329,3161,4159, //32
            380,950,1710,2661,3612,4752, //33
            432,1080,1944,3024,4104,5400,6696, //34
            488,1220,2197,3417,4638,6103,7568, //35
            549,1373,2471,3844,5217,6865,8513, //36
            615,1537,2767,4305,5843,7688,9533, //37
            686,1715,3087,4802,6517,8575,10633, //38
            762,1905,3429,5335,7240,9526,11813,14099, //39
            843,2109,3796,5906,8015,10546,13078,15609, //40
            930,2327,4189,6516,8844,11637,14430,17222, //41
            1024,2560,4608,7168,9728,1280,15872,18944, //42
            1123,2807,5053,7861,10668,14037,17406,20776, //43
            1228,3070,5527,8597,11668,15353,19037,22722, //44
            1339,3349,6029,9378,12725,16748,20767,24787,28806, //45
            1458,3645,6561,10206,13851,18225,22599,26973,31347, //46
            1582,3957,7123,11080,15037,19786,24535,29283,34032, //47
            1714,4286,7716,12003,16290,21434,26578,31722,36867, //48
            1853,4634,8341,12976,17610,23171,28732,34293,39854, //49
            2000,5000,9000,14000,19000,25000,31000,37000,43000,50000 //50
        };


        /// <summary>
        /// How much does this player have to pay for a respec?
        /// </summary>
        public virtual long RespecCost
        {
            get
            {
                if (Level <= 12) //1-12
                    return m_respecCost[0];

                if (CanBuyRespec)
                {
                    int t = 0;
                    for (int i = 13; i < Level; i++)
                    {
                        t += m_numRespecsCanBuyOnLevel[i - 1];
                    }

                    return m_respecCost[t + RespecBought];
                }

                return -1;
            }
        }

        /// <summary>
        /// give player a new Specialization or improve existing one
        /// </summary>
        /// <param name="skill"></param>
        public void AddSpecialization(Specialization skill)
        {
            AddSpecialization(skill, true);
        }

        /// <summary>
        /// give player a new Specialization or improve existing one
        /// </summary>
        /// <param name="skill"></param>
        protected virtual void AddSpecialization(Specialization skill, bool notify)
        {
            if (skill == null)
                return;

            lock (_specializationLock)
            {
                if (m_specialization.TryGetValue(skill.KeyName, out Specialization specialization))
                {
                    specialization.Level = skill.Level;
                    return;
                }

                m_specialization.Add(skill.KeyName, skill);

                if (notify)
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.AddSpecialisation.YouLearn", skill.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Removes the existing specialization from the player
        /// </summary>
        /// <param name="specKeyName">The spec keyname to remove</param>
        /// <returns>true if removed</returns>
        public virtual bool RemoveSpecialization(string specKeyName)
        {
            Specialization playerSpec = null;

            lock (_specializationLock)
            {
                if (!m_specialization.TryGetValue(specKeyName, out playerSpec))
                    return false;

                m_specialization.Remove(specKeyName);
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.RemoveSpecialization.YouLose", playerSpec.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return true;
        }

        /// <summary>
        /// Removes the existing spellline from the player, the line instance should be called with GamePlayer.GetSpellLine ONLY and NEVER SkillBase.GetSpellLine!!!!!
        /// </summary>
        /// <param name="line">The spell line to remove</param>
        /// <returns>true if removed</returns>
        protected virtual bool RemoveSpellLine(SpellLine line)
        {
            lock (_spellLinesListLock)
            {
                if (!m_spellLines.Contains(line))
                {
                    return false;
                }

                m_spellLines.Remove(line);
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.RemoveSpellLine.YouLose", line.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return true;
        }

        /// <summary>
        /// Removes the existing specialization from the player
        /// </summary>
        /// <param name="lineKeyName">The spell line keyname to remove</param>
        /// <returns>true if removed</returns>
        public virtual bool RemoveSpellLine(string lineKeyName)
        {
            SpellLine line = GetSpellLine(lineKeyName);
            if (line == null)
                return false;

            return RemoveSpellLine(line);
        }

        /// <summary>
        /// Reset this player to level 1, respec all skills, remove all spec points, and reset stats
        /// </summary>
        public virtual void Reset()
        {
            byte originalLevel = Level;
            Level = 1;
            Experience = 0;
            RespecAllLines(true);
            RespecRealm(false);

            if (Level < originalLevel && originalLevel > 5)
            {
                for (int i = 6; i <= originalLevel; i++)
                {
                    if (CharacterClass.PrimaryStat != eStat.UNDEFINED)
                    {
                        ChangeBaseStat(CharacterClass.PrimaryStat, -1);
                    }
                    if (CharacterClass.SecondaryStat != eStat.UNDEFINED && ((i - 6) % 2 == 0))
                    {
                        ChangeBaseStat(CharacterClass.SecondaryStat, -1);
                    }
                    if (CharacterClass.TertiaryStat != eStat.UNDEFINED && ((i - 6) % 3 == 0))
                    {
                        ChangeBaseStat(CharacterClass.TertiaryStat, -1);
                    }
                }
            }

            CharacterClass.OnLevelUp(this, originalLevel);
        }

        public virtual bool RespecAll(bool useRespecPoint = true)
        {
            if (RespecAllLines())
            {
                // Wipe skills and styles.
                if (useRespecPoint && !ServerProperties.Properties.FREE_RESPEC)
                    RespecAmountAllSkill--; // Decriment players respecs available.
                if (Level == 5)
                    IsLevelRespecUsed = true;

                return true;
            }

            return false;
        }

        public virtual int RespecSingle(Specialization specLine, bool useRespecPoint = true)
        {
            int specPoints = RespecSingleLine(specLine); // Wipe skills and styles.
            if (useRespecPoint && !ServerProperties.Properties.FREE_RESPEC)
                RespecAmountSingleSkill--; // Decriment players respecs available.
            if (Level == 20 || Level == 40)
            {
                IsLevelRespecUsed = true;
            }
            return specPoints;
        }

        public virtual bool RespecRealm(bool useRespecPoint = true)
        {
            bool any = m_realmAbilities.Count > 0;

            // Saving the skills before we drop anything will ensure that any on cooldown RAs have their times saved.
            // If we wait until after, it will hit the logic around not having the ability and using the db string rather than the in-memory object.
            SaveSkillsToCharacter();

            foreach (Ability ab in m_realmAbilities)
            {
                RemoveAbility(ab.KeyName);
            }

            m_realmAbilities.Clear();
            if (!Properties.FREE_RESPEC && useRespecPoint)
                RespecAmountRealmSkill--;
            
            return any;
        }

        protected virtual bool RespecAllLines(bool resetSpecs = false)
        {
            bool ok = false;
            IList<Specialization> specList = GetSpecList().Where(e => e.Trainable).ToList();
            foreach (Specialization cspec in specList)
            {
                if (cspec.Level < 2)
                    continue;
                RespecSingleLine(cspec);
                ok = true;
            }
            
            return ok;
        }

        /// <summary>
        /// Respec single line
        /// </summary>
        /// <param name="specLine">spec line being respec'd</param>
        /// <returns>Amount of points spent in that line</returns>
        protected virtual int RespecSingleLine(Specialization specLine)
        {
            int specPoints = (specLine.Level * (specLine.Level + 1) - 2) / 2;
            // Graveen - autotrain 1.87
            specPoints -= GetAutoTrainPoints(specLine, 0);

            //setting directly the autotrain points in the spec
            if (GetAutoTrainPoints(specLine, 4) == 1 && Level >= 8)
                specLine.Level = (int)Math.Floor((double)Level / 4);
            else
                specLine.Level = 1;

            return specPoints;
        }

        /// <summary>
        /// Send this players trainer window
        /// </summary>
        public virtual void SendTrainerWindow()
        {
            Out.SendTrainerWindow();
        }

        /// <summary>
        /// returns a list with all specializations
        /// in the order they were added
        /// </summary>
        /// <returns>list of Spec's</returns>
        public virtual IList<Specialization> GetSpecList()
        {
            List<Specialization> list;

            lock (_specializationLock)
            {
                // sort by Level and ID to simulate "addition" order... (try to sort your DB if you want to change this !)
                list = m_specialization.Select(item => item.Value).OrderBy(it => it.LevelRequired).ThenBy(it => it.ID).ToList();
            }

            if (SequenceSpecialization.HasVisibleSequences(this))
                list.Add(new SequenceSpecialization());

            return list;
        }

        /// <summary>
        /// returns a list with all non trainable skills without styles
        /// This is a copy of Ability until any unhandled Skill subclass needs to go in there...
        /// </summary>
        /// <returns>list of Skill's</returns>
        public virtual IList GetNonTrainableSkillList()
        {
            return GetAbilities();
        }

        /// <summary>
        /// Retrives a specific specialization by name
        /// </summary>
        /// <param name="name">the name of the specialization line</param>
        /// <returns>found specialization or null</returns>
        public virtual Specialization GetSpecializationByName(string name)
        {
            Specialization spec = null;

            lock (_specializationLock)
            {
                foreach (KeyValuePair<string, Specialization> entry in m_specialization)
                {
                    if (entry.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        spec = entry.Value;
                        break;
                    }
                }
            }

            return spec;
        }

        /// <summary>
        /// The best armor level this player can use.
        /// </summary>
        public virtual int BestArmorLevel
        {
            get
            {
                int bestLevel = -1;
                bestLevel = Math.Max(bestLevel, GetAbilityLevel(Abilities.AlbArmor));
                bestLevel = Math.Max(bestLevel, GetAbilityLevel(Abilities.HibArmor));
                bestLevel = Math.Max(bestLevel, GetAbilityLevel(Abilities.MidArmor));
                return bestLevel;
            }
        }

        #region Abilities

        /// <summary>
        /// Adds a new Ability to the player
        /// </summary>
        /// <param name="ability"></param>
        /// <param name="sendUpdates"></param>
        public override void AddAbility(Ability ability, bool sendUpdates)
        {
            if (ability == null)
                return;

            base.AddAbility(ability, sendUpdates);
        }

        /// <summary>
        /// Adds a Realm Ability to the player
        /// </summary>
        /// <param name="ability"></param>
        /// <param name="sendUpdates"></param>
        public virtual void AddRealmAbility(RealmAbility ability, bool sendUpdates)
        {
            if (ability == null)
                return;

            m_realmAbilities.FreezeWhile(list => {
                int index = list.FindIndex(ab => ab.ID == ability.ID);
                if (index > -1)
                {
                    list[index].Level = ability.Level;
                }
                else
                {
                    list.Add(ability);
                }
            });
        }

        #endregion Abilities

        public virtual void RemoveAllAbilities()
        {
            lock (_abilitiesLock)
            {
                foreach (var ability in m_abilities)
                    ability.Value.Deactivate(this, false);

                ClearAbilitiesUnlocked();
            }
        }

        public virtual void RemoveAllSpecs()
        {
            lock (_specializationLock)
            {
                m_specialization.Clear();
            }
        }

        public virtual void RemoveAllSpellLines()
        {
            lock (_spellLinesListLock)
            {
                m_spellLines.Clear();
            }
        }

        /// <summary>
        /// Retrieve this player Realm Abilities.
        /// </summary>
        /// <returns></returns>
        public virtual List<RealmAbility> GetRealmAbilities()
        {
            return m_realmAbilities.ToList();
        }

        /// <summary>
        /// Asks for existance of specific specialization
        /// </summary>
        /// <param name="keyName"></param>
        /// <returns></returns>
        public virtual bool HasSpecialization(string keyName)
        {
            bool hasit = false;

            lock (_specializationLock)
            {
                hasit = m_specialization.ContainsKey(keyName);
            }

            return hasit;
        }

        /// <summary>
        /// returns the level of a specialization
        /// if 0 is returned, the spec is non existent on player
        /// </summary>
        /// <param name="keyName"></param>
        /// <returns></returns>
        public override int GetBaseSpecLevel(string keyName)
        {
            Specialization spec = null;
            int level = 0;

            lock (_specializationLock)
            {
                if (m_specialization.TryGetValue(keyName, out spec))
                    level = m_specialization[keyName].Level;
            }

            return level;
        }

        /// <summary>
        /// returns the level of a specialization + bonuses from RR and Items
        /// if 0 is returned, the spec is non existent on the player
        /// </summary>
        /// <param name="keyName"></param>
        /// <returns></returns>
        public override int GetModifiedSpecLevel(string keyName)
        {
            if (keyName.StartsWith(GlobalSpellsLines.Champion_Lines_StartWith))
                return 50;

            if (keyName.StartsWith(GlobalSpellsLines.Realm_Spells))
                return Level;

            Specialization spec = null;
            int level = 0;
            lock (_specializationLock)
            {
                if (!m_specialization.TryGetValue(keyName, out spec))
                {
                    if (keyName == GlobalSpellsLines.Combat_Styles_Effect)
                    {
                        if (CharacterClass.ID == (int)eCharacterClass.Reaver || CharacterClass.ID == (int)eCharacterClass.Heretic)
                            level = GetModifiedSpecLevel(Specs.Flexible);
                        if (CharacterClass.ID == (int)eCharacterClass.Valewalker)
                            level = GetModifiedSpecLevel(Specs.Scythe);
                        if (CharacterClass.ID == (int)eCharacterClass.Savage)
                            level = GetModifiedSpecLevel(Specs.Savagery);
                    }

                    level = 0;
                }
            }

            if (spec != null)
            {
                level = spec.Level;
                if (Bolstered)
                {
                    double percentage = (double)level / (double)Level;

                    level = (int)(BolsterLevel * percentage);
                    if (level < 1) level = 1;
                }
                // TODO: should be all in calculator later, right now
                // needs specKey -> eProperty conversion to find calculator and then
                // needs eProperty -> specKey conversion to find how much points player has spent
                eProperty skillProp = SkillBase.SpecToSkill(keyName);
                if (skillProp != eProperty.Undefined)
                    level += GetModified(skillProp);
            }

            return level;
        }

        /// <summary>
        /// Adds a spell line to the player
        /// </summary>
        /// <param name="line"></param>
        public virtual void AddSpellLine(SpellLine line)
        {
            AddSpellLine(line, true);
        }

        /// <summary>
        /// Adds a spell line to the player
        /// </summary>
        /// <param name="line"></param>
        public virtual void AddSpellLine(SpellLine line, bool notify)
        {
            if (line == null)
                return;

            SpellLine oldline = GetSpellLine(line.KeyName);
            if (oldline == null)
            {
                lock (_spellLinesListLock)
                {
                    m_spellLines.Add(line);
                }

                if (notify)
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.AddSpellLine.YouLearn", line.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                // message to player
                if (notify && oldline.Level < line.Level)
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UpdateSpellLine.GainPower", line.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                oldline.Level = line.Level;
            }
        }

        /// <summary>
        /// return a list of spell lines in the order they were added
        /// this is a copy only.
        /// </summary>
        /// <returns></returns>
        public virtual List<SpellLine> GetSpellLines()
        {
            List<SpellLine> list = new List<SpellLine>();
            lock (_spellLinesListLock)
            {
                list = new List<SpellLine>(m_spellLines);
            }

            return list;
        }

        /// <summary>
        /// find a spell line on player and return them
        /// </summary>
        /// <param name="keyname"></param>
        /// <returns></returns>
        public virtual SpellLine GetSpellLine(string keyname)
        {
            lock (_spellLinesListLock)
            {
                foreach (SpellLine line in m_spellLines)
                {
                    if (line.KeyName == keyname)
                        return line;
                }
            }
            return null;
        }

        private volatile List<(Skill, Skill)> _usableSkills = new();
        private readonly Lock _usableSkillsLock = new();

        private volatile List<(SpellLine, List<Skill>)> _usableListSpells = new();
        private readonly Lock _usableListSpellsLock = new();

        public virtual List<(SpellLine, List<Skill>)> GetAllUsableListSpells(bool update = false)
        {
            // The returned list must not be modified by the caller.

            if (!update)
            {
                var snapshot = _usableListSpells;

                if (snapshot.Count > 0)
                    return snapshot;
            }

            lock (_usableListSpellsLock)
            {
                if (!update && _usableListSpells.Count > 0)
                    return _usableListSpells;

                // Copy-on-write.
                List<(SpellLine, List<Skill>)> newList = [.. _usableListSpells];
                GamePlayerUtils.UpdateUsableListSpells(this, newList);
                _usableListSpells = newList;
                return newList;
            }
        }

        public List<(Skill, Skill)> GetAllUsableSkills(bool update = false)
        {
            // The returned list must not be modified by the caller.

            if (!update)
            {
                var snapshot = _usableSkills;

                if (snapshot.Count > 0)
                    return snapshot;
            }

            lock (_usableSkillsLock)
            {
                if (!update && _usableSkills.Count > 0)
                    return _usableSkills;

                // Copy-on-write.
                List<(Skill, Skill)> newList = [.. _usableSkills];
                GamePlayerUtils.UpdateUsableSkills(this, newList);
                _usableSkills = newList;
                return newList;
            }
        }

        /// <summary>
        /// updates the list of available skills (dependent on caracter specs)
        /// </summary>
        /// <param name="sendMessages">sends "you learn" messages if true</param>
        public virtual List<Ability> RefreshSpecDependantSkills(bool sendMessages)
        {
            List<Ability> newAbilities = new();
            // refresh specs
            LoadClassSpecializations(sendMessages);

            // lock specialization while refreshing...
            lock (_specializationLock)
            {
                foreach (Specialization spec in m_specialization.Values)
                {
                    // check for new Abilities
                    foreach (Ability ab in spec.GetAbilitiesForLiving(this))
                    {
                        if (!HasAbility(ab.KeyName) || GetAbility(ab.KeyName).Level < ab.Level)
                        {
                            newAbilities.Add(ab);
                            AddAbility(ab, sendMessages);
                        }
                    }

                    // check for new Styles
                    foreach (Style st in spec.GetStylesForLiving(this))
                    {
                        styleComponent.AddStyle(st, sendMessages);
                    }

                    // check for new SpellLine
                    foreach (SpellLine sl in spec.GetSpellLinesForLiving(this))
                    {
                        AddSpellLine(sl, sendMessages);
                    }
                }
            }

            // Grants the hybrid Longshot/Volley spells once the matching realm ability is owned; hidden otherwise.
            DOL.GS.Spells.HybridArcherySpellLineSync.Sync(this);

            return newAbilities;
        }

        /// <summary>
        /// effectiveness of the player (resurrection illness)
        /// Effectiveness is used in physical/magic damage (exept dot), in weapon skill and max concentration formula
        /// </summary>
        protected double m_playereffectiveness = 1.0;

        /// <summary>
        /// get / set the player's effectiveness.
        /// Effectiveness is used in physical/magic damage (exept dot), in weapon skill and max concentration
        /// </summary>
        public override double Effectiveness
        {
            get { return m_playereffectiveness; }
            set { m_playereffectiveness = value; }
        }

        /// <summary>
        /// Creates new effects list for this living.
        /// </summary>
        /// <returns>New effects list instance</returns>
        protected override GameEffectList CreateEffectsList()
        {
            return new GameEffectPlayerList(this);
        }

        #endregion

        #region Realm-/Region-/Bount-/Skillpoints...

        /// <summary>
        /// Gets/sets player bounty points
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual long BountyPoints
        {
            get { return DBCharacter != null ? DBCharacter.BountyPoints : 0; }
            set { if (DBCharacter != null) DBCharacter.BountyPoints = value; }
        }

        /// <summary>
        /// Gets/sets player realm points
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual long RealmPoints
        {
            get { return DBCharacter != null ? DBCharacter.RealmPoints : 0; }
            set { if (DBCharacter != null) DBCharacter.RealmPoints = value; }
        }

        /// <summary>
        /// Gets/sets player skill specialty points
        /// </summary>
        public virtual int SkillSpecialtyPoints
        {
            get { return VerifySpecPoints(); }
        }

        /// <summary>
        /// Gets/sets player realm specialty points
        /// </summary>
        public virtual int RealmSpecialtyPoints
        {
            get { return GameServer.ServerRules.GetPlayerRealmPointsTotal(this) 
                         - GetRealmAbilities().Where(ab => !(ab is RR5RealmAbility))
                             .Sum(ab => Enumerable.Range(0, ab.Level).Sum(i => ab.CostForUpgrade(i))); }
        }

        /// <summary>The realm level a character passes to become realm rank 5.</summary>
        private const int RealmStandingRealmRankFiveLevel = 40;

        /// <summary>
        /// Gets/sets player realm rank
        /// </summary>
        public virtual int RealmLevel
        {
            get { return DBCharacter != null ? DBCharacter.RealmLevel : 0; }
            set
            {
                if (DBCharacter != null)
                    DBCharacter.RealmLevel = value;
                CharacterClass.OnRealmLevelUp(this);
            }
        }

        /// <summary>
        /// Returns the translated realm rank title of the player.
        /// </summary>
        /// <param name="language"></param>
        /// <returns></returns>
        public virtual string RealmRankTitle(string language)
        {
            string translationId = string.Empty;

            if (Realm != eRealm.None && Realm != eRealm.Door)
            {
                int RR = 0;

                if (RealmLevel > 0)
                    RR = RealmLevel / 10 + 1;

                string realm = string.Empty;
                if (Realm == eRealm.Albion)
                    realm = "Albion";
                else if (Realm == eRealm.Midgard)
                    realm = "Midgard";
                else
                    realm = "Hibernia";

                string gender = Gender == eGender.Female ? "Female" : "Male";

                translationId = string.Format("{0}.RR{1}.{2}", realm, RR, gender);
            }
            else
            {
                translationId = "UnknownRealm";
            }

            string translation;
            if (!LanguageMgr.TryGetTranslation(out translation, language, string.Format("GamePlayer.RealmTitle.{0}", translationId)))
                translation = RealmTitle;

            return translation;
        }

        /// <summary>
        /// Gets player realm rank name
        /// sirru mod 20.11.06
        /// </summary>
        public virtual string RealmTitle
        {
            get
            {
                if (Realm == eRealm.None)
                    return "Unknown Realm";

                try
                {
                    return GlobalConstants.REALM_RANK_NAMES[(int)Realm - 1, (int)Gender - 1, (RealmLevel / 10)];
                }
                catch
                {
                    return "Unknown Rank"; // why aren't all the realm ranks defined above?
                }
            }
        }

        /// <summary>
        /// Called when this player gains realm points
        /// </summary>
        /// <param name="amount">The amount of realm points gained</param>
        public override void GainRealmPoints(long amount)
        {
            GainRealmPoints(amount, true, true);
            CurrentWeekRps += amount;
            CurrentMonthRps += amount;
        }

        /// <summary>
        /// Called when this living gains realm points
        /// </summary>
        /// <param name="amount">The amount of realm points gained</param>
        public void GainRealmPoints(long amount, bool modify)
        {
            GainRealmPoints(amount, modify, true);
        }

        /// <summary>
        /// Called when this player gains realm points
        /// </summary>
        public void GainRealmPoints(long amount, bool modify, bool sendMessage)
        {
            GainRealmPoints(amount, modify, sendMessage, true);
        }

        /// <summary>
        /// Called when this player gains realm points
        /// </summary>
        /// <param name="amount">The amount of realm points gained</param>
        /// <param name="modify">Should we apply the rp modifer</param>
        /// <param name="sendMessage">Wether to send a message like "You have gained N realmpoints"</param>
        /// <param name="notify"></param>
        public virtual void GainRealmPoints(long amount, bool modify, bool sendMessage, bool notify)
        {
            GainRealmPoints(amount, modify, sendMessage, notify, ERealmPointGainOptions.None);
        }

        /// <summary>
        /// Called when this player gains realm points
        /// </summary>
        /// <param name="amount">The amount of realm points gained</param>
        /// <param name="modify">Should we apply the rp modifer</param>
        /// <param name="sendMessage">Wether to send a message like "You have gained N realmpoints"</param>
        /// <param name="notify"></param>
        /// <param name="options">How the award is treated beyond what <paramref name="modify"/> decides.</param>
        public virtual void GainRealmPoints(long amount, bool modify, bool sendMessage, bool notify, ERealmPointGainOptions options)
        {
            if (!GainRP)
                return;

            if (modify)
            {
                double modifier = ServerProperties.Properties.RP_RATE;
                if (modifier != -1)
                    amount = (long)(amount * modifier);

                if (ServerProperties.Properties.ENABLE_ZONE_BONUSES)
                {
                    int zoneBonus = (((int)amount * ZoneBonus.GetRPBonus(CurrentZone)) / 100);
                    if (zoneBonus > 0)
                    {
                        Out.SendMessage(ZoneBonus.GetBonusMessage(this, (int)(zoneBonus * ServerProperties.Properties.RP_RATE), ZoneBonusType.Rp),
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        GainRealmPoints((long)(zoneBonus * ServerProperties.Properties.RP_RATE), false, false, false, options & ~ERealmPointGainOptions.ShareEligible);
                    }
                }

                long rpBonus = GetModified(eProperty.RealmPoints);
                if (rpBonus > 0)
                {
                    amount += (amount * rpBonus) / 100;
                }
            }

            bool isFlat = (options & ERealmPointGainOptions.Flat) != 0;

            long bonusRP = 0;
            if (!isFlat && RestedExperience.RestedBuffer > 0 && amount > 0)
            {
                bonusRP = amount * RecruitAFriendService.GetRestedBonusPercent(this) / 100; // 50% bonus, 100% with a recruit bonus
                long drain = RestedExperienceUtil.CalculateRPDrain(bonusRP);

                if (drain > RestedExperience.RestedBuffer)
                {
                    double percentage = (double)RestedExperience.RestedBuffer / drain;
                    bonusRP = (long)(bonusRP * percentage);
                    drain = RestedExperience.RestedBuffer;
                }

                if (drain > 0)
                {
                    RestedExperience.RestedBuffer -= drain;
                    UpdateRestedEffect();
                }
            }
            
            long finalAmount = amount + bonusRP;

            // Realm Point Sharing takes its cut of what the kill finally paid, after every bonus
            // above. The rested buffer is drained against the whole award on purpose, so sharing
            // costs rested at the rate the full kill would have.
            RealmPointSharingPolicy.ShareResult share = (options & ERealmPointGainOptions.ShareEligible) != 0
                ? RealmPointSharingPolicy.OnRealmPointsEarned(this, finalAmount)
                : default;

            if (share.Diverted > 0)
            {
                finalAmount -= share.Diverted;

                // The messages below report what was earned rather than what was credited, so both
                // halves of the award are cut back to the share that was actually kept.
                amount = (long) (amount * share.KeptShare);
                bonusRP = (long) (bonusRP * share.KeptShare);
            }

            if (notify)
                base.GainRealmPoints(finalAmount);

            if (finalAmount > 0 && this is BTPlayer btPlayer)
            {
                btPlayer.WebSocket?.SendFloatingUiEvent(API.Realtime.FloatingUiEventType.RealmPointsGained, finalAmount);
                RvrObjectiveRealmLockout.RecordRealmPoints(btPlayer);
            }

            RealmPoints += finalAmount;
            m_statistics.AddToTotalRealmPointsEarned((uint) finalAmount);

            if (m_guild != null && Client.Account.PrivLevel == 1)
            {
                m_guild.RealmPoints     += finalAmount;
                if (Level >= global::Blackthorn.GS.AchievementGuardService.MinimumTrackedLevel)
                    m_guild.CurrentWeekRps  += finalAmount;
            }

            if (sendMessage && amount > 0)
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainRealmPoints.YouGet", amount.ToString()), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            // [BT]
            if (sendMessage && bonusRP > 0)
            {
                Out.SendMessage($"You receive an additional {bonusRP:N0} realm points from your rested bonus!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                if (RestedExperience.RestedBuffer == 0)
                {
                    Out.SendMessage("Your rested realm point bonus has been depleted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            if (sendMessage)
                share.SendMessage(this);

            while (RealmPoints >= CalculateRPsFromRealmLevel(RealmLevel + 1) && RealmLevel < (REALMPOINTS_FOR_LEVEL.Length - 1))
            {
                RealmLevel++;
                Out.SendUpdatePlayer();
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainRealmPoints.GainedLevel"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (RealmLevel == RealmStandingRealmRankFiveLevel)
                {
                    RealmStandingService.AwardMilestone(
                        this,
                        EStandingSource.RealmRank5,
                        RealmStandingService.GetCharacterMilestoneKey(EStandingSource.RealmRank5, DBCharacter?.ObjectId));
                }

                if (RealmLevel % 10 == 0)
                {
                    Out.SendUpdatePlayerSkills(true);
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainRealmPoints.GainedRank"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainRealmPoints.ReachedRank", (RealmLevel / 10) + 1), eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainRealmPoints.NewRealmTitle", RealmRankTitle(Client.Account.Language)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainRealmPoints.GainBonus", RealmLevel / 10), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    foreach (GamePlayer plr in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        plr.Out.SendLivingDataUpdate(this, true);

                    Notify(GamePlayerEvent.RRLevelUp, this);
                }
                else
                    Notify(GamePlayerEvent.RLLevelUp, this);

                if (GameServer.ServerRules.CanGenerateNews(this) && ((RealmLevel >= 40 && RealmLevel % 10 == 0) || RealmLevel >= 60))
                {
                    string newsmessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainRealmPoints.ReachedRankNews", Name, RealmLevel + 10, LastPositionUpdateZone.Description);
                    NewsMgr.CreateNews(newsmessage, Realm, eNewsType.RvRLocal, true);
                }
            }

            if (amount < 0)
            {
                int newLevel = CalculateRealmLevelFromRPs(RealmPoints);

                if (newLevel < RealmLevel)
                {
                    RealmLevel = newLevel;
                    RespecRealm(false);
                    Out.SendUpdatePlayer();
                    Out.SendUpdatePlayerSkills(true);
                }
            }

            if (amount < 0)
            {
                int newLevel = CalculateRealmLevelFromRPs(RealmPoints);

                if (newLevel < RealmLevel)
                {
                    RealmLevel = newLevel;
                    RespecRealm(false);
                    Out.SendUpdatePlayer();
                    Out.SendUpdatePlayerSkills(true);
                }
            }

            if (GetAchievementProgress(AchievementUtils.AchievementNames.Realm_Rank) <= (int) Math.Floor((double)(RealmLevel + 10.0) / 10.0))
            {
                SetAchievementTo(AchievementUtils.AchievementNames.Realm_Rank, (int) Math.Floor((double)(RealmLevel + 10.0) / 10.0));
            }

            Out.SendUpdatePoints();
        }

        /// <summary>
        /// Called when this living buy something with realm points
        /// </summary>
        /// <param name="amount">The amount of realm points loosed</param>
        public bool RemoveBountyPoints(long amount)
        {
            return RemoveBountyPoints(amount, null);
        }
        /// <summary>
        /// Called when this living buy something with realm points
        /// </summary>
        /// <param name="amount"></param>
        /// <param name="str"></param>
        /// <returns></returns>
        public bool RemoveBountyPoints(long amount, string str)
        {
            return RemoveBountyPoints(amount, str, eChatType.CT_Say, eChatLoc.CL_SystemWindow);
        }
        /// <summary>
        /// Called when this living buy something with realm points
        /// </summary>
        /// <param name="amount">The amount of realm points loosed</param>
        /// <param name="loc">The chat location</param>
        /// <param name="str">The message</param>
        /// <param name="type">The chat type</param>
        public virtual bool RemoveBountyPoints(long amount, string str, eChatType type, eChatLoc loc)
        {
            if (BountyPoints < amount)
                return false;
            BountyPoints -= amount;
            Out.SendUpdatePoints();
            if (str != null && amount != 0)
                Out.SendMessage(str, type, loc);
            return true;
        }

        /// <summary>
        /// Player gains bounty points
        /// </summary>
        /// <param name="amount">The amount of bounty points</param>
        public override void GainBountyPoints(long amount)
        {
            GainBountyPoints(amount, true, true);
        }

        /// <summary>
        /// Player gains bounty points
        /// </summary>
        /// <param name="amount">The amount of bounty points</param>
        public void GainBountyPoints(long amount, bool modify)
        {
            GainBountyPoints(amount, modify, true);
        }

        /// <summary>
        /// Called when player gains bounty points
        /// </summary>
        /// <param name="amount"></param>
        /// <param name="modify"></param>
        /// <param name="sendMessage"></param>
        public void GainBountyPoints(long amount, bool modify, bool sendMessage)
        {
            GainBountyPoints(amount, modify, true, true);
        }

        /// <summary>
        /// Called when player gains bounty points
        /// </summary>
        /// <param name="amount">The amount of bounty points gained</param>
        /// <param name="multiply">Should this amount be multiplied by the BP Rate</param>
        /// <param name="sendMessage">Wether to send a message like "You have gained N bountypoints"</param>
        public virtual void GainBountyPoints(long amount, bool modify, bool sendMessage, bool notify)
        {
            if (modify)
            {
                double modifier = ServerProperties.Properties.BP_RATE;
                if (modifier != -1)
                    amount = (long)(amount * modifier);

                if (ServerProperties.Properties.ENABLE_ZONE_BONUSES)
                {
                    int zoneBonus = (((int)amount * ZoneBonus.GetBPBonus(CurrentZone)) / 100);
                    if (zoneBonus > 0)
                    {
                        Out.SendMessage(ZoneBonus.GetBonusMessage(this, (int)(zoneBonus * ServerProperties.Properties.BP_RATE), ZoneBonusType.Bp),
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        GainBountyPoints((long)(zoneBonus * ServerProperties.Properties.BP_RATE), false, false, false);
                    }
                }

                long bpBonus = GetModified(eProperty.BountyPoints);
                if (bpBonus > 0)
                {
                    amount += (amount * bpBonus) / 100;
                }
            }

            long bonusBP = 0;
            if (RestedExperience.RestedBuffer > 0 && amount > 0)
            {
                bonusBP = amount * RecruitAFriendService.GetRestedBonusPercent(this) / 100; // 50% bonus, 100% with a recruit bonus
                long drain = RestedExperienceUtil.CalculateBPDrain(bonusBP);

                if (drain > RestedExperience.RestedBuffer)
                {
                    double percentage = (double)RestedExperience.RestedBuffer / drain;
                    bonusBP = (long)(bonusBP * percentage);
                    drain = RestedExperience.RestedBuffer;
                }
                
                if (drain > 0)
                {
                    RestedExperience.RestedBuffer -= drain;
                    UpdateRestedEffect();
                }
            }

            long finalAmount = amount + bonusBP;

            if (notify)
                base.GainBountyPoints(finalAmount);

            if (this is BTPlayer btPlayer && btPlayer.FrontierParticipant != null)
            {
                var BPAmount = (long)Math.Round(finalAmount * 0.25);
                var bountyPools = btPlayer.FrontierParticipant.AddToBountyPools(BPAmount); // when you cash in, this will be reset right after
                
                if (btPlayer.Settings != null)
                {
                    btPlayer.Settings.PersonalBountyPool = bountyPools.personal;
                    btPlayer.Settings.StealableBountyPool = bountyPools.stealable;
                    btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                    btPlayer.Settings.Dirty = true;
                }
            }

            BountyPoints += finalAmount;

            // Cashing in (modify == false) pays the pool out, so it must not bring the cash-in tip.
            if (modify)
                DOL.GS.Tips.TipTriggers.OnBountyPointsGained(this, finalAmount);

            if (m_guild != null && Client.Account.PrivLevel == 1)
                m_guild.BountyPoints += finalAmount;

            if (sendMessage && amount > 0)
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainBountyPoints.YouGet", amount.ToString()), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            
            if (sendMessage && bonusBP > 0)
            {
                Out.SendMessage($"You receive an additional {bonusBP:N0} bounty points from your rested bonus!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                if (RestedExperience.RestedBuffer == 0)
                {
                    Out.SendMessage("Your rested bounty point bonus has been depleted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            Out.SendUpdatePoints();
        }

        /// <summary>
        /// Holds realm points needed for special realm level
        /// </summary>
        public static readonly long[] REALMPOINTS_FOR_LEVEL =
        {
            0,	// for level 0
            0,	// for level 1
            25,	// for level 2
            125,	// for level 3
            350,	// for level 4
            750,	// for level 5
            1375,	// for level 6
            2275,	// for level 7
            3500,	// for level 8
            5100,	// for level 9
            7125,	// for level 10
            9625,	// for level 11
            12650,	// for level 12
            16250,	// for level 13
            20475,	// for level 14
            25375,	// for level 15
            31000,	// for level 16
            37400,	// for level 17
            44625,	// for level 18
            52725,	// for level 19
            61750,	// for level 20
            71750,	// for level 21
            82775,	// for level 22
            94875,	// for level 23
            108100,	// for level 24
            122500,	// for level 25
            138125,	// for level 26
            155025,	// for level 27
            173250,	// for level 28
            192850,	// for level 29
            213875,	// for level 30
            236375,	// for level 31
            260400,	// for level 32
            286000,	// for level 33
            313225,	// for level 34
            342125,	// for level 35
            372750,	// for level 36
            405150,	// for level 37
            439375,	// for level 38
            475475,	// for level 39
            513500,	// for level 40
            553500,	// for level 41
            595525,	// for level 42
            639625,	// for level 43
            685850,	// for level 44
            734250,	// for level 45
            784875,	// for level 46
            837775,	// for level 47
            893000,	// for level 48
            950600,	// for level 49
            1010625,	// for level 50
            1073125,	// for level 51
            1138150,	// for level 52
            1205750,	// for level 53
            1275975,	// for level 54
            1348875,	// for level 55
            1424500,	// for level 56
            1502900,	// for level 57
            1584125,	// for level 58
            1668225,	// for level 59
            1755250,	// for level 60
            1845250,	// for level 61
            1938275,	// for level 62
            2034375,	// for level 63
            2133600,	// for level 64
            2236000,	// for level 65
            2341625,	// for level 66
            2450525,	// for level 67
            2562750,	// for level 68
            2678350,	// for level 69
            2797375,	// for level 70
            2919875,	// for level 71
            3045900,	// for level 72
            3175500,	// for level 73
            3308725,	// for level 74
            3445625,	// for level 75
            3586250,	// for level 76
            3730650,	// for level 77
            3878875,	// for level 78
            4030975,	// for level 79
            4187000,	// for level 80
            4347000,	// for level 81
            4511025,	// for level 82
            4679125,	// for level 83
            4851350,	// for level 84
            5027750,	// for level 85
            5208375,	// for level 86
            5393275,	// for level 87
            5582500,	// for level 88
            5776100,	// for level 89
            5974125,	// for level 90
            6176625,	// for level 91
            6383650,	// for level 92
            6595250,	// for level 93
            6811475,	// for level 94
            7032375,	// for level 95
            7258000,	// for level 96
            7488400,	// for level 97
            7723625,	// for level 98
            7963725,	// for level 99
            8208750,	// for level 100
            9111713,	// for level 101
            10114001,	// for level 102
            11226541,	// for level 103
            12461460,	// for level 104
            13832221,	// for level 105
            15353765,	// for level 106
            17042680,	// for level 107
            18917374,	// for level 108
            20998286,	// for level 109
            23308097,	// for level 110
            25871988,	// for level 111
            28717906,	// for level 112
            31876876,	// for level 113
            35383333,	// for level 114
            39275499,	// for level 115
            43595804,	// for level 116
            48391343,	// for level 117
            53714390,	// for level 118
            59622973,	// for level 119
            66181501,	// for level 120
            73461466,	// for level 121
            81542227,	// for level 122
            90511872,	// for level 123
            100468178,	// for level 124
            111519678,	// for level 125
            123786843,	// for level 126
            137403395,	// for level 127
            152517769,	// for level 128
            169294723,	// for level 129
            187917143,	// for level 130

        };

        /// <summary>
        /// Calculates amount of RealmPoints needed for special realm level
        /// </summary>
        /// <param name="realmLevel">realm level</param>
        /// <returns>amount of realm points</returns>
        protected virtual long CalculateRPsFromRealmLevel(int realmLevel)
        {
            if (realmLevel < REALMPOINTS_FOR_LEVEL.Length)
                return REALMPOINTS_FOR_LEVEL[realmLevel];

            // thanks to Linulo from http://daoc.foren.4players.de/viewtopic.php?t=40839&postdays=0&postorder=asc&start=0
            return (long)(25.0 / 3.0 * (realmLevel * realmLevel * realmLevel) - 25.0 / 2.0 * (realmLevel * realmLevel) + 25.0 / 6.0 * realmLevel);
        }

        /// <summary>
        /// Calculates realm level from realm points. SLOW.
        /// </summary>
        /// <param name="realmPoints">amount of realm points</param>
        /// <returns>realm level: RR5L3 = 43, RR1L2 = 2</returns>
        protected virtual int CalculateRealmLevelFromRPs(long realmPoints)
        {
            if (realmPoints == 0)
                return 0;

            int i;

            for (i = REALMPOINTS_FOR_LEVEL.Length - 1; i > 0; i--)
            {
                if (REALMPOINTS_FOR_LEVEL[i] <= realmPoints)
                    break;
            }

            return i;
        }

        /// <summary>
        /// Realm point value of this player
        /// </summary>
        public override int RealmPointsValue
        {
            get
            {
                // Pre-1.81 formula: https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.81
                // 25 at RR1, level 25.
                // 225 at RR1, level 35, 245 at RR3, level 35.
                // 900 at RR1, level 50. 990 at RR10, level 50.
                int modifiedLevel = LevelToUse - 20;
                return Math.Max(1, modifiedLevel * modifiedLevel) + RealmLevel;
            }
        }

        /// <summary>
        /// Bounty point value of this player
        /// </summary>
        public override int BountyPointsValue
        {
            // TODO: correct formula!
            get { return (int)(1 + Level * 0.6) * 5; }
        }

        /// <summary>
        /// Returns the amount of experience this player is worth
        /// </summary>
        public override long ExperienceValue => base.ExperienceValue * Properties.PLAYER_XP_VALUE_MULTIPLIER;

        public static readonly int[] prcRestore =
        {
            // http://www.silicondragon.com/Gaming/DAoC/Misc/XPs.htm
            1,//0
            3,//1
            6,//2
            10,//3
            15,//4
            21,//5
            33,//6
            53,//7
            82,//8
            125,//9
            188,//10
            278,//11
            352,//12
            443,//13
            553,//14
            688,//15
            851,//16
            1048,//17
            1288,//18
            1578,//19
            1926,//20
            2347,//21
            2721,//22
            3146,//23
            3633,//24
            4187,//25
            4820,//26
            5537,//27
            6356,//28
            7281,//29
            8337,//30
            9532,//31 - from logs
            10886,//32 - from logs
            12421,//33 - from logs
            14161,//34
            16131,//35
            18360,//36 - recheck
            19965,//37 - guessed
            21857,//38
            23821,//39
            25928,//40 - guessed
            28244,//41
            30731,//42
            33411,//43
            36308,//44
            39438,//45
            42812,//46
            46454,//47
            50385,//48
            54625,//49
            59195,//50
        };

        /// <summary>
        /// Money value of this player
        /// </summary>
        public override long MoneyValue => 3 * prcRestore[Level < prcRestore.Length ? Level : prcRestore.Length - 1];

        public static int GetMoneyValue(int level)
        {
            return 3 * prcRestore[level < prcRestore.Length ? level : prcRestore.Length - 1];
        }

        #endregion

        #region Level/Experience

        public const byte MAX_LEVEL = 50;

        /// <summary>
        /// How much experience is needed for a given level?
        /// </summary>
        public virtual long GetExperienceNeededForLevel(int level)
        {
            if (level > MAX_LEVEL)
                return GetExperienceAmountForLevel(MAX_LEVEL);

            if (level <= 0)
                return GetExperienceAmountForLevel(0);

            return GetExperienceAmountForLevel(level - 1);
        }

        /// <summary>
        /// How Much Experience Needed For Level
        /// </summary>
        /// <param name="level"></param>
        /// <returns></returns>
        public static long GetExperienceAmountForLevel(int level)
        {
            try
            {
                return XPForLevel[level];
            }
            catch
            {
                return 0;
            }
        }

        public static int GetLevelForExp(long exp)
        {
            for (int i = XPForLevel.Length - 1; i >= 0; i--)
            {
                if (exp >= XPForLevel[i]) return i;
            }
            return 0;
        }

        /// <summary>
        /// A table that holds the required XP/Level
        /// This must include a final entry for MaxLevel + 1
        /// </summary>
        private static readonly long[] UnmodifiedXPForLevel =
        {

            0, // xp to level 1
            50, // xp to level 2
            250, // xp to level 3
            850, // xp to level 4
            2300, // xp to level 5
            6350, // xp to level 6
            15950, // xp to level 7
            37950, // xp to level 8
            88950, // xp to level 9
            203950, // xp to level 10
            459950, // xp to level 11
            839950, // xp to level 12
            1399950, // xp to level 13
            2199950, // xp to level 14
            3399950, // xp to level 15
            5199950, // xp to level 16
            7899950, // xp to level 17
            11799950, // xp to level 18
            17499950, // xp to level 19
            25899950, // xp to level 20
            38199950, // xp to level 21
            54699950, // xp to level 22
            76999950, // xp to level 23
            106999950, // xp to level 24
            146999950, // xp to level 25
            199999950, // xp to level 26
            269999950, // xp to level 27
            359999950, // xp to level 28
            479999950, // xp to level 29
            639999950, // xp to level 30
            849999950, // xp to level 31
            1119999950, // xp to level 32
            1469999950, // xp to level 33
            1929999950, // xp to level 34
            2529999950, // xp to level 35
            3319999950, // xp to level 36
            4299999950, // xp to level 37
            5499999950, // xp to level 38
            6899999950, // xp to level 39
            8599999950, // xp to level 40
            12899999950, // xp to level 41
            20699999950, // xp to level 42
            29999999950, // xp to level 43
            40799999950, // xp to level 44
            53999999950, // xp to level 45
            69599999950, // xp to level 46
            88499999950, // xp to level 47
            110999999950, // xp to level 48
            137999999950, // xp to level 49
            169999999950, // xp to level 50
            999999999950, // xp to level 51
        };
        
        private static readonly long[] XPForLevel =
        {
            0, // xp to level 1
            50, // xp to level 2
            250, // xp to level 3
            850, // xp to level 4
            2300, // xp to level 5
            6350, // xp to level 6
            15950, // xp to level 7
            38950, // xp to level 8
            90950, // xp to level 9
            208050, // xp to level 10
            464050, // xp to level 11
            844050, // xp to level 12
            1414930, // xp to level 13
            2235610, // xp to level 14
            3449690, // xp to level 15
            5288090, // xp to level 16
            8003410, // xp to level 17
            12014480, // xp to level 18
            17988880, // xp to level 19
            26711630, // xp to level 20
            39630110, // xp to level 21
            57079530, // xp to level 22
            77340229, // xp to level 23
            106881509, // xp to level 24
            146760409, // xp to level 25
            199746489, // xp to level 26
            269523769, // xp to level 27
            362327235, // xp to level 28
            486305391, // xp to level 29
            650381551, // xp to level 30
            869130603, // xp to level 31
            1163112877, // xp to level 32
            1558908397, // xp to level 33
            2096490498, // xp to level 34
            2823454856, // xp to level 35
            3801303816, // xp to level 36
            4990712896, // xp to level 37
            6575873562, // xp to level 38
            8658291162, // xp to level 39
            11400610714, // xp to level 40
            14918114074, // xp to level 41
            19546328949, // xp to level 42
            25551715783, // xp to level 43
            33300566983, // xp to level 44
            43100350556, // xp to level 45
            55928287836, // xp to level 46
            72960417260, // xp to level 47
            97330878160, // xp to level 48
            130779828190, // xp to level 49
            179367688340, // xp to level 50
            999999999950, // xp to level 51
        };

        /// <summary>
        /// Gets or sets the current xp of this player
        /// </summary>
        public virtual long Experience
        {
            get { return DBCharacter != null ? DBCharacter.Experience : 0; }
            set
            {
                if (DBCharacter != null)
                    DBCharacter.Experience = value;
            }
        }

        /// <summary>
        /// Returns the xp that are needed for the next level
        /// </summary>
        public virtual long ExperienceForNextLevel
        {
            get
            {
                return GetExperienceNeededForLevel(Level + 1);
            }
        }

        /// <summary>
        /// Returns the xp that were needed for the current level
        /// </summary>
        public virtual long ExperienceForCurrentLevel
        {
            get
            {
                return GetExperienceNeededForLevel(Level);
            }
        }

        /// <summary>
        /// Returns the xp that is needed for the second stage of current level
        /// </summary>
        public virtual long ExperienceForCurrentLevelSecondStage
        {
            get { return 1 + ExperienceForCurrentLevel + (ExperienceForNextLevel - ExperienceForCurrentLevel) / 2; }
        }

        /// <summary>
        /// Returns how far into the level we have progressed
        /// A value between 0 and 1000 (1 bubble = 100)
        /// </summary>
        public virtual ushort LevelPermill
        {
            get
            {
                //No progress if we haven't even reached current level!
                if (Experience < ExperienceForCurrentLevel)
                    return 0;
                //No progess after maximum level
                if (Level > MAX_LEVEL)
                    return 0;
                return (ushort)(1000 * (Experience - ExperienceForCurrentLevel) / (ExperienceForNextLevel - ExperienceForCurrentLevel));
            }
        }

        public void ForceGainExperience(long expTotal)
        {
            if (!GainXP && expTotal >= 0)
                return;

            if (IsLevelSecondStage)
            {
                if (Experience + expTotal < ExperienceForCurrentLevelSecondStage)
                {
                    expTotal = ExperienceForCurrentLevelSecondStage - Experience;
                }
            }
            else if (Experience + expTotal < ExperienceForCurrentLevel)
            {
                expTotal = ExperienceForCurrentLevel - Experience;
            }

            long experienceBefore = Experience;
            Experience += expTotal;
            EconomyGuardService.RecordExperience(this, eXPSource.Quest, expTotal, experienceBefore, Experience);

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainExperience.YouGet", expTotal.ToString("N0", System.Globalization.NumberFormatInfo.InvariantInfo)), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            if (expTotal >= 0)
            {
                //Level up
                if (Level >= 5 && !CharacterClass.HasAdvancedFromBaseClass())
                {
                    if (expTotal > 0)
                    {
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainExperience.CannotRaise"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainExperience.TalkToTrainer"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                }
                else if (Level >= 40 && Level < MAX_LEVEL && !IsLevelSecondStage && Experience >= ExperienceForCurrentLevelSecondStage)
                {
                    OnLevelSecondStage();
                    Notify(GamePlayerEvent.LevelSecondStage, this);
                }
                else if (Level < MAX_LEVEL && Experience >= ExperienceForNextLevel)
                {
                    Level++;
                }
            }
            Out.SendUpdatePoints();
        }

        /// <summary>
        /// Called whenever this player gains experience
        /// </summary>
        public override void GainExperience(GainedExperienceEventArgs arguments, bool notify = true)
        {
            long expTotal = arguments.ExpTotal;
            long appliedXpChargeBonus = arguments.ExpXpChargeBonus;
            long bonusXP = 0;
            double restedXpPercent = 0;
            double zoneXpPercent = 0;
            double standingXpPercent = 0;

            // Release and other bookkeeping paths can submit zero XP. XP-off must prevent
            // those calls from leveling a character whose bar is already full.
            if (!GainXP && expTotal >= 0)
                return;

            if (HCFlag && this.Group != null)
            {
                GamePlayer higherPlayer = null;
                foreach (var player in this.Group.GetPlayersInTheGroup())
                {
                    if (player.LevelToUse > this.LevelToUse + 5)
                    {
                        expTotal = 0;
                        appliedXpChargeBonus = 0;
                        higherPlayer = player;
                    }
                }

                if (expTotal == 0 && higherPlayer != null)
                    this.Out.SendMessage($"This kill was not hardcore enough to gain experience. {higherPlayer.Name} is higher than you by {higherPlayer.LevelToUse - this.LevelToUse} levels.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            // Reduce NPC kill experience by 90% when bolstered in Old Frontiers
            if (BolsterType == EBolsterType.OldFrontiers && arguments.XPSource == eXPSource.NPC)
            {
                expTotal = (long)(expTotal * 0.10); // Keep only 10% of exp (90% reduction)
                appliedXpChargeBonus = (long)(appliedXpChargeBonus * 0.10);
            }

            // Realm standing kill experience. Only kill experience, and only the strongest holder
            // among those the kill rewards counts, so stacking the choice gains nothing.
            if (arguments.XPSource == eXPSource.NPC)
            {
                double standingBonus = RealmStandingBonusMgr.GetKillExperienceMultiplier(this, arguments.Source as GameNPC);

                if (standingBonus > 1.0)
                {
                    expTotal = (long)(expTotal * standingBonus);
                    appliedXpChargeBonus = (long)(appliedXpChargeBonus * standingBonus);
                    standingXpPercent = standingBonus - 1.0;
                }
            }

            long baseXp = arguments.ExpBase;
            long zoneBonus = 0;
            if (arguments.AllowMultiply && Properties.ENABLE_ZONE_BONUSES)
            {
                zoneXpPercent = ZoneBonus.GetXPBonus(CurrentZone) * 0.01;
                zoneBonus = baseXp * ZoneBonus.GetXPBonus(CurrentZone) / 100;
                if (zoneBonus > 0)
                {
                    // This just says a generic message, not a number.
                    Out.SendMessage(ZoneBonus.GetBonusMessage(this, (int)zoneBonus, ZoneBonusType.Xp), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    // Now combining the zone bonus into the main bonus.
                    //GainExperience(new(null, zoneBonus, 0, 0, 0, 0, 0, false, false, eXPSource.Other), false);
                }
            }

            if (expTotal > 0)
            {
                int xpPointsBonus = GetModified(eProperty.XpPoints);
                if (xpPointsBonus > 0)
                {
                    expTotal += expTotal * xpPointsBonus / 100;
                    appliedXpChargeBonus += appliedXpChargeBonus * xpPointsBonus / 100;
                }

                if (Level >= RestedExperienceUtil.MINIMUM_XP_LEVEL && Level < MAX_LEVEL && !CharacterModeRules.IsRaceTo50(this)
                    && RestedExperience.RestedBuffer > 0 && arguments.XPSource != eXPSource.Crafting)
                {
                    long expBeforeRestedBonus = expTotal;
                    bonusXP = expTotal * RecruitAFriendService.GetRestedBonusPercent(this) / 100; // 50% bonus, 100% with a recruit bonus
                    long drain = RestedExperienceUtil.CalculateXPDrain(this, bonusXP);

                    if (drain > RestedExperience.RestedBuffer)
                    {
                        // Adjust bonusXP to what can be afforded
                        double percentage = (double)RestedExperience.RestedBuffer / drain;
                        bonusXP = (long)(bonusXP * percentage);
                        drain = RestedExperience.RestedBuffer;
                    }

                    if (drain > 0)
                    {
                        RestedExperience.RestedBuffer -= drain;
                        UpdateRestedEffect();
                    }

                    restedXpPercent = (double)bonusXP / baseXp;

                    if (appliedXpChargeBonus > 0 && expBeforeRestedBonus > 0 && bonusXP > 0)
                        appliedXpChargeBonus += bonusXP * appliedXpChargeBonus / expBeforeRestedBonus;
                }
            }

            if (IsLevelSecondStage)
            {
                if (Experience + expTotal + bonusXP < ExperienceForCurrentLevelSecondStage)
                {
                    expTotal = ExperienceForCurrentLevelSecondStage - Experience;
                }
            }
            else if (Experience + expTotal + bonusXP < ExperienceForCurrentLevel)
            {
                expTotal = ExperienceForCurrentLevel - Experience;
            }

            var finalXp = expTotal + bonusXP + zoneBonus;
            arguments.AppliedXpChargeBonus = Math.Clamp(appliedXpChargeBonus, 0, Math.Max(0, finalXp));
            if (arguments.SendMessage && (expTotal > 0 || bonusXP > 0))
            {
                System.Globalization.NumberFormatInfo format = System.Globalization.NumberFormatInfo.InvariantInfo;
                string totalExpStr = finalXp.ToString("N0", format);
                string expCampBonusStr = string.Empty;
                string expGroupBonusStr = string.Empty;
                string expGuildBonusStr = string.Empty;
                string expBafBonusStr = string.Empty;
                string expOutpostBonusStr = string.Empty;
                string expRestedBonusStr = string.Empty;
                string expZoneBonusStr = string.Empty;
                string expStandingBonusStr = string.Empty;
                string expDownlevelPenaltyStr = string.Empty;
                string expXpChargeBonusStr = string.Empty;
                string expBaseStr = $"{arguments.ExpBase.ToString("N0", format)} base XP";

                if (bonusXP > 0)
                {
                    //expRestedBonusStr = $"({bonusXP:N0} rested bonus) ";
                    expRestedBonusStr = $" + {restedXpPercent:P0} rested bonus";
                    if (RestedExperience.RestedBuffer == 0)
                    {
                        Out.SendMessage("Your rested bonus has been depleted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }

                if (arguments.ExpCampBonus > 0)
                    expCampBonusStr = $" + {arguments.CampBonusPercent:P0} camp bonus";
                    //expCampBonusStr = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainExperience.CampBonus", arguments.ExpCampBonus.ToString("N0", format)) + " ";
                if (arguments.ExpGroupBonus > 0)
                    expGroupBonusStr = $" + {arguments.GroupBonusPercent:P0} group size bonus";
                //expGroupBonusStr = "("+ arguments.ExpGroupBonus.ToString("N0", format) + " blackthorn bonus) ";
                if (arguments.ExpGuildBonus > 0)
                    expGuildBonusStr = $" + {arguments.GuildBonusPercent:P0} guild bonus";
                //expGuildBonusStr = "("+ arguments.ExpGuildBonus.ToString("N0", format) + " guild bonus) ";
                if (arguments.ExpBafBonus > 0)
                    expBafBonusStr = $" + {arguments.BafBonusPercent:P0} BAF bonus";
                //expBafBonusStr = "("+ arguments.ExpBafBonus.ToString("N0", format) + " baf bonus) ";
                if (arguments.ExpOutpostBonus > 0)
                    expOutpostBonusStr = $" + {arguments.OutputBonusPercent:P0} outpost bonus";
                if (arguments.DownlevelXpPenaltyPercent > 0)
                    expDownlevelPenaltyStr = $" - {arguments.DownlevelXpPenaltyPercent}% downlevel camp penalty";
                if (arguments.AppliedXpChargeBonus > 0)
                    expXpChargeBonusStr = $" + {arguments.AppliedXpChargeBonus.ToString("N0", format)} XP charge bonus";
                if (zoneXpPercent > 0)
                    expZoneBonusStr = $" + {zoneXpPercent:P0} zone bonus";
                if (standingXpPercent > 0)
                    expStandingBonusStr = $" + {standingXpPercent:P0} realm standing bonus";
                //expOutpostBonusStr = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainExperience.OutpostBonus", arguments.ExpOutpostBonus.ToString("N0", format)) + " ";

                //string message = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainExperience.YouGet", totalExpStr) + " " + expCampBonusStr + expGroupBonusStr + expGuildBonusStr + expBafBonusStr + expOutpostBonusStr + expRestedBonusStr;
                string message = $"You get {totalExpStr} XP ( {expBaseStr}{expCampBonusStr}{expGroupBonusStr}{expGuildBonusStr}{expBafBonusStr}{expOutpostBonusStr}{expXpChargeBonusStr}{expDownlevelPenaltyStr}{expRestedBonusStr}{expZoneBonusStr}{expStandingBonusStr} )";

                Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            RecordExperienceForCurrentLevel(arguments.XPSource, finalXp, arguments);

            long experienceBefore = Experience;
            Experience += finalXp;
            EconomyGuardService.RecordExperience(this, arguments.XPSource, finalXp, experienceBefore, Experience, arguments.Source);

            if (finalXp >= 0)
            {
                if (Level >= 5 && !CharacterClass.HasAdvancedFromBaseClass())
                {
                    if (expTotal > 0)
                    {
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainExperience.CannotRaise"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainExperience.TalkToTrainer"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                }
                else if (Level >= 40 && Level < MAX_LEVEL && !IsLevelSecondStage && Experience >= ExperienceForCurrentLevelSecondStage)
                {
                    OnLevelSecondStage();
                    Notify(GamePlayerEvent.LevelSecondStage, this);
                }
                else if (Level < MAX_LEVEL && Experience >= ExperienceForNextLevel)
                {
                    Level++; 
                }
            }
            Out.SendUpdatePoints();
        }

        protected virtual void RecordExperienceForCurrentLevel(eXPSource xpSource, long expTotal, GainedExperienceEventArgs arguments)
        {
        }

        /// <summary>
        /// Gets or sets the level of the player
        /// (delegate to PlayerCharacter)
        /// </summary>
        public override byte Level
        {
            get { return DBCharacter != null ? (byte)DBCharacter.Level : base.Level; }
            set
            {
                int oldLevel = Level;

                // `base.Level` ends up having to call the getter (in `SendLivingDataUpdate`).
                // Which, in the case of `GamePlayer`, accesses `DBCharacter`.
                // For this reason, `DBCharacter.Level` must be set first.
                if (DBCharacter != null)
                    DBCharacter.Level = value;

                base.Level = value;

                if (oldLevel > 0)
                {
                    if (value > oldLevel)
                    {
                        OnLevelUp(oldLevel);
                        Notify(GamePlayerEvent.LevelUp, this);
                    }
                    else
                    {
                        //update the mob colours
                        Out.SendLevelUpSound();

                        // A level decrease can make an offer unavailable. Unlike the
                        // level-up refresh, send None effects too so stale indicators
                        // are removed from the client immediately.
                        if (value < oldLevel)
                            RefreshQuestIndicators();
                    }
                }
            }
        }

        /// <summary>
        /// What is the base, unmodified level of this character.
        /// </summary>
        public override byte BaseLevel
        {
            get { return DBCharacter != null ? (byte)DBCharacter.Level : base.BaseLevel; }
        }

        /// <summary>
        /// What level is displayed to another player
        /// </summary>
        public override byte GetDisplayLevel(GamePlayer player)
        {
            return Math.Min((byte)50, Level);
        }

        /// <summary>
        /// Is this player in second stage of current level
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual bool IsLevelSecondStage
        {
            get { return DBCharacter != null ? DBCharacter.IsLevelSecondStage : false; }
            set { if (DBCharacter != null) DBCharacter.IsLevelSecondStage = value; }
        }

        /// <summary>
        /// Called when this player levels
        /// </summary>
        /// <param name="previouslevel"></param>
        public virtual void OnLevelUp(int previouslevel)
        {
            IsLevelSecondStage = false;

            // Fake players (bots) have no saved character: keep them off milestones, level-time records and news.
            bool realCharacter = this is not Commands.FakePlayer;

            if (realCharacter && Level >= 50 && previouslevel < 50)
            {
                RealmStandingService.AwardMilestone(
                    this,
                    EStandingSource.Level50,
                    RealmStandingService.GetCharacterMilestoneKey(EStandingSource.Level50, DBCharacter?.ObjectId));
            }

            int isHardcore = 0;
            int realm = 0;

            if (HCFlag)
                isHardcore = 1;

            if (this is BTPlayer btPlayer && btPlayer.FrontierParticipant != null)
            {
                btPlayer.FrontierParticipant.ClearStealableBounty();
                
                if (btPlayer.Settings != null)
                {
                    btPlayer.Settings.StealableBountyPool = 0;
                    btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                    btPlayer.Settings.Dirty = true;
                }
            }

            switch (Realm)
            {
                case eRealm._FirstPlayerRealm:
                    realm = 1;
                    break;
                case eRealm.Midgard:
                    realm = 2;
                    break;
                case eRealm._LastPlayerRealm:
                    realm = 3;
                    break;
                default:
                    realm = 0;
                    break;
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.YouRaise", Level), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.YouAchieved", Level), eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            Out.SendPlayerFreeLevelUpdate();

            if (FreeLevelState == 2)
            {
                Out.SendDialogBox(eDialogCode.SimpleWarning, 0, 0, 0, 0, eDialogType.Ok, true, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.FreeLevelEligible"));
            }

            if (realCharacter && Client.Account.PrivLevel == 1)
            {
                TimeSpan playedTime = TimeSpan.FromSeconds(this.PlayedTime);
                DbTimeXLevel MaxLevelTime = new DbTimeXLevel();
                MaxLevelTime.Character_ID = this.ObjectId;
                MaxLevelTime.Character_Name = this.Name;
                MaxLevelTime.Character_Realm = realm;
                MaxLevelTime.Character_Class = ((eCharacterClass)this.CharacterClass.ID).ToString();
                MaxLevelTime.Character_Level = this.Level;
                MaxLevelTime.Hardcore = isHardcore;
                MaxLevelTime.TimeToLevel = playedTime.Days + "d " + playedTime.Hours + "h " + playedTime.Minutes + "m ";
                MaxLevelTime.SecondsToLevel = PlayedTime;
                MaxLevelTime.HoursToLevel = PlayedTime / 60 / 60;
                MaxLevelTime.ExperienceSourceData = GetExperienceSourceDataForTimeXLevel();
                MaxLevelTime.DownlevelExperience = GetDownlevelExperienceForTimeXLevel();
                MaxLevelTime.AccountName = Client?.Account?.Name ?? string.Empty;
                MaxLevelTime.CharacterModes = DBCharacter?.CharacterModes ?? 0;
                MaxLevelTime.RecordedAt = DateTime.UtcNow;
                GameServer.Database.AddObject(MaxLevelTime);
            }


            if (Level == MAX_LEVEL)
            {
                // Hardcore completion at level 50
                if (HCFlag)
                {
                    HCFlag = false;
                    HCCompleted = true;
                    Out.SendMessage("You have completed HARDCORE mode! You earned the Hardcore title prefix and your character will no longer be deleted on death.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    Out.SendMessage("Congratulations on reaching level 50 in Hardcore mode!", eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
                }

                if (realCharacter && !TempProperties.GetProperty<bool>(SUPPRESS_NEWS_PROPERTY) && GameServer.ServerRules.CanGenerateNews(this))
                {
                    string newsmessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.Reached", Name, Level, LastPositionUpdateZone.Description);
                    NewsMgr.CreateNews(newsmessage, Realm, eNewsType.PvE, true);
                }
            }

            //level 20 changes realm title and gives 1 realm skill point
            if (Level == 20)
                GainRealmPoints(0);

            // Adjust stats
            bool statsChanged = false;
            // stat increases start at level 6
            if (Level > 5)
            {
                for (int i = Level; i > Math.Max(previouslevel, 5); i--)
                {
                    if (CharacterClass.PrimaryStat != eStat.UNDEFINED)
                    {
                        ChangeBaseStat(CharacterClass.PrimaryStat, 1);
                        statsChanged = true;
                    }
                    if (CharacterClass.SecondaryStat != eStat.UNDEFINED && ((i - 6) % 2 == 0))
                    { // base level to start adding stats is 6
                        ChangeBaseStat(CharacterClass.SecondaryStat, 1);
                        statsChanged = true;
                    }
                    if (CharacterClass.TertiaryStat != eStat.UNDEFINED && ((i - 6) % 3 == 0))
                    { // base level to start adding stats is 6
                        ChangeBaseStat(CharacterClass.TertiaryStat, 1);
                        statsChanged = true;
                    }
                }
            }

            if (statsChanged)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.StatRaise"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            if (realCharacter)
                AccountFriendService.TrackLevelMilestones(this, previouslevel);

            CharacterClass.OnLevelUp(this, previouslevel);
            GameServer.ServerRules.OnPlayerLevelUp(this, previouslevel);
            RefreshSpecDependantSkills(true);

            // Echostorm - Code for display of new title on level up
            // Get old and current rank titles
            string currenttitle = CharacterClass.GetTitle(this, Level);

            // check for difference
            if (CharacterClass.GetTitle(this, previouslevel) != currenttitle)
            {
                // Inform player of new title.
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.AttainedRank", currenttitle), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            // spec points
            int specpoints = 0;
            for (int i = Level; i > previouslevel; i--)
            {
                if (i <= 5) specpoints += i; //start levels
                else specpoints += CharacterClass.SpecPointsMultiplier * i / 10; //spec levels
            }
            if (specpoints > 0)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.YouGetSpec", specpoints), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            // old hp
            int oldhp = CalculateMaxHealth(previouslevel, GetBaseStat(eStat.CON));

            // old power
            int oldpow = 0;
            if (CharacterClass.ManaStat != eStat.UNDEFINED)
            {
                oldpow = CalculateMaxMana(previouslevel, GetBaseStat(CharacterClass.ManaStat));
            }

            // hp upgrade
            int newhp = CalculateMaxHealth(Level, GetBaseStat(eStat.CON));
            if (oldhp > 0 && oldhp < newhp)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.HitsRaise", (newhp - oldhp)), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            // power upgrade
            if (CharacterClass.ManaStat != eStat.UNDEFINED)
            {
                int newpow = CalculateMaxMana(Level, GetBaseStat(CharacterClass.ManaStat));
                if (newpow > 0 && oldpow < newpow)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.PowerRaise", (newpow - oldpow)), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            if (IsAlive)
            {
                // workaround for starting regeneration
                StartHealthRegeneration();
                StartPowerRegeneration();
            }

            DeathCount = 0;

            if (Group != null)
            {
                Group.UpdateGroupWindow();
            }
            // Send skills before the player update so client quickbar indices stay aligned.
            Out.SendUpdatePlayerSkills(true);
            Out.SendUpdatePlayer(); // Update player level
            Out.SendCharStatsUpdate(); // Update Stats and MaxHitpoints
            Out.SendCharResistsUpdate();
            Out.SendUpdatePoints();

            // not sure what package this is, but it triggers the mob color update
            Out.SendLevelUpSound();

            // update color on levelup
            if (ObjectState == eObjectState.Active)
            {
                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (player == null) continue;
                    player.Out.SendEmoteAnimation(this, eEmote.LvlUp);
                }
            }

            // Reset taskDone per level.
            if (GameTask != null)
            {
                GameTask.TasksDone = 0;
                GameTask.SaveIntoDatabase();
            }

            DBCharacter.PlayedTimeSinceLevel = 0;

            // save player to database
            SaveIntoDatabase();
        }

        /// <summary>
        /// Re-evaluates quest indicators for NPCs currently visible to this player.
        /// Quest completion can make a prerequisite-gated offer available without a
        /// level-up or NPC respawn, so the client needs an explicit repaint.
        /// </summary>
        public void RefreshQuestIndicators(bool includeNone = true)
        {
            foreach (GameNPC npc in GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                eQuestIndicator indicator = npc.GetQuestIndicator(this);
                if (!includeNone && indicator == eQuestIndicator.None)
                    continue;

                Out.SendNPCsQuestEffect(npc, indicator);
            }
        }

        protected virtual string GetExperienceSourceDataForTimeXLevel()
        {
            return "{}";
        }

        protected virtual long GetDownlevelExperienceForTimeXLevel()
        {
            return 0;
        }

        /// <summary>
        /// Called when this player reaches second stage of the current level
        /// </summary>
        public virtual void OnLevelSecondStage()
        {
            IsLevelSecondStage = true;

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.SecondStage", Level), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            // spec points
            int specpoints = CharacterClass.SpecPointsMultiplier * Level / 20;
            if (specpoints > 0)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnLevelUp.YouGetSpec", specpoints), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            //death penalty reset on mini-ding
            DeathCount = 0;

            if (Group != null)
            {
                Group.UpdateGroupWindow();
            }
            // Send skills before the player update so client quickbar indices stay aligned.
            Out.SendUpdatePlayerSkills(true);
            Out.SendUpdatePlayer(); // Update player level
            Out.SendCharStatsUpdate(); // Update Stats and MaxHitpoints
            Out.SendUpdatePoints();
            // save player to database
            SaveIntoDatabase();

            Out.SendLevelUpSound(); // level animation
            if (ObjectState == eObjectState.Active)
            {
                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (player == null) continue;
                    player.Out.SendEmoteAnimation(this, eEmote.LvlUp);
                }
            }
        }

        /// <summary>
        /// Calculate the Autotrain points.
        /// </summary>
        /// <param name="spec">Specialization</param>
        /// <param name="mode">various AT related calculations (amount of points, level of AT...)</param>
        public virtual int GetAutoTrainPoints(Specialization spec, int Mode)
        {
            int max_autotrain = Level / 4;
            if (max_autotrain == 0) max_autotrain = 1;

            foreach (string autotrainKey in CharacterClass.GetAutotrainableSkills())
            {
                if (autotrainKey == spec.KeyName)
                {
                    switch (Mode)
                    {
                        case 0:// return sum of all AT points in the spec
                        {
                            int pts_to_refund = Math.Min(max_autotrain, spec.Level);
                            return ((pts_to_refund * (pts_to_refund + 1) - 2) / 2);
                        }
                        case 1: // return max AT level + message
                        {
                            if (Level % 4 == 0)
                                if (spec.Level >= max_autotrain)
                                    return max_autotrain;
                                else
                                    Out.SendDialogBox(eDialogCode.SimpleWarning, 0, 0, 0, 0, eDialogType.Ok, true, LanguageMgr.GetTranslation(Client.Account.Language, "PlayerClass.OnLevelUp.Autotrain", spec.Name, max_autotrain));
                            return 0;
                        }
                        case 2: // return next free points due to AT change on levelup
                        {
                            if (spec.Level < max_autotrain)
                                return (spec.Level + 1);
                            else
                                return 0;
                        }
                        case 3: // return sum of all free AT points
                        {
                            if (spec.Level < max_autotrain)
                                return (((max_autotrain * (max_autotrain + 1) - 2) / 2) - ((spec.Level * (spec.Level + 1) - 2) / 2));
                            else
                                return ((max_autotrain * (max_autotrain + 1) - 2) / 2);
                        }
                        case 4: // spec is autotrainable
                        {
                            return 1;
                        }
                    }
                }
            }
            return 0;
        }
        #endregion

        #region Combat

        public override bool BenefitsFromRelics => true;
        public override double DualWieldDefensePenetrationFactor => 0.5;
        public override double TwoHandedDefensePenetrationFactor => 0.5;

        /// <summary>
        /// Gets/Sets safety flag
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual bool SafetyFlag
        {
            get { return DBCharacter != null ? DBCharacter.SafetyFlag : false; }
            set { if (DBCharacter != null) DBCharacter.SafetyFlag = value; }
        }

        /// <summary>
        /// Sets/gets the living's cloak hood state
        /// (delegate to PlayerCharacter)
        /// </summary>
        public override bool IsCloakHoodUp
        {
            get { return DBCharacter != null ? DBCharacter.IsCloakHoodUp : base.IsCloakHoodUp; }
            set
            {
                //base.IsCloakHoodUp = value; // only needed if some special code will be added in base-property in future
                DBCharacter.IsCloakHoodUp = value;

                Out.SendInventoryItemsUpdate(null);
                BroadcastEquipmentUpdate();

                if (value)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.IsCloakHoodUp.NowWear"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.IsCloakHoodUp.NoLongerWear"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        /// <summary>
        /// Sets/gets the living's cloak visible state
        /// (delegate to PlayerCharacter)
        /// </summary>
        public override bool IsCloakInvisible
        {
            get
            {
                return DBCharacter != null ? DBCharacter.IsCloakInvisible : base.IsCloakInvisible;
            }
            set
            {
                DBCharacter.IsCloakInvisible = value;

                Out.SendInventoryItemsUpdate(null);
                BroadcastEquipmentUpdate();

                if (value)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.IsCloakInvisible.Invisible"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.IsCloakInvisible.Visible"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        /// <summary>
        /// Sets/gets the living's helm visible state
        /// (delegate to PlayerCharacter)
        /// </summary>
        public override bool IsHelmInvisible
        {
            get
            {
                return DBCharacter != null ? DBCharacter.IsHelmInvisible : base.IsHelmInvisible;
            }
            set
            {
                DBCharacter.IsHelmInvisible = value;

                Out.SendInventoryItemsUpdate(null);
                BroadcastEquipmentUpdate();

                if (value)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.IsHelmInvisible.Invisible"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.IsHelmInvisible.Visible"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        /// <summary>
        /// Gets or sets the players SpellQueue option
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual bool SpellQueue
        {
            get { return DBCharacter != null ? DBCharacter.SpellQueue : false; }
            set { if (DBCharacter != null) DBCharacter.SpellQueue = value; }
        }

        /// <summary>
        /// Switches the active weapon to another one
        /// </summary>
        /// <param name="slot">the new eActiveWeaponSlot</param>
        public override void SwitchWeapon(eActiveWeaponSlot slot)
        {
            if (attackComponent.AttackState)
                attackComponent.StopAttack();

            if (effectListComponent.ContainsEffectForEffectType(eEffect.Volley))
            {
                AtlasOF_VolleyECSEffect volley = EffectListService.GetEffectOnTarget(this, eEffect.Volley) as AtlasOF_VolleyECSEffect;
                volley?.OnPlayerSwitchedWeapon();
            }

            if (CurrentSpellHandler != null)
            {
                // [BT] Hybrid ranged shots use a cast bar the same way a spell does, but they're the player's
                // draw, not a spell in the traditional sense - "your shot is cancelled" matches what switching
                // weapons mid-draw says in the traditional system, instead of the generic spell-cancel message.
                string cancelMessageKey = CurrentSpellHandler is HybridRangedShotSpellHandler
                    ? "GamePlayer.SwitchWeapon.ShotCancelled"
                    : "GamePlayer.SwitchWeapon.SpellCancelled";
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, cancelMessageKey), eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                StopCurrentSpellcast();
            }

            foreach (Spell spell in ActivePulseSpells.Values)
            {
                if (spell.InstrumentRequirement != 0)
                {
                    ECSPulseEffect effect = EffectListService.GetPulseEffectOnTarget(this, spell);

                    if (effect != null)
                    {
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.SwitchWeapon.SpellCancelled"), eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                        effect.End();
                    }
                }
            }

            DbInventoryItem rightHandItem = Inventory.GetItem(eInventorySlot.RightHandWeapon);
            DbInventoryItem leftHandItem = Inventory.GetItem(eInventorySlot.LeftHandWeapon);
            DbInventoryItem twoHandItem = Inventory.GetItem(eInventorySlot.TwoHandWeapon);
            DbInventoryItem distanceItem = Inventory.GetItem(eInventorySlot.DistanceWeapon);

            int mask = VisibleActiveWeaponSlots;
            bool wasRightActive = (mask & 0x0F) == 0;
            bool wasLeftActive  = (mask & 0xF0) == 0x10;
            bool wasTwoHandActive = (mask & 0x0F) == 2;
            bool wasDistanceActive = (mask & 0x0F) == 3;

            base.SwitchWeapon(slot);

            mask = VisibleActiveWeaponSlots;
            bool isRightActive = (mask & 0x0F) == 0;
            bool isLeftActive  = (mask & 0xF0) == 0x10;
            bool isTwoHandActive = (mask & 0x0F) == 2;
            bool isDistanceActive = (mask & 0x0F) == 3;

            if (rightHandItem != null)
            {
                if (wasRightActive && !isRightActive)
                    OnItemUnequipped(rightHandItem, (eInventorySlot) rightHandItem.SlotPosition);
                else if (!wasRightActive && isRightActive)
                    OnItemEquipped(rightHandItem, (eInventorySlot) rightHandItem.SlotPosition);
            }

            if (leftHandItem != null)
            {
                if (wasLeftActive && !isLeftActive)
                    OnItemUnequipped(leftHandItem, (eInventorySlot) leftHandItem.SlotPosition);
                else if (!wasLeftActive && isLeftActive)
                    OnItemEquipped(leftHandItem, (eInventorySlot) leftHandItem.SlotPosition);
            }

            if (twoHandItem != null)
            {
                if (wasTwoHandActive && !isTwoHandActive)
                    OnItemUnequipped(twoHandItem, (eInventorySlot) twoHandItem.SlotPosition);
                else if (!wasTwoHandActive && isTwoHandActive)
                    OnItemEquipped(twoHandItem, (eInventorySlot )twoHandItem.SlotPosition);
            }

            if (distanceItem != null)
            {
                if (wasDistanceActive && !isDistanceActive)
                    OnItemUnequipped(distanceItem, (eInventorySlot) distanceItem.SlotPosition);
                else if (!wasDistanceActive && isDistanceActive)
                    OnItemEquipped(distanceItem, (eInventorySlot) distanceItem.SlotPosition);
            }

            if (ObjectState is eObjectState.Active)
                Out.SendInventorySlotsUpdate(null);
        }

        /// <summary>
        /// Switches the active quiver slot to another one
        /// </summary>
        public virtual void SwitchQuiver(eActiveQuiverSlot slot, bool forced)
        {
            eActiveQuiverSlot currentActiveQuiverSlot = rangeAttackComponent.ActiveQuiverSlot;

            if (slot is not eActiveQuiverSlot.None)
            {
                eInventorySlot updatedSlot = eInventorySlot.Invalid;

                if ((slot & eActiveQuiverSlot.Fourth) > 0)
                    updatedSlot = eInventorySlot.FourthQuiver;
                else if ((slot & eActiveQuiverSlot.Third) > 0)
                    updatedSlot = eInventorySlot.ThirdQuiver;
                else if ((slot & eActiveQuiverSlot.Second) > 0)
                    updatedSlot = eInventorySlot.SecondQuiver;
                else if ((slot & eActiveQuiverSlot.First) > 0)
                    updatedSlot = eInventorySlot.FirstQuiver;

                if (Inventory.GetItem(updatedSlot) != null && (rangeAttackComponent.ActiveQuiverSlot != slot || forced))
                {
                    if (currentActiveQuiverSlot != slot)
                    {
                        rangeAttackComponent.ActiveQuiverSlot = slot;
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.SwitchQuiver.ShootWith", Inventory.GetItem(updatedSlot).GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
                else if (currentActiveQuiverSlot != slot)
                {
                    rangeAttackComponent.ActiveQuiverSlot = eActiveQuiverSlot.None;
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.SwitchQuiver.NoMoreAmmo"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                Out.SendInventorySlotsUpdate([updatedSlot]);
            }
            else
            {
                if (Inventory.GetItem(eInventorySlot.FirstQuiver) != null)
                    SwitchQuiver(eActiveQuiverSlot.First, true);
                else if (Inventory.GetItem(eInventorySlot.SecondQuiver) != null)
                    SwitchQuiver(eActiveQuiverSlot.Second, true);
                else if (Inventory.GetItem(eInventorySlot.ThirdQuiver) != null)
                    SwitchQuiver(eActiveQuiverSlot.Third, true);
                else if (Inventory.GetItem(eInventorySlot.FourthQuiver) != null)
                    SwitchQuiver(eActiveQuiverSlot.Fourth, true);
                else if (currentActiveQuiverSlot != slot)
                {
                    rangeAttackComponent.ActiveQuiverSlot = eActiveQuiverSlot.None;
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.SwitchQuiver.NotUseQuiver"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    Out.SendInventorySlotsUpdate(null);
                }
            }
        }

        public override void OnAttackEnemy(AttackData ad)
        {
            LastPlayerActivityTime = GameLoop.GameLoopTime;
            base.OnAttackEnemy(ad);
        }

        /// <summary>
        /// This method is called at the end of the attack sequence to
        /// notify objects if they have been attacked/hit by an attack
        /// </summary>
        /// <param name="ad">information about the attack</param>
        public override void OnAttackedByEnemy(AttackData ad)
        {
            if (IsOnHorse && ad.IsHit)
                IsOnHorse = false;

            base.OnAttackedByEnemy(ad);

            if (ControlledBrain != null && ControlledBrain is ControlledMobBrain brain)
                brain.OnOwnerAttacked(ad);

            switch (ad.AttackResult)
            {
                // is done in game living because of guard
                //case eAttackResult.Blocked : Out.SendMessage(ad.Attacker.GetName(0, true) + " attacks you and you block the blow!", eChatType.CT_Action, eChatLoc.CL_SystemWindow); break;
                case eAttackResult.Blocked:
                    if (this is BTPlayer defenderBtPlayer0)
                    {
                        defenderBtPlayer0.WebSocket?.SendFloatingUiEvent(DOL.GS.API.Realtime.FloatingUiEventType.YouBlocked);
                    }
                    break;
                case eAttackResult.Parried:
                    if (ad.Attacker is GameNPC)
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Parry", ad.Attacker.GetName(0, true, Client.Account.Language, (ad.Attacker as GameNPC))) + " (" + /*GetParryChance()*/ad.ParryChance.ToString("0.0") + "%)", eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                    else
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Parry", ad.Attacker.GetName(0, true)) + " (" + /*GetParryChance()*/ad.ParryChance.ToString("0.0") + "%)", eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                    if (this is BTPlayer defenderBtPlayer)
                    {
                        defenderBtPlayer.WebSocket?.SendFloatingUiEvent(DOL.GS.API.Realtime.FloatingUiEventType.YouParried);
                    }
                    break;
                case eAttackResult.Evaded:
                    if (ad.Attacker is GameNPC)
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Evade", ad.Attacker.GetName(0, true, Client.Account.Language, (ad.Attacker as GameNPC))) + " (" + /*GetEvadeChance()*/ad.EvadeChance.ToString("0.0") + "%)", eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                    else
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Evade", ad.Attacker.GetName(0, true)) + " (" + /*GetEvadeChance()*/ad.EvadeChance.ToString("0.0") + "%)", eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                    if (this is BTPlayer defenderBtPlayer2)
                    {
                        defenderBtPlayer2.WebSocket?.SendFloatingUiEvent(DOL.GS.API.Realtime.FloatingUiEventType.YouEvaded);
                    }
                    break;
                case eAttackResult.Fumbled:
                    if (ad.Attacker is GameNPC)
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Fumbled", ad.Attacker.GetName(0, true, Client.Account.Language, (ad.Attacker as GameNPC))), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                    else
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Fumbled", ad.Attacker.GetName(0, true)), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                    if (this is BTPlayer defenderBtPlayer3)
                    {
                        defenderBtPlayer3.WebSocket?.SendFloatingUiEvent(DOL.GS.API.Realtime.FloatingUiEventType.Fumbled);
                    }
                    break;
                case eAttackResult.Missed:
                    if (ad.AttackType == AttackData.eAttackType.Spell)
                        break;
                    if (ad.Attacker is GameNPC)
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Missed", ad.Attacker.GetName(0, true, Client.Account.Language, (ad.Attacker as GameNPC))) + " (" + Math.Min(ad.MissChance, 100).ToString("0.0") + "%)", eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                    else
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Missed", ad.Attacker.GetName(0, true)), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                    if (this is BTPlayer defenderBtPlayer4)
                    {
                        defenderBtPlayer4.WebSocket?.SendFloatingUiEvent(DOL.GS.API.Realtime.FloatingUiEventType.Missed);
                    }
                    break;
                case eAttackResult.HitStyle:
                case eAttackResult.HitUnstyled:
                {
                    // If attacked by a non-damaging spell, we should not show damage numbers.
                    // We need to check the damage on the spell here, not in the AD, since this could in theory be a damaging spell that had its damage modified to 0.
                    if (ad.AttackType is AttackData.eAttackType.Spell && ad.SpellHandler?.Spell?.Damage == 0)
                        break;

                    string hitLocName = null;
                    switch (ad.ArmorHitLocation)
                    {
                        //GamePlayer.Attack.Location.Feet:	feet
                        // LanguageMgr.GetTranslation(Client.Account.Language, "", ad.Attacker.GetName(0, true))
                        case eArmorSlot.TORSO: hitLocName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Location.Torso"); break;
                        case eArmorSlot.ARMS: hitLocName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Location.Arm"); break;
                        case eArmorSlot.HEAD: hitLocName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Location.Head"); break;
                        case eArmorSlot.LEGS: hitLocName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Location.Leg"); break;
                        case eArmorSlot.HAND: hitLocName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Location.Hand"); break;
                        case eArmorSlot.FEET: hitLocName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.Location.Foot"); break;
                    }
                    string modmessage = string.Empty;
                    if (ad.Attacker is GamePlayer == false) // if attacked by player, don't show resists (?)
                    {
                        if (ad.Modifier > 0) modmessage = " (+" + ad.Modifier + ")";
                        if (ad.Modifier < 0) modmessage = " (" + ad.Modifier + ")";
                    }

                    if (ad.Attacker is GameNPC)
                    {
                        if (hitLocName != null)
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.HitsYour",
                                ad.Attacker.GetName(0, true, Client.Account.Language, (ad.Attacker as GameNPC)), hitLocName, ad.Damage, modmessage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
                        else
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.HitsYou",
                                ad.Attacker.IsAlive ? ad.Attacker.GetName(0, true, Client.Account.Language, (ad.Attacker as GameNPC)) : "A dead enemy", ad.Damage, modmessage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);

                        if (ad.CriticalDamage > 0)
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.HitsYouCritical",
                                ad.Attacker.GetName(0, true, Client.Account.Language, (ad.Attacker as GameNPC)), ad.CriticalDamage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        if (hitLocName != null)
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.HitsYour", ad.Attacker.GetName(0, true), hitLocName, ad.Damage, modmessage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
                        else
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.HitsYou", ad.Attacker.IsAlive ? ad.Attacker.GetName(0, true) : "A dead enemy", ad.Damage, modmessage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);

                        if (ad.CriticalDamage > 0)
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.HitsYouCritical", ad.Attacker.GetName(0, true), ad.CriticalDamage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
                    }

                    break;
                }
            }

            // vampiir
            if (CharacterClass is PlayerClass.ClassVampiir)
            {
                GameSpellEffect removeEffect = SpellHandler.FindEffectOnTarget(this, "VampiirSpeedEnhancement");
                if (removeEffect != null)
                    removeEffect.Cancel(false);
            }

            if (IsCrafting)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.InterruptedCrafting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                //CraftTimer.Stop();
                craftComponent.StopCraft();
                CraftTimer = null;
                Out.SendCloseTimerWindow();
            }

            if (IsSalvagingOrRepairing)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.InterruptedCrafting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                ECSGameTimer craftTimer = CraftTimer;
                EnhanceComplete.TryCancelScheduledEnhancement(this);
                if (craftTimer != null && ReferenceEquals(CraftTimer, craftTimer))
                {
                    craftTimer.Stop();
                    CraftTimer = null;
                }
                Out.SendCloseTimerWindow();
            }
        }

        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            // Apply at damage intake so direct damage and DoT ticks are protected too.
            // Controlling a ram alone does not grant protection: the player must occupy a seat.
            if (IsAlive && Steed is GameSiegeRam ram
                && ram.ObjectState == eObjectState.Active && ram.IsAlive
                && ram.RiderArrayLocation(this) >= 0)
            {
                int reductionPercent = ram.PassengerProtectionPercent;

                if (reductionPercent > 0)
                {
                    int remainingPercent = 100 - reductionPercent;
                    int reducedDamage = damageAmount > 0 ? (int)((long)damageAmount * remainingPercent / 100) : damageAmount;
                    int reducedCritical = criticalAmount > 0 ? (int)((long)criticalAmount * remainingPercent / 100) : criticalAmount;
                    long absorbed = (long)damageAmount - reducedDamage + criticalAmount - reducedCritical;
                    damageAmount = reducedDamage;
                    criticalAmount = reducedCritical;

                    if (absorbed > 0)
                    {
                        if (source is GamePlayer attacker && attacker.IsAlive)
                            attacker.Out.SendMessage($"Your target is protected by a {ram.Name}! ({reductionPercent}% damage absorbed)",
                                eChatType.CT_Action, eChatLoc.CL_SystemWindow);

                        Out.SendMessage($"The {ram.Name} absorbs {absorbed} damage ({reductionPercent}%)!",
                            eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                    }
                }
            }

            if (Duel != null && !IsDuelPartner(source as GameLiving))
                Duel.Stop();

            if (GMPowers.GodModeEnabled)
            {
                // Combat messages are sent by OnAttackedByEnemy before this method is called.
                // Still publish the damage event for scripts and effects, but do not change health.
                Notify(GameObjectEvent.TakeDamage, this, new TakeDamageEventArgs(source, damageType, damageAmount, criticalAmount));
            }
            else
                base.TakeDamage(source, damageType, damageAmount, criticalAmount);

            if (HasAbility(Abilities.DefensiveCombatPowerRegeneration))
                Mana += (int)((damageAmount + criticalAmount) * 0.25);
        }

        public override int MeleeAttackRange
        {
            get
            {
                int range = 128;

                if (TargetObject is GameKeepComponent)
                    range += 150;
                else
                {
                    if (TargetObject is GameLiving target && target.IsMoving)
                        range += 32;

                    if (IsMoving)
                        range += 32;
                }

                return range;
            }
        }

        private static readonly Dictionary<eArmorSlot, int> _armorHitLocationChances = new()
        {
            { eArmorSlot.TORSO, 40 },
            { eArmorSlot.LEGS, 25 },
            { eArmorSlot.ARMS, 15 },
            { eArmorSlot.HEAD, 10 },
            { eArmorSlot.FEET, 5 },
            { eArmorSlot.HAND, 5 },
        };

        /// <summary>
        /// Gets the effective AF of this living.  This is used for the overall AF display
        /// on the character but not used in any damage equations.
        /// </summary>
        public override int EffectiveOverallAF
        {
            get
            {
                double armorLevel = 0;
                double armorAbsorb = 0;

                foreach (DbInventoryItem item in Inventory.VisibleItems)
                {
                    if (!GlobalConstants.IsArmor(item.Object_Type))
                        continue;

                    eArmorSlot armorSlot = item.Item_Type switch
                    {
                        Slot.TORSO => eArmorSlot.TORSO,
                        Slot.LEGS => eArmorSlot.LEGS,
                        Slot.ARMS => eArmorSlot.ARMS,
                        Slot.HELM => eArmorSlot.HEAD,
                        Slot.HANDS => eArmorSlot.HAND,
                        Slot.FEET => eArmorSlot.FEET,
                        _ => eArmorSlot.NOTSET,
                    };

                    if (!_armorHitLocationChances.TryGetValue(armorSlot, out int hitChancePercent) || hitChancePercent <= 0)
                        continue;

                    eObjectType armorType = (eObjectType) item.Object_Type;
                    _ = GetArmorFactorCap(armorType, out int itemArmorFactorCap);
                    double effectiveAF = Math.Min(item.DPS_AF, itemArmorFactorCap) * item.Quality * 0.01 * item.ConditionPercent * 0.01;
                    double useableItemLevel = effectiveAF * 0.5;
                    double itemAbsorb = item.SPD_ABS * 0.01;

                    armorLevel += useableItemLevel * hitChancePercent * 0.01;
                    armorAbsorb += itemAbsorb * hitChancePercent * 0.01;
                }

                double eaf = 10 * armorLevel * (1 + armorAbsorb);
                // Base buff before cap. Shouldn't this be applied on a per armor piece basis?
                eaf += BaseBuffBonusCategory[eProperty.ArmorFactor];
                eaf = Math.Min(eaf, GetDisplayedArmorFactorCap(this));
                eaf += GetModified(eProperty.ArmorFactor);
                return (int) eaf;

                static int GetDisplayedArmorFactorCap(GamePlayer player)
                {
                    int bestLevel = -1;
                    bestLevel = Math.Max(bestLevel, player.GetAbilityLevel(Abilities.AlbArmor));
                    bestLevel = Math.Max(bestLevel, player.GetAbilityLevel(Abilities.HibArmor));
                    bestLevel = Math.Max(bestLevel, player.GetAbilityLevel(Abilities.MidArmor));

                    int abs = bestLevel switch
                    {
                        ArmorLevel.Leather => GetArmorTypeAbsorbPercent(eObjectType.Leather),
                        ArmorLevel.Studded => GetArmorTypeAbsorbPercent(eObjectType.Studded),
                        ArmorLevel.Chain => GetArmorTypeAbsorbPercent(eObjectType.Chain),
                        ArmorLevel.Plate => GetArmorTypeAbsorbPercent(eObjectType.Plate),
                        _ => 0
                    };

                    int playerLevel = player.LevelToUse;

                    if (player.RealmLevel > 39)
                        playerLevel++;

                    return (int) (10 * playerLevel * (1 + abs * 0.01));
                }

                static int GetArmorTypeAbsorbPercent(eObjectType armorType)
                {
                    return armorType switch
                    {
                        eObjectType.Cloth => 0,
                        eObjectType.Leather => 10,
                        eObjectType.Studded or eObjectType.Reinforced => 19,
                        eObjectType.Chain or eObjectType.Scale => 27,
                        eObjectType.Plate => 34,
                        _ => 0,
                    };
                }
            }
        }

        public virtual eArmorSlot CalculateArmorHitLocation(AttackData ad)
        {
            if (ad.Style != null)
            {
                if (ad.Style.ArmorHitLocation is not eArmorSlot.NOTSET)
                    return ad.Style.ArmorHitLocation;
            }

            int roll = Util.Random(1, 100);
            int cumulative = 0;

            foreach (var pair in _armorHitLocationChances)
            {
                cumulative += pair.Value;

                if (roll <= cumulative)
                    return pair.Key;
            }

            return eArmorSlot.FEET;
        }

        public override int WeaponSpecLevel(eObjectType objectType, int slotPosition)
        {
            // Use axe spec if left hand axe is not in the left hand slot.
            if (objectType is eObjectType.LeftAxe && slotPosition is not Slot.LEFTHAND)
                return GameServer.ServerRules.GetObjectSpecLevel(this, eObjectType.Axe);

            // Use left axe spec if axe is in the left hand slot.
            if (slotPosition is Slot.LEFTHAND && objectType is eObjectType.Axe)
                return GameServer.ServerRules.GetObjectSpecLevel(this, eObjectType.LeftAxe);

            return GameServer.ServerRules.GetObjectSpecLevel(this, objectType);
        }

        /// <summary>
        /// determines current weaponspeclevel
        /// </summary>
        public override int WeaponSpecLevel(DbInventoryItem weapon)
        {

            if (weapon == null)
                return 0;

            /*
            if (Bolstered)
            {
                int baseSpecLevel = WeaponSpecLevel((eObjectType)weapon.Object_Type, weapon.SlotPosition);
                double div = (double)baseSpecLevel / Level;
                return (int)Math.Round(div * BolsterLevel);
            }
            */
            return WeaponSpecLevel((eObjectType) weapon.Object_Type, weapon.SlotPosition);
        }

        /// <summary>
        /// determines current weaponspeclevel
        /// </summary>
        public int WeaponBaseSpecLevel(eObjectType objectType, int slotPosition)
        {
            // Use axe spec if left hand axe is not in the left hand slot.
            if (objectType is eObjectType.LeftAxe && slotPosition is not Slot.LEFTHAND)
                return GameServer.ServerRules.GetObjectBaseSpecLevel(this, eObjectType.Axe);

            // Use left axe spec if axe is in the left hand slot.
            if (slotPosition is Slot.LEFTHAND && objectType is eObjectType.Axe)
                return GameServer.ServerRules.GetObjectBaseSpecLevel(this, eObjectType.LeftAxe);

            return GameServer.ServerRules.GetObjectBaseSpecLevel(this, objectType);
        }

        public int WeaponBaseSpecLevel(DbInventoryItem weapon)
        {
            if (weapon == null)
                return 0;

            return WeaponBaseSpecLevel((eObjectType) weapon.Object_Type, weapon.SlotPosition);
        }

        public override int GetClassBaseWeaponSkill(DbInventoryItem weapon)
        {
            if (weapon == null)
                return 0;

            return (eInventorySlot) weapon.SlotPosition is eInventorySlot.DistanceWeapon ?
                CharacterClass.WeaponSkillRangedBase :
                CharacterClass.WeaponSkillBase;
        }

        public override double GetWeaponSkill(int weaponStat, int classBaseWeaponSkill)
        {
            double weaponSkill = LevelToUse * classBaseWeaponSkill * 0.005 * (1 + weaponStat * 0.005) * Effectiveness;
            return Math.Max(1, weaponSkill * GetModified(eProperty.WeaponSkill) * 0.01);
        }

        /// <summary>
        /// calculates weapon stat
        /// </summary>
        /// <param name="weapon"></param>
        /// <returns></returns>
        public override int GetWeaponStat(DbInventoryItem weapon)
        {
            if (HasAbility(typeof(BlackthornOF_AgileStrikes)))
                return (GetModified(eProperty.Strength) + GetModified(eProperty.Dexterity)) >> 1; // BT
            
            if (weapon != null)
            {
                switch ((eObjectType)weapon.Object_Type)
                {
                    // DEX modifier
                    case eObjectType.Staff:
                    case eObjectType.Fired:
                    case eObjectType.Longbow:             
                    case eObjectType.Crossbow:
                    case eObjectType.CompositeBow:
                    case eObjectType.RecurveBow:
                    case eObjectType.Thrown:
                    case eObjectType.Shield:
                        return GetModified(eProperty.Dexterity);

                    // STR+DEX modifier
                    case eObjectType.ThrustWeapon:
                    case eObjectType.Piercing:
                    case eObjectType.Spear:
                    case eObjectType.Flexible:
                    case eObjectType.HandToHand:
                        return (GetModified(eProperty.Strength) + GetModified(eProperty.Dexterity)) >> 1;
                }
            }
            // STR modifier for others
            return GetModified(eProperty.Strength);
        }

        public int GetArmorFactorCap(eObjectType type, out int itemArmorFactorCap)
        {
            int modifiedCharacterLevel = LevelToUse;

            if (RealmLevel > 39)
                modifiedCharacterLevel++;

            // Returns two caps:
            // * One for player AF, which is twice the modified character level and is meant to be applied after base AF buffs.
            // * One for the item AF, which depends on the armor type and is meant to be applied first.
            int playerArmorFactorCap = modifiedCharacterLevel * 2;
            itemArmorFactorCap = type is eObjectType.Cloth ? modifiedCharacterLevel : playerArmorFactorCap;
            return playerArmorFactorCap;
        }

        /// <summary>
        /// calculate item armor factor influenced by quality, con and duration
        /// </summary>
        public override double GetArmorAF(eArmorSlot slot)
        {
            if (slot is eArmorSlot.NOTSET)
                return 0;

            DbInventoryItem item = Inventory.GetItem((eInventorySlot) slot);

            if (item == null)
                return 0;

            // [BT] Modify item AF with bolster before use.
            int itemAf = item.DPS_AF;
            if (Bolstered)
            {
                if (item.Object_Type == (int)eObjectType.Cloth)
                {
                    itemAf = LevelToUse;
                } else
                {
                    itemAf = LevelToUse * 2;
                }
            }

            int characterLevel = LevelToUse;

            if (RealmLevel > 39)
                characterLevel++;

            //commented out 30th nov 2025, OD merge stuff, this might not play well with bolster. We'll see
            //int armorFactorCap = characterLevel * 2;
            //double armorFactor = Math.Min(itemAf, (eObjectType) item.Object_Type is eObjectType.Cloth ? characterLevel : armorFactorCap);
            int armorFactorCap = GetArmorFactorCap((eObjectType) item.Object_Type, out int itemArmorFactorCap);
            double armorFactor = Math.Min(itemAf, itemArmorFactorCap); // Cap item AF first.
            armorFactor += BaseBuffBonusCategory[eProperty.ArmorFactor] / 5.0; // Base AF buffs need to be applied manually for players.
            armorFactor *= item.Quality * 0.01 * item.ConditionPercent * 0.01; // Apply condition and quality before the second cap. Maybe incorrect, but it makes base AF buffs a little more useful.
            armorFactor = Math.Min(armorFactor, armorFactorCap);
            armorFactor += GetModified(eProperty.ArmorFactor) / 5.0; // Don't call base here.

            /*GameSpellEffect effect = SpellHandler.FindEffectOnTarget(this, typeof(VampiirArmorDebuff));
            if (effect != null && slot == (effect.SpellHandler as VampiirArmorDebuff).Slot)
                armorFactor -= (int) (effect.SpellHandler as VampiirArmorDebuff).Spell.Value;*/

            return Math.Max(0, armorFactor);
        }

        /// <summary>
        /// Calculates armor absorb level
        /// </summary>
        public override double GetArmorAbsorb(eArmorSlot slot)
        {
            if (slot is eArmorSlot.NOTSET)
                return 0;

            DbInventoryItem item = Inventory.GetItem((eInventorySlot)slot);

            if (item == null)
                return 0;

            // Debuffs can't lower absorb below 0%: https://darkageofcamelot.com/article/friday-grab-bag-08302019
            // ABS debuffs can either be multiplicative (if appended with a minus sign) or flat. In 1.65, all debuffs are believed to be multiplicative.
            double absorb = item.SPD_ABS * 0.01 * (1 + GetModified(eProperty.ArmorAbsorption) * 0.01);
            return Math.Clamp(absorb, 0, 1);
        }

        public int GetDisplayedWeaponSkill()
        {
            DbInventoryItem weapon = ActiveWeapon;

            if (weapon == null)
                return 0;

            int trainedSpec = WeaponBaseSpecLevel(weapon);
            int itemBonus = 0;
            int weaponSpec = 0;

            if (trainedSpec > 0)
            {
                string specName = SkillBase.ObjectTypeToSpec((eObjectType) weapon.Object_Type);

                if (specName != null)
                    itemBonus = GetModifiedFromItems(SkillBase.SpecToSkill(specName));

                int realmBonus = RealmLevel / 10;
                weaponSpec = itemBonus + realmBonus + trainedSpec;
            }

            int baseWeaponSkill = (eInventorySlot) weapon.SlotPosition is eInventorySlot.DistanceWeapon ? CharacterClass.WeaponSkillRangedBase : CharacterClass.WeaponSkillBase;
            int stat = GetWeaponStat(weapon) & ~1; // Live rounds down to the closest even number on both Str and Dex, then on the result. It also adds a penalty when a stat is <50.
            int damageTable = LevelToUse * baseWeaponSkill / 20;

            double damageWithBonus = Math.Floor(damageTable * (200 + itemBonus) / 500.0);
            double damageWithStat = Math.Floor(damageWithBonus * (100 + (stat - 50) / 2.0) / 100.0);
            double damageWithSpec = Math.Floor(damageWithStat * (100 + weaponSpec) / 100.0);
            return (int) Math.Floor(damageWithSpec * GetModified(eProperty.WeaponSkill) * 0.01);
        }

        /// <summary>
        /// Gets the weapondamage of currently used weapon
        /// Used to display weapon damage in stats, 16.5dps = 1650
        /// </summary>
        /// <param name="weapon">the weapon used for attack</param>
        public override double WeaponDamage(DbInventoryItem weapon)
        {
            if (weapon == null)
                return 0;

            return WeaponDamageWithoutQualityAndCondition(weapon) * attackComponent.GetWeaponQualityConditionModifier(weapon);
        }

        public double GetWeaponDpsCap()
        {
            double dpsCap = 1.2 + 0.3 * LevelToUse;

            if (RealmLevel > 39)
                dpsCap += 0.3;

            return dpsCap;
        }

        public double WeaponDamageWithoutQualityAndCondition(DbInventoryItem weapon)
        {
            if (weapon == null)
                return 0;
            // Apply dps cap before quality and condition.
            // http://www.classesofcamelot.com/faq.asp?mode=view&cat=10
            double weaponDps = weapon.DPS_AF * 0.1;
            if (Bolstered)
            {
                weaponDps = (12 + 3 * LevelToUse) * 0.1;
            }
            double dps = Math.Min(weaponDps, GetWeaponDpsCap());
            dps *= 1 + GetModified(eProperty.DPS) * 0.01;
            return dps;
        }

        public override bool CanCastWhileAttacking()
        {
            switch (CharacterClass)
            {
                case ClassVampiir:
                case ClassMaulerAlb:
                case ClassMaulerMid:
                case ClassMaulerHib:
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Stores the amount of realm points gained by other players on last death
        /// </summary>
        protected long m_lastDeathRealmPoints;

        /// <summary>
        /// Gets/sets the amount of realm points gained by other players on last death
        /// </summary>
        public long LastDeathRealmPoints
        {
            get { return m_lastDeathRealmPoints; }
            set { m_lastDeathRealmPoints = value; }
        }

        public override void AddXPGainer(GameLiving xpGainer, double damageAmount)
        {
            // In case a player is attacked by a player of the same realm (e.g. in a duel, due to a confusion spell, a bug, etc.).
            // This also means the amount of damage dealt by the xp gainer won't be taken into account when awarding XP, RPs, BPs.
            if (xpGainer.Realm == Realm)
                return;

            base.AddXPGainer(xpGainer, damageAmount);
        }

        private BTPlayer GetParticipationKiller(GameObject killer)
        {
            if (killer is BTPlayer player)
                return player;

            if (killer is GameNPC npc && npc.Brain is IControlledBrain brain && brain.GetLivingOwner() is BTPlayer owner)
                return owner;

            BTPlayer topPlayer = null;
            double topDamage = 0;
            double playerDamage = 0;
            double totalDamage = 0;

            lock (XpGainersLock)
            {
                foreach (var pair in XPGainers)
                {
                    totalDamage += pair.Value;

                    if (pair.Key is BTPlayer gainer)
                    {
                        playerDamage += pair.Value;

                        if (pair.Value > topDamage)
                        {
                            topPlayer = gainer;
                            topDamage = pair.Value;
                        }
                    }
                }
            }

            return playerDamage > totalDamage * 0.5 ? topPlayer : null;
        }

        /// <summary>
        /// Called when the player dies
        /// </summary>
        /// <param name="killer">the killer</param>
        private static bool HasRealClient(GamePlayer player, object _) => player.Client is not Commands.FakeClient;

        public override void ProcessDeath(GameObject killer, PerformanceMeasurer performanceMeasurer)
        {
            // Ambient trigger upon killing player
            if (killer is GameNPC)
                (killer as GameNPC).FireAmbientSentence(GameNPC.eAmbientTrigger.killing, killer as GameLiving);

            CharacterClass.Die(killer);

            bool killingBlowByEnemyRealm = killer != null && killer.Realm != eRealm.None && killer.Realm != Realm;

            TargetObject = null;
            UpdateWaterBreathState(eWaterBreath.None);
            if (IsOnHorse)
                IsOnHorse = false;

            // cancel task if active
            if (GameTask != null && GameTask.TaskActive)
                GameTask.ExpireTask();

            string playerMessage;
            string publicMessage;
            ushort messageDistance = WorldMgr.DEATH_MESSAGE_DISTANCE;
            m_releaseType = eReleaseType.Normal;

            string location = string.Empty;
            if (CurrentAreas.Count > 0 && (CurrentAreas[0] is Area.BindArea) == false)
                location = (CurrentAreas[0] as AbstractArea).Description;
            else
                location = CurrentZone.Description;

            if (killer == null)
            {
                if (killingBlowByEnemyRealm)
                {
                    playerMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.KilledLocation", GetName(0, true), location);
                    publicMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.KilledLocation", GetName(0, true), location);
                }
                else
                {
                    playerMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.Killed", GetName(0, true));
                    publicMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.Killed", GetName(0, true));
                }
            }
            else
            {
                if (IsDuelPartner(killer as GameLiving))
                {
                    m_releaseType = eReleaseType.Duel;
                    messageDistance = WorldMgr.YELL_DISTANCE;
                    playerMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.DuelDefeated", GetName(0, true), killer.GetName(1, false));
                    publicMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.DuelDefeated", GetName(0, true), killer.GetName(1, false));
                }
                else
                {
                    messageDistance = 0;
                    if (killingBlowByEnemyRealm)
                    {
                        playerMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.KilledByLocation", GetName(0, true), killer.GetName(1, false), location);
                        publicMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.KilledByLocation", GetName(0, true), killer.GetName(1, false), location);
                    }
                    else
                    {
                        playerMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.KilledBy", GetName(0, true), killer.GetName(1, false));
                        publicMessage = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.KilledBy", GetName(0, true), killer.GetName(1, false));
                    }
                }
            }

            if (HasPermanentDeathMode)
            {
                string deathMode = HCFlag ? "HC" : "PD";
                playerMessage = "[" + deathMode + " Lv" + Level + "] " + playerMessage;
                publicMessage = "[" + deathMode + " Lv" + Level + "] " + publicMessage;
            }

            Duel?.Stop();

            eChatType messageType;
            if (m_releaseType == eReleaseType.Duel)
                messageType = eChatType.CT_Emote;
            else if (killer == null)
            {
                messageType = eChatType.CT_OthersDeath;
            }
            else
            {
                switch ((eRealm)killer.Realm)
                {
                    case eRealm.Albion: messageType = eChatType.CT_KilledByAlb; break;
                    case eRealm.Midgard: messageType = eChatType.CT_KilledByMid; break;
                    case eRealm.Hibernia: messageType = eChatType.CT_KilledByHib; break;
                    default: messageType = eChatType.CT_OthersDeath; break; // killed by mob
                }
            }

            if (killer is GamePlayer && killer != this)
            {
                ((GamePlayer)killer).Out.SendMessage(LanguageMgr.GetTranslation(((GamePlayer)killer).Client.Account.Language, "GamePlayer.Die.YouKilled", GetName(0, false)), eChatType.CT_OthersDeath, eChatLoc.CL_SystemWindow);
                ((GamePlayer)killer).Out.SendMessage(playerMessage, messageType, eChatLoc.CL_SystemWindow);
            }

            if (killer != this && killer is not GameKeepGuard && ReleaseType != eReleaseType.Duel)
            {
                BTPlayer participationKiller = GetParticipationKiller(killer);

                if (participationKiller != null)
                {
                    if (CurrentZone is { ID: OldThidranki.ZoneId })
                        ThidrankiParticipationService.DiesToPlayer(this as BTPlayer);
                    else if (CurrentZone.IsRvR && !CurrentZone.IsBG)
                        FrontierParticipationService.DiesToPlayer(participationKiller, this as BTPlayer);
                }
            }

            // [BT]
            if (killer is GameKeepGuard)
            {
                if(killer.CurrentZone is {ID: OldThidranki.ZoneId})
                    ThidrankiParticipationService.DiesToGuard(this as BTPlayer);
                else if (CurrentZone.IsRvR && !CurrentZone.IsBG) 
                    FrontierParticipationService.DiesToGuard(this as BTPlayer); //register participation
            }

            bool frontierKillSpam = messageDistance == 0 && KillSpamSettingsService.IsFrontierKill(this, killer);
            List<GamePlayer> players;

            // Wide death notices go to players with a real client only. With 19,000 autobots each death built a
            // list of every player (a 150 KB array, 25 deaths a second) and queued the notice for thousands of
            // bots that cannot read it, pushing NPC dialogue they do read out of their recent messages.
            if (frontierKillSpam)
                players = ClientService.Instance.GetPlayers<object>(HasRealClient);
            else if (messageDistance == 0)
            {
                // Old Thidranki (OldThidranki.RegionId) is not included in GetPlayersInOldFrontiers, so handle it separately
                if (CurrentRegionID == OldThidranki.RegionId)
                    players = ClientService.Instance.GetPlayersOfRegion<object>(CurrentRegion, HasRealClient);
                else
                    players = ClientService.Instance.GetPlayersInOldFrontiers<object>((eRealm.None, HasRealClient, null));
            }
            else
                players = GetPlayersInRadius(messageDistance);

            foreach (GamePlayer player in players)
            {
                // The killer's direct messages above and the victim's own death message are never muted.
                if (frontierKillSpam && !KillSpamSettingsService.ShouldReceive(player, this))
                    continue;

                // on normal server type send messages only to the killer and dead players realm
                // check for gameplayer is needed because killers realm don't see deaths by guards
                if (
                    (player != killer) && (
                        (CurrentZone.ID == OldThidranki.ZoneId) // Show all death messages in Thidranki to all realms
                        || (killer != null && killer is GamePlayer && GameServer.ServerRules.IsSameRealm((GamePlayer)killer, player, true))
                        || (GameServer.ServerRules.IsSameRealm(this, player, true))
                        || (Properties.DEATH_MESSAGES_ALL_REALMS && (killer is GamePlayer || killer is GameKeepGuard))) //Only show Player/Guard kills if shown to all realms
                )
                    if (player == this)
                        player.Out.SendMessage(playerMessage, messageType, eChatLoc.CL_SystemWindow);
                    else player.Out.SendMessage(publicMessage, messageType, eChatLoc.CL_SystemWindow);
            }

            //Dead ppl. dismount ...
            if (Steed != null)
                DismountSteed(true);
            //Dead ppl. don't sit ...
            if (IsSitting)
            {
                IsSitting = false;
                UpdatePlayerStatus();
            }

            // then buffs drop messages
            base.ProcessDeath(killer);

            lock (_tradeLock)
            {
                if (m_releaseTimer != null)
                {
                    m_releaseTimer.Stop();
                    m_releaseTimer = null;
                }

                if (_quitTimer != null)
                {
                    _quitTimer.Stop();
                    _quitTimer = null;
                    movementComponent.UseSafePosition = false;
                }

                m_automaticRelease = m_releaseType == eReleaseType.Duel;
                m_releasePhase = 0;
                DeathTick = GameLoop.GameLoopTime; // we use realtime, because timer window is realtime

                if (HasPermanentDeathMode)
                    Out.SendTimerWindow(GetPermanentDeathModeName() + " Run Over", PERMANENT_DEATH_RELEASE_TIME);
                else
                    Out.SendTimerWindow(LanguageMgr.GetTranslation(Client.Account.Language, "System.ReleaseTimer"), (m_automaticRelease ? RELEASE_MINIMUM_WAIT : RELEASE_TIME));

                m_releaseTimer = new ECSGameTimer(this);
                m_releaseTimer.Callback = new ECSGameTimer.ECSTimerCallback(ReleaseTimerCallback);
                m_releaseTimer.Start(1000);

                if (HasPermanentDeathMode)
                {
                    Out.SendMessage("Your " + GetPermanentDeathModeName() + " run is over. Your spirit is being drawn back to the character creation hall.", eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);
                    if (HardcoreDeathResets)
                        Out.SendMessage("When the final moments pass, you will be returned to character selection and this character will begin again as a new level 1 character.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    else
                        Out.SendMessage("When the final moments pass, this fallen character will remain sealed and you will be returned to character selection.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.ReleaseToReturn"), eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);

                // clear target object so no more actions can used on this target, spells, styles, attacks...
                TargetObject = null;

                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (player == null) continue;
                    player.Out.SendPlayerDied(this, killer);
                }

                // first penalty is 5% of expforlevel, second penalty comes from release
                int xpLossPercent;
                if (Level < 40)
                {
                    xpLossPercent = MAX_LEVEL - Level;
                }
                else
                {
                    xpLossPercent = MAX_LEVEL - 40;
                }

                if (killingBlowByEnemyRealm || InCombatPvP || killer?.Realm == Realm)
                {
                    LastDeathPvP = true;

                    // count playerdeaths for statistics
                    m_dbCharacter.DeathsPvP++;
                    m_dbCharacter.CurrentWeekDeathsPvP++;
                    m_dbCharacter.CurrentMonthDeathsPvP++;


                    int conPenalty = 0;

                    switch (GameServer.Instance.Configuration.ServerType)
                    {
                        case EGameServerType.GST_Normal:
                        {
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.DeadRVR"), eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);
                            xpLossPercent = 0;
                            m_deathtype = eDeathType.RvR;
                            break;
                        }
                        case EGameServerType.GST_PvP:
                        {
                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.DeadRVR"), eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);
                            xpLossPercent = 0;
                            m_deathtype = eDeathType.PvP;

                            // Live PvP servers have 3 con loss on pvp death.
                            if (Properties.PVP_DEATH_CON_LOSS)
                            {
                                conPenalty = 3;
                                TempProperties.SetProperty(DEATH_CONSTITUTION_LOSS_PROPERTY, conPenalty);
                            }

                            break;
                        }
                    }
                }
                else
                {
                    if (Level >= Properties.PVE_EXP_LOSS_LEVEL)
                    {
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.LoseExperience"), eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);
                        // if this is the first death in level, you lose only half the penalty
                        switch (DeathCount)
                        {
                            case 0:
                                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.DeathN1"), eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);
                                xpLossPercent /= 3;
                                break;
                            case 1:
                                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Die.DeathN2"), eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);
                                xpLossPercent = xpLossPercent * 2 / 3;
                                break;
                        }

                        DeathCount++;
                        m_deathtype = eDeathType.PvE;
                        long xpLoss = (ExperienceForNextLevel - ExperienceForCurrentLevel) * xpLossPercent / 1000;
                        GainExperience(new(null, -xpLoss, 0, 0, 0, 0, 0, false, true, eXPSource.Other));
                        TempProperties.SetProperty(DEATH_EXP_LOSS_PROPERTY, xpLoss);
                    }

                    if (Level >= Properties.PVE_CON_LOSS_LEVEL)
                    {
                        int conLoss = DeathCount;
                        if (conLoss > 3)
                            conLoss = 3;
                        else if (conLoss < 1)
                            conLoss = 1;
                        TempProperties.SetProperty(DEATH_CONSTITUTION_LOSS_PROPERTY, conLoss);
                    }
                }
                GameEventMgr.AddHandler(this, GamePlayerEvent.Revive, new DOLEventHandler(OnRevive));
            }

            if (this.ControlledBrain != null)
                CommandNpcRelease(true);

            if (this.SiegeWeapon != null)
                SiegeWeapon.ReleaseControl();

            // sent after buffs drop
            // GamePlayer.Die.CorpseLies:		{0} just died. {1} corpse lies on the ground.
            Message.SystemToOthers2(this, eChatType.CT_OthersDeath, "GamePlayer.Die.CorpseLies", GetName(0, true), GetPronoun(this.Client, 1, true));

            if (m_releaseType == eReleaseType.Duel)
            {
                foreach (GamePlayer player in killer.GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
                {
                    if (player != killer)
                        // Message: {0} wins the duel!
                        player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.Duel.Die.KillerWinsDuel", killer.Name), eChatType.CT_Emote, eChatLoc.CL_SystemWindow);
                }
                // Message: {0} wins the duel!
                //Message.SystemToOthers(Client, LanguageMgr.GetTranslation(this, "GamePlayer.Duel.Die.KillerWinsDuel", killer.Name), eChatType.CT_Emote);
            }

            // deal out exp and realm points based on server rules
            // no other way to keep correct message order...
            GameServer.ServerRules.OnPlayerKilled(this, killer);

            // Track death for keep siege activity (exclude duels)
            if (m_releaseType != eReleaseType.Duel)
                KeepSiegeService.TrackPlayerDeath(this);

            // Permanent-death modes delete the character on any non-completed permanent death.
            if (HasPermanentDeathMode)
                HardCoreLogin.HandleDeath(this);

            if (m_releaseType != eReleaseType.Duel)
                DeathTime = PlayedTime;

            CancelAllConcentrationEffects();
            //effectListComponent.CancelAll();

            IsSwimming = false;

            lock (CombatSessionLock)
            {
                m_combatSessionParticipants.Clear();
            }
        }

        public override void EnemyKilled(GameLiving enemy, PerformanceMeasurer measure = null)
        {
            if (Group != null)
            {
                foreach (GamePlayer player in Group.GetPlayersInTheGroup())
                {
                    if (player == this)
                        continue;

                    if (enemy.attackComponent.AttackerTracker.ContainsAttacker(player))
                        continue;

                    if (IsWithinRadius(player, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                        Notify(GameLivingEvent.EnemyKilled, player, new EnemyKilledEventArgs(enemy));
                }
            }

            base.EnemyKilled(enemy, measure);
        }

        public override bool InCombatPvE => base.InCombatPvE || ControlledBrain?.Body.InCombatPvE == true;
        public override bool InCombatPvP => base.InCombatPvP || ControlledBrain?.Body.InCombatPvP == true;
        public override bool InCombat => base.InCombat || ControlledBrain?.Body.InCombat == true;

        #endregion

        #region Duel

        public GameDuel Duel { get; private set; }
        public GamePlayer DuelPartner => Duel?.GetPartnerOf(this);

        public void OnDuelStart(GameDuel duel)
        {
            Duel?.Stop();
            Duel = duel;
        }

        public void OnDuelStop()
        {
            if (Duel == null)
                return;

            Duel = null;
        }

        public bool IsDuelPartner(GameLiving living)
        {
            if (living == null)
                return false;

            GamePlayer partner = DuelPartner;

            if (partner == null)
                return false;

            if (living is GameNPC npc && npc.Brain is ControlledMobBrain brain)
                living = brain.GetPlayerOwner();

            return partner == living;
        }

        #endregion

        #region Spell cast

        /// <summary>
        /// Grey out some skills on client for specified duration
        /// </summary>
        /// <param name="skill">the skill to disable</param>
        /// <param name="duration">duration of disable in milliseconds</param>
        public override void DisableSkill(Skill skill, int duration, long timestamp = 0)
        {
            if ((ePrivLevel) Client.Account.PrivLevel >= ePrivLevel.GM)
                return;

            base.DisableSkill(skill, duration, timestamp);
            Out.SendDisableSkill([new(skill, duration)]);
        }

        /// <summary>
        /// Grey out collection of skills on client for specified duration
        /// </summary>
        /// <param name="skill">the skill to disable</param>
        /// <param name="duration">duration of disable in milliseconds</param>
        public override void DisableSkills(List<(Skill, int)> skills)
        {
            if ((ePrivLevel) Client.Account.PrivLevel >= ePrivLevel.GM)
                return;

            if (skills.Count == 0)
                return;

            base.DisableSkills(skills);
            Out.SendDisableSkill(skills);
        }

        /// <summary>
        /// The next spell
        /// </summary>
        protected Spell m_nextSpell;
        /// <summary>
        /// The next spell line
        /// </summary>
        protected SpellLine m_nextSpellLine;
        /// <summary>
        /// The next spell target
        /// </summary>
        protected GameLiving m_nextSpellTarget;

        /// <summary>
        /// Clears the spell queue when a player is interrupted
        /// </summary>
        public void ClearSpellQueue()
        {
            m_nextSpell = null;
            m_nextSpellLine = null;
            m_nextSpellTarget = null;
        }

        public override bool CastSpell(Spell spell, SpellLine line, ISpellCastingAbilityHandler spellCastingAbilityHandler = null, bool checkLos = true)
        {
            // Don't pass the current target to the casting component. It's supposed to be the one at cast time, not the one at queue time.
            return castingComponent.RequestCastSpell(spell, line, spellCastingAbilityHandler, null, checkLos);
        }

        public override bool CastSpell(ISpellCastingAbilityHandler ab)
        {
            bool casted = false;

            if (IsCrafting)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.InterruptedCrafting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                craftComponent.StopCraft();
                CraftTimer = null;
                Out.SendCloseTimerWindow();
            }

            if (IsSalvagingOrRepairing)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Attack.InterruptedCrafting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                ECSGameTimer craftTimer = CraftTimer;
                EnhanceComplete.TryCancelScheduledEnhancement(this);
                if (craftTimer != null && ReferenceEquals(CraftTimer, craftTimer))
                {
                    craftTimer.Stop();
                    CraftTimer = null;
                }
                Out.SendCloseTimerWindow();
            }

            GameLiving target = TargetObject as GameLiving;
            ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(this, ab.Spell, ab.SpellLine);

            if (spellHandler != null)
            {
                spellHandler.Ability = ab;
                casted = spellHandler.CheckBeginCast(target) && spellHandler.StartSpell(target);
            }
            else
                Out.SendMessage(ab.Spell.Name + " not implemented yet (" + ab.Spell.SpellType + ")", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return casted;
        }

        public override int CalculateCastingTime(SpellHandler spellHandler)
        {
            int castTime;

            if (!CharacterClass.CanChangeCastingSpeed(spellHandler.SpellLine, spellHandler.Spell))
                castTime = spellHandler.Spell.CastTime;
            else
                castTime = base.CalculateCastingTime(spellHandler);

            if (UseDetailedCombatLog)
                Out.SendMessage($"Casting Speed: {castTime * 0.001:0.##}s", eChatType.CT_ResistsChanged, eChatLoc.CL_SystemWindow);

            return castTime;
        }

        #endregion

        #region Realm Abilities
        /// <summary>
        /// This is the timer used to count time when a player casts a RA
        /// </summary>
        private ECSGameTimer m_realmAbilityCastTimer;

        /// <summary>
        /// Get and set the RA cast timer
        /// </summary>
        public ECSGameTimer RealmAbilityCastTimer
        {
            get { return m_realmAbilityCastTimer; }
            set { m_realmAbilityCastTimer = value; }
        }

        /// <summary>
        /// Does the player is casting a realm ability
        /// </summary>
        public bool IsCastingRealmAbility
        {
            get { return (m_realmAbilityCastTimer != null && m_realmAbilityCastTimer.IsAlive); }
        }
        #endregion

        #region Vault/Money/Items/Trading/UseSlot/ApplyPoison

        private IGameInventoryObject m_activeInventoryObject;

        public AccountVault AccountVault { get; private set; }

        /// <summary>
        /// The currently active InventoryObject
        /// </summary>
        public IGameInventoryObject ActiveInventoryObject
        {
            get { return m_activeInventoryObject; }
            set	{ m_activeInventoryObject = value; }
        }

        /// <summary>
        /// Property that holds tick when charged item was used last time
        /// </summary>
        public const string LAST_CHARGED_ITEM_USE_TICK = "LastChargedItemUsedTick";
        public const string ITEM_USE_DELAY = "ItemUseDelay";
        public const string ITEM_REUSE_DELAY_PREFIX = "ITEMREUSEDELAY";
        public const string NEXT_POTION_AVAIL_TIME = "LastPotionItemUsedTick";
        public const string NEXT_SPELL_AVAIL_TIME_BECAUSE_USE_POTION = "SpellAvailableTime";

        /// <summary>
        /// Called when this player receives a trade item
        /// </summary>
        /// <param name="source">the source of the item</param>
        /// <param name="item">the item</param>
        /// <returns>true to accept, false to deny the item</returns>
        public virtual bool ReceiveTradeItem(GamePlayer source, DbInventoryItem item)
        {
            if (source == null || item == null || source == this)
                return false;

            if (ItemLock.IsBlocked(this, item, "traded"))
                return false;

            if (!CharacterModeRules.CanInteract(source, this))
                return false;

            if (CharacterModeRules.IsRaceTo50(this) && IsBuffPotion(item))
            {
                source.Out.SendMessage("Buff potions cannot be traded to Race to 50 characters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            lock (_tradeLock)
            {
                lock (source)
                {
                    if ((TradeWindow != null && source != TradeWindow.Partner) || (TradeWindow == null && !OpenTrade(source)))
                    {
                        if (TradeWindow != null)
                        {
                            GamePlayer partner = TradeWindow.Partner;
                            if (partner == null)
                            {
                                source.Out.SendMessage(Name + " is still selfcrafting.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                            else
                            {
                                source.Out.SendMessage(Name + " is still trading with " + partner.Name + ".", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                        else if (source.TradeWindow != null)
                        {
                            GamePlayer sourceTradePartner = source.TradeWindow.Partner;
                            if (sourceTradePartner == null)
                            {
                                source.Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ReceiveTradeItem.StillSelfcrafting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                            else
                            {
                                source.Out.SendMessage("You are still trading with " + sourceTradePartner.Name + ".", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                        return false;
                    }
                    if (item.IsTradable == false && source.CanTradeAnyItem == false && TradeWindow.Partner.CanTradeAnyItem == false)
                    {
                        source.Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ReceiveTradeItem.CantTrade"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    if (!source.TradeWindow.AddItemToTrade(item))
                    {
                        source.Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ReceiveTradeItem.CantTrade"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    return true;
                }
            }
        }

        internal static bool IsBuffPotion(DbInventoryItem item)
        {
            if (item.Object_Type != (int)eObjectType.Magical
                || (item.Item_Type != (int)eInventorySlot.FirstBackpack && item.Item_Type != 41)
                || item.SpellID <= 0)
            {
                return false;
            }

            SpellLine spellLine = SkillBase.GetSpellLine(item.Item_Type == 41
                ? GlobalSpellsLines.Item_Effects
                : GlobalSpellsLines.Potions_Effects);
            Spell spell = spellLine == null ? null : SkillBase.FindSpell(item.SpellID, spellLine);
            return spell?.IsBuff == true;
        }

        /// <summary>
        /// Called when the player receives trade money
        /// </summary>
        /// <param name="source">the source</param>
        /// <param name="money">the money value</param>
        /// <returns>true to accept, false to deny</returns>
        public virtual bool ReceiveTradeMoney(GamePlayer source, long money)
        {
            if (source == null || source == this || money == 0)
                return false;

            if (!CharacterModeRules.CanInteract(source, this))
                return false;

            lock (_tradeLock)
            {
                lock (source)
                {
                    if ((TradeWindow != null && source != TradeWindow.Partner) || (TradeWindow == null && !OpenTrade(source)))
                    {
                        if (TradeWindow != null)
                        {
                            GamePlayer partner = TradeWindow.Partner;
                            if (partner == null)
                            {
                                source.Out.SendMessage(Name + " is still selfcrafting.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                            else
                            {
                                source.Out.SendMessage(Name + " is still trading with " + partner.Name + ".", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                        else if (source.TradeWindow != null)
                        {
                            GamePlayer sourceTradePartner = source.TradeWindow.Partner;
                            if (sourceTradePartner == null)
                            {
                                source.Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ReceiveTradeItem.StillSelfcrafting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                            else
                            {
                                source.Out.SendMessage("You are still trading with " + sourceTradePartner.Name + ".", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                        return false;
                    }

                    source.TradeWindow.AddMoneyToTrade(money);
                    return true;
                }
            }
        }

        #region Money

        /// <summary>
        /// Player Mithril Amount
        /// </summary>
        public virtual int Mithril { get { return m_Mithril; } protected set { m_Mithril = value; if (DBCharacter != null) DBCharacter.Mithril = m_Mithril; }}
        protected int m_Mithril = 0;

        /// <summary>
        /// Player Platinum Amount
        /// </summary>
        public virtual int Platinum { get { return m_Platinum; } protected set { m_Platinum = value; if (DBCharacter != null) DBCharacter.Platinum = m_Platinum; }}
        protected int m_Platinum = 0;

        /// <summary>
        /// Player Gold Amount
        /// </summary>
        public virtual int Gold { get { return m_Gold; } protected set { m_Gold = value; if (DBCharacter != null) DBCharacter.Gold = m_Gold; }}
        protected int m_Gold = 0;

        /// <summary>
        /// Player Silver Amount
        /// </summary>
        public virtual int Silver { get { return m_Silver; } protected set { m_Silver = value; if (DBCharacter != null) DBCharacter.Silver = m_Silver; }}
        protected int m_Silver = 0;

        /// <summary>
        /// Player Copper Amount
        /// </summary>
        public virtual int Copper { get { return m_Copper; } protected set { m_Copper = value; if (DBCharacter != null) DBCharacter.Copper = m_Copper; }}
        protected int m_Copper = 0;

        /// <summary>
        /// Gets the money value this player owns
        /// </summary>
        /// <returns></returns>
        private readonly object _moneyLock = new();

        public virtual long GetCurrentMoney()
        {
            lock (_moneyLock)
                return Money.GetMoney(Mithril, Platinum, Gold, Silver, Copper);
        }

        private void SetMoneyBalance(long balance)
        {
            Copper = Money.GetCopper(balance);
            Silver = Money.GetSilver(balance);
            Gold = Money.GetGold(balance);
            Platinum = Money.GetPlatinum(balance);
            Mithril = Money.GetMithril(balance);
        }

        /// <summary>Reserves the charge before delivery while the caller holds the inventory lock.</summary>
        internal bool TryPayForDelivery(EMoneySink sink, object context, long charge, Func<bool> deliver,
            out bool affordable, DbItemTemplate expenseTemplate = null)
        {
            long before;
            long after;
            lock (_moneyLock)
            {
                before = GetCurrentMoney();
                if (charge < 0 || !Money.TryChangeBalance(before, -charge, out after))
                {
                    affordable = false;
                    return false;
                }

                affordable = true;
                SetMoneyBalance(after);
                if (!deliver())
                {
                    SetMoneyBalance(before);
                    return false;
                }
            }

            MoneyAuditService.RecordSpend(this, sink, charge, before, after, context);
            RealmMoneyExchangeService.RecordMoneyChange(this, -charge);
            if (expenseTemplate != null)
                EconomyGuardService.RecordMerchantPurchase(this, expenseTemplate, charge, before, after);
            Out.SendUpdateMoney();
            if (this is BTPlayer player)
                player.WebSocket.SendPlayerMoneyWeight();
            return true;
        }

        // Settlement callers hold any inventory or bank lock before entering the wallet lock.
        internal bool TrySettleMoney(long change, EMoneySource source, EMoneySink sink, object context,
            IReadOnlyList<DataObject> updates, IReadOnlyList<DataObject> inserts)
        {
            if (change == 0)
                return EconomySettlementPersistence.TryWrite(updates, inserts);

            long before;
            long after;
            lock (_moneyLock)
            {
                before = GetCurrentMoney();
                if (!Money.TryChangeBalance(before, change, out after))
                    return false;

                DataObject wallet = GetSettlementWallet();
                if (wallet == null)
                    return false;

                SetSettlementWallet(wallet, after);
                List<DataObject> rows = new(updates.Count + 1);
                rows.AddRange(updates);
                rows.Add(wallet);
                if (!EconomySettlementPersistence.TryWrite(rows, inserts))
                    return false;
                SetMoneyBalance(after);
            }

            if (change > 0)
            {
                RealmMoneyExchangeService.RecordMoneyChange(this, change);
                EconomyGuardService.RecordMoney(this, source, change, before, after, context);
                MoneyAuditService.RecordGain(this, source, change, before, after, context);
            }
            else
            {
                RealmMoneyExchangeService.RecordMoneyChange(this, change);
                MoneyAuditService.RecordSpend(this, sink, -change, before, after, context);
            }
            Out.SendUpdateMoney();
            if (this is BTPlayer player)
                player.WebSocket.SendPlayerMoneyWeight();
            return true;
        }

        internal static bool TrySettleTrade(GamePlayer first, GamePlayer second, long firstOffer, long secondOffer,
            IReadOnlyList<DataObject> items)
        {
            if (firstOffer < 0 || secondOffer < 0)
                return false;
            if (firstOffer == 0 && secondOffer == 0)
                return items.Count == 0 || EconomySettlementPersistence.TryWrite(items, []);

            GamePlayer low = string.CompareOrdinal(first.InternalID, second.InternalID) < 0 ? first : second;
            GamePlayer high = ReferenceEquals(low, first) ? second : first;
            long firstBefore, secondBefore, firstAfter, secondAfter;
            lock (low._moneyLock)
            lock (high._moneyLock)
            {
                firstBefore = first.GetCurrentMoney();
                secondBefore = second.GetCurrentMoney();
                if (firstOffer > firstBefore || secondOffer > secondBefore
                    || !Money.TryChangeBalance(firstBefore - firstOffer, secondOffer, out firstAfter)
                    || !Money.TryChangeBalance(secondBefore - secondOffer, firstOffer, out secondAfter))
                    return false;

                DataObject firstWallet = first.GetSettlementWallet();
                DataObject secondWallet = second.GetSettlementWallet();
                if (firstWallet == null || secondWallet == null
                    || (firstWallet is DbAccountXMoney a && secondWallet is DbAccountXMoney b
                        && a.AccountxMoney_ID == b.AccountxMoney_ID))
                    return false;

                SetSettlementWallet(firstWallet, firstAfter);
                SetSettlementWallet(secondWallet, secondAfter);
                List<DataObject> rows = new(items.Count + 2);
                rows.AddRange(items);
                rows.Add(firstWallet);
                rows.Add(secondWallet);
                if (!EconomySettlementPersistence.TryWrite(rows, []))
                    return false;

                first.SetMoneyBalance(firstAfter);
                second.SetMoneyBalance(secondAfter);
            }

            first.RecordTradeMoney(second, firstBefore, firstOffer, secondOffer, firstAfter);
            second.RecordTradeMoney(first, secondBefore, secondOffer, firstOffer, secondAfter);
            RealmMoneyExchangeService.RecordMoneyChange(first, firstAfter - firstBefore);
            RealmMoneyExchangeService.RecordMoneyChange(second, secondAfter - secondBefore);
            return true;
        }

        /// <summary>
        /// Atomically debits the source realm wallet and credits the destination realm wallet for
        /// one account. The caller supplies rows that were read before this operation; the
        /// settlement persistence layer uses their original values as optimistic concurrency
        /// guards. If the destination character is online, its in-memory wallet is updated under
        /// the same lock ordering as player trades.
        /// </summary>
        internal static bool TrySettleRealmTransfer(GamePlayer source, GamePlayer destinationOnline,
            DbAccountXMoney sourceWallet, DbAccountXMoney destinationWallet,
            long sourceAmount, long destinationAmount,
            out long sourceBefore, out long sourceAfter,
            out long destinationBefore, out long destinationAfter)
        {
            sourceBefore = 0;
            sourceAfter = 0;
            destinationBefore = 0;
            destinationAfter = 0;

            if (source == null || sourceWallet == null || destinationWallet == null
                || sourceAmount <= 0 || destinationAmount <= 0
                || sourceWallet.AccountxMoney_ID == destinationWallet.AccountxMoney_ID
                || CharacterModeRules.IsRaceTo50(source)
                || destinationOnline != null && CharacterModeRules.IsRaceTo50(destinationOnline))
                return false;

            GamePlayer low = destinationOnline == null || string.CompareOrdinal(source.InternalID, destinationOnline.InternalID) < 0
                ? source
                : destinationOnline;
            GamePlayer high = ReferenceEquals(low, source) ? destinationOnline : source;

            if (high == null)
            {
                lock (low._moneyLock)
                {
                    sourceBefore = source.GetCurrentMoney();
                    destinationBefore = Money.GetMoney(destinationWallet.Mithril, destinationWallet.Platinum,
                        destinationWallet.Gold, destinationWallet.Silver, destinationWallet.Copper);
                    if (!Money.TryChangeBalance(sourceBefore, -sourceAmount, out sourceAfter)
                        || !Money.TryChangeBalance(destinationBefore, destinationAmount, out destinationAfter))
                        return false;

                    SetSettlementWallet(sourceWallet, sourceAfter);
                    SetSettlementWallet(destinationWallet, destinationAfter);
                    if (!EconomySettlementPersistence.TryWrite([sourceWallet, destinationWallet], []))
                        return false;

                    source.SetMoneyBalance(sourceAfter);
                }

                return true;
            }

            lock (low._moneyLock)
            lock (high._moneyLock)
            {
                sourceBefore = source.GetCurrentMoney();
                destinationBefore = destinationOnline.GetCurrentMoney();
                if (!Money.TryChangeBalance(sourceBefore, -sourceAmount, out sourceAfter)
                    || !Money.TryChangeBalance(destinationBefore, destinationAmount, out destinationAfter))
                    return false;

                SetSettlementWallet(sourceWallet, sourceAfter);
                SetSettlementWallet(destinationWallet, destinationAfter);
                if (!EconomySettlementPersistence.TryWrite([sourceWallet, destinationWallet], []))
                    return false;

                source.SetMoneyBalance(sourceAfter);
                destinationOnline.SetMoneyBalance(destinationAfter);
            }

            return true;
        }

        private void RecordTradeMoney(GamePlayer partner, long before, long spent, long received, long after)
        {
            MoneyAuditService.RecordSpend(this, EMoneySink.Trade, spent, before, before - spent, partner);
            MoneyAuditService.RecordGain(this, EMoneySource.Trade, received, before - spent, after, partner);
            EconomyGuardService.RecordMoney(this, EMoneySource.Trade, received, before - spent, after, partner);
            if (received > 0)
                Out.SendMessage($"You get {Money.GetString(received)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            Out.SendUpdateMoney();
            if (this is BTPlayer player)
                player.WebSocket.SendPlayerMoneyWeight();
        }

        internal bool TrySettleBountyPoints(long change, IReadOnlyList<DataObject> updates)
        {
            lock (_moneyLock)
            {
                long before = BountyPoints;
                if (change < -before || change > long.MaxValue - before)
                    return false;
                DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>(InternalID);
                if (character == null)
                    return false;
                character.BountyPoints = before + change;
                List<DataObject> rows = new(updates.Count + 1);
                rows.AddRange(updates);
                rows.Add(character);
                if (!EconomySettlementPersistence.TryWrite(rows, []))
                    return false;
                BountyPoints = before + change;
            }
            Out.SendUpdatePoints();
            return true;
        }

        private DataObject GetSettlementWallet()
        {
            if (CharacterModeRules.IsRaceTo50(this))
                return GameServer.Database.FindObjectByKey<DbCoreCharacter>(InternalID);

            return DOLDB<DbAccountXMoney>.SelectObject(DB.Column("AccountID").IsEqualTo(Client.Account.ObjectId)
                .And(DB.Column("Realm").IsEqualTo(Realm)));
        }

        internal static void SetSettlementWallet(DataObject wallet, long balance)
        {
            if (wallet is DbAccountXMoney shared)
            {
                shared.Copper = Money.GetCopper(balance);
                shared.Silver = Money.GetSilver(balance);
                shared.Gold = Money.GetGold(balance);
                shared.Platinum = Money.GetPlatinum(balance);
                shared.Mithril = Money.GetMithril(balance);
            }
            else if (wallet is DbCoreCharacter character)
            {
                character.Copper = Money.GetCopper(balance);
                character.Silver = Money.GetSilver(balance);
                character.Gold = Money.GetGold(balance);
                character.Platinum = Money.GetPlatinum(balance);
                character.Mithril = Money.GetMithril(balance);
            }
        }

        public long ApplyGuildDues(long money)
        {
            Guild guild = Guild;

            if (guild == null || !guild.IsGuildDuesOn())
                return money;

            long moneyToGuild = money * guild.GetGuildDuesPercent() / 100;

            if (moneyToGuild <= 0 || !guild.AddToBank(moneyToGuild, false, "GuildDues", this))
                return money;

            return money - moneyToGuild;
        }

        /// <summary>
        /// Adds money to this player
        /// </summary>
        /// <param name="money">money to add</param>
        public virtual void AddMoney(EMoneySource source, long money)
        {
            AddMoney(source, money, null, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Adds money to this player
        /// </summary>
        /// <param name="money">money to add</param>
        /// <param name="messageFormat">null if no message or "text {0} text"</param>
        public virtual void AddMoney(EMoneySource source, long money, string messageFormat)
        {
            AddMoney(source, money, messageFormat, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        public virtual void AddMoney(EMoneySource source, object sourceData, long money, string messageFormat)
        {
            AddMoney(source, sourceData, money, messageFormat, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        public virtual void AddMoney(EMoneySource source, long money, string messageFormat, eChatType ct, eChatLoc cl)
        {
            AddMoney(source, null, money, messageFormat, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public List<GoldGeneratingEvent> GoldEvents
        {
            get;
            set;
        }
        /// <summary>
        /// Adds money to this player
        /// </summary>
        /// <param name="money">money to add</param>
        /// <param name="messageFormat">null if no message or "text {0} text"</param>
        /// <param name="ct">message chat type</param>
        /// <param name="cl">message chat location</param>
        public virtual void AddMoney(EMoneySource source, object sourceData, long money, string messageFormat, eChatType ct, eChatLoc cl)
        {
            if (money > 0 && ShouldApplyGoldBonus(source))
            {
                int goldBonus = GetModified(eProperty.MythicalCoin);
                if (goldBonus > 0)
                    money = (long)Math.Min((decimal)Money.MaximumBalance, money + (decimal)money * goldBonus / 100);
            }

            long moneyBefore;
            long moneyAfter;
            lock (_moneyLock)
            {
                moneyBefore = GetCurrentMoney();
                if (!Money.TryChangeBalance(moneyBefore, money, out moneyAfter))
                    return;
                SetMoneyBalance(moneyAfter);
            }

            RealmMoneyExchangeService.RecordMoneyChange(this, money);
            EconomyGuardService.RecordMoney(this, source, money, moneyBefore, moneyAfter, sourceData);
            MoneyAuditService.RecordGain(this, source, money, moneyBefore, moneyAfter, sourceData);
            Out.SendUpdateMoney();

            if (messageFormat != null)
                Out.SendMessage(string.Format(messageFormat, Money.GetString(money)), ct, cl);

            if (this is BTPlayer btp)
                btp.WebSocket.SendPlayerMoneyWeight();
        }

        private static bool ShouldApplyGoldBonus(EMoneySource source)
        {
            return source is EMoneySource.MobKill
                or EMoneySource.PlayerKill
                or EMoneySource.TaskReward
                or EMoneySource.QuestReward
                or EMoneySource.Participation
                or EMoneySource.Exploration
                or EMoneySource.SkullReward;
        }

        /// <summary>
        /// Removes money from the player
        /// </summary>
        /// <param name="money">money value to subtract</param>
        /// <returns>true if successfull, false if player doesn't have enough money</returns>
        public virtual bool RemoveMoney(EMoneySink sink, long money)
        {
            return RemoveMoney(sink, null, money, null, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Removes money from the player
        /// </summary>
        /// <param name="sink">why the money is spent (gold audit log)</param>
        /// <param name="context">what it was spent on: an item, NPC, player or <see cref="MoneyContext"/></param>
        /// <param name="money">money value to subtract</param>
        public virtual bool RemoveMoney(EMoneySink sink, object context, long money)
        {
            return RemoveMoney(sink, context, money, null, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Removes money from the player
        /// </summary>
        /// <param name="money">money value to subtract</param>
        /// <param name="messageFormat">null if no message or "text {0} text"</param>
        /// <returns>true if successfull, false if player doesn't have enough money</returns>
        public virtual bool RemoveMoney(EMoneySink sink, long money, string messageFormat)
        {
            return RemoveMoney(sink, null, money, messageFormat, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public virtual bool RemoveMoney(EMoneySink sink, long money, string messageFormat, eChatType ct, eChatLoc cl)
        {
            return RemoveMoney(sink, null, money, messageFormat, ct, cl);
        }

        /// <summary>
        /// Removes money from the player
        /// </summary>
        /// <param name="money">money value to subtract</param>
        /// <param name="messageFormat">null if no message or "text {0} text"</param>
        /// <param name="ct">message chat type</param>
        /// <param name="cl">message chat location</param>
        /// <returns>true if successfull, false if player doesn't have enough money</returns>
        public virtual bool RemoveMoney(EMoneySink sink, object context, long money, string messageFormat, eChatType ct, eChatLoc cl)
        {
            if (money < 0)
                return false;

            long moneyBefore;
            long moneyAfter;
            lock (_moneyLock)
            {
                moneyBefore = GetCurrentMoney();
                if (!Money.TryChangeBalance(moneyBefore, -money, out moneyAfter))
                    return false;
                SetMoneyBalance(moneyAfter);
            }

            RealmMoneyExchangeService.RecordMoneyChange(this, -money);
            MoneyAuditService.RecordSpend(this, sink, money, moneyBefore, moneyAfter, context);
            Out.SendUpdateMoney();

            if (messageFormat != null && money != 0)
            {
                Out.SendMessage(string.Format(messageFormat, Money.GetString(money)), ct, cl);
            }
            if (this is BTPlayer btp)
                btp.WebSocket.SendPlayerMoneyWeight();
            return true;
        }
        #endregion

        private DbInventoryItem m_useItem;

        /// <summary>
        /// The item the player is trying to use.
        /// </summary>
        public DbInventoryItem UseItem
        {
            get { return m_useItem; }
            set { m_useItem = value; }
        }

        /// <summary>
        /// Called when the player uses an inventory in a slot
        /// eg. by clicking on the icon in the qickbar dragged from a slot
        /// </summary>
        /// <param name="slot">inventory slot used</param>
        /// <param name="type">type of slot use (0=simple click on icon, 1=use, 2=/use2)</param>
        public virtual void UseSlot(eInventorySlot slot, eUseType type)
        {
            UseSlot((int)slot, (int)type);
        }

        public virtual void UseSlot(int slot, int type)
        {
            if (!IsAlive)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.CantFire"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            lock (Inventory.Lock)
            {
                DbInventoryItem useItem = Inventory.GetItem((eInventorySlot) slot);
                UseItem = useItem;

                if (useItem == null)
                {
                    if (slot is >= Slot.FIRSTQUIVER and <= Slot.FOURTHQUIVER)
                        Out.SendMessage($"The quiver slot {slot - Slot.FIRSTQUIVER + 1} is empty!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    else
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.IllegalSourceObject", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    return;
                }

                if (QuestItemProtection.IsProtected(useItem) &&
                    !global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.CanUseProtectedItem(this, useItem))
                {
                    Out.SendMessage("This quest item can only be used as part of its active quest.",
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (useItem is IGameInventoryItem inventoryItem)
                {
                    if (inventoryItem.Use(this))
                        return;
                }

                if (useItem.Item_Type is >= ((int) eInventorySlot.LeftFrontSaddleBag) and <= ((int) eInventorySlot.RightRearSaddleBag))
                {
                    UseSaddleBag(useItem);
                    return;
                }

                if (useItem.Item_Type != Slot.RANGED && (slot != Slot.HORSE || type != 0))
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.AttemptToUse", useItem.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                switch (slot)
                {
                    case Slot.HORSEARMOR:
                    case Slot.HORSEBARDING:
                        return;
                    case Slot.HORSE:
                    {
                        if (type != 0)
                            break;

                        if (IsOnHorse)
                            IsOnHorse = false;
                        else
                        {
                            if (ServerProperties.Properties.ENABLE_MOUNTS)
                            {
                                if (LevelToUse < useItem.Level)
                                {
                                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.SummonHorseLevel"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    return;
                                }

                                string reason = GameServer.ServerRules.ReasonForDisallowMounting(this);

                                if (!string.IsNullOrEmpty(reason))
                                {
                                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, reason), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    return;
                                }

                                if (IsSummoningMount)
                                {
                                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.StopCallingMount"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    StopWhistleTimers();
                                    return;
                                }
                                
                                Out.SendTimerWindow("Summoning Mount", 5);

                                foreach (GamePlayer plr in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                                {
                                    if (plr == null)
                                        continue;
                                    plr.Out.SendEmoteAnimation(this, eEmote.Horse_whistle);
                                }

                                GameSpellEffect effects = SpellHandler.FindEffectOnTarget(this, "VampiirSpeedEnhancement");
                                ECSGameEffect effect = EffectListService.GetEffectOnTarget(this, eEffect.MovementSpeedBuff);

                                effects?.Cancel(false);
                                effect?.End();

                                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.WhistleMount"), eChatType.CT_Emote, eChatLoc.CL_SystemWindow);
                                m_whistleMountTimer = new(this, new ECSGameTimer.ECSTimerCallback(WhistleMountTimerCallback), 5000);
                            }
                            else
                            {
                                if (LevelToUse < useItem.Level)
                                {
                                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.HorseItemLevel", useItem.Level), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    return;
                                }
                                if (useItem.PackageID == "BT_UseItem_From_Mountslot")
                                {
                                    SpellLine line = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Spells);
                                    Spell castSpell = SkillBase.GetSpellByID(useItem.SpellID);
                                    this.CastSpell(castSpell, line);
                                    return;
                                }
                            }
                        }

                        return;
                    }
                    case Slot.RIGHTHAND:
                    case Slot.LEFTHAND:
                    {
                        if (type != 0 || ActiveWeaponSlot == eActiveWeaponSlot.Standard)
                            break;

                        SwitchWeapon(eActiveWeaponSlot.Standard);
                        Notify(GamePlayerEvent.UseSlot, this, new UseSlotEventArgs(slot, type));
                        return;
                    }
                    case Slot.TWOHAND:
                    {
                        if (type != 0 || ActiveWeaponSlot == eActiveWeaponSlot.TwoHanded)
                            break;

                        SwitchWeapon(eActiveWeaponSlot.TwoHanded);
                        Notify(GamePlayerEvent.UseSlot, this, new UseSlotEventArgs(slot, type));
                        return;
                    }
                    case Slot.RANGED:
                    {
                        if (type != 0)
                           break;

                        bool newAttack = false;
                        ECSGameEffect volley = EffectListService.GetEffectOnTarget(this, eEffect.Volley);

                        if (ActiveWeaponSlot != eActiveWeaponSlot.Distance)
                        {
                            SwitchWeapon(eActiveWeaponSlot.Distance);

                            if(useItem.Object_Type == (int) eObjectType.Instrument)
                                return;
                        }
                        else if (!attackComponent.AttackState && useItem.Object_Type != (int) eObjectType.Instrument && volley == null)
                        {
                            StopCurrentSpellcast();
                            attackComponent.RequestStartAttack();
                            newAttack = true;
                        }

                        if (!attackComponent.AttackState && volley == null)
                        {
                            rangeAttackComponent.RangedAttackState = eRangedAttackState.None;
                            rangeAttackComponent.RangedAttackType = eRangedAttackType.Normal;
                        }

                        if (!newAttack && rangeAttackComponent.RangedAttackState != eRangedAttackState.None && volley == null)
                        {
                            if (rangeAttackComponent.RangedAttackState == eRangedAttackState.ReadyToFire)
                            {
                                rangeAttackComponent.AutoFireTarget = null;
                                rangeAttackComponent.RangedAttackState = eRangedAttackState.Fire;
                                StopCurrentSpellcast();
                            }
                            else if (rangeAttackComponent.RangedAttackState == eRangedAttackState.Aim)
                            {
                                if (!TargetInView)
                                {
                                    if (volley == null)
                                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.CantSeeTarget"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                }
                                else
                                {
                                    rangeAttackComponent.AutoFireTarget = TargetObject as GameLiving;
                                    rangeAttackComponent.RangedAttackState = eRangedAttackState.AimFire;
                                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.AutoReleaseShot"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                }
                            }
                            else if (rangeAttackComponent.RangedAttackState == eRangedAttackState.AimFire)
                            {
                                rangeAttackComponent.RangedAttackState = eRangedAttackState.AimFireReload;
                                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.AutoReleaseShotReload"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                            else if (rangeAttackComponent.RangedAttackState == eRangedAttackState.AimFireReload)
                            {
                                rangeAttackComponent.RangedAttackState = eRangedAttackState.Aim;
                                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.NoAutoReleaseShotReload"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }

                        // Temporary. We shouldn't use UseSlot even for Volley.
                        if (volley != null)
                            Notify(GamePlayerEvent.UseSlot, this, new UseSlotEventArgs(slot, type));

                        return;
                    }
                    case Slot.FIRSTQUIVER: SwitchQuiver(eActiveQuiverSlot.First, false);
                        return;
                    case Slot.SECONDQUIVER: SwitchQuiver(eActiveQuiverSlot.Second, false);
                        return;
                    case Slot.THIRDQUIVER: SwitchQuiver(eActiveQuiverSlot.Third, false);
                        return;
                    case Slot.FOURTHQUIVER: SwitchQuiver(eActiveQuiverSlot.Fourth, false);
                        return;
                }

                if (useItem.SpellID != 0 || useItem.SpellID1 != 0 || useItem.PoisonSpellID != 0)
                {
                    if (IsSitting && useItem.Object_Type != (int) eObjectType.Poison)
                    {
                        Out.SendMessage("You can't use an item while sitting!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    // Item with a non-charge ability.
                    if (useItem.Object_Type == (int) eObjectType.Magical &&
                        useItem.Item_Type == (int) eInventorySlot.FirstBackpack &&
                        useItem.SpellID > 0 &&
                        useItem.MaxCharges == 0)
                    {
                        UseMagicalItem(useItem, type);
                        return;
                    }

                    // Artifacts don't require charges.
                    if ((type < 2 && useItem.SpellID > 0 && useItem.Charges < 1 && useItem.MaxCharges > -1) ||
                        (type == 2 && useItem.SpellID1 > 0 && useItem.Charges1 < 1 && useItem.MaxCharges1 > -1) ||
                        (useItem.PoisonSpellID > 0 && useItem.PoisonCharges < 1))
                    {
                        Out.SendMessage($"The {useItem.Name} is out of charges.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    else
                    {
                        if (useItem.Object_Type == (int) eObjectType.Poison)
                        {
                            if (InCombatInLast(10000))
                            {
                                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ApplyPoison.CantApplyRecentCombat"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                return;
                            }

                            DbInventoryItem mainHand = ActiveWeapon;
                            DbInventoryItem leftHand = ActiveLeftWeapon;

                            if (mainHand != null && mainHand.PoisonSpellID == 0)
                                ApplyPoison(useItem, mainHand);
                            else if (leftHand != null && leftHand.PoisonSpellID == 0)
                                ApplyPoison(useItem, leftHand);
                        }
                        else if (useItem.SpellID > 0 && useItem.Charges > 0 && useItem.Object_Type == (int) eObjectType.Magical && (useItem.Item_Type == (int) eInventorySlot.FirstBackpack || useItem.Item_Type == 41))
                        {
                            SpellLine potionEffectLine = SkillBase.GetSpellLine(GlobalSpellsLines.Potions_Effects);

                            if (useItem.Item_Type == 41)
                                potionEffectLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);

                            Spell spell = SkillBase.FindSpell(useItem.SpellID, potionEffectLine);

                            if (spell != null)
                            {
                                // For potions most can be used by any player level except a few higher level ones.
                                // So for the case of potions we will only restrict the level of usage if LevelRequirement is >0 for the item.
                                long nextPotionAvailTime = TempProperties.GetProperty<long>($"{NEXT_POTION_AVAIL_TIME}_Type{spell.SharedTimerGroup}");

                                // If you have 2 active buff charges, you cannot use a subsistence potion
                                if ((spell.SpellType == eSpellType.AllStatsBarrel || spell.SpellType == eSpellType.AllStatsBarrelWeak)
                                    && ActiveBuffCharges >= 2
                                    && !HasSubsistenceActive)
                                {
                                    Out.SendMessage("You have reached the maximum amount of stat potion buffs!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    return;
                                }

                                // You can only have 2 stat buffs period (base + spec, base + base, base + subsistence, spec + subsistence)
                                if (ActiveBuffCharges >= 2
                                    && StatBuffChargeIDs.Contains(spell.ID)
                                    && effectListComponent.GetSpellEffects().FirstOrDefault(x => x.SpellHandler.Spell.ID == spell.ID) == null)
                                {
                                    Out.SendMessage("You have reached the maximum amount of stat potion buffs!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    return;
                                }

                                // You can't have 2 spec buff potions
                                if (ActiveSpecBuffCharges >= 1
                                    && SpecStatBuffChargeIDs.Contains(spell.ID)
                                    && effectListComponent.GetSpellEffects().FirstOrDefault(x => x.SpellHandler.Spell.ID == spell.ID) == null)
                                {
                                    Out.SendMessage("You have reached the maximum amount of spec stat potion buffs!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    return;
                                }

                                // You can only have 2 secondary potion buffs:
                                if (ActiveSecondaryBuffCharges >= 2
                                   && SecondaryBuffChargeIDs.Contains(spell.ID)
                                   && effectListComponent.GetSpellEffects().FirstOrDefault(x => x.SpellHandler.Spell.ID == spell.ID) == null)
                                {
                                    Out.SendMessage("You have reached the maximum amount of secondary potion buffs!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    return;
                                }

                                if (Client.Account.PrivLevel == 1 && nextPotionAvailTime > CurrentRegion.Time)
                                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.MustWaitBeforeUse", (nextPotionAvailTime - CurrentRegion.Time) / 1000), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                else
                                {
                                    if (potionEffectLine != null)
                                    {
                                        if (GameInventoryItem.CanPlayerUseMagicalProperties(this, useItem))
                                        {
                                            if ((IsStunned && !(Steed != null && Steed.Name == "Forceful Zephyr")) || IsMezzed || !IsAlive)
                                                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.CantUseState", useItem.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                            else if (spell.CastTime > 0 && IsCasting)
                                                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.CantUseCast", useItem.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                            else if (CheckSpellTimerForPotionRefresh(spell, out long nextSpellAvailTime) == false)
                                                Out.SendMessage(LanguageMgr.GetTranslation(Client, "GamePlayer.CastSpell.MustWaitBeforeCast", (nextSpellAvailTime - CurrentRegion.Time) / 1000), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                            else if ((StatBuffChargeIDs.Contains(spell.ID) || SecondaryBuffChargeIDs.Contains(spell.ID) || ShardSkinIDArray.Contains(spell.ID)) && effectListComponent.GetSpellEffects().FirstOrDefault(x => x.SpellHandler.Spell.ID == spell.ID) != null)
                                            {
                                                DrinkPotion(useItem, spell);
                                                RefreshPotion(effectListComponent, spell.Duration, spell.ID, potionEffectLine);
                                                DecrementPotionCharge(useItem);
                                            }
                                            else if ((spell.ID is 31051 or 310510) && HasSubsistenceActive) // special handling for subsistence
                                            {
                                                DrinkPotion(useItem, spell);

                                                if (spell.ID == 31051)
                                                {
                                                    foreach (var subsistencebuff in AllStatsBarrel.BuffList)
                                                    {
                                                        RefreshPotion(effectListComponent, spell.Duration, subsistencebuff, potionEffectLine);
                                                    }

                                                    // Also handle necromancer pet buffs if one exists
                                                    ApplyOrRefreshNecromancerPetSubsistence(AllStatsBarrel.BuffList, spell.Duration, potionEffectLine);
                                                }
                                                else if (spell.ID == 310510)
                                                {
                                                    foreach (var subsistencebuff in AllStatsBarrelWeak.BuffList)
                                                    {
                                                        RefreshPotion(effectListComponent, spell.Duration, subsistencebuff, potionEffectLine);
                                                    }

                                                    // Also handle necromancer pet buffs if one exists
                                                    ApplyOrRefreshNecromancerPetSubsistence(AllStatsBarrelWeak.BuffList, spell.Duration, potionEffectLine);
                                                }

                                                DecrementPotionCharge(useItem);
                                            }
                                            else
                                            {
                                                if (ScriptMgr.CreateSpellHandler(this, spell, potionEffectLine) is SpellHandler spellHandler)
                                                {
                                                    DrinkPotion(useItem, spell);

                                                    if (spellHandler.StartSpell(this, useItem))
                                                    {
                                                        if (useItem.Count > 1)
                                                        {
                                                            Inventory.RemoveCountFromStack(useItem, 1);
                                                            InventoryLogging.LogInventoryAction(this, "(potion)", eInventoryActionType.Other, useItem.Template);
                                                        }
                                                        else
                                                        {
                                                            DecrementPotionCharge(useItem);
                                                        }

                                                        if (spell.SpellType is not eSpellType.Tinderbox)
                                                            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.Used", useItem.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                                    }
                                                }
                                                else
                                                    Out.SendMessage($"Potion effect ID {spell.ID} is not implemented yet.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                            }
                                        }
                                        else
                                            Out.SendMessage("This item is too powerful for you to use its magical properties!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    else
                                        Out.SendMessage("Potion effect line not found", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                }
                            }
                            else
                                Out.SendMessage($"Potion effect spell ID {useItem.SpellID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        else if (type > 0)
                        {
                            if (!Inventory.EquippedItems.Contains(useItem) && useItem is not ExplorationKillItem)
                                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.CantUseFromBackpack"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            else
                            {
                                long lastChargedItemUseTick = TempProperties.GetProperty<long>(LAST_CHARGED_ITEM_USE_TICK);
                                long changeTime = CurrentRegion.Time - lastChargedItemUseTick;
                                long delay = TempProperties.GetProperty<long>(ITEM_USE_DELAY);
                                long itemDelay = TempProperties.GetProperty<long>(ITEM_REUSE_DELAY_PREFIX + useItem.Id_nb);
                                long itemReuse = (long)useItem.CanUseEvery * 1000;

                                if (itemDelay == 0)
                                    itemDelay = CurrentRegion.Time - itemReuse;

                                if ((IsStunned && !(Steed != null && Steed.Name == "Forceful Zephyr")) || IsMezzed || !IsAlive)
                                    Out.SendMessage("In your state you can't discharge any object.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                else if ((type == 1 && StatBuffChargeIDs.Contains(useItem.SpellID)) || (type == 2 && StatBuffChargeIDs.Contains(useItem.SpellID1)))
                                    UseItemCharge(useItem, type);
                                else if (Client.Account.PrivLevel == 1 && (changeTime < delay || (CurrentRegion.Time - itemDelay) < itemReuse)) //2 minutes reuse timer
                                {
                                    // Calculate both cooldown times
                                    long itemCooldownRemaining = itemReuse - (CurrentRegion.Time - itemDelay);
                                    long globalCooldownRemaining = delay - changeTime;

                                    // Show the longer cooldown to avoid confusing cooldown jumps
                                    if (itemCooldownRemaining > globalCooldownRemaining)
                                    {
                                        Out.SendMessage($"You must wait {itemCooldownRemaining / 1000} more second before discharge {useItem.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    else
                                    {
                                        Out.SendMessage($"You must wait {globalCooldownRemaining / 1000} more second before discharge another object!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }

                                    return;
                                }
                                else
                                {
                                    if (type == 1)
                                    {
                                        if (useItem.SpellID == 0)
                                            return;

                                        UseItemCharge(useItem, type);
                                    }
                                    else if (type == 2)
                                    {
                                        if (useItem.SpellID1 == 0)
                                            return;

                                        UseItemCharge(useItem, type);
                                    }
                                }
                            }
                        }
                    }
                }

                Notify(GamePlayerEvent.UseSlot, this, new UseSlotEventArgs(slot, type));
            }
        }

        // Decrement the potion charge and remove the item from inventory if charges reach zero.
        private void DecrementPotionCharge(DbInventoryItem useItem)
        {
            if (useItem == null)
                return;

            useItem.Charges--;

            // Reported before the item is taken away, so the last charge still gets a line.
            SendChargesRemaining(useItem, useItem.Charges, useItem.MaxCharges);

            if (useItem.Charges < 1)
            {
                Inventory.RemoveCountFromStack(useItem, 1);
                InventoryLogging.LogInventoryAction(this, "(potion)", eInventoryActionType.Other, useItem.Template);
            }
        }

        /// <summary>
        /// Tells the player what a charge use left behind. Spending the charge is the only point
        /// that knows the new count, so both consumers report from there rather than each caller
        /// working it out again.
        /// </summary>
        private void SendChargesRemaining(DbInventoryItem item, int remaining, int maxCharges)
        {
            // Items that never had charges (artifacts, non-charge magical items) shouldn't report any.
            if (item == null || maxCharges < 1)
                return;

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.UseSlot.ChargesRemaining", item.GetName(0, true), remaining, maxCharges), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
        }

        // Check if the spell timer allows for a potion to be drank
        private bool CheckSpellTimerForPotionRefresh(Spell spell, out long nextSpellAvailTime)
        {
            nextSpellAvailTime = TempProperties.GetProperty<long>(NEXT_SPELL_AVAIL_TIME_BECAUSE_USE_POTION);
            if (nextSpellAvailTime > CurrentRegion.Time && spell.CastTime > 0) // instant spells ignore the potion cast delay
            {
                return false;
            }

            return true;
        }

        // Unstealth, emote the potion swig, and set the next spell available time if the potion has a cast time.
        private void DrinkPotion(DbInventoryItem useItem, Spell spell)
        {
            Stealth(false);

            if (useItem.Item_Type == (int)eInventorySlot.FirstBackpack)
            {
                Emote(eEmote.Drink);

                if (spell.CastTime > 0)
                {
                    TempProperties.SetProperty(NEXT_SPELL_AVAIL_TIME_BECAUSE_USE_POTION, spell.CastTime + CurrentRegion.Time);
                    attackComponent.StopAttack(); // stop attacking if you drank a potion with a cast time
                    attackComponent.attackAction.AddPotionCastTimeToTick(spell.CastTime);
                }

                TempProperties.SetProperty($"{NEXT_POTION_AVAIL_TIME}_Type{spell.SharedTimerGroup}", useItem.CanUseEvery * 1000 + CurrentRegion.Time);
            }
        }

        // Refresh the potion effect if it exists, or re-apply the component buff if it was cancelled.
        private void RefreshPotion(EffectListComponent effectListComponent, int spellDuration, int spellId, SpellLine spellLine)
        {
            if (effectListComponent == null)
            {
                return;
            }

            var existingEffect = effectListComponent.GetSpellEffects().FirstOrDefault(x => x.SpellHandler.Spell.ID == spellId);
            if (existingEffect == null)
            {
                Spell spell = SkillBase.FindSpell(spellId, spellLine);
                if (spell == null)
                {
                    return;
                }

                ISpellHandler reapplySpellHandler = ScriptMgr.CreateSpellHandler(effectListComponent.Owner, spell, spellLine);
                reapplySpellHandler?.StartSpell(effectListComponent.Owner);
                return;
            }

            bool isPotionLine = spellLine?.KeyName == GlobalSpellsLines.Potions_Effects;
            int duration = isPotionLine ? NeverWasteADropPolicy.ExtendPotionDuration(player: this, durationMs: spellDuration) : spellDuration;
            int cap = isPotionLine ? NeverWasteADropPolicy.GetStackingDurationCap(this) : Properties.POTION_STACKING_DURATION_CAP;

            existingEffect.Duration = Math.Min(duration + existingEffect.GetRemainingTimeForClient(), cap);
            existingEffect.ExpireTick = existingEffect.Duration + GameLoop.GameLoopTime;
            existingEffect.NeedsClientUpdate = true;
            effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Icons);
            if (existingEffect.SpellHandler is SpellHandler spellHandler)
            {
                spellHandler.SendEffectAnimation(this, 0, false, 1);
            }
        }

        // Apply or refresh subsistence buffs on necromancer pet
        private void ApplyOrRefreshNecromancerPetSubsistence(List<int> buffList, int spellDuration, SpellLine potionEffectLine)
        {
            if (ControlledBrain is AI.Brain.NecromancerPetBrain necroPetBrain)
            {
                GameNPC pet = necroPetBrain.Body;
                if (pet != null && pet.IsAlive && pet.effectListComponent != null)
                {
                    // Check if pet has subsistence buffs, if not apply them, otherwise refresh
                    bool petHasBuffs = pet.effectListComponent.GetSpellEffects()
                        .Any(e => buffList.Contains(e.SpellHandler.Spell.ID));

                    if (!petHasBuffs)
                    {
                        // Pet doesn't have subsistence buffs, apply them using the shared helper
                        Spells.AllStatsBarrel.ApplyBuffsToNecromancerPet(this, buffList, potionEffectLine);
                    }
                    else
                    {
                        // Pet has buffs, refresh them
                        foreach (var subsistencebuff in buffList)
                        {
                            RefreshPotion(pet.effectListComponent, spellDuration, subsistencebuff, potionEffectLine);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Player is using a saddle bag to open up slots on a mount
        /// </summary>
        /// <param name="useItem"></param>
        protected virtual void UseSaddleBag(DbInventoryItem useItem)
        {
            eHorseSaddleBag bag = eHorseSaddleBag.None;

            switch ((eInventorySlot)useItem.Item_Type)
            {
                case eInventorySlot.LeftFrontSaddleBag:
                    if (ChampionLevel >= 2)
                    {
                        bag = eHorseSaddleBag.LeftFront;
                    }
                    else
                    {
                        Out.SendMessage("This saddlebag requires Champion Level 2!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case eInventorySlot.RightFrontSaddleBag:
                    if (ChampionLevel >= 3)
                    {
                        bag = eHorseSaddleBag.RightFront;
                    }
                    else
                    {
                        Out.SendMessage("This saddlebag requires Champion Level 3!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case eInventorySlot.LeftRearSaddleBag:
                    if (ChampionLevel >= 4)
                    {
                        bag = eHorseSaddleBag.LeftRear;
                    }
                    else
                    {
                        Out.SendMessage("This saddlebag requires Champion Level 4!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case eInventorySlot.RightRearSaddleBag:
                    if (ChampionLevel >= 5)
                    {
                        bag = eHorseSaddleBag.RightRear;
                    }
                    else
                    {
                        Out.SendMessage("This saddlebag requires Champion Level 5!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }
                    break;
            }

            if (bag != eHorseSaddleBag.None)
            {
                if ((ActiveSaddleBags & (byte)bag) == 0)
                {
                    if (Inventory.RemoveItem(useItem))
                    {
                        InventoryLogging.LogInventoryAction(this, "(HorseSaddleBag)", eInventoryActionType.Other, useItem.Template, useItem.Count);
                        ActiveSaddleBags |= (byte)bag;
                        Out.SendSetControlledHorse(this);
                        Out.SendMessage("You've activated a saddlebag!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        SaveIntoDatabase();
                    }
                    else
                    {
                        Out.SendMessage("An error occurred while trying to activate this saddlebag!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }
                }
                else
                {
                    Out.SendMessage("You've already activated this saddlebag!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private const int NUM_SLOTS_PER_SADDLEBAG = 4;

        /// <summary>
        /// Can player use this horse inventory slot
        /// </summary>
        /// <param name="slot"></param>
        /// <returns></returns>
        public virtual bool CanUseHorseInventorySlot(int slot)
        {
            if (Inventory.GetItem(eInventorySlot.Horse) == null)
            {
                Out.SendMessage("You must be equipped with a horse.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (IsOnHorse == false)
            {
                Out.SendMessage("You must be on your horse to use this inventory.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (ChampionLevel == 0)
            {
                Out.SendMessage("You must be a champion to use this inventory.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (slot < (int)eInventorySlot.FirstBagHorse || slot > (int)eInventorySlot.LastBagHorse || (ChampionLevel >= 5 && ActiveSaddleBags == (byte)eHorseSaddleBag.All))
            {
                return true;
            }

            try
            {
                eHorseSaddleBag saddleBagRequired = (eHorseSaddleBag)Enum.GetValues(typeof(eHorseSaddleBag)).GetValue(((slot / NUM_SLOTS_PER_SADDLEBAG) - 19)); // 1, 2, 3, or 4

                // ChatUtil.SendDebugMessage(this, string.Format("Check slot {0} if between {1} and {2}.  CL is {3}, ActiveSaddleBags is {4}, Required Bag is {5}", slot, (int)eInventorySlot.FirstBagHorse, (int)eInventorySlot.LastBagHorse, ChampionLevel, ActiveSaddleBags, saddleBagRequired));

                if ((ActiveSaddleBags & (byte)saddleBagRequired) > 0)
                {
                    if (ChampionLevel >= 2 && slot < (int)eInventorySlot.FirstBagHorse + NUM_SLOTS_PER_SADDLEBAG)
                    {
                        return true;
                    }
                    else if (ChampionLevel >= 3 && slot < (int)eInventorySlot.FirstBagHorse + NUM_SLOTS_PER_SADDLEBAG * 2)
                    {
                        return true;
                    }
                    else if (ChampionLevel >= 4 && slot < (int)eInventorySlot.FirstBagHorse + NUM_SLOTS_PER_SADDLEBAG * 3)
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                ChatUtil.SendDebugMessage(this, "CanSeeInventory: " + ex.Message);
            }

            Out.SendMessage("You can't use this inventory.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }


        /// <summary>
        /// Use a charged ability on an item
        /// </summary>
        /// <param name="useItem"></param>
        /// <param name="type">1 == use1, 2 == use2</param>
        protected virtual void UseItemCharge(DbInventoryItem useItem, int type)
        {
            if (!GameInventoryItem.CanPlayerUseMagicalProperties(this, useItem) || GameInventoryItem.ExceedsBolsteredItemLevel(this, useItem))
            {
                Out.SendMessage("This item is too powerful for you to use its magical properties!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            SpellLine chargeEffectLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
            Spell spell = null;

            if (type == 1)
            {
                spell = SkillBase.FindSpell(useItem.SpellID, chargeEffectLine);
            }
            else
            {
                spell = SkillBase.FindSpell(useItem.SpellID1, chargeEffectLine);
            }

            // [BT] Bolster scales charges like it scales the rest of the player.
            spell = BolsterItemSpells.GetScaledSpell(this, useItem, spell, isCharge: true);

            if (spell != null)
            {
                GameLiving target = TargetObject as GameLiving;
                ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(this, spell, chargeEffectLine);

                if (spellHandler != null)
                {
                    if (!spellHandler.CheckBeginCast(target))
                        return;

                    if (IsOnHorse && !spellHandler.HasPositiveEffect)
                        IsOnHorse = false;

                    Stealth(false);

                    if (spellHandler.StartSpell(target, useItem))
                    {
                        bool castOk = spellHandler.StartReuseTimer;

                        if (spell.SubSpellID > 0)
                        {
                            Spell subspell = BolsterItemSpells.GetScaledSpell(this, useItem, SkillBase.GetSpellByID(spell.SubSpellID), isCharge: true);
                            if (subspell != null)
                            {
                                ISpellHandler subSpellHandler = ScriptMgr.CreateSpellHandler(this, subspell, chargeEffectLine);

                                if (subSpellHandler != null && subSpellHandler.CheckBeginCast(target))
                                    subSpellHandler.StartSpell(target, useItem);
                            }
                        }

                        if (type == 1)
                        {
                            if (useItem.MaxCharges > 0)
                            {
                                useItem.Charges--;
                                SendChargesRemaining(useItem, useItem.Charges, useItem.MaxCharges);
                            }
                        }
                        else
                        {
                            if (useItem.MaxCharges1 > 0)
                            {
                                useItem.Charges1--;
                                SendChargesRemaining(useItem, useItem.Charges1, useItem.MaxCharges1);
                            }
                        }

                        if (castOk)
                        {
                            TempProperties.SetProperty(LAST_CHARGED_ITEM_USE_TICK, CurrentRegion.Time);
                            TempProperties.SetProperty(ITEM_USE_DELAY, (long)(60000 * 2));
                            TempProperties.SetProperty(ITEM_REUSE_DELAY_PREFIX + useItem.Id_nb, CurrentRegion.Time);
                        }
                    }
                }
                else
                {
                    Out.SendMessage("Charge effect ID " + spell.ID + " is not implemented yet.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else
            {
                if (type == 1)
                {
                    Out.SendMessage("Charge effect ID " + useItem.SpellID + " not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    Out.SendMessage("Charge effect ID " + useItem.SpellID1 + " not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }


        /// <summary>
        /// Use a magical item's spell.
        /// </summary>
        /// <param name="item"></param>
        /// <param name="type"></param>
        protected virtual bool UseMagicalItem(DbInventoryItem item, int type)
        {
            if (item == null)
                return false;

            int cooldown = item.CanUseAgainIn;
            if (cooldown > 0 && Client.Account.PrivLevel == (uint)ePrivLevel.Player)
            {
                int minutes = cooldown / 60;
                int seconds = cooldown % 60;
                Out.SendMessage(String.Format("You must wait {0} to discharge this item!",
                        (minutes <= 0)
                            ? String.Format("{0} more seconds", seconds)
                            : String.Format("{0} more minutes and {1} seconds",
                                minutes, seconds)),
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);

                return false;
            }


            //Eden
            if (IsMezzed || (IsStunned && !(Steed != null && Steed.Name == "Forceful Zephyr")) || !IsAlive)
            {
                Out.SendMessage("You can't use anything in your state.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (CurrentSpellHandler != null)
            {
                Out.SendMessage("You are already casting a spell.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            SpellLine itemSpellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);

            if (itemSpellLine == null)
                return false;

            if (type == 1 || type == 0)
            {
                Spell spell = SkillBase.FindSpell(item.SpellID, itemSpellLine);

                if (spell != null)
                {
                    if (!GameInventoryItem.CanPlayerUseMagicalProperties(this, item) || GameInventoryItem.ExceedsBolsteredItemLevel(this, item))
                    {
                        Out.SendMessage("This item is too powerful for you to use its magical properties!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    Out.SendMessage(String.Format("You use {0}.", item.GetName(0, false)), eChatType.CT_Items, eChatLoc.CL_SystemWindow);

                    ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(this, spell, itemSpellLine);
                    if (spellHandler == null)
                        return false;

                    if (IsOnHorse && !spellHandler.HasPositiveEffect)
                        IsOnHorse = false;

                    Stealth(false);

                    if (spellHandler != null && spellHandler.CheckBeginCast(TargetObject as GameLiving))
                    {
                        CastSpell(spell, itemSpellLine);
                        TempProperties.SetProperty(LAST_USED_ITEM_SPELL, item);
                        //CurrentSpellHandler = spellHandler;
                        //CurrentSpellHandler.CastingCompleteEvent += new CastingCompleteCallback(OnAfterSpellCastSequence);
                        //spellHandler.CastSpell(item);
                        return true;
                    }
                }
            }
            return false;
        }

        public static bool CanPoisonWeapon(int objectType)
        {
            switch (objectType)
            {
                case (int)eObjectType.Crossbow:
                case (int)eObjectType.Thrown:
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Apply poison to weapon
        /// </summary>
        /// <param name="poisonPotion"></param>
        /// <param name="toItem"></param>
        /// <returns>true if applied</returns>
        public bool ApplyPoison(DbInventoryItem poisonPotion, DbInventoryItem toItem)
        {
            if (poisonPotion == null || toItem == null) return false;
            int envenomSpec = GetModifiedSpecLevel(Specs.Envenom);
            if (envenomSpec < 1)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ApplyPoison.CantUsePoisons"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            if (!GlobalConstants.IsWeapon(toItem.Object_Type))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ApplyPoison.PoisonsAppliedWeapons"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            if (!HasAbilityToUseItem(toItem.Template) || !CanPoisonWeapon(toItem.Object_Type))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ApplyPoison.CantPoisonWeapon"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            if (envenomSpec < poisonPotion.Level || BolsterLevel < poisonPotion.Level)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ApplyPoison.CantUsePoison"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            if (EffectListService.GetEffectOnTarget(this, eEffect.Mez) != null)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ApplyPoison.CantApplyRecentCombat"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            //if (toItem.PoisonCharges > 0)
            //{
            //	Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GameObjects.GamePlayer.ApplyPoison.CantReapplyPoison"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //	return false;
            //}

            //if (toItem.PoisonSpellID != 0)
            //{
            //	bool canApply = false;
            //	SpellLine poisonLine = SkillBase.GetSpellLine(GlobalSpellsLines.Mundane_Poisons);
            //	if (poisonLine != null)
            //	{
            //		List<Spell> spells = SkillBase.GetSpellList(poisonLine.KeyName);
            //		foreach (Spell spl in spells)
            //		{
            //			if (spl.ID == toItem.PoisonSpellID)
            //			{
            //				canApply = true;
            //				break;
            //			}
            //		}
            //	}
            //	if (canApply == false)
            //	{
            //		Out.SendMessage(string.Format("You can't poison your {0}!", toItem.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //		return false;
            //	}
            //}

            // Apply poison effect to weapon
            if (poisonPotion.PoisonSpellID != 0)
            {
                toItem.PoisonCharges = poisonPotion.PoisonCharges;
                toItem.PoisonMaxCharges = poisonPotion.PoisonMaxCharges;
                toItem.PoisonSpellID = poisonPotion.PoisonSpellID;
            }
            else
            {
                toItem.PoisonCharges = poisonPotion.Template.PoisonCharges;
                toItem.PoisonMaxCharges = poisonPotion.Template.PoisonMaxCharges;
                toItem.PoisonSpellID = poisonPotion.Template.PoisonSpellID;
            }
            Inventory.RemoveCountFromStack(poisonPotion, 1);
            InventoryLogging.LogInventoryAction(this, "(poison)", eInventoryActionType.Other, poisonPotion.Template);
            Out.SendMessage(string.Format("You apply {0} to {1}.", poisonPotion.GetName(0, false), toItem.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }

        #endregion

        #region Send/Say/Yell/Whisper/Messages

        public bool IsIgnoring(GameLiving source)
        {
            if (source is GamePlayer)
            {
                var sender = source as GamePlayer;
                // GMs cannot be ignored
                if (sender.Client.Account.PrivLevel >= 2)
                    return false;

                foreach (string Name in IgnoreList)
                {
                    // Check if the sender's current character is ignored
                    if (sender.Name == Name)
                        return true;

                    // Check if any other character on the sender's account is ignored
                    if (sender.Client?.Account?.Characters != null)
                    {
                        foreach (var character in sender.Client.Account.Characters)
                        {
                            if (character.Name == Name)
                                return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Delegate to be called when this player receives a text
        /// by someone sending something
        /// </summary>
        public delegate bool SendReceiveHandler(GamePlayer source, GamePlayer receiver, string str);

        /// <summary>
        /// Delegate to be called when this player is about to send a text
        /// </summary>
        public delegate bool SendHandler(GamePlayer source, GamePlayer receiver, string str);

        /// <summary>
        /// Event that is fired when the Player is about to send a text
        /// </summary>
        public event SendHandler OnSend;

        /// <summary>
        /// Event that is fired when the Player receives a Send text
        /// </summary>
        public event SendReceiveHandler OnSendReceive;

        /// <summary>
        /// Clears all send event handlers
        /// </summary>
        public void ClearOnSend()
        {
            OnSend = null;
        }

        /// <summary>
        /// Clears all OnSendReceive event handlers
        /// </summary>
        public void ClearOnSendReceive()
        {
            OnSendReceive = null;
        }

        /// <summary>
        /// This function is called when the Player receives a sent text
        /// </summary>
        /// <param name="source">GamePlayer that was sending</param>
        /// <param name="str">string that was sent</param>
        /// <returns>true if the string was received successfully, false if it was not received</returns>
        public virtual bool PrivateMessageReceive(GamePlayer source, string str)
        {
            var onSendReceive = OnSendReceive;

            if (onSendReceive != null && !onSendReceive(source, this, str))
                return false;

            if (IsIgnoring(source))
                return true;

            if (GameServer.ServerRules.IsAllowedToUnderstand(source, this))
            {
                if (source.Client.Account.PrivLevel > 1)
                    // Message: {0} [TEAM] sends, "{1}"
                    ChatUtil.SendGMMessage(Client, "Social.ReceiveMessage.Staff.SendsToYou", source.Name, str);
                else
                    // Message: {0} sends, "{1}"
                    ChatUtil.SendSendMessage(Client, "Social.ReceiveMessage.Private.Sends", source.Name, str);
            }
            else
            {
                // Message: {0} sends something in a language you don't understand.
                ChatUtil.SendSystemMessage(Client, "Social.ReceiveMessage.Private.FalseLanguage", source.Name);
                return true;
            }

            var afkmessage = TempProperties.GetProperty<string>(AFK_MESSAGE);
            if (afkmessage != null)
            {
                if (afkmessage == string.Empty)
                {
                    // Message: {0} is currently AFK.
                    ChatUtil.SendSystemMessage(source.Client, "Social.ReceiveMessage.AFK.PlayerAFK", Name);
                }
                else
                {
                    // Message: {0} is currently AFK.
                    ChatUtil.SendSystemMessage(source.Client, "Social.ReceiveMessage.AFK.PlayerAFK", Name);
                    // Message: <AFK> {0} sends, "{1}"
                    ChatUtil.SendSendMessage(source.Client, "Social.ReceiveMessage.AFK.Sends", Name, afkmessage);
                }
            }

            return true;
        }

        /// <summary>
        /// Sends a text to a target
        /// </summary>
        /// <param name="target">The target of the send</param>
        /// <param name="str">string to send (without any "xxx sends:" in front!!!)</param>
        /// <returns>true if text was sent successfully</returns>
        public virtual bool SendPrivateMessage(GamePlayer target, string str)
        {
            if (target == null || str == null)
                return false;

            SendHandler onSend = OnSend;
            if (onSend != null && !onSend(this, target, str))
                return false;

            if (!target.PrivateMessageReceive(this, str))
            {
                // Message: {0} doesn't seem to understand you!
                ChatUtil.SendSystemMessage(Client, "Social.SendMessage.Private.DontUnderstandYou", target.Name);
                return false;
            }

            if (Client.Account.PrivLevel == 1 && target.Client.Account.PrivLevel > 1 && target.IsAnonymous)
                return true;

            // Message: You send, "{0}" to {1}.
            ChatUtil.SendSendMessage(Client, "Social.SendMessage.Private.YouSendTo", str, target.Name);

            return true;
        }

        /// <summary>
        /// This function is called when the Player receives a Say text!
        /// </summary>
        /// <param name="source">The source living saying something</param>
        /// <param name="str">the text that was said</param>
        /// <returns>true if received successfully</returns>
        public override bool SayReceive(GameLiving source, string str)
        {
            if (!base.SayReceive(source, str))
                return false;
            if (IsIgnoring(source))
                return true;

            if (GameServer.ServerRules.IsAllowedToUnderstand(source, this) || Properties.ENABLE_DEBUG)
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.SayReceive.Says", source.GetName(0, false), str),
                    eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            else
                Out.SendMessage(
                    LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.SayReceive.FalseLanguage", source.GetName(0, false)),
                    eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            return true;
        }

        /// <summary>
        /// Call this function to make the player say something
        /// </summary>
        /// <param name="str">string to say</param>
        /// <returns>true if said successfully</returns>
        public override bool Say(string str)
        {
            if (!GameServer.ServerRules.IsAllowedToSpeak(this, "talk"))
                return false;
            if (!base.Say(str))
                return false;


            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Say.YouSay", str), eChatType.CT_Say,
                eChatLoc.CL_ChatWindow);
            return true;
        }

        /// <summary>
        /// This function is called when the player hears a yell
        /// </summary>
        /// <param name="source">the source living yelling</param>
        /// <param name="str">string that was yelled</param>
        /// <returns>true if received successfully</returns>
        public override bool YellReceive(GameLiving source, string str)
        {
            if (!base.YellReceive(source, str))
                return false;
            if (IsIgnoring(source))
                return true;
            if (GameServer.ServerRules.IsAllowedToUnderstand(source, this))
                Out.SendMessage(source.GetName(0, false) + " yells, \"" + str + "\"", eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            else
                Out.SendMessage(source.GetName(0, false) + " yells something in a language you don't understand.", eChatType.CT_Say,
                    eChatLoc.CL_ChatWindow);
            return true;
        }

        /// <summary>
        /// Call this function to make the player yell something
        /// </summary>
        /// <param name="str">string to yell</param>
        /// <returns>true if yelled successfully</returns>
        public override bool Yell(string str)
        {
            if (!GameServer.ServerRules.IsAllowedToSpeak(this, "yell"))
                return false;
            if (!base.Yell(str))
                return false;
            Out.SendMessage("You yell, \"" + str + "\"", eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            return true;
        }

        /// <summary>
        /// This function is called when the player hears a whisper
        /// from some living
        /// </summary>
        /// <param name="source">Source that was living</param>
        /// <param name="str">string that was whispered</param>
        /// <returns>true if whisper was received successfully</returns>
        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (!base.WhisperReceive(source, str))
                return false;
            if (IsIgnoring(source))
                return true;
            if (GameServer.ServerRules.IsAllowedToUnderstand(source, this))
                Out.SendMessage(source.GetName(0, false) + " whispers to you, \"" + str + "\"", eChatType.CT_Say,
                    eChatLoc.CL_ChatWindow);
            else
                Out.SendMessage(source.GetName(0, false) + " whispers something in a language you don't understand.",
                    eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            return true;
        }

        /// <summary>
        /// Call this function to make the player whisper to someone
        /// </summary>
        /// <param name="target">GameLiving to whisper to</param>
        /// <param name="str">string to whisper</param>
        /// <returns>true if whispered successfully</returns>
        public override bool Whisper(GameObject target, string str)
        {
            if (target == null)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Whisper.SelectTarget"), eChatType.CT_System,
                    eChatLoc.CL_ChatWindow);
                return false;
            }
            if (!GameServer.ServerRules.IsAllowedToSpeak(this, "whisper"))
                return false;
            if (!base.Whisper(target, str))
                return false;
            if (target is GamePlayer)
                Out.SendMessage("You whisper, \"" + str + "\" to " + target.GetName(0, false), eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            return true;
        }

        /// <summary>
        /// A message to this player from some piece of code (message to ourself)
        /// </summary>
        /// <param name="message"></param>
        /// <param name="chatType"></param>
        public override void MessageToSelf(string message, eChatType chatType)
        {
            Out.SendMessage(message, chatType, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// A message sent to all objects within a set radius of the triggering entity (e.g., MessageToArea)
        /// </summary>
        /// <param name="source">The originating source of the message</param>
        /// <param name="message">The content of the message</param>
        /// <param name="chatType">The message type (e.g., CT_Say, CT_Spell)</param>
        /// <param name="chatLocation">The UI element to display the message in (e.g., CL_SystemWindow)</param>
        public virtual void MessageFromArea(GameObject source, string message, eChatType chatType, eChatLoc chatLocation)
        {
            Out.SendMessage(message, chatType, chatLocation);
        }

        #endregion

        #region Steed

        /// <summary>
        /// Holds the GameLiving that is the steed of this player as weakreference
        /// </summary>
        protected WeakReference m_steed;
        /// <summary>
        /// Holds the Steed of this player
        /// </summary>
        public GameNPC Steed
        {
            get { return m_steed.Target as GameNPC; }
            set { m_steed.Target = value; }
        }

        /// <summary>
        /// Delegate callback to be called when the player
        /// tries to mount a steed
        /// </summary>
        public delegate bool MountSteedHandler(GamePlayer rider, GameNPC steed, bool forced);

        /// <summary>
        /// Event will be fired whenever the player tries to
        /// mount a steed
        /// </summary>
        public event MountSteedHandler OnMountSteed;
        /// <summary>
        /// Clears all MountSteed handlers
        /// </summary>
        public void ClearMountSteedHandlers()
        {
            OnMountSteed = null;
        }

        /// <summary>
        /// Mounts the player onto a steed
        /// </summary>
        /// <param name="steed">the steed to mount</param>
        /// <param name="forced">true if the mounting can not be prevented by handlers</param>
        /// <returns>true if mounted successfully or false if not</returns>
        public virtual bool MountSteed(GameNPC steed, bool forced)
        {
            // Sanity 'coherence' checks
            if (Steed != null)
                if (!DismountSteed(forced))
                    return false;
            
            if (IsOnHorse)
                IsOnHorse = false;

            if (!steed.RiderMount(this, forced) && !forced)
                return false;

            if (OnMountSteed != null && !OnMountSteed(this, steed, forced) && !forced)
                return false;

            // Standard checks, as specified in rules
            if (GameServer.ServerRules.ReasonForDisallowMounting(this) != string.Empty && !forced)
                return false;

            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player == null) continue;
                player.Out.SendRiding(this, steed, false);
            }

            return true;
        }

        /// <summary>
        /// Delegate callback to be called whenever the player tries
        /// to dismount from a steed
        /// </summary>
        public delegate bool DismountSteedHandler(GamePlayer rider, GameLiving steed, bool forced);

        /// <summary>
        /// Event will be fired whenever the player tries to dismount
        /// from a steed
        /// </summary>
        public event DismountSteedHandler OnDismountSteed;
        /// <summary>
        /// Clears all DismountSteed handlers
        /// </summary>
        public void ClearDismountSteedHandlers()
        {
            OnDismountSteed = null;
        }

        /// <summary>
        /// Dismounts the player from it's steed.
        /// </summary>
        /// <param name="forced">true if the dismounting should not be prevented by handlers</param>
        /// <returns>true if the dismount was successful, false if not</returns>
        public virtual bool DismountSteed(bool forced)
        {
            if (Steed == null)
                return false;
            if (Steed.Name == "Forceful Zephyr" && !forced) return false;
            if (OnDismountSteed != null && !OnDismountSteed(this, Steed, forced) && !forced)
                return false;
            GameObject steed = Steed;
            if (!Steed.RiderDismount(forced, this) && !forced)
                return false;

            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player == null) continue;
                player.Out.SendRiding(this, steed, true);
            }
            return true;
        }

        /// <summary>
        /// Returns if the player is riding or not
        /// </summary>
        /// <returns>true if on a steed, false if not</returns>
        public virtual bool IsRiding
        {
            get { return Steed != null; }
        }

        public void SwitchSeat(int slot)
        {
            if (Steed == null)
                return;

            if (Steed.Riders[slot] != null)
                return;

            Out.SendMessage("You switch to seat " + slot + ".", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            GameNPC steed = Steed;
            steed.RiderDismount(true, this);
            steed.RiderMount(this, true, slot);
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player == null) continue;
                player.Out.SendRiding(this, steed, false);
            }
        }

        #endregion

        #region Add/Move/Remove

        /// <summary>
        /// Called to create an player in the world and send the other
        /// players around this player an update
        /// </summary>
        /// <returns>true if created, false if creation failed</returns>
        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
            {
                if (log.IsErrorEnabled)
                    log.Error($"Failed to add player to world: {this}");

                return false;
            }

            RefreshCachedHealthPercentGroupWindow();
            movementComponent.ForceUpdatePosition();
            m_invulnerabilityTick = 0;

            foreach (GamePlayer playerInRadius in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                // Prevents players from seeing stealthed GMs during their loading time.
                if (playerInRadius != this && playerInRadius.CanDetect(this))
                    playerInRadius.Out.SendPlayerCreate(this);
            }

            BroadcastEquipmentUpdate();
            UpdateEncumbrance(true);

            // display message
            if (SpecPointsOk == false)
            {
                log.Debug(Name + " is told spec points are incorrect!");
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language,"GamePlayer.AddToWorld.SpecsPointsIncorrect"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                SpecPointsOk = true;
            }

            (CurrentRegion as BaseInstance)?.OnPlayerEnterInstance(this);
            AppealMgr.OnPlayerEnter(this);
            RefreshItemBonuses();
            LastPositionUpdatePacketReceivedTime = GameLoop.GameLoopTime;
            LastPlayerActivityTime = GameLoop.GameLoopTime;
            PeriodicQuestService.OnPlayerJoin(this);
            ClientService.Instance.OnPlayerJoin(this);

            // Load contender progression from database (safe if no progression exists).
            // The first world entry after a load uses the row the load already read off the game loop.
            LoginRow<DbContenderProgression> prefetchedProgression = _loginContenderProgression;
            _loginContenderProgression = null;

            if (prefetchedProgression != null)
                ContenderReputation.LoadProgression(this, prefetchedProgression.Value);
            else
                ContenderReputation.LoadProgression(this);

            if (RestedExperience?.RestedBuffer > 0)
            {
                // Add rested effect when player enters the world
                ECSGameEffectInitParams effectInitParams = new ECSGameEffectInitParams(this, 0, 1.0);
                var restedEffect = ECSGameEffectFactory.Create(effectInitParams, static (in ECSGameEffectInitParams i) => new RestedECSAbilityEffect(i));

                // Set initial state based on current buffer
                if (RestedExperience.RestedBuffer <= 0)
                {
                    restedEffect.Disable();
                }
            }

            // Process login rewards
            ProcessLoginRewards();

            return true;
        }

        /// <summary>
        /// Processes login rewards when the player enters the world
        /// </summary>
        private void ProcessLoginRewards()
        {
            lock (_loginRewardsLock)
            {
                foreach (var loginReward in _loginRewards)
                {
                    if (loginReward.Deleted) continue;

                    bool handled = false;
                    try
                    {
                        // Handle different reward types
                        switch (loginReward.Type.ToLower())
                        {
                            case "gold":
                            case "money":
                            case "bug_reward_gold":
                                if (long.TryParse(loginReward.Data, out long moneyReward))
                                {
                                    AddMoney(EMoneySource.Mail, moneyReward);
                                    Out.SendMessage(loginReward.Message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                    handled = true;
                                }
                                else
                                {
                                    try
                                    {
                                        using var doc = JsonDocument.Parse(loginReward.Data);
                                        if (doc.RootElement.TryGetProperty("moneyReward", out var moneyProp) &&
                                            moneyProp.ValueKind == JsonValueKind.Number &&
                                            moneyProp.TryGetInt64(out moneyReward))
                                        {
                                            AddMoney(EMoneySource.Mail, moneyReward);
                                            Out.SendMessage(loginReward.Message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                            handled = true;
                                            break;
                                        }

                                        if (doc.RootElement.TryGetProperty("copperReward", out var copperProp) &&
                                            copperProp.ValueKind == JsonValueKind.Number &&
                                            copperProp.TryGetInt64(out moneyReward))
                                        {
                                            AddMoney(EMoneySource.Mail, moneyReward);
                                            Out.SendMessage(loginReward.Message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                            handled = true;
                                            break;
                                        }

                                        if (log.IsWarnEnabled)
                                            log.Warn($"Missing or invalid money reward in login reward JSON: {loginReward.Data} {Name}");
                                    }
                                    catch (JsonException)
                                    {
                                        if (log.IsWarnEnabled)
                                            log.Warn($"Invalid money reward data for login reward: {loginReward.Data} {Name}");
                                    }
                                }
                                break;
                            case "rp":
                                if (int.TryParse(loginReward.Data, out int realmPoints))
                                {
                                    GainRealmPoints(realmPoints);
                                    Out.SendMessage(loginReward.Message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                    handled = true;
                                }
                                else
                                {
                                    if (log.IsWarnEnabled)
                                        log.Warn($"Invalid realm points data for login reward: {loginReward.Data} {Name}");
                                }
                                break;
                            case "xp":
                            case "quality_assessment_xp":
                                {
                                    if (int.TryParse(loginReward.Data, out int xp))
                                    {
                                        GainExperience(new(this, xp, 0, 0, 0, 0, 0, false, false, eXPSource.Other));
                                        Out.SendMessage(loginReward.Message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                        handled = true;
                                    }
                                    else
                                    {
                                        try
                                        {
                                            using var doc = JsonDocument.Parse(loginReward.Data);

                                            if (doc.RootElement.TryGetProperty("xpReward", out var xpProp) &&
                                                xpProp.ValueKind == JsonValueKind.Number &&
                                                xpProp.TryGetInt32(out xp))
                                            {
                                                GainExperience(new(this, xp, 0, 0, 0, 0, 0, false, false, eXPSource.Other));
                                                Out.SendMessage(loginReward.Message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                                handled = true;
                                                break;
                                            }

                                            if (log.IsWarnEnabled)
                                                log.Warn($"Missing or invalid xpReward in login reward JSON: {loginReward.Data} {Name}");
                                        }
                                        catch (JsonException ee)
                                        {
                                            if (log.IsWarnEnabled)
                                                log.Warn($"Invalid xp data for login reward: {loginReward.Data} {Name}");
                                        }
                                    }
                                    break;
                                }
                            case "crafting_skill_points":
                                try
                                {
                                    var skillData = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(loginReward.Data);
                                    if (skillData != null)
                                    {
                                        var enhancementType = (eCraftingSkill)((JsonElement)skillData["enhancementType"]).GetInt32();
                                        int itemLevel = 0;
                                        bool freePass = false;
                                        if (skillData.ContainsKey("itemLevel"))
                                            itemLevel = ((JsonElement)skillData["itemLevel"]).GetInt32();
                                        else
                                            freePass = true; // TODO: Delete me after November

                                        var currentCraftingSkillValue = GetCraftingSkillValue(enhancementType);
                                        if (freePass || itemLevel > 0 && currentCraftingSkillValue < itemLevel * Properties.ENHANCE_DIFFERENCE_TO_EARN_SKILLUPS)
                                        {
                                            var skillPoints = ((JsonElement)skillData["skillPoints"]).GetInt32();
                                            var secondarySkills = ((JsonElement)skillData["secondarySkills"]).EnumerateArray().Select(x => (eCraftingSkill)x.GetInt32()).ToArray();
                                            // Award main skill points
                                            GainCraftingSkill(enhancementType, skillPoints);

                                            // Award secondary skill points
                                            foreach (var skill in secondarySkills)
                                            {
                                                GainCraftingSkill(skill, skillPoints);
                                            }

                                            // Update crafting skills display
                                            Out.SendUpdateCraftingSkills();

                                            // Send the message
                                            Out.SendMessage(loginReward.Message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                                            if (log.IsDebugEnabled)
                                                log.Debug($"Awarded {skillPoints} crafting skill points ({enhancementType}) to offline player {Name}");
                                        }
                                        // no message if they were too high to gain skillups

                                        handled = true;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    if (log.IsWarnEnabled)
                                        log.Warn($"Error processing crafting skill points reward for player {Name}: {ex.Message}");
                                }
                                break;
                            default:
                                // Handle other reward types here
                                Out.SendMessage(loginReward.Message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                break;
                        }
                        if (handled) {
                            // Mark reward as deleted and save to database
                            loginReward.Deleted = true;
                            loginReward.Dirty = true;
                            GameServer.Database.SaveObject(loginReward);

                            if (log.IsDebugEnabled)
                                log.Debug($"Processed login reward for player {Name}: Type={loginReward.Type}, Message={loginReward.Message}");
                        }
                    }
                    catch (Exception ex)
                    {
                        if (log.IsErrorEnabled)
                            log.Error($"Error processing login reward for player {Name}: {ex.Message}", ex);
                    }
                } 
            }
        }

        /// <summary>
        /// Called to remove the item from the world. Also removes the
        /// player visibly from all other players around this one
        /// </summary>
        /// <returns>true if removed, false if removing failed</returns>
        public override bool RemoveFromWorld()
        {
            if (!CharacterClass.RemoveFromWorld())
                return false;

            DismountSteed(true);

            if (!base.RemoveFromWorld())
                return false;

            if (CurrentRegion.GetZone(X, Y) == null)
                MoveToBind();

            if (m_invulnerabilityTimer != null)
            {
                m_invulnerabilityTimer.Stop();
                m_invulnerabilityTimer = null;
            }

            UpdateWaterBreathState(eWaterBreath.None);

            if (IsOnHorse)
                IsOnHorse = false;

            if (CurrentRegion is BaseInstance instance)
                instance.OnPlayerLeaveInstance(this);
            

            Duel?.Stop();
            ClientService.Instance.OnPlayerLeave(this);
            return true;
        }

        /// <summary>
        /// Marks this player as deleted
        /// </summary>
        public override void Delete()
        {
            CleanupOnDisconnect();
            base.Delete();
        }

        /// <summary>
        /// The property to save debug mode on region change
        /// </summary>
        public const string DEBUG_MODE_PROPERTY = "Player.DebugMode";

        /// <summary>
        /// This function moves a player to a specific region and
        /// specific coordinates.
        /// </summary>
        /// <param name="regionID">RegionID to move to</param>
        /// <param name="x">X target coordinate</param>
        /// <param name="y">Y target coordinate</param>
        /// <param name="z">Z target coordinate (0 to put player on floor)</param>
        /// <param name="heading">Target heading</param>
        /// <returns>true if move succeeded, false if failed</returns>
        public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
        {
            // A dead player must remain in the region where they died. In particular,
            // do not let a zone point move the corpse into the destination region.
            if (regionID != CurrentRegionID && !IsAlive)
                return false;

            
            Salvage.StopWork(this);
            this.craftComponent?.StopCraft();

            // If we are jumping somewhere away from our house not using house.Exit, we need to make the server know we have left the house.
            if ((CurrentHouse != null || InHouse) && CurrentHouse.RegionID != regionID)
            {
                InHouse = false;
                CurrentHouse = null;
            }

            if (IsOnHorse)
                IsOnHorse = false;

            Region rgn = WorldMgr.GetRegion(regionID);

            if (rgn == null || !GameServer.ServerRules.IsAllowedToZone(this, rgn))
                return false;

            Zone targetZone = rgn.GetZone(x, y);
            if (targetZone == null)
                return false;

            if (!HomelandProtection.CheckAccess(this, targetZone, moveToBind: false))
                return false;

            if (targetZone.IsRvR && !RealmSwitchingTimer.HasMinimumBtClientRvrVersion(this))
            {
                RealmSwitchingTimer.SendBtClientVersionDeniedMessage(this);
                return false;
            }

            UpdateWaterBreathState(eWaterBreath.None);
            SiegeWeapon?.ReleaseControl();

            if (regionID != CurrentRegionID)
            {
                GameEventMgr.Notify(GameLivingEvent.RegionChanging, this);

                if (!RemoveFromWorld())
                    return false;

                CurrentRegion.Notify(RegionEvent.PlayerLeave, CurrentRegion, new RegionPlayerEventArgs(this));

                if (ControlledBrain != null)
                {
                    if (CurrentRegionID == OldThidranki.RegionId || regionID == OldThidranki.RegionId || rgn.IsCapitalCity)
                        CommandNpcRelease(true);
                    else if (ControlledBrain.Body != null)
                    {
                        if (EffectListService.GetEffectOnTarget(ControlledBrain.Body, eEffect.Charm, eSpellType.Charm) != null)
                            CommandNpcRelease(true);
                        else
                            ControlledBrain.Body.MoveToRegionPreservingState(regionID, x, y, z, heading);
                    }
                }
            }
            else
            {
                if (Steed != null)
                    DismountSteed(true);
            }

            CurrentSpeed = 0;
            X = x;
            Y = y;
            Z = z;
            Heading = heading;
            IsSitting = false;
            movementComponent.ForceUpdatePosition();

            if (regionID != CurrentRegionID)
            {
                CurrentRegionID = regionID;
                Client.ActiveKeepHookPointComponent = null;
                Out.SendRegionChanged();
                return true;
            }

            Out.SendPlayerJump(false);
            BroadcastEquipmentUpdate();

            if (IsUnderwater)
                IsDiving = true;

            if (ControlledBrain == null)
                return true;

            Point2D point = GetPointFromHeading(Heading, 64);
            IControlledBrain petBrain = ControlledBrain;

            if (petBrain == null)
                return true;

            GameNPC pet = petBrain.Body;

            if (pet.MaxSpeedBase <= 0)
                return true;

            // MoveTo is also used when a player boards a siege weapon. A pet commanded
            // to stay must keep its position instead of being teleported beside its owner.
            if (petBrain.WalkState == eWalkState.Stay)
                return true;

            pet.MoveInRegion(CurrentRegionID, point.X, point.Y, Z + 10, (ushort) ((Heading + 2048) % 4096));
            return true;
        }

        public virtual bool MoveToBind()
        {
            if (!GameServer.ServerRules.IsAllowedToMoveToBind(this))
                return false;

            ValidateBind();
            return MoveTo((ushort) BindRegion, BindXpos, BindYpos, BindZpos, (ushort) BindHeading);
        }

        public void ValidateBind()
        {
            Region region = WorldMgr.GetRegion((ushort) BindRegion);

            if (region != null && GameServer.ServerRules.IsAllowedToZone(this, region) && region.GetZone(BindXpos, BindYpos) != null)
                return;

            if (log.IsErrorEnabled)
                log.Error($"Unknown bind point (Bind: {BindXpos},{BindYpos} in {BindRegion}) (Player: {this})");

            // This method wasn't meant to be used this way, but this is good enough for now.
            GameEvents.StartupLocations.CharacterCreation(null, null, new CharacterEventArgs(DBCharacter, Client));
        }

        #endregion

        #region Group/Friendlist/guild

        private Guild m_guild;
        private DbGuildRank m_guildRank;

        /// <summary>
        /// Gets or sets the player's guild
        /// </summary>
        public Guild Guild
        {
            get => m_guild;
            set
            {
                if (value == null)
                    m_guild.RemoveOnlineMember(this);

                m_guild = value;

                // Update guild name for all players if client is playing.
                if (ObjectState == eObjectState.Active)
                {
                    Out.SendUpdatePlayer();

                    foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        if (player != this)
                        {
                            player.Out.SendObjectRemove(this);
                            player.Out.SendPlayerCreate(this);
                            player.Out.SendLivingEquipmentUpdate(this);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Gets or sets the player's guild rank
        /// </summary>
        public DbGuildRank GuildRank
        {
            get { return m_guildRank; }
            set
            {
                m_guildRank = value;
                if (value != null && DBCharacter != null)
                    DBCharacter.GuildRank = value.RankLevel;//maybe mistake here and need to change and make an index var
            }
        }

        /// <summary>
        /// Gets or sets the database guildid of this player
        /// (delegate to DBCharacter)
        /// </summary>
        public string GuildID
        {
            get { return DBCharacter != null ? DBCharacter.GuildID : string.Empty; }
            set { if (DBCharacter != null) DBCharacter.GuildID = value; }
        }

        /// <summary>
        /// Gets or sets the player's guild flag
        /// (delegate to DBCharacter)
        /// </summary>
        public bool ClassNameFlag
        {
            get { return DBCharacter != null ? DBCharacter.FlagClassName : false; }
            set { if (DBCharacter != null) DBCharacter.FlagClassName = value; }
        }

        /// <summary>
        /// true if this player is looking for a group
        /// </summary>
        protected bool m_lookingForGroup;
        /// <summary>
        /// true if this player want to receive loot with autosplit between members of group
        /// </summary>
        protected bool m_autoSplitLoot = true;

        /// <summary>
        /// Gets or sets the LookingForGroup flag in this player
        /// </summary>
        public bool LookingForGroup
        {
            get { return m_lookingForGroup; }
            set { m_lookingForGroup = value; }
        }

        /// <summary>
        /// Gets/sets the autosplit for loot
        /// </summary>
        public bool AutoSplitLoot
        {
            get { return m_autoSplitLoot; }
            set { m_autoSplitLoot = value; }
        }

        /// <summary>
        /// Gets or sets the IgnoreList of a Player
        /// (delegate to PlayerCharacter)
        /// </summary>
        public ArrayList IgnoreList
        {
            get
            {
                if (SerializedIgnoreList.Length > 0)
                    return new ArrayList(SerializedIgnoreList);
                return new ArrayList(0);
            }
            set
            {
                if (value == null)
                    SerializedIgnoreList = new string[0];
                else
                    SerializedIgnoreList = value.OfType<string>().ToArray();

                if (DBCharacter != null)
                    GameServer.Database.SaveObject(DBCharacter);
            }
        }

        /// <summary>
        /// Modifies the friend list of this player
        /// </summary>
        /// <param name="friendName">the friend name</param>
        /// <param name="remove">true to remove this friend, false to add it</param>
        public void ModifyIgnoreList(string Name, bool remove)
        {
            ArrayList currentIgnores = IgnoreList;
            if (remove && currentIgnores != null)
            {
                if (currentIgnores.Contains(Name))
                {
                    currentIgnores.Remove(Name);
                    IgnoreList = currentIgnores;
                }
            }
            else
            {
                if (!currentIgnores.Contains(Name))
                {
                    currentIgnores.Add(Name);
                    IgnoreList = currentIgnores;
                }
            }
        }

        #endregion

        #region X/Y/Z/Region/Realm/Position...

        /// <summary>
        /// Holds all areas this player is currently within
        /// </summary>
        private List<IArea> _currentAreas = new();
        private List<IArea> _areaBuffer = new();

        /// <summary>
        /// Holds all areas this player is currently within
        /// </summary>
        public override List<IArea> CurrentAreas
        {
            get => _currentAreas;
            set => _currentAreas = value;
        }

        /// <summary>
        /// Property that saves last maximum Z value
        /// </summary>
        public const string MAX_LAST_Z = "max_last_z";

        /// <summary>
        /// The base speed of the player
        /// </summary>
        public const int PLAYER_BASE_SPEED = 191;

        private long _nextAreaUpdateTick;

        public virtual void CheckAreas(Zone newZone)
        {
            // Uses a double-buffer swap.

            if (GameLoop.GameLoopTime <= _nextAreaUpdateTick)
                return;

            List<IArea> activeAreas = CurrentAreas;
            List<IArea> areasOfZone = CurrentRegion.GetAreasOfZone(newZone, this, true);

            _areaBuffer.Clear();

            for (int i = 0; i < activeAreas.Count; i++)
            {
                IArea area = activeAreas[i];

                if (!areasOfZone.Contains(area))
                    area.OnPlayerLeave(this);
                else
                    _areaBuffer.Add(area);
            }

            for (int i = 0; i < areasOfZone.Count; i++)
            {
                IArea area = areasOfZone[i];

                if (!activeAreas.Contains(area))
                {
                    area.OnPlayerEnter(this);
                    _areaBuffer.Add(area);
                }
            }

            _areaBuffer = Interlocked.Exchange(ref _currentAreas, _areaBuffer);

            const int UPDATE_INTERVAL = 2000;
            _nextAreaUpdateTick = GameLoop.GameLoopTime + UPDATE_INTERVAL;
        }

        /// <summary>
        /// Gets the current position of this player
        /// </summary>
        public override int X
        {
            set
            {
                base.X = value;

                if (DBCharacter != null)
                    DBCharacter.Xpos = base.X;
            }
        }

        /// <summary>
        /// Gets the current position of this player
        /// </summary>
        public override int Y
        {
            set
            {
                base.Y = value;

                if (DBCharacter != null)
                    DBCharacter.Ypos = base.Y;
            }
        }

        /// <summary>
        /// Gets the current position of this player
        /// </summary>
        public override int Z
        {
            set
            {
                base.Z = value;

                if (DBCharacter != null)
                    DBCharacter.Zpos = base.Z;
            }
        }

        /// <summary>
        /// Gets or sets the current speed of this player
        /// </summary>
        public override short CurrentSpeed
        {
            set => base.CurrentSpeed = value;
        }

        public short FallSpeed { get; set; }
        public PlayerPositionUpdateHandler.StateFlags StateFlags { get; set; }
        public PlayerPositionUpdateHandler.ActionFlags ActionFlags { get; set; }

        /// <summary>
        /// Gets or sets the region of this player
        /// </summary>
        public override Region CurrentRegion
        {
            set
            {
                base.CurrentRegion = value;
                if (DBCharacter != null) DBCharacter.Region = CurrentRegionID;
            }
        }

        public Zone LastPositionUpdateZone { get; set; }
        public long LastPlayerActivityTime { get; set; }

        /// <summary>
        /// Holds the players max Z for fall damage
        /// </summary>
        private int m_maxLastZ;

        /// <summary>
        /// Gets or sets the players max Z for fall damage
        /// </summary>
        public int MaxLastZ
        {
            get { return m_maxLastZ; }
            set { m_maxLastZ = value; }
        }

        /// <summary>
        /// Gets or sets the realm of this player
        /// </summary>
        public override eRealm Realm
        {
            get { return DBCharacter != null ? (eRealm)DBCharacter.Realm : base.Realm; }
            set
            {
                base.Realm = value;
                if (DBCharacter != null) DBCharacter.Realm = (byte)value;
            }
        }

        /// <summary>
        /// Gets or sets the heading of this player
        /// </summary>
        public override ushort Heading
        {
            set
            {
                base.Heading = value;

                if (DBCharacter != null)
                    DBCharacter.Direction = value;

                attackComponent.attackAction.OnHeadingUpdate();
            }
        }

        protected bool m_climbing;
        /// <summary>
        /// Gets/sets the current climbing state
        /// </summary>
        public bool IsClimbing
        {
            get { return m_climbing; }
            set
            {
                if (value == m_climbing) return;
                m_climbing = value;
            }
        }

        protected bool m_swimming;
        /// <summary>
        /// Gets/sets the current swimming state
        /// </summary>
        public virtual bool IsSwimming
        {
            get { return m_swimming; }
            set
            {
                if (value == m_swimming) return;
                m_swimming = value;
                Notify(GamePlayerEvent.SwimmingStatus, this);
                //Handle Lava Damage
                if (m_swimming && CurrentZone.IsLava == true)
                {
                    if (m_lavaBurningTimer == null)
                    {
                        m_lavaBurningTimer = new ECSGameTimer(this);
                        m_lavaBurningTimer.Callback = new ECSGameTimer.ECSTimerCallback(LavaBurnTimerCallback);
                        m_lavaBurningTimer.Interval = 2000;
                        m_lavaBurningTimer.Start(1);
                    }
                }
                if (!m_swimming && CurrentZone.IsLava == true && m_lavaBurningTimer != null)
                {
                    m_lavaBurningTimer.Stop();
                    m_lavaBurningTimer = null;
                }
            }
        }

        protected long m_beginDrowningTick;
        protected eWaterBreath m_currentWaterBreathState;

        protected int DrowningTimerCallback(ECSGameTimer callingTimer)
        {
            if (!IsAlive)
            {
                Out.SendCloseTimerWindow();
                return 0;
            }

            if (ObjectState != eObjectState.Active)
                return 0;

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.DrowningTimerCallback.CannotBreath"), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.DrowningTimerCallback.Take5%Damage"), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);

            if (GameLoop.GameLoopTime - m_beginDrowningTick > 15000)
            {
                TakeDamage(null, eDamageType.Natural, MaxHealth, 0);
                Out.SendCloseTimerWindow();
                return 0;
            }
            else
                TakeDamage(null, eDamageType.Natural, MaxHealth / 20, 0);

            return 1000;
        }

        protected ECSGameTimer m_drowningTimer;
        protected ECSGameTimer m_holdBreathTimer;
        protected ECSGameTimer m_lavaBurningTimer;
        /// <summary>
        /// The diving state of this player
        /// </summary>
        protected bool m_diving;

        public bool IsDiving
        {
            get => m_diving;
            set
            {
                // Force the diving state instead of trusting the client.
                if (!value)
                    value = IsUnderwater;

                if (value && !CurrentZone.IsDivingEnabled && Client.Account.PrivLevel == 1)
                {
                    Z += 1;
                    Out.SendPlayerJump(false);
                    return;
                }

                if (m_diving == value)
                    return;

                m_diving = value;

                if (m_diving)
                {
                    if (!CanBreathUnderWater)
                        UpdateWaterBreathState(eWaterBreath.Holding);
                }
                else
                    UpdateWaterBreathState(eWaterBreath.None);
            }
        }

        protected bool m_canBreathUnderwater;
        public bool CanBreathUnderWater
        {
            get => m_canBreathUnderwater;
            set
            {
                if (m_canBreathUnderwater == value)
                    return;

                m_canBreathUnderwater = value;

                if (IsDiving)
                {
                    if (m_canBreathUnderwater)
                        UpdateWaterBreathState(eWaterBreath.None);
                    else
                        UpdateWaterBreathState(eWaterBreath.Holding);
                }
            }
        }

        public void UpdateWaterBreathState(eWaterBreath state)
        {
            if (Client.Account.PrivLevel != 1)
                return;

            switch (state)
            {
                case eWaterBreath.None:
                {
                    m_holdBreathTimer.Stop();
                    m_drowningTimer.Stop();
                    Out.SendCloseTimerWindow();
                    break;
                }
                case eWaterBreath.Holding:
                {

                    m_drowningTimer.Stop();

                    if (!m_holdBreathTimer.IsAlive)
                    {
                        Out.SendTimerWindow("Holding Breath", 30);
                        m_holdBreathTimer.Start(30000);
                    }

                    break;
                }
                case eWaterBreath.Drowning:
                {
                    if (m_holdBreathTimer.IsAlive)
                    {
                        m_holdBreathTimer.Stop();

                        if (!m_drowningTimer.IsAlive)
                        {
                            Out.SendTimerWindow("Drowning", 15);
                            m_beginDrowningTick = CurrentRegion.Time;
                            m_drowningTimer.Start(0);
                        }
                    }
                    else
                    {
                        // In case the player gets out of water right before the timer is stopped (and ticks instead).
                        UpdateWaterBreathState(eWaterBreath.None);
                        return;
                    }

                    break;
                }
            }

            m_currentWaterBreathState = state;
        }

        protected int LavaBurnTimerCallback(ECSGameTimer callingTimer)
        {
            if (!IsAlive || ObjectState != eObjectState.Active || !IsSwimming)
                return 0;

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.LavaBurnTimerCallback.YourInLava"), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.LavaBurnTimerCallback.Take34%Damage"), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);

            if (Client.Account.PrivLevel == 1)
            {
                TakeDamage(null, eDamageType.Natural, (int)(MaxHealth * 0.34), 0);

                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendCombatAnimation(null, this, 0x0000, 0x0000, 0x00, 0x00, 0x14, HealthPercent);
            }

            return 2000;
        }

        protected bool m_sitting;
        public override bool IsSitting
        {
            get => m_sitting;
            set
            {
                if (!m_sitting && value)
                {
                    CurrentSpellHandler?.CasterMoves();

                    if (attackComponent.AttackState && ActiveWeaponSlot == eActiveWeaponSlot.Distance)
                    {
                        string attackTypeMsg = (eObjectType) ActiveWeapon.Object_Type == eObjectType.Thrown ? "throw" : "shot";
                        Out.SendMessage($"You move and interrupt your {attackTypeMsg}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        attackComponent.StopAttack();
                    }
                }

                m_sitting = value;
            }
        }

        /// <summary>
        /// Gets or sets the max speed of this player
        /// (delegate to PlayerCharacter)
        /// </summary>
        public override short MaxSpeedBase
        {
            get => DBCharacter != null ? (short) DBCharacter.MaxSpeed : base.MaxSpeedBase;
            set
            {
                base.MaxSpeedBase = value;

                if (DBCharacter != null)
                    DBCharacter.MaxSpeed = value;
            }
        }

        public override bool IsMoving => base.IsMoving || IsStrafing;

        public bool IsSprinting => effectListComponent.ContainsEffectForEffectType(eEffect.Sprint);

        public virtual bool Sprint(bool state)
        {
            if (state == IsSprinting)
                return state;

            if (state)
            {
                // Can't start sprinting with 10 endurance on 1.68 server.
                if (Endurance <= 10)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sprint.TooFatigued"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                if (IsStealthed)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sprint.CantSprintHidden"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                if (!IsAlive)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sprint.CantSprintDead"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                ECSGameEffectFactory.Create(new(this, 0, 1), static (in i) => new SprintECSGameEffect(i));
                return true;
            }
            else
            {
                ECSGameEffect effect = EffectListService.GetEffectOnTarget(this, eEffect.Sprint);
                effect?.End();
                return false;
            }
        }

        protected bool m_strafing;
        public override bool IsStrafing
        {
            get => m_strafing;
            set => m_strafing = value;
        }

        public virtual void OnPlayerMove()
        {
            if (IsSitting)
                Sit(false);

            if (IsCasting)
                CurrentSpellHandler?.CasterMoves();

            if (IsCastingRealmAbility)
            {
                Out.SendInterruptAnimation(this);
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "SpellHandler.CasterMove"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                RealmAbilityCastTimer.Stop();
                RealmAbilityCastTimer = null;
            }

            if (IsCrafting)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnPlayerMove.InterruptCrafting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                craftComponent.StopCraft();
                Out.SendCloseTimerWindow();
            }

            if (IsSummoningMount)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnPlayerMove.CannotCallMount"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                StopWhistleTimers();
            }

            if (attackComponent.AttackState)
            {
                if (ActiveWeaponSlot == eActiveWeaponSlot.Distance)
                {
                    string attackTypeMsg = (ActiveWeapon.Object_Type == (int)eObjectType.Thrown ? "throw" : "shot");
                    Out.SendMessage("You move and interrupt your " + attackTypeMsg + "!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    attackComponent.StopAttack();
                }
                else
                {
                    AttackData ad = attackComponent.attackAction.LastAttackData;

                    if (ad != null && ad.IsMeleeAttack && (ad.AttackResult == eAttackResult.TargetNotVisible || ad.AttackResult == eAttackResult.OutOfRange))
                    {
                        if (ad.Target != null && IsObjectInFront(ad.Target, 120) && IsWithinRadius(ad.Target, attackComponent.AttackRange))
                            attackComponent.attackAction.OnHeadingUpdate();
                    }
                }
            }

            // Volley is weird and doesn't activate attack mode.
            if (effectListComponent.ContainsEffectForEffectType(eEffect.Volley))
            {
                AtlasOF_VolleyECSEffect volley = EffectListService.GetEffectOnTarget(this, eEffect.Volley) as AtlasOF_VolleyECSEffect;
                volley?.OnPlayerMoved();
            }
        }

        public virtual void Sit(bool sit)
        {
            Sprint(false);

            if (IsSummoningMount)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.InterruptCallMount"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                StopWhistleTimers();
            }

            if (IsSitting == sit)
            {
                if (sit)
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.AlreadySitting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.NotSitting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                return;
            }

            if (!IsAlive)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.CantSitDead"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (IsStunned)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.CantSitStunned"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (IsMezzed)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.CantSitMezzed"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (sit && IsMoving)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.MustStandingStill"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (Steed != null || IsOnHorse)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.MustDismount"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (sit)
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.YouSitDown"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.YouStandUp"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Stop attacking if the player sits down.
            if (sit && attackComponent.AttackState)
                attackComponent.StopAttack();

            if (!sit)
            {
                // Stop quit sequence if the player stands up.
                if (_quitTimer != null)
                {
                    _quitTimer.Stop();
                    _quitTimer = null;
                    OnGamePlayerQuitCancelled(); // [BT]
                    movementComponent.UseSafePosition = false;
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Sit.NoLongerWaitingQuit"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                // Stop praying if the player stands up.
                if (IsPraying)
                    m_prayAction.Stop();
            }

            IsSitting = sit;
            UpdatePlayerStatus();
            if (sit)
                global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.HandleSit(this);
        }

        protected override bool CanSetGroundTarget()
        {
            ECSGameEffect volley = EffectListService.GetEffectOnTarget(this, eEffect.Volley);

            if (volley != null)
            {
                Out.SendMessage("You can't change ground target under volley effect!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            return true;
        }


        /// <summary>
        /// Updates Health, Mana, Sitting, Endurance, Concentration and Alive status to client
        /// </summary>
        public void UpdatePlayerStatus(bool notifyGroup = false)
        {
            Out.SendStatusUpdate();

            if (notifyGroup)
                Group?.UpdateMember(this, false);
        }
        #endregion

        #region Equipment/Encumberance

        public int MaxCarryingCapacity
        {
            get
            {
                // Patch 1.62
                // Strength (and strength only) debuffs and disease spells should no longer reduce a player's encumbrance below their unbuffed maximum.
                // Debuffers were using the fact that you could reduce an enemy to 0 movement speed as an effective one minute total snare with no counter,
                // which was not the intention of strength debuff spells.

                double result = Math.Max(GetModified(eProperty.Strength), GetModifiedBase(eProperty.Strength));
                RAPropertyEnhancer lifter = GetAbility<AtlasOF_LifterAbility>();

                if (lifter != null)
                    result *= 1 + lifter.Amount * 0.01;

                return (int) result;
            }
        }

        private int _previousInventoryWeight;
        private int _previousMaxCarryingCapacity;

        public bool IsEncumbered { get; private set;}
        public double MaxSpeedModifierFromEncumbrance { get; private set; }

        public void UpdateEncumbrance(bool forced = false)
        {
            int inventoryWeight = Inventory.InventoryWeight;
            int maxCarryingCapacity = MaxCarryingCapacity;

            if (!forced && _previousInventoryWeight == inventoryWeight && _previousMaxCarryingCapacity == maxCarryingCapacity)
                return;

            double maxCarryingCapacityRatio = maxCarryingCapacity * 0.35;
            double newMaxSpeedModifier = 1 - inventoryWeight / maxCarryingCapacityRatio + maxCarryingCapacity / maxCarryingCapacityRatio;

            if (forced || MaxSpeedModifierFromEncumbrance != newMaxSpeedModifier)
            {
                if (inventoryWeight > maxCarryingCapacity)
                {
                    IsEncumbered = true;
                    string message;

                    if (movementComponent.MaxSpeedPercent <= 0)
                        message = "GamePlayer.UpdateEncumbrance.EncumberedCannotMove";
                    else
                        message = "GamePlayer.UpdateEncumbrance.EncumberedMoveSlowly";

                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, message), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                    IsEncumbered = false;

                MaxSpeedModifierFromEncumbrance = newMaxSpeedModifier;
                Out.SendUpdateMaxSpeed(); // Should automatically end up updating max speed using `MaxSpeedModifierFromEncumbrance` if `IsEncumbered` is set to true.
            }

            _previousInventoryWeight = inventoryWeight;
            _previousMaxCarryingCapacity = maxCarryingCapacity;
            Out.SendEncumbrance();
            if (this is BTPlayer btp)
                btp.WebSocket.SendPlayerMoneyWeight();
        }

        public void BroadcastEquipmentUpdate()
        {
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player != this)
                    player.Out.SendLivingEquipmentUpdate(this);
            }
        }

        public override void UpdateHealthManaEndu()
        {
            Out.SendCharStatsUpdate();
            Out.SendUpdateWeaponAndArmorStats();
            UpdateEncumbrance();
            base.UpdateHealthManaEndu();
        }

        /// <summary>
        /// Get the bonus names
        /// </summary>
        public string ItemBonusName(int BonusType)
        {
            string BonusName = string.Empty;

            if (BonusType == 1) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus1");//Strength
            if (BonusType == 2) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus2");//Dexterity
            if (BonusType == 3) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus3");//Constitution
            if (BonusType == 4) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus4");//Quickness
            if (BonusType == 5) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus5");//Intelligence
            if (BonusType == 6) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus6");//Piety
            if (BonusType == 7) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus7");//Empathy
            if (BonusType == 8) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus8");//Charisma
            if (BonusType == 9) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus9");//Power
            if (BonusType == 10) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus10");//Hits
            if (BonusType == 11) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus11");//Body
            if (BonusType == 12) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus12");//Cold
            if (BonusType == 13) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus13");//Crush
            if (BonusType == 14) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus14");//Energy
            if (BonusType == 15) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus15");//Heat
            if (BonusType == 16) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus16");//Matter
            if (BonusType == 17) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus17");//Slash
            if (BonusType == 18) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus18");//Spirit
            if (BonusType == 19) BonusName = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ItemBonusName.Bonus19");//Thrust
            return BonusName;
        }

        /// <summary>
        /// Adds magical bonuses whenever item was equipped
        /// </summary>
        public virtual void OnItemEquipped(DbInventoryItem item, eInventorySlot slot)
        {
            if (item == null)
                return;

            if (item is IGameInventoryItem inventoryItem)
                inventoryItem.OnEquipped(this);

            if (item.Item_Type is >= Slot.RIGHTHAND and <= Slot.RANGED)
            {
                if (item.Hand == 1) // 2h
                    Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.WieldBothHands", item.GetName(0, false))), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else if (item.SlotPosition == Slot.LEFTHAND)
                    Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.WieldLeftHand", item.GetName(0, false))), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else
                    Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.WieldRightHand", item.GetName(0, false))), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            if ((eInventorySlot) item.Item_Type == eInventorySlot.Horse)
            {
                if (item.SlotPosition == Slot.HORSE)
                {
                    ActiveHorse.ID = (byte) (item.SPD_ABS == 0 ? 1 : item.SPD_ABS);
                    ActiveHorse.Name = item.Creator;
                }

                return;
            }
            else if ((eInventorySlot) item.Item_Type == eInventorySlot.HorseArmor)
            {
                if (item.SlotPosition == Slot.HORSEARMOR)
                    ActiveHorse.Saddle = (byte) item.DPS_AF;

                return;
            }
            else if ((eInventorySlot) item.Item_Type == eInventorySlot.HorseBarding)
            {
                if (item.SlotPosition == Slot.HORSEBARDING)
                    ActiveHorse.Barding = (byte) item.DPS_AF;

                return;
            }

            // Check if item is purple con to the player - if so, don't apply bonuses
            if (item.Template != null && item.CanBeRefundedForPoints)
            {
                if (item.IsMagical)
                    Out.SendMessage($"[Blackthorn Team]: {item.Name} no longer grants you stats, this item was given out by a Keep Lord in error, you can hand it in to a Keep Lord in exchange for 5 FSM points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            else if (!GameInventoryItem.CanPlayerUseMagicalProperties(this, item))
            {
                if (item.IsMagical)
                    Out.SendMessage("This item is too powerful for you to benefit from its magical properties!", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
            }
            else
            {
                if (item.IsMagical)
                    Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Magic", item.GetName(0, false))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);

                if (item.Bonus1 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus1Type] += item.Bonus1;

                    if (item.Bonus1Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus1Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus2 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus2Type] += item.Bonus2;

                    if (item.Bonus2Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus2Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus3 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus3Type] += item.Bonus3;

                    if (item.Bonus3Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus3Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus4 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus4Type] += item.Bonus4;

                    if (item.Bonus4Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus4Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus5 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus5Type] += item.Bonus5;

                    if (item.Bonus5Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus5Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus6 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus6Type] += item.Bonus6;

                    if (item.Bonus6Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus6Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus7 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus7Type] += item.Bonus7;

                    if (item.Bonus7Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus7Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus8 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus8Type] += item.Bonus8;

                    if (item.Bonus8Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus8Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus9 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus9Type] += item.Bonus9;

                    if (item.Bonus9Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus9Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus10 != 0)
                {
                    ItemBonus[(eProperty)item.Bonus10Type] += item.Bonus10;

                    if (item.Bonus10Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemEquipped.Increased", ItemBonusName(item.Bonus10Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.ExtraBonus != 0)
                    ItemBonus[(eProperty)item.ExtraBonusType] += item.ExtraBonus;
            }

            if (this is BTPlayer btPlayer)
            {
                var itemEquippedArgs = new ItemEquippedArgs(item, slot);
                btPlayer.OnDoAction(EPlayerAction.ItemEquipped, itemEquippedArgs);
            }

            if ((ePrivLevel) Client.Account.PrivLevel == ePrivLevel.Player && Client.Player != null && Client.Player.ObjectState == eObjectState.Active)
            {
                if (item.SpellID > 0 || item.SpellID1 > 0)
                    TempProperties.SetProperty(ITEM_REUSE_DELAY_PREFIX + item.Id_nb, CurrentRegion.Time);
            }

            // [BT] Recalculate bolster bonuses when equipment changes to prevent naked bolster exploit
            if (Bolstered)
            {
                var bolsterEffect = effectListComponent.GetAbilityEffects(eEffect.BGBolster).FirstOrDefault() as Blackthorn_BGBolsterECSEffect;
                bolsterEffect?.RecalculateBonuses();
            }

            SpellcraftAdaptiveStat.Refresh(this);
            _statsSenderOnEquipmentChange.Start(0);
            _statsSenderOnEquipmentChange.BroadcastEquipment |= GameLivingInventory.VisibleSlots.Contains((eInventorySlot) item.Template.Item_Type);
        }

        public int ActiveBuffCharges => effectListComponent.GetSpellEffects().Count(e => StatBuffChargeIDs.Contains(e.SpellHandler.Spell.ID))
                                        + (effectListComponent.GetSpellEffects().Any(e => SubsistenceSpellIds.Contains(e.SpellHandler.Spell.ID)) ? 1 : 0); // Subsistence spells count as 1 
        public int ActiveSpecBuffCharges => effectListComponent.GetSpellEffects().Count(e => SpecStatBuffChargeIDs.Contains(e.SpellHandler.Spell.ID));
        public int ActiveSecondaryBuffCharges => effectListComponent.GetSpellEffects().Count(e => SecondaryBuffChargeIDs.Contains(e.SpellHandler.Spell.ID));

        public bool HasSubsistenceActive => (effectListComponent.GetSpellEffects().Any(e => SubsistenceSpellIds.Contains(e.SpellHandler.Spell.ID)));

        private List<int> m_subsistenceSpellIds;
        
        public List<int> SubsistenceSpellIds
        {
            get
            {
                if (m_subsistenceSpellIds == null)
                {
                    m_subsistenceSpellIds = new List<int>
                    {
                        62183, //strength
                        62184, //con
                        62186, //str/con
                        62185, //dex
                        62188, //dex/qui
                        62187, //acuity
                        31051, //all-cast buff
                        621830, //weak strength
                        621840, //weak con
                        621850, //weak dex
                        621860, //weak str/con
                        621870, //weak acuity
                        621880, //weak dex/qui
                        310510, //weak all-cast buff
                    };
                }
                
                return m_subsistenceSpellIds;
            }
        }
        
        private List<int> m_selfBuffIds;
        public List<int> StatBuffChargeIDs {
            get
            {
                if (m_selfBuffIds == null)
                {
                    m_selfBuffIds = new List<int>();
                    m_selfBuffIds.AddRange(SpecStatBuffChargeIDs);
                    m_selfBuffIds.AddRange(BaseStatBuffChargeIDs);
                }

                return m_selfBuffIds;
            }
        }

        private List<int> m_selfSpecBuffIds;
        public List<int> SpecStatBuffChargeIDs
        {
            get
            {
                if (m_selfSpecBuffIds == null)
                {
                    m_selfSpecBuffIds = new List<int>();

                    //Str/Con 
                    m_selfSpecBuffIds.Add(62028); //Weak barrel 40
                    m_selfSpecBuffIds.Add(62031); //Weak draught 50
                    m_selfSpecBuffIds.Add(62034); //Weak elixir 50
                    m_selfSpecBuffIds.Add(62035); //Barrel 70
                    m_selfSpecBuffIds.Add(62032); //Draught 70
                    m_selfSpecBuffIds.Add(62029); //Elixir 70
                    m_selfSpecBuffIds.Add(62036); //Strong barrel 75
                    m_selfSpecBuffIds.Add(62033); //Strong draught 75
                    m_selfSpecBuffIds.Add(62030); //Strong elixir 75

                    //Dex/Qui 
                    m_selfSpecBuffIds.Add(62043); //Weak barrel 50
                    m_selfSpecBuffIds.Add(62040); //Weak draught 50
                    m_selfSpecBuffIds.Add(62037); //Weak elixir 50
                    m_selfSpecBuffIds.Add(62044); //Barrel 70
                    m_selfSpecBuffIds.Add(62041); //Draught 70
                    m_selfSpecBuffIds.Add(62038); //Elixir 70
                    m_selfSpecBuffIds.Add(62045); //Strong barrel 75
                    m_selfSpecBuffIds.Add(62042); //Strong draught 75
                    m_selfSpecBuffIds.Add(62039); //Strong elixir 75

                    //Acuity
                    m_selfSpecBuffIds.Add(62052); //Weak Barrel 50
                    m_selfSpecBuffIds.Add(62049); //Weak Draught 50
                    m_selfSpecBuffIds.Add(62046); //Weak Elixir 50
                    m_selfSpecBuffIds.Add(62053); //Barrel 70
                    m_selfSpecBuffIds.Add(62050); //Draught 70
                    m_selfSpecBuffIds.Add(62047); //Elixir 70
                    m_selfSpecBuffIds.Add(62054); //Strong barrel 75 
                    m_selfSpecBuffIds.Add(62051); //Strong draught 75
                    m_selfSpecBuffIds.Add(62048); //Strong elixir 75
                }

                return m_selfSpecBuffIds;
            }
        }

        private List<int> m_selfBaseBuffIds;

        public List<int> BaseStatBuffChargeIDs
        {
            get
            {
                if (m_selfBaseBuffIds == null)
                {
                    m_selfBaseBuffIds = new List<int>();

                    //Str 
                    m_selfBaseBuffIds.Add(62003); //Weak barrel 30
                    m_selfBaseBuffIds.Add(62002); //Weak draught 30
                    m_selfBaseBuffIds.Add(62001); //Weak elixir 30
                    m_selfBaseBuffIds.Add(62006); //Barrel 40
                    m_selfBaseBuffIds.Add(62005); //Draught 40
                    m_selfBaseBuffIds.Add(62004); //Elixir 40
                    m_selfBaseBuffIds.Add(62009); //Strong barrel 45
                    m_selfBaseBuffIds.Add(62008); //Strong draught 45
                    m_selfBaseBuffIds.Add(62007); //Strong elixir 45

                    //Con 
                    m_selfBaseBuffIds.Add(62025); //Weak barrel 30
                    m_selfBaseBuffIds.Add(62022); //Weak draught 30
                    m_selfBaseBuffIds.Add(62019); //Weak elixir 30
                    m_selfBaseBuffIds.Add(62026); //Barrel 40
                    m_selfBaseBuffIds.Add(62023); //Draught 40
                    m_selfBaseBuffIds.Add(62020); //Elixir 40
                    m_selfBaseBuffIds.Add(62027); //Strong barrel 45
                    m_selfBaseBuffIds.Add(62024); //Strong draught 45
                    m_selfBaseBuffIds.Add(62021); //Strong elixir 45

                    //Dex 
                    m_selfBaseBuffIds.Add(62016); //Weak barrel 30
                    m_selfBaseBuffIds.Add(62013); //Weak draught 30
                    m_selfBaseBuffIds.Add(62010); //Weak elixir 30
                    m_selfBaseBuffIds.Add(62017); //Barrel  40
                    m_selfBaseBuffIds.Add(62014); //Draught 40
                    m_selfBaseBuffIds.Add(62011); //Elixir 40
                    m_selfBaseBuffIds.Add(62018); //Strong barrel 45
                    m_selfBaseBuffIds.Add(62015); //Strong draught 45
                    m_selfBaseBuffIds.Add(62012); //Strong elixir 45
                }

                return m_selfBaseBuffIds;
            }
        }

        public static List<int> SelfBuffChargeIDs { get; } =
            [
                31133, // Strength/Constitution Charge
                31132, // Dexterity/Quickness Charge
                31131, // Acuity Charge
                31130  // AF Charge
            ];

        private List<int> m_secondaryBuffIds;
        
        public List<int> SecondaryBuffChargeIDs
        {
            get
            {
                if (m_secondaryBuffIds == null)
                {
                    m_secondaryBuffIds = new List<int>();
                    
                    //AF
                    m_secondaryBuffIds.Add(16000);
                    m_secondaryBuffIds.Add(16001);
                    m_secondaryBuffIds.Add(16002);
                    m_secondaryBuffIds.Add(16003);
                    m_secondaryBuffIds.Add(16004);
                    m_secondaryBuffIds.Add(62059); //Barrel 60
                    m_secondaryBuffIds.Add(62057); //Draught 60
                    m_secondaryBuffIds.Add(62055); //Elixir 60
                    m_secondaryBuffIds.Add(62060); //Strong barrel 75
                    m_secondaryBuffIds.Add(62058); //Strong draught 75
                    m_secondaryBuffIds.Add(62056); //Strong elixir 75
                    
                    //Haste
                    m_secondaryBuffIds.Add(31019);
                    m_secondaryBuffIds.Add(31020);
                    m_secondaryBuffIds.Add(31021);
                    m_secondaryBuffIds.Add(31022);
                    m_secondaryBuffIds.Add(62081); //weak barrel
                    m_secondaryBuffIds.Add(62077); //weak draught
                    m_secondaryBuffIds.Add(62073); //weak elixir
                    m_secondaryBuffIds.Add(62082); //Barrel
                    m_secondaryBuffIds.Add(62078); //Draught
                    m_secondaryBuffIds.Add(62074); //Elixir
                    m_secondaryBuffIds.Add(62083); //Improved barrel
                    m_secondaryBuffIds.Add(62079); //Improved draught
                    m_secondaryBuffIds.Add(62075); //Improved elixir
                    m_secondaryBuffIds.Add(62084); //Strong barrel
                    m_secondaryBuffIds.Add(62080); //Strong draught
                    m_secondaryBuffIds.Add(62076); //Strong elixir
                    
                    //Health Regen
                    m_secondaryBuffIds.Add(62097); //Weak barrel
                    m_secondaryBuffIds.Add(62093); //Weak draught
                    m_secondaryBuffIds.Add(62085); //Weak elixir
                    m_secondaryBuffIds.Add(62089); //Weak potion
                    m_secondaryBuffIds.Add(62098); //Barrel
                    m_secondaryBuffIds.Add(62094); //Draught
                    m_secondaryBuffIds.Add(62086); //Elixir
                    m_secondaryBuffIds.Add(62090); //Potion
                    m_secondaryBuffIds.Add(62099); //Improved barrel
                    m_secondaryBuffIds.Add(62095); //Improved draught
                    m_secondaryBuffIds.Add(62087); //Improved elixir
                    m_secondaryBuffIds.Add(62091); //Improved potion
                    m_secondaryBuffIds.Add(62100); //Strong barrel
                    m_secondaryBuffIds.Add(62096); //Strong draught
                    m_secondaryBuffIds.Add(62088); //Strong elixir
                    m_secondaryBuffIds.Add(62092); //Strong potion
                    
                    //Endu Regen
                    m_secondaryBuffIds.Add(62113); //Weak barrel
                    m_secondaryBuffIds.Add(62109); //Weak draught
                    m_secondaryBuffIds.Add(62101); //Weak elixir
                    m_secondaryBuffIds.Add(62105); //Weak potion
                    m_secondaryBuffIds.Add(62114); //Barrel
                    m_secondaryBuffIds.Add(62110); //Draught
                    m_secondaryBuffIds.Add(62102); //Elixir
                    m_secondaryBuffIds.Add(62106); //Potion
                    m_secondaryBuffIds.Add(62115); //Improved barrel
                    m_secondaryBuffIds.Add(62111); //Improved draught
                    m_secondaryBuffIds.Add(62103); //Improved elixir
                    m_secondaryBuffIds.Add(62107); //Improved potion
                    m_secondaryBuffIds.Add(62116); //Strong barrel
                    m_secondaryBuffIds.Add(62112); //Strong draught
                    m_secondaryBuffIds.Add(62104); //Strong elixir
                    m_secondaryBuffIds.Add(62108); //Strong potion
                    
                    //Power Regen
                    m_secondaryBuffIds.Add(62129); //Weak barrel
                    m_secondaryBuffIds.Add(62125); //Weak draught
                    m_secondaryBuffIds.Add(62117); //Weak elixir
                    m_secondaryBuffIds.Add(62121); //Weak potion
                    m_secondaryBuffIds.Add(62130); //Barrel 
                    m_secondaryBuffIds.Add(62126); //Draught
                    m_secondaryBuffIds.Add(62118); //Elixir
                    m_secondaryBuffIds.Add(62122); //Potion
                    m_secondaryBuffIds.Add(62131); //Improved barrel
                    m_secondaryBuffIds.Add(62127); //Improved draught
                    m_secondaryBuffIds.Add(62119); //Improved elixir
                    m_secondaryBuffIds.Add(62123); //Improved potion
                    m_secondaryBuffIds.Add(62132); //Strong barrel
                    m_secondaryBuffIds.Add(62128); //Strong draught
                    m_secondaryBuffIds.Add(62120); //Strong elixir
                    m_secondaryBuffIds.Add(62124); //Strong potion
                }

                return m_secondaryBuffIds;
            }
        }

        /// <summary>
        /// Removes magical bonuses whenever item was unequipped
        /// </summary>
        public virtual void OnItemUnequipped(DbInventoryItem item, eInventorySlot slot)
        {
            if (item == null)
                return;

            if (item.Item_Type is >= Slot.RIGHTHAND and <= Slot.RANGED)
            {
                if (item.Hand == 1) // 2h
                    Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.BothHandsFree", item.GetName(0, false))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                else if (slot == eInventorySlot.LeftHandWeapon)
                    Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.LeftHandFree", item.GetName(0, false))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                else
                    Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.RightHandFree", item.GetName(0, false))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
            }

            if (slot == eInventorySlot.Mythical && (eInventorySlot) item.Item_Type == eInventorySlot.Mythical && item is GameMythirian mythirian)
                mythirian.OnUnEquipped(this);

            if ((eInventorySlot) item.Item_Type == eInventorySlot.Horse)
            {
                if (IsOnHorse)
                    IsOnHorse = false;

                ActiveHorse.ID = 0;
                ActiveHorse.Name = string.Empty;
                return;
            }
            else if ((eInventorySlot) item.Item_Type == eInventorySlot.HorseArmor)
            {
                ActiveHorse.Saddle = 0;
                return;
            }
            else if ((eInventorySlot) item.Item_Type == eInventorySlot.HorseBarding)
            {
                ActiveHorse.Barding = 0;
                return;
            }

            // Cancel any self buffs that are unequipped.
            if (item.SpellID > 0 && StatBuffChargeIDs.Contains(item.SpellID) && Inventory.EquippedItems.Where(x => x.SpellID == item.SpellID).Count() <= 1)
                CancelChargeBuff(item.SpellID);

            if (item.Template != null && item.CanBeRefundedForPoints)
            {
                if (item.IsMagical)
                    Out.SendMessage($"[Blackthorn Team]: {item.Name} no longer grants you stats, this item was given out by a Keep Lord in error, you can hand it in to a Keep Lord in exchange for 5 FSM points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            else if (GameInventoryItem.CanPlayerUseMagicalProperties(this, item))
            {
                if (item.Bonus1 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus1Type] -= item.Bonus1;

                    if (item.Bonus1Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus1Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus2 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus2Type] -= item.Bonus2;

                    if (item.Bonus2Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus2Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus3 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus3Type] -= item.Bonus3;

                    if (item.Bonus3Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus3Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus4 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus4Type] -= item.Bonus4;

                    if (item.Bonus4Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus4Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus5 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus5Type] -= item.Bonus5;

                    if (item.Bonus5Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus5Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus6 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus6Type] -= item.Bonus6;

                    if (item.Bonus6Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus6Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus7 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus7Type] -= item.Bonus7;

                    if (item.Bonus7Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus7Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus8 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus8Type] -= item.Bonus8;

                    if (item.Bonus8Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus8Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus9 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus9Type] -= item.Bonus9;

                    if (item.Bonus9Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus9Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.Bonus10 != 0)
                {
                    ItemBonus[(eProperty) item.Bonus10Type] -= item.Bonus10;

                    if (item.Bonus10Type < 20)
                        Out.SendMessage(string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OnItemUnequipped.Decreased", ItemBonusName(item.Bonus10Type))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                }

                if (item.ExtraBonus != 0)
                    ItemBonus[(eProperty) item.ExtraBonusType] -= item.ExtraBonus;
            }

            if (item is IGameInventoryItem inventoryItem)
                inventoryItem.OnUnEquipped(this);

            // [BT] Recalculate bolster bonuses when equipment changes to prevent naked bolster exploit
            if (Bolstered)
            {
                var bolsterEffect = effectListComponent.GetAbilityEffects(eEffect.BGBolster).FirstOrDefault() as Blackthorn_BGBolsterECSEffect;
                bolsterEffect?.RecalculateBonuses();
            }

            SpellcraftAdaptiveStat.Refresh(this);
            _statsSenderOnEquipmentChange.Start(0);
            _statsSenderOnEquipmentChange.BroadcastEquipment |= GameLivingInventory.VisibleSlots.Contains((eInventorySlot) item.Template.Item_Type);
        }

        private void RequestResourceStatusUpdate(bool notifyGroup)
        {
            if (notifyGroup)
                _statusSenderOnResourceChange.NotifyGroupOnTick = true;

            _statusSenderOnResourceChange.Start(0);
        }

        private StatusSenderOnResourceChange _statusSenderOnResourceChange;
        private StatsSenderOnEquipmentChange _statsSenderOnEquipmentChange;

        public class StatusSenderOnResourceChange : ECSGameTimerWrapperBase
        {
            private new GamePlayer Owner { get; }

            public bool NotifyGroupOnTick { get; set; }

            public StatusSenderOnResourceChange(GameObject owner) : base(owner)
            {
                Owner = owner as GamePlayer;
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                if (Owner.ObjectState is not eObjectState.Active)
                    return 0;

                bool notifyGroup = NotifyGroupOnTick;
                NotifyGroupOnTick = false;
                Owner.UpdatePlayerStatus(notifyGroup);
                return 0;
            }
        }

        public class StatsSenderOnEquipmentChange : ECSGameTimerWrapperBase
        {
            private new GamePlayer Owner { get; }

            public bool BroadcastEquipment { get; set; }

            public StatsSenderOnEquipmentChange(GameObject owner) : base(owner)
            {
                Owner = owner as GamePlayer;
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                if (Owner.ObjectState is not eObjectState.Active)
                    return 0;

                Owner.Out.SendCharStatsUpdate();
                Owner.Out.SendCharResistsUpdate();
                Owner.Out.SendUpdateWeaponAndArmorStats();
                Owner.Out.SendUpdateMaxSpeed();
                Owner.Out.SendUpdatePlayerSkills(false);
                Owner.UpdateEncumbrance(); // Currently also sent by GamePlayerInventory.UpdateChangedSlots, but too early.

                if (BroadcastEquipment)
                    Owner.BroadcastEquipmentUpdate();

                if (!IsAlive)
                    return 0;

                int maxHealth = Owner.MaxHealth;

                if (Owner.Health < maxHealth)
                    Owner.StartHealthRegeneration();
                else if (Owner.Health > maxHealth)
                    Owner.Health = maxHealth;

                int maxMana = Owner.MaxMana;

                if (Owner.Mana < maxMana)
                    Owner.StartPowerRegeneration();
                else if (Owner.Mana > maxMana)
                    Owner.Mana = maxMana;

                int maxEndurance = Owner.MaxEndurance;

                if (Owner.Endurance < maxEndurance)
                    Owner.StartEnduranceRegeneration();
                else if (Owner.Endurance > maxEndurance)
                    Owner.Endurance = maxEndurance;

                return 0;
            }
        }

        private void CancelChargeBuff(int spellID)
        {
            effectListComponent.GetSpellEffects().FirstOrDefault(x => x.SpellHandler.Spell.ID == spellID)?.End();
        }

        /// <summary>
        /// Cancels all buffs cast by the player themselves.
        /// This should be called when bolster level changes or downlevel changes to prevent
        /// players from keeping buffs cast at a different effective level.
        /// This includes class buffs, stat potions, item charge buffs, etc.
        /// </summary>
        public void CancelBolsterSensitiveBuffs()
        {
            // Build a list of spell IDs that should be excluded from cancellation (limited buffs)
            var excludedSpellIds = new HashSet<int>();

            // Add subsistence spell IDs
            excludedSpellIds.UnionWith(SubsistenceSpellIds);

            // Add stat buff charge IDs (base and spec)
            excludedSpellIds.UnionWith(StatBuffChargeIDs);

            // Add secondary buff charge IDs
            excludedSpellIds.UnionWith(SecondaryBuffChargeIDs);

            // Add self buff charge IDs (item charges)
            excludedSpellIds.UnionWith(SelfBuffChargeIDs);

            // Get all active spell effects on the player (from any source)
            // BUT exclude limited buffs (subsistence, stat buffs, secondary charge buffs, and item charge buffs)
            // AND exclude zone-restricted effects (they manage themselves)
            var effectsToCancel = effectListComponent.GetSpellEffects()
                .Where(e => e.SpellHandler?.Spell != null
                         // A bolster-scaled charge buff must not outlive the bolster.
                         && (!excludedSpellIds.Contains(e.SpellHandler.Spell.ID) || BolsterItemSpells.IsScaled(e.SpellHandler.Spell))
                         && e is not IZoneRestricted)
                .ToList();

            // Cancel each effect
            foreach (var effect in effectsToCancel)
            {
                effect.End();
            }

            // Also cancel any concentration buffs the player is maintaining on other targets
            CancelAllConcentrationEffects();

            if (effectsToCancel.Count > 0)
            {
                Out.SendMessage($"Your active buffs have been cancelled due to your effective level changing.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        public void CancelRaceTo50ActivationBuffs()
        {
            var effectsToCancel = effectListComponent.GetSpellEffects()
                .Where(effect => effect.SpellHandler?.Spell?.IsBuff == true)
                .ToList();

            foreach (var effect in effectsToCancel)
                effect.End();

            CancelAllConcentrationEffects();

            if (effectsToCancel.Count > 0)
            {
                Out.SendMessage("Your active buffs have been stripped for Race to 50 mode.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        public virtual void RefreshItemBonuses()
        {
            ItemBonus.Clear();
            string slotToLoad = string.Empty;
            switch (VisibleActiveWeaponSlots)
            {
                case 16: slotToLoad = "rightandleftHandSlot"; break;
                case 18: slotToLoad = "leftandtwoHandSlot"; break;
                case 31: slotToLoad = "leftHandSlot"; break;
                case 34: slotToLoad = "twoHandSlot"; break;
                case 51: slotToLoad = "distanceSlot"; break;
                case 240: slotToLoad = "righttHandSlot"; break;
                case 242: slotToLoad = "twoHandSlot"; break;
                default: break;
            }

            //log.Debug("VisibleActiveWeaponSlots= " + VisibleActiveWeaponSlots);
            foreach (DbInventoryItem item in Inventory.EquippedItems)
            {
                if (item == null)
                    continue;
                // skip weapons. only active weapons should fire equip event, done in player.SwitchWeapon
                bool add = true;
                if (slotToLoad != string.Empty)
                {
                    switch (item.SlotPosition)
                    {

                        case Slot.TWOHAND:
                            if (slotToLoad.Contains("twoHandSlot") == false)
                            {
                                add = false;
                            }
                            break;

                        case Slot.RIGHTHAND:
                            if (slotToLoad.Contains("right") == false)
                            {
                                add = false;
                            }
                            break;
                        case Slot.SHIELD:
                        case Slot.LEFTHAND:
                            if (slotToLoad.Contains("left") == false)
                            {
                                add = false;
                            }
                            break;
                        case Slot.RANGED:
                            if (slotToLoad != "distanceSlot")
                            {
                                add = false;
                            }
                            break;
                        default: break;
                    }
                }

                if (!add) continue;
                if (item is IGameInventoryItem)
                {
                    (item as IGameInventoryItem).CheckValid(this);
                }
                if (item.Template != null && item.CanBeRefundedForPoints)
                {
                    Out.SendMessage($"[Blackthorn Team]: {item.Name} no longer grants you stats, this item was given out by a Keep Lord in error, you can hand it in to a Keep Lord in exchange for 5 FSM points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else if (item.IsMagical)
                {
                    ConColor itemConLevel = ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(Level, item.Level));
                    if (itemConLevel >= ConColor.Purple && Level < 36)
                        continue;

                    if (item.Bonus1 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus1Type] += item.Bonus1;
                    }
                    if (item.Bonus2 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus2Type] += item.Bonus2;
                    }
                    if (item.Bonus3 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus3Type] += item.Bonus3;
                    }
                    if (item.Bonus4 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus4Type] += item.Bonus4;
                    }
                    if (item.Bonus5 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus5Type] += item.Bonus5;
                    }
                    if (item.Bonus6 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus6Type] += item.Bonus6;
                    }
                    if (item.Bonus7 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus7Type] += item.Bonus7;
                    }
                    if (item.Bonus8 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus8Type] += item.Bonus8;
                    }
                    if (item.Bonus9 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus9Type] += item.Bonus9;
                    }
                    if (item.Bonus10 != 0)
                    {
                        ItemBonus[(eProperty) item.Bonus10Type] += item.Bonus10;
                    }
                    if (item.ExtraBonus != 0)
                    {
                        ItemBonus[(eProperty) item.ExtraBonusType] += item.ExtraBonus;
                    }
                }
            }

            SpellcraftAdaptiveStat.Reapply(this);
        }

        /// <summary>
        /// Handles a bonus change on an item.
        /// </summary>
        protected virtual void OnItemBonusChanged(eProperty bonusType, int bonusAmount)
        {
            if (bonusType == 0 || bonusAmount == 0)
                return;

            ItemBonus[bonusType] += bonusAmount;

            if (ObjectState is eObjectState.Active)
            {
                Out.SendCharStatsUpdate();
                Out.SendCharResistsUpdate();
                Out.SendUpdateWeaponAndArmorStats();
                Out.SendUpdateMaxSpeed();
                Out.SendEncumbrance();
                // Out.SendUpdatePlayerSkills();

                if (IsAlive)
                {
                    if (Health < MaxHealth)
                        StartHealthRegeneration();
                    else if (Health > MaxHealth)
                        Health = MaxHealth;

                    if (Mana < MaxMana)
                        StartPowerRegeneration();
                    else if (Mana > MaxMana)
                        Mana = MaxMana;

                    if (Endurance < MaxEndurance)
                        StartEnduranceRegeneration();
                    else if (Endurance > MaxEndurance)
                        Endurance = MaxEndurance;
                }
            }
        }

        #endregion

        #region ReceiveItem/DropItem/PickupObject

        /// <summary>
        /// Receive an item from another living
        /// </summary>
        /// <returns>true if player took the item</returns>
        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            //if (item == null) return false;
            GamePlayer sourcePlayer = source as GamePlayer;
            if (item == null) return false;

            QuestItemProtection.Mark(item);

            if (!Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
                return false;
            InventoryLogging.LogInventoryAction(source, this, eInventoryActionType.Trade, item.Template, item.Count);

            ReceiveItemEventArgs args = new ReceiveItemEventArgs(sourcePlayer, source, item);

            Notify(GameLivingEvent.ReceiveItem, this, args);
            global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.Progress(
                this,
                new global::Blackthorn.GS.QuestDirector.QuestDirectorObjectiveSignal(
                    "collect-item",
                    ItemId: item.Id_nb,
                    Amount: Math.Max(1, item.Count)));
            if (this is BTPlayer btp)
            {
                btp.OnDoAction(EPlayerAction.GiveItemToPlayer, args);
            }

            string itemName = item.PackSize > 1 ? $"{item.PackSize} {item.Name}" : item.GetName(0, false);

            if (source == null)
            {
                Out.SendMessage(String.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ReceiveItem.Receive", itemName)), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
            }
            else
            {
                if (source is GameNPC)
                    Out.SendMessage(String.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ReceiveItem.ReceiveFrom", itemName, source.GetName(0, false, Client.Account.Language, (source as GameNPC)))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                else
                    Out.SendMessage(String.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.ReceiveItem.ReceiveFrom", itemName, source.GetName(0, false))), eChatType.CT_Items, eChatLoc.CL_SystemWindow);
            }

            //if (source is gameplayer)
            //{
            //	gameplayer sourceplayer = source as gameplayer;
            //	if (sourceplayer != null)
            //	{
            //		uint privlevel1 = client.account.privlevel;
            //		uint privlevel2 = sourceplayer.client.account.privlevel;
            //		if (privlevel1 != privlevel2
            //		    && (privlevel1 > 1 || privlevel2 > 1)
            //		    && (privlevel1 == 1 || privlevel2 == 1))
            //		{
            //			gameserver.instance.loggmaction("   item: " + source.name + "(" + sourceplayer.client.account.name + ") -> " + name + "(" + client.account.name + ") : " + item.name + "(" + item.id_nb + ")");
            //		}
            //	}
            //}
            //return true;
            if (sourcePlayer != null)
            {
                uint privLevel1 = Client.Account.PrivLevel;
                uint privLevel2 = sourcePlayer.Client.Account.PrivLevel;
                if (privLevel1 != privLevel2
                    && (privLevel1 > 1 || privLevel2 > 1)
                    && (privLevel1 == 1 || privLevel2 == 1))
                {
                    string gmAccountName = sourcePlayer.Client.Account.PrivLevel > 1
                        ? sourcePlayer.Client.Account.Name
                        : Client.Account.Name;
                    GameServer.Instance.LogGMAction("   Item: " + source.Name + "(" + sourcePlayer.Client.Account.Name + ") -> " + Name + "(" + Client.Account.Name + ") : " + item.Name + "(" + item.Id_nb + ")", gmAccountName);
                }
            }
            return true;

        }

        /// <summary>
        /// Called to drop an Item from the Inventory to the floor
        /// </summary>
        /// <param name="slot_pos">SlotPosition to drop</param>
        /// <returns>true if dropped</returns>
        public virtual bool DropItem(eInventorySlot slot_pos)
        {
            return DropItem(slot_pos, out _);
        }

        /// <summary>
        /// Called to drop an item from the Inventory to the floor
        /// and return the GameInventoryItem that is created on the floor
        /// </summary>
        /// <param name="slot">SlotPosition to drop</param>
        /// <param name="droppedItem">out GameItem that was created</param>
        /// <returns>true if dropped</returns>
        public virtual bool DropItem(eInventorySlot slot, out WorldInventoryItem droppedItem)
        {
            droppedItem = null;

            if (slot is
                (< eInventorySlot.FirstBackpack or > eInventorySlot.LastBackpack) and
                (< eInventorySlot.FirstQuiver or > eInventorySlot.FourthQuiver))
            {
                return false;
            }

            DbInventoryItem item;

            lock (Inventory.Lock)
            {
                item = Inventory.GetItem(slot);

                if (ItemLock.IsBlocked(this, item, "dropped"))
                    return false;

                if (!item.IsDropable)
                {
                    Out.SendMessage($"{item.GetName(0, true)} can not be dropped!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                if (!Inventory.RemoveItem(item))
                    return false;
            }

            InventoryLogging.LogInventoryAction(this, "(ground)", eInventoryActionType.Other, item.Template, item.Count);
            droppedItem = CreateItemOnTheGround(item);

            if (droppedItem != null)
                Notify(PlayerInventoryEvent.ItemDropped, this, new ItemDroppedEventArgs(item, droppedItem));

            return true;
        }

        /// <summary>
        /// called to make an item on the ground with owner is player
        /// </summary>
        /// <param name="item">the item to create on the ground</param>
        /// <returns>the GameInventoryItem on the ground</returns>
        public virtual WorldInventoryItem CreateItemOnTheGround(DbInventoryItem item)
        {
            WorldInventoryItem gameItem;

            if (item is IGameInventoryItem)
                gameItem = (item as IGameInventoryItem).Drop(this);
            else
            {
                gameItem = new PlayerDiscardedWorldInventoryItem(item);
                Point2D loc = GetPointFromHeading(Heading, 30);
                gameItem.X = loc.X;
                gameItem.Y = loc.Y;
                gameItem.Z = Z;
                gameItem.Heading = Heading;
                gameItem.CurrentRegionID = CurrentRegionID;
                gameItem.CurrentHouse = CurrentHouse;

                if (gameItem.CurrentHouse != null)
                    gameItem.InHouse = true;

                gameItem.AddOwner(this);
                gameItem.AddToWorld();
            }

            return gameItem;
        }

        /// <summary>
        /// Called when the player tries to pick up an object
        /// </summary>
        public virtual void PickupObject(GameObject floorObject, bool checkRange)
        {
            if (floorObject == null)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.MustHaveTarget"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (floorObject.ObjectState is not eObjectState.Active)
                return;

            if (floorObject is GameStaticItemTimed staticItem &&
                !staticItem.IsOwner(this) &&
                (ePrivLevel) Client.Account.PrivLevel <= ePrivLevel.Player
                && !CanAnyPlayerPickUp(staticItem))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.LootDoesntBelongYou"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (floorObject is not GameBoat && !checkRange && !floorObject.IsWithinRadius(this, Properties.WORLD_PICKUP_DISTANCE, true))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.ObjectTooFarAway", floorObject.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (floorObject is WorldInventoryItem floorItem)
            {
                if (floorItem.Item == null || !floorItem.Item.IsPickable)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.CantGetThat"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (floorItem.GetPickupTime > 0)
                {
                    Out.SendMessage($"You must wait another {floorItem.GetPickupTime / 1000} seconds to pick up {floorItem.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                BattleGroup battleGroup = TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);

                if (battleGroup == null || floorItem.TryPickUp(this, battleGroup) is TryPickUpResult.DoesNotWant)
                {
                    Group group = Group;

                    if (group == null || floorItem.TryPickUp(this, group) is TryPickUpResult.DoesNotWant)
                        floorItem.TryPickUp(this, this);
                }

                return;
            }

            if (floorObject is GameMoney money)
            {
                BattleGroup battleGroup = TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);

                if (battleGroup == null || money.TryPickUp(this, battleGroup) is TryPickUpResult.DoesNotWant)
                {
                    Group group = Group;

                    if (group == null || money.TryPickUp(this, group) is TryPickUpResult.DoesNotWant)
                        money.TryPickUp(this, this);
                }

                return;
            }

            if (floorObject is GameBoat)
            {
                if (!IsWithinRadius(floorObject, 1000))
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.TooFarFromBoat"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (!InCombat)
                    MountSteed(floorObject as GameBoat, false);

                return;
            }

            if (floorObject is GameConsignmentMerchant)
            {
                floorObject.CurrentHouse.PickUpConsignmentMerchant(this);
                return;
            }

            if (floorObject is GameHouseVault && floorObject.CurrentHouse != null)
            {
                GameHouseVault houseVault = floorObject as GameHouseVault;
                DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(houseVault.TemplateID);

                if (template == null)
                {
                    Out.SendMessage("Couldn't pick up that house vault due to an internal error.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                DbInventoryItem inventoryItem = GameInventoryItem.Create(template);

                if (Inventory.FindFirstPartiallyFullSlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack, inventoryItem) == eInventorySlot.Invalid)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.BackpackFull"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (houseVault.Detach(this) && Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, inventoryItem))
                {
                    InventoryLogging.LogInventoryAction("(HOUSE;" + floorObject.CurrentHouse.HouseNumber + ")", this, eInventoryActionType.Other, template);
                }

                return;
            }

            if ((floorObject is GameNPC || floorObject is GameStaticItem) && floorObject.CurrentHouse != null)
            {
                floorObject.CurrentHouse.EmptyHookPoint(this, floorObject);
                return;
            }

            if (floorObject is ExplorationChest)
            {
                floorObject.Interact(this);
                return;
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.CantGetThat"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return;

            static bool CanAnyPlayerPickUp(GameStaticItemTimed staticItem)
            {
                return staticItem is WorldInventoryItem worldItem && IsEtherealOrb(worldItem.Item?.Id_nb)
                    || string.Equals(staticItem.Name, "ethereal orbs", StringComparison.OrdinalIgnoreCase);
            }

            static bool IsEtherealOrb(string id)
            {
                return id != null && id.Contains("ethereal_orb_", StringComparison.OrdinalIgnoreCase);
            }
        }

        public object GameStaticItemOwnerComparand => AccountName;

        public TryPickUpResult TryAutoPickUpMoney(GameMoney money)
        {
            return Autoloot ? TryPickUpMoney(this, money) : TryPickUpResult.DoesNotWant;
        }

        public TryPickUpResult TryAutoPickUpItem(WorldInventoryItem inventoryItem)
        {
            return Autoloot ? TryPickUpItem(this, inventoryItem) : TryPickUpResult.DoesNotWant;
        }

        public TryPickUpResult TryPickUpMoney(GamePlayer source, GameMoney money)
        {
            money.AssertLockAcquisition();

            if (this != source)
            {
                if (log.IsErrorEnabled)
                    log.Error($"The passed down {nameof(source)} isn't equal to 'this'. Money pick up aborted. ({nameof(source)}: {source}) (this: {this})");

                return TryPickUpResult.DoesNotWant;
            }

            long moneyToPlayer = ApplyGuildDues(money.Value);

            if (moneyToPlayer > 0)
            {
                AddMoney(EMoneySource.MobKill, moneyToPlayer, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.YouPickUp", Money.GetString(moneyToPlayer)));
                InventoryLogging.LogInventoryAction("(ground)", this, eInventoryActionType.Loot, moneyToPlayer);
            }

            money.RemoveFromWorld();
            return TryPickUpResult.Success;
        }

        public TryPickUpResult TryPickUpItem(GamePlayer source, WorldInventoryItem item)
        {
            item.AssertLockAcquisition();

            if (this != source)
            {
                if (log.IsErrorEnabled)
                    log.Error($"The passed down {nameof(source)} isn't equal to 'this'. Item pick up aborted. ({nameof(source)}: {source}) (this: {this})");

                return TryPickUpResult.DoesNotWant;
            }

            if (!CharacterModeRules.CanPickUpPlayerDiscardedItem(this, item))
                return TryPickUpResult.Blocked;

            if (!CharacterModeRules.CanPickUpGroundItem(this, item.Item))
                return TryPickUpResult.Blocked;

            if (IsActivelyDownleveled
                && KeepReforgeService.GetFrontierResourceKind(item.Item) == EFrontierResource.VeilDust
                && !VeilDustLootGen.CanEarnVeilDust(this))
            {
                Out.SendMessage("You must be grouped to collect Veil Dust while downleveled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return TryPickUpResult.DoesNotWant;
            }

            if (!GiveItem(this, item.Item))
            {
                EFrontierResource resource = KeepReforgeService.GetFrontierResourceKind(item.Item);

                if (resource != EFrontierResource.None && !KeepReforgeService.CanCarryFrontierResource(this, item.Item))
                {
                    int carryCap = KeepReforgeService.GetFrontierResourceCarryCap(this);
                    string resourceName = KeepReforgeService.GetFrontierResourceInfo(resource).name;
                    int space = carryCap - KeepReforgeService.GetCarriedFrontierResourceCount(this, resource);

                    // A stack larger than the room left is split: what fits is taken and the rest
                    // stays on the ground for later, or for someone else.
                    if (space > 0 && item.Item.IsStackable && item.Item.Count > space
                        && Inventory.AddTemplate(item.Item, space, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        item.Item.Count -= space;
                        InventoryLogging.LogInventoryAction("(ground)", this, eInventoryActionType.Loot, item.Item.Template, space);
                        NotifyLooted(item.Item);
                        Out.SendMessage($"You pick up {space} {resourceName}. You can only carry {carryCap} at a time, so the rest stays where it is.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        Message.SystemToOthers(this, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.GroupMemberPicksUp", Name, item.Item.GetName(1, false)), eChatType.CT_System);
                        return TryPickUpResult.Blocked;
                    }

                    Out.SendMessage($"You can only carry {carryCap} {resourceName} at a time.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.BackpackFull"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                return TryPickUpResult.Blocked;
            }

            NotifyLooted(item.Item);

            string itemName = item.Name;
            string msg = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.YouGet", itemName);
            if (item.Item.PackSize > 1)
            {
                itemName = $"{itemName}s";
                msg = LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.YouGetAmount",  item.Item.PackSize, itemName);
            }
            Out.SendMessage(msg, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            Message.SystemToOthers(this, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.PickupObject.GroupMemberPicksUp", Name, item.Item.GetName(1, false)), eChatType.CT_System);
            InventoryLogging.LogInventoryAction("(ground)", this, eInventoryActionType.Loot, item.Item.Template, item.Item.IsStackable ? item.Item.Count : 1);
            item.RemoveFromWorld();
            return TryPickUpResult.Success;

            static bool GiveItem(GamePlayer player, DbInventoryItem item)
            {
                if (item.IsStackable)
                    return player.Inventory.AddTemplate(item, item.Count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                return player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item);
            }
        }

        /// <summary>
        /// Raises the loot action the trigger and quest systems listen for. Only items that came
        /// from mobs or were dropped by a player count; crafted goods put on the ground do not.
        /// </summary>
        private void NotifyLooted(DbInventoryItem lootedItem)
        {
            if (this is not BTPlayer btPlayer)
                return;

            if (!string.IsNullOrEmpty(lootedItem.Creator) && !lootedItem.IsCrafted)
            {
                btPlayer.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(lootedItem));
            }
            else if (!string.IsNullOrEmpty(lootedItem.OwnerID))
            {
                LootItemEventArgs args = new(lootedItem);
                Notify(GameLivingEvent.LootItem, this, args);
                btPlayer.OnDoAction(EPlayerAction.LootItem, args);
            }
        }

        /// <summary>
        /// Checks to see if an object is viewable from the players perspective
        /// </summary>
        /// <param name="obj">The Object to be seen</param>
        /// <returns>True/False</returns>
        public bool CanSeeObject(GameObject obj)
        {
            return IsWithinRadius(obj, WorldMgr.VISIBILITY_DISTANCE);
        }

        /// <summary>
        /// Checks to see if an object is viewable from the players perspective
        /// </summary>
        /// <param name="player">The Player that can see</param>
        /// <param name="obj">The Object to be seen</param>
        /// <returns>True/False</returns>
        public static bool CanSeeObject(GamePlayer player, GameObject obj)
        {
            return player.IsWithinRadius(obj, WorldMgr.VISIBILITY_DISTANCE);
        }

        #endregion

        #region Database

        /// <summary>
        /// Subtracts the current time from the last time the character was saved
        /// and adds it in the form of seconds to player.PlayedTime
        /// for the /played command.
        /// </summary>
        public long PlayedTime
        {
            get
            {
                DateTime rightNow = DateTime.Now;
                DateTime oldLast = LastPlayed;
                // Get the total amount of time played between now and lastplayed
                // This is safe as lastPlayed is updated on char load.
                TimeSpan playaPlayed = rightNow.Subtract(oldLast);
                TimeSpan newPlayed = playaPlayed + TimeSpan.FromSeconds(DBCharacter.PlayedTime);
                return (long)newPlayed.TotalSeconds;
            }
        }

        /// <summary>
        /// Subtracts the current time from the last time the character was saved
        /// and adds it in the form of seconds to player.PlayedTime
        /// for the /played level command.
        /// </summary>
        public long PlayedTimeSinceLevel
        {
            get
            {
                DateTime rightNow = DateTime.Now;
                DateTime oldLast = LastPlayed;
                // Get the total amount of time played between now and lastplayed
                // This is safe as lastPlayed is updated on char load.
                TimeSpan playaPlayed = rightNow.Subtract(oldLast);
                TimeSpan newPlayed = playaPlayed + TimeSpan.FromSeconds(DBCharacter.PlayedTimeSinceLevel);
                return (long)newPlayed.TotalSeconds;
            }
        }

        /// <summary>
        /// Saves the player's skills
        /// </summary>
        protected virtual void SaveSkillsToCharacter()
        {
            StringBuilder ab = new StringBuilder();
            StringBuilder sp = new StringBuilder();

            // Build Serialized Spec list
            List<Specialization> specs = null;
            lock (_specializationLock)
            {
                specs = m_specialization.Values.Where(s => s.AllowSave).ToList();
                foreach (Specialization spec in specs)
                {
                    if (sp.Length > 0)
                    {
                        sp.Append(";");
                    }
                    sp.AppendFormat("{0}|{1}", spec.KeyName, spec.GetSpecLevelForLiving(this));
                }
            }

            lock (_usableSkillsLock)
            {
                // Build Serialized Ability List to save Order
                foreach (Ability ability in _usableSkills.Where(e => e.Item1 is Ability).Select(e => e.Item1).Cast<Ability>())
                {					
                    if (ability != null)
                    {
                        if (ab.Length > 0)
                        {
                            ab.Append(";");
                        }
                        ab.AppendFormat("{0}|{1}", ability.KeyName, ability.Level);
                    }
                }
            }

            // Build Serialized disabled Spell/Ability
            StringBuilder disabledSpells = new StringBuilder();
            StringBuilder disabledAbilities = new StringBuilder();
            ICollection<Skill> disabledSkills = GetAllDisabledSkills();

            foreach (Skill skill in disabledSkills)
            {
                Ability ability = skill as Ability;
                bool doesNotHaveAbility = ability != null && HasAbility(ability.KeyName) == false;
                // we have to do this before GetSkillDisabledDuration or it may remove it because the time is 0
                if (doesNotHaveAbility)
                {
                    var existingDbEntry = GetDisabledAbilityString(ability.KeyName);
                    if (string.IsNullOrEmpty(existingDbEntry) == false)
                    {
                        if (disabledAbilities.Length > 0)
                            disabledAbilities.Append(";");

                        disabledAbilities.Append(existingDbEntry);
                        continue;
                    }
                }

                long duration = (long)GetSkillDisabledDuration(skill);

                if (duration <= 0)
                    continue;

                if (skill is Spell spl)
                {
                    if (disabledSpells.Length > 0)
                        disabledSpells.Append(";");

                    disabledSpells.AppendFormat("{0}|{1}", spl.ID, duration);
                }
                else if (ability != null)
                {
                    if (disabledAbilities.Length > 0)
                        disabledAbilities.Append(";");
                    
                    disabledAbilities.AppendFormat("{0}|{1}|{2}", ability.KeyName, duration, GetDisabledSkillTimestamp(skill));
                }
                else
                {
                    if (log.IsWarnEnabled)
                        log.WarnFormat("{0}: Can't save disabled skill {1}", Name, skill.GetType().ToString());
                }
            }

            StringBuilder sra = new StringBuilder();

            foreach (RealmAbility rab in m_realmAbilities)
            {
                if (sra.Length > 0)
                    sra.Append(";");

                sra.AppendFormat("{0}|{1}", rab.KeyName, rab.Level);
            }

            if (DBCharacter != null)
            {
                DBCharacter.SerializedAbilities = ab.ToString();
                if (this is BTPlayer btplayer)
                {
                    btplayer.SaveIntoSpecs(sp.ToString(), sra.ToString());
                }
                else
                {
                    DBCharacter.SerializedSpecs = sp.ToString();
                    DBCharacter.SerializedRealmAbilities = sra.ToString();
                }

                DBCharacter.DisabledSpells = disabledSpells.ToString();
                DBCharacter.DisabledAbilities = disabledAbilities.ToString();
            }
        }

        public string GetDisabledAbilityString(string abilityKeyName)
        {
            if (DBCharacter == null || string.IsNullOrEmpty(DBCharacter.DisabledAbilities) || string.IsNullOrEmpty(abilityKeyName))
                return string.Empty;

            foreach (string ability in Util.SplitCSV(DBCharacter.DisabledAbilities))
            {
                string[] values = ability.Split('|');
                if (values.Length >= 3 && values[0].Equals(abilityKeyName, StringComparison.InvariantCultureIgnoreCase))
                {
                    return ability;
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Load this player Classes Specialization.
        /// </summary>
        public virtual void LoadClassSpecializations(bool sendMessages)
        {
            // Get this Attached Class Specialization from SkillBase.
            IDictionary<Specialization, int> careers = SkillBase.GetSpecializationCareer(CharacterClass.ID);

            // Remove All Trainable Specialization or "Career Spec" that aren't managed by This Data Career anymore
            var speclist = GetSpecList();
            var careerslist = careers.Keys.Select(k => k.KeyName.ToLower());
            foreach (var spec in speclist.Where(sp => sp.Trainable || !sp.AllowSave))
            {
                if (!careerslist.Contains(spec.KeyName.ToLower()))
                    RemoveSpecialization(spec.KeyName);
            }

            // sort ML Spec depending on ML Line
            byte mlindex = 0;
            foreach (KeyValuePair<Specialization, int> constraint in careers)
            {
                if (constraint.Key is IMasterLevelsSpecialization)
                {
                    if (mlindex != MLLine)
                    {
                        if (HasSpecialization(constraint.Key.KeyName))
                            RemoveSpecialization(constraint.Key.KeyName);

                        mlindex++;
                        continue;
                    }

                    mlindex++;

                    if (!MLGranted || MLLevel < 1)
                    {
                        continue;
                    }
                }

                // load if the spec doesn't exists
                if (Level >= constraint.Value)
                {
                    if (!HasSpecialization(constraint.Key.KeyName))
                        AddSpecialization(constraint.Key, sendMessages);
                }
                else
                {
                    if (HasSpecialization(constraint.Key.KeyName))
                        RemoveSpecialization(constraint.Key.KeyName);
                }
            }
        }

        /// <summary>
        /// Takes a string in the format of "spec1|level1;spec2|level2;spec3|level3" and loads the Specializations
        /// </summary>
        /// <param name="serializedSpecs">The spec string</param>
        public virtual void LoadClassSpecFromString(string serializedSpecs)
        {
            if (serializedSpecs != null && serializedSpecs.Length > 0)
            {
                foreach (string spec in Util.SplitCSV(serializedSpecs))
                {
                    string[] values = spec.Split('|');
                    if (values.Length >= 2)
                    {
                        Specialization tempSpec = SkillBase.GetSpecialization(values[0], false);

                        if (tempSpec != null)
                        {
                            if (tempSpec.AllowSave)
                            {
                                int level;
                                if (int.TryParse(values[1], out level))
                                {
                                    if (HasSpecialization(tempSpec.KeyName))
                                    {
                                        GetSpecializationByName(tempSpec.KeyName).Level = level;
                                    }
                                    else
                                    {
                                        tempSpec.Level = level;
                                        AddSpecialization(tempSpec, false);
                                    }
                                }
                                else if (log.IsErrorEnabled)
                                {
                                    log.ErrorFormat("{0} : error in loading specs => '{1}'", Name, serializedSpecs);
                                }
                            }
                        }
                        else if (log.IsErrorEnabled)
                        {
                            log.ErrorFormat("{0}: can't find spec '{1}'", Name, values[0]);
                        }
                    }
                }
            }
        }
        /// <summary>
        /// Verify this player has the correct number of spec points for the players level
        /// </summary>
        public virtual int VerifySpecPoints()
        {
            // calc normal spec points for the level & classe
            int allpoints = -1;
            for (int i = 1; i <= Level; i++)
            {
                if (i <= 5) allpoints += i; //start levels
                if (i > 5) allpoints += CharacterClass.SpecPointsMultiplier * i / 10; //normal levels
                if (i > 40) allpoints += CharacterClass.SpecPointsMultiplier * (i - 1) / 20; //half levels
            }
            if (IsLevelSecondStage && Level != MAX_LEVEL)
                allpoints += CharacterClass.SpecPointsMultiplier * Level / 20; // add current half level

            // calc spec points player have (autotrain is not anymore processed here - 1.87 livelike)
            int usedpoints = 0;
            foreach (Specialization spec in GetSpecList().Where(e => e.Trainable))
            {
                usedpoints += (spec.Level * (spec.Level + 1) - 2) / 2;
                usedpoints -= GetAutoTrainPoints(spec, 0);
            }

            allpoints -= usedpoints;

            // check if correct, if not respec. Not applicable to GMs
            if (allpoints < 0)
            {
                if (Client.Account.PrivLevel == 1)
                {
                    log.WarnFormat("Spec points total for player {0} incorrect: {1} instead of {2}.", Name, usedpoints, allpoints+usedpoints);
                    RespecAllLines(true);
                    return allpoints+usedpoints;
                }
            }

            return allpoints;
        }

        /// <summary>A row read ahead by the load. Null when the read failed, so the caller reads it the original way.</summary>
        protected sealed class LoginRow<T>(T value)
        {
            public T Value { get; } = value;
        }

        private sealed record DataQuestRows(List<DbCharacterXRewardQuest> Rows, Stopwatch TotalLoadWatch, long DatabaseLoadMs);

        // Read by the load, consumed by the first `AddToWorld` after it.
        private LoginRow<DbContenderProgression> _loginContenderProgression;

        /// <summary>
        /// Runs reads off the game loop as part of the load batch. Several reads share one task so a login
        /// does not take a thread pool thread per row; each read is wrapped by <see cref="ReadLoginRow"/>.
        /// </summary>
        protected static Task RunLoginPrefetch(Action reads)
        {
            return Task.Factory.StartNew(static state => ((Action) state)(), reads, CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
        }

        /// <summary>One prefetched read. A failure is logged and returns null, so the row is read on demand instead.</summary>
        protected static LoginRow<T> ReadLoginRow<T>(Func<T> read)
        {
            try
            {
                return new(read());
            }
            catch (Exception e)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Login prefetch of {typeof(T).Name} failed, it will be read on demand.", e);

                return null;
            }
        }

        /// <summary>Lets a subclass add its own reads to the load batch.</summary>
        protected virtual void AddLoadPrefetchTasks(List<Task> tasks) { }

        /// <summary>Called on the game loop once the load batch has completed, before anything else is loaded.</summary>
        protected virtual void ApplyLoadPrefetch() { }

        private static async Task WhenAllSettled(List<Task> tasks)
        {
            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch
            {
                // Each task is awaited again by the load, which throws its fault where it used to.
            }
        }

        /// <param name="refreshCharacterRelations">
        /// Re-read the character's relations (custom params) in the same batch. The login path asks for this
        /// because the copy on the account was loaded at account login and may be stale by now.
        /// </param>
        public virtual async Task LoadFromDatabaseAsync(DataObject obj, bool refreshCharacterRelations = false)
        {
            base.LoadFromDatabase(obj);


            if (obj is not DbCoreCharacter dbCoreCharacter)
                return;

            m_dbCharacter = dbCoreCharacter;
            if (CharacterModeRules.IsRaceTo50(this))
            {
                CharacterModes &= ~CharacterMode.RaceTo50;
                ClearRaceTo50Title();
                GameServer.Database.SaveObject(DBCharacter);
                log.Info($"Race to 50 disabled on login for {Name} (account {Client?.Account?.Name}, character id {InternalID}).");
            }

            m_previousLoginDate = DBCharacter.LastPlayed;
            DBCharacter.LastPlayed = DateTime.Now; // Has to be updated on load to ensure time offline isn't added to character /played.
            IsMuted = Client.Account.IsMuted; // Account mutes are persistent.
            PlayerSimType = Client.Account.DiscordID == "BlackthornSimulator" ?  ePlayerSimType.WIZARD_PBAOE : ePlayerSimType.NONE;
            // Prepare the tasks. Every read is started here and the batch is awaited once below, so the load
            // resumes on the game loop a single time instead of once per read that had not finished yet.
            var characterRelationsTask = refreshCharacterRelations ? DOLDB<DbCoreCharacter>.FillObjectRelationsAsync(DBCharacter) : Task.CompletedTask;
            var moneyForRealmTask = DOLDB<DbAccountXMoney>.SelectObjectAsync(DB.Column("AccountID").IsEqualTo(Client.Account.ObjectId).And(DB.Column("Realm").IsEqualTo(Realm)));
            var inventoryTask = Inventory.StartLoadFromDatabaseTask(InternalID);
            var scriptedQuestsTask = DOLDB<DbQuest>.SelectObjectsAsync(DB.Column("Character_ID").IsEqualTo(QuestPlayerID));
            var dataQuestRowsTask = LoadDataQuestRowsAsync();
            var factionRelationsTask = DOLDB<DbFactionAggroLevel>.SelectObjectsAsync(DB.Column("CharacterID").IsEqualTo(ObjectId));
            var tasksTask = DOLDB<DbTask>.SelectObjectsAsync(DB.Column("Character_ID").IsEqualTo(InternalID));
            var masterLevelsTask = DOLDB<DbCharacterXMasterLevel>.SelectObjectsAsync(DB.Column("Character_ID").IsEqualTo(QuestPlayerID));
            var loginRewardsTask = DOLDB<DbCharacterLoginReward>.SelectObjectsAsync(DB.Column("Character_ID").IsEqualTo(InternalID));
            var accountAssistanceCraftingTask = DOLDB<DbAccountAssistanceCrafting>.SelectObjectsAsync(DB.Column("HelperAccountId").IsEqualTo(AccountName).And(DB.Column("Realm").IsEqualTo((byte)Realm)));

            //[BT] stuff
            var mobTypeTaskProgress = DOLDB<DbCharacterXTaskProgress>.SelectObjectAsync(DB.Column("Character_ID").IsEqualTo(InternalID).And(DB.Column("Task").IsEqualTo("MobType")));

            // Rows that used to be read synchronously on the game loop later in the load and on world entry.
            // They are only an optimisation: a failed prefetch falls back to the original read.
            bool prefetchRestedExperience = _restedExperience == null;
            LoginRow<DbRestedExperience> loginRestedExperience = null;
            string internalId = InternalID;
            string name = Name;
            int realm = (int)Realm;
            var worldEntryRowsTask = RunLoginPrefetch(() =>
            {
                if (prefetchRestedExperience)
                    loginRestedExperience = ReadLoginRow(() => GameServer.Database.SelectObject<DbRestedExperience>(DB.Column("CharacterId").IsEqualTo(internalId)));

                _loginContenderProgression = ReadLoginRow(() => GameServer.Database.SelectObject<DbContenderProgression>(
                    DB.Column("PlayerName").IsEqualTo(name).And(DB.Column("Realm").IsEqualTo(realm))));
            });

            List<Task> loadTasks =
            [
                characterRelationsTask, moneyForRealmTask, inventoryTask, scriptedQuestsTask, dataQuestRowsTask, factionRelationsTask,
                tasksTask, masterLevelsTask, loginRewardsTask, accountAssistanceCraftingTask, mobTypeTaskProgress, worldEntryRowsTask
            ];
            AddLoadPrefetchTasks(loadTasks);

            SetCharacterClass(DBCharacter.Class);
            HandleWorldPosition();
            HandleCharacterModel();
            HandleGuild();

            // The single resume on the game loop. Faults are not thrown here but by the awaits below, which
            // complete synchronously now, so a failed read aborts the load at the same point as before.
            await WhenAllSettled(loadTasks);
            await characterRelationsTask;

            // A character without a row yet is left to the getter, which creates one.
            if (_restedExperience == null && loginRestedExperience is { Value: DbRestedExperience restedExperience })
                _restedExperience = restedExperience;

            ApplyLoadPrefetch();
            HandleMoney(CharacterModeRules.IsRaceTo50(this) ? null : await moneyForRealmTask);
            HandleInventory(await inventoryTask);
            HandleCharacterSkills();
            HandleCraftingSkills();
            HandleQuests(await scriptedQuestsTask, BuildDataQuests(await dataQuestRowsTask));
            FactionMgr.LoadAllAggroToFaction(this, await factionRelationsTask);
            HandleTasks(await tasksTask);
            HandleMasterLevels(await masterLevelsTask);
            HandleLoginRewards(await loginRewardsTask);
            HandleStats(); // Should be done after loading gear, abilities, buffs.
            HandleTitles(); // Should be done after loading crafting skills.
            HandleFirstTimeMobKills();
            HandleMobTypeTaskProgress(await mobTypeTaskProgress);

            // No need to do this if the account has already been loaded
            if (CharacterModeRules.CanUseSharedCrafting(this, true) && AccountAssistanceCraftingManager.Instance.ContainsAccount(AccountName, (byte)Realm) == false)
            {
                HandleAccountAssistanceCrafting(await accountAssistanceCraftingTask);
            }

            VerifySpecPoints();
            GuildMgr.AddPlayerToGuildMemberViews(this); // Needed for starter guilds since they are forced onto the `DBCharacter`.
            styleComponent.OnPlayerLoadFromDatabase(); // Sets `AutomaticBackupStyle`.
            castingComponent.OnPlayerLoadFromDatabase(); // Sets cast sequences

            // Load ELO data
            if (Properties.ENABLE_ELO_RATING_SYSTEM)
            {
                // The custom params were just re-read in the load batch, so the ELO rows come from them
                // instead of three more queries on the game loop.
                if (refreshCharacterRelations)
                    EloRatingService.Instance.LoadPlayerElo(this, DBCharacter.CustomParams);
                else
                    EloRatingService.Instance.LoadPlayerElo(this);
            }

            // [BT] Rewritten
            // The rows are read with the rest of the batch; turning them into quests stays on the game loop.
            async Task<DataQuestRows> LoadDataQuestRowsAsync()
            {
				if (!Properties.LOAD_REWARD_QUESTS)
					return null;

                Stopwatch totalLoadWatch = Stopwatch.StartNew();
                Stopwatch databaseLoadWatch = Stopwatch.StartNew();
                var loadedDataQuests = await DOLDB<DbCharacterXRewardQuest>.SelectObjectsAsync(
                    DB.Column("Character_ID").IsEqualTo(QuestPlayerID)).ConfigureAwait(false);
                databaseLoadWatch.Stop();
                return new(loadedDataQuests, totalLoadWatch, databaseLoadWatch.ElapsedMilliseconds);
            }

            PlayerRewardQuestProgress[] BuildDataQuests(DataQuestRows rows)
            {
                if (rows == null)
                    return Array.Empty<PlayerRewardQuestProgress>();

                List<DbCharacterXRewardQuest> loadedDataQuests = rows.Rows;
                Stopwatch totalLoadWatch = rows.TotalLoadWatch;
                var characterDataQuests = loadedDataQuests.ToList();
                RemoveDuplicateActiveTaskmasterQuests(characterDataQuests);
                RemoveCompletedRewardQuestActiveDuplicates(characterDataQuests);
                PlayerRewardQuestProgress[] dataQuests = characterDataQuests
                    .Select(characterQuest =>
                    {
                        var baseQuest = FindBaseRewardQuest(characterQuest);
                        if (baseQuest == null)
                        {
                            return null;
                        }

                        return QuestManager.CreatePlayerRewardQuest(this as BTPlayer, baseQuest, baseQuest.DBDataQuest?.ClassType, characterQuest);
                    })
                    .Where(quest => quest != null)
                    .ToArray();

                totalLoadWatch.Stop();
                log.Info($"LoadDataQuestsAsync DB load time: {rows.DatabaseLoadMs} ms; total load time: {totalLoadWatch.ElapsedMilliseconds} ms; rows: {loadedDataQuests.Count}.");
                return dataQuests;
            }

            RewardQuestTemplate FindBaseRewardQuest(DbCharacterXRewardQuest characterQuest)
            {
                if (!string.IsNullOrWhiteSpace(characterQuest.DataQuestCode))
                {
                    RewardQuestTemplate questByCode = DataQuestCache.FirstOrDefault(quest =>
                        quest?.DBDataQuest != null &&
                        string.Equals(quest.DBDataQuest.UUID, characterQuest.DataQuestCode, StringComparison.Ordinal));

                    if (questByCode != null)
                    {
                        return questByCode;
                    }
                }

                return DataQuestCache.FirstOrDefault(quest => quest != null && quest.ID == characterQuest.DataQuestID);
            }

            string GetRewardQuestRowIdentity(DbCharacterXRewardQuest characterQuest, RewardQuestTemplate baseQuest)
            {
                string questCode = !string.IsNullOrWhiteSpace(characterQuest.DataQuestCode)
                    ? characterQuest.DataQuestCode.Trim()
                    : PlayerRewardQuestProgress.GetQuestIdentityCode(baseQuest);

                return !string.IsNullOrWhiteSpace(questCode)
                    ? $"code:{questCode}"
                    : $"id:{characterQuest.DataQuestID}";
            }

            void RemoveCompletedRewardQuestActiveDuplicates(IList<DbCharacterXRewardQuest> characterDataQuests)
            {
                var duplicateRows = characterDataQuests
                    .Select(quest => new { Row = quest, BaseQuest = FindBaseRewardQuest(quest) })
                    .Where(quest => quest.BaseQuest != null)
                    .GroupBy(quest => GetRewardQuestRowIdentity(quest.Row, quest.BaseQuest))
                    .SelectMany(group =>
                    {
                        int maxQuestCount = group.First().BaseQuest.MaxQuestCount;
                        int completedCount = group
                            .Where(quest => quest.Row.Step == 0)
                            .Sum(quest => Math.Max(0, (int)quest.Row.Count));

                        var activeRows = group
                            .Where(quest => quest.Row.Step > 0)
                            .OrderBy(quest => quest.Row.ID)
                            .ToList();

                        if (activeRows.Count == 0)
                        {
                            return Enumerable.Empty<DbCharacterXRewardQuest>();
                        }

                        if (maxQuestCount != int.MaxValue && completedCount >= maxQuestCount)
                        {
                            return activeRows.Select(quest => quest.Row);
                        }

                        return activeRows.Skip(1).Select(quest => quest.Row);
                    })
                    .ToList();

                foreach (DbCharacterXRewardQuest duplicateRow in duplicateRows)
                {
                    GameServer.Database.DeleteObject(duplicateRow);
                    characterDataQuests.Remove(duplicateRow);
                }

                if (duplicateRows.Count > 0)
                {
                    log.Warn($"Removed {duplicateRows.Count} duplicate active reward quest rows for player {Name}");
                }
            }

            void RemoveDuplicateActiveTaskmasterQuests(IList<DbCharacterXRewardQuest> characterDataQuests)
            {
                var activeTaskmasterQuests = characterDataQuests
                    .Where(quest => quest.DataQuestID == TaskmasterQuest.TASKMASTER_QUEST_ID && quest.Step > 0)
                    .OrderBy(quest => quest.ID)
                    .ToList();

                if (activeTaskmasterQuests.Count <= 1)
                {
                    return;
                }

                foreach (var duplicateQuest in activeTaskmasterQuests.Skip(1))
                {
                    GameServer.Database.DeleteObject(duplicateQuest);
                    characterDataQuests.Remove(duplicateQuest);
                }

                log.Warn($"Removed {activeTaskmasterQuests.Count - 1} duplicate active Taskmaster quest rows for player {Name}");
            }

            void HandleWorldPosition()
            {
                m_x = DBCharacter.Xpos;
                m_y = DBCharacter.Ypos;
                m_z = DBCharacter.Zpos;
                Heading = (ushort) DBCharacter.Direction;
                CurrentRegionID = (ushort) DBCharacter.Region; // Sets `Region` too.

                if (CurrentRegion == null || CurrentRegion.GetZone(m_x, m_y) == null)
                {
                    log.WarnFormat("Invalid region/zone on char load ({0}): x={1} y={2} z={3} reg={4}; moving to bind point.", DBCharacter.Name, X, Y, Z, DBCharacter.Region);
                    m_x = DBCharacter.BindXpos;
                    m_y = DBCharacter.BindYpos;
                    m_z = DBCharacter.BindZpos;
                    Heading = (ushort) DBCharacter.BindHeading;
                    CurrentRegionID = (ushort) DBCharacter.BindRegion;
                }
            }

            void HandleCharacterModel()
            {
                Model = (ushort) DBCharacter.CurrentModel;
                m_customFaceAttributes[(int) eCharFacePart.EyeSize] = DBCharacter.EyeSize;
                m_customFaceAttributes[(int) eCharFacePart.LipSize] = DBCharacter.LipSize;
                m_customFaceAttributes[(int) eCharFacePart.EyeColor] = DBCharacter.EyeColor;
                m_customFaceAttributes[(int) eCharFacePart.HairColor] = DBCharacter.HairColor;
                m_customFaceAttributes[(int) eCharFacePart.FaceType] = DBCharacter.FaceType;
                m_customFaceAttributes[(int) eCharFacePart.HairStyle] = DBCharacter.HairStyle;
                m_customFaceAttributes[(int) eCharFacePart.MoodType] = DBCharacter.MoodType;
            }

            void HandleGuild()
            {
                m_guildId = DBCharacter.GuildID;

                if (m_guildId != null)
                {
                    m_guild = GuildMgr.GetGuildByGuildID(m_guildId);

                    // If the guild is not found, we need to refresh the emblem ourselves.
                    // Otherwise this is done in `AddOnlineMember`.
                    if (m_guild == null)
                        GuildMgr.RefreshPersonalHouseEmblem(this);
                    else
                    {
                        foreach (DbGuildRank rank in m_guild.Ranks)
                        {
                            if (rank == null)
                                continue;

                            if (rank.RankLevel == DBCharacter.GuildRank)
                            {
                                m_guildRank = rank;
                                break;
                            }
                        }

                        m_guildName = m_guild.Name;
                        m_guild.AddOnlineMember(this);
                    }
                }
                else
                    m_guild = null;
            }

            void HandleMoney(DbAccountXMoney moneyForRealm)
            {
                if (CharacterModeRules.IsRaceTo50(this))
                {
                    m_Copper = DBCharacter.Copper;
                    m_Silver = DBCharacter.Silver;
                    m_Gold = DBCharacter.Gold;
                    m_Platinum = DBCharacter.Platinum;
                    m_Mithril = DBCharacter.Mithril;
                    return;
                }

                if (moneyForRealm == null)
                {
                    int realmMithril = 0;
                    int realmPlatinum = 0;
                    int realmGold = 0;
                    int realmSilver = 0;
                    int realmCopper = 0;

                    DbAccountXMoney newMoney = new()
                    {
                        AccountId = Client.Account.ObjectId,
                        Realm = (int) Realm
                    };

                    foreach (DbCoreCharacter character in Client.Account.Characters)
                    {
                        if ((eRealm) character.Realm == Realm)
                        {
                            realmCopper += character.Copper;
                            realmSilver += character.Silver;
                            realmGold += character.Gold;
                            realmPlatinum += character.Platinum;
                            realmMithril += character.Mithril;

                            if (realmCopper > 100)
                            {
                                realmCopper -= 100;
                                realmSilver += 1;
                            }

                            if (realmSilver > 100)
                            {
                                realmSilver -= 100;
                                realmGold += 1;
                            }

                            if (realmGold > 1000)
                            {
                                realmGold -= 1000;
                                realmPlatinum += 1;
                            }
                        }
                    }

                    newMoney.Copper = realmCopper;
                    newMoney.Silver = realmSilver;
                    newMoney.Gold = realmGold;
                    newMoney.Platinum = realmPlatinum;
                    newMoney.Mithril = realmMithril;

                    if (Client.Account?.DiscordID != "BlackthornSimulator"
                        && GameServer.Database.AddObject(newMoney))
                    {
                        RealmMoneyExchangeService.RecordWalletCreated(Realm,
                            Money.GetMoney(newMoney.Mithril, newMoney.Platinum, newMoney.Gold,
                                newMoney.Silver, newMoney.Copper));
                    }

                    moneyForRealm = newMoney;
                }

                m_Copper = moneyForRealm.Copper;
                m_Silver = moneyForRealm.Silver;
                m_Gold = moneyForRealm.Gold;
                m_Platinum = moneyForRealm.Platinum;
                m_Mithril = moneyForRealm.Mithril;
            }

            void HandleInventory(IList items)
            {
                Inventory.LoadInventory(InternalID, items);
            }

            void HandleCharacterSkills()
            {
                LoadClassSpecializations(false);
                string tmpStr = DBCharacter.SerializedSpecs;

                if (tmpStr != null && tmpStr.Length > 0)
                {
                    foreach (string spec in Util.SplitCSV(tmpStr))
                    {
                        string[] values = spec.Split('|');

                        if (values.Length >= 2)
                        {
                            Specialization tempSpec = SkillBase.GetSpecialization(values[0], false);

                            if (tempSpec != null)
                            {
                                if (tempSpec.AllowSave)
                                {
                                    if (int.TryParse(values[1], out int level))
                                    {
                                        if (HasSpecialization(tempSpec.KeyName))
                                            GetSpecializationByName(tempSpec.KeyName).Level = level;
                                        else
                                        {
                                            tempSpec.Level = level;
                                            AddSpecialization(tempSpec, false);
                                        }
                                    }
                                    else if (log.IsErrorEnabled)
                                        log.Error($"{Name}: error in loading specs => '{tmpStr}'");
                                }
                            }
                            else if (log.IsErrorEnabled)
                                log.Error($"{Name}: can't find spec '{values[0]}'");
                        }
                    }
                }

                tmpStr = DBCharacter.SerializedAbilities;

                lock (_usableSkillsLock)
                {
                    if (tmpStr != null && tmpStr.Length > 0 && _usableSkills.Count == 0)
                    {
                        foreach (string abilities in Util.SplitCSV(tmpStr))
                        {
                            string[] values = abilities.Split('|');

                            if (values.Length >= 2)
                            {
                                if (int.TryParse(values[1], out int level))
                                {
                                    Ability ability = SkillBase.GetAbility(values[0], level);

                                    if (ability != null)
                                        _usableSkills.Add(new(ability, ability));
                                }
                            }
                        }
                    }
                }

                tmpStr = DBCharacter.SerializedRealmAbilities;

                if (tmpStr != null && tmpStr.Length > 0)
                {
                    foreach (string abilities in Util.SplitCSV(tmpStr))
                    {
                        string[] values = abilities.Split('|');

                        if (values.Length >= 2)
                        {
                            if (int.TryParse(values[1], out int level))
                            {
                                Ability ability = SkillBase.GetAbility(values[0], level);

                                if (ability is RealmAbility realmAbility)
                                    m_realmAbilities.Add(realmAbility);
                            }
                        }
                    }
                }

                RefreshSpecDependantSkills(false);
                tmpStr = DBCharacter.DisabledAbilities;

                if (tmpStr != null && tmpStr.Length > 0)
                {
                    foreach (string str in Util.SplitCSV(tmpStr))
                    {
                        string[] values = str.Split('|');

                        if (values.Length >= 2)
                        {
                            string key= values[0];

                            bool parsedDuration = int.TryParse(values[1], out int duration);
                            bool parsedTimestamp = false;
                            long timestamp = 0;

                            if (values.Length >= 3)
                            {
                                parsedTimestamp = long.TryParse(values[2], out timestamp);
                            }

                            if (HasAbility(key) && parsedDuration)
                            {
                                DisableSkill(GetAbility(key), duration, timestamp);
                            }
                            else if (parsedDuration)
                            {
                                var skill = SkillBase.GetAbility(key, 0);
                                timestamp = parsedTimestamp && timestamp != 0 ? timestamp : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                                DisableSkill(skill, duration, timestamp);
                            }
                            else if (log.IsErrorEnabled)
                            {
                                log.Error($"{Name}: error in loading disabled abilities => '{tmpStr}'");
                            }
                        }
                    }
                }

                tmpStr = DBCharacter.DisabledSpells;

                if (!string.IsNullOrEmpty(tmpStr))
                {
                    foreach (string str in Util.SplitCSV(tmpStr))
                    {
                        string[] values = str.Split('|');

                        if (values.Length >= 2 && int.TryParse(values[0], out int spellId) && int.TryParse(values[1], out int duration))
                        {
                            Spell sp = SkillBase.GetSpellByID(spellId);

                            if (sp != null)
                                DisableSkill(sp, duration);
                        }
                        else if (log.IsErrorEnabled)
                            log.ErrorFormat("{0}: error in loading disabled spells => '{1}'", Name, tmpStr);
                    }
                }

                CharacterClass.OnLevelUp(this, Level);
                CharacterClass.OnRealmLevelUp(this);
            }
            bool IsCraftingSkillDefined(int craftingSkillToCheck)
            {
                return Enum.IsDefined(typeof(eCraftingSkill), craftingSkillToCheck);
            }

            bool TryParseCraftingSkillId(string key, out int craftingSkillId)
            {
                if (int.TryParse(key, out craftingSkillId))
                    return true;

                craftingSkillId = key switch
                {
                    "WeaponCrafting" => (int)eCraftingSkill.WeaponCrafting,
                    "ArmorCrafting" => (int)eCraftingSkill.ArmorCrafting,
                    "SiegeCrafting" => (int)eCraftingSkill.SiegeCrafting,
                    "Alchemy" => (int)eCraftingSkill.Alchemy,
                    "MetalWorking" => (int)eCraftingSkill.MetalWorking,
                    "LeatherCrafting" => (int)eCraftingSkill.LeatherCrafting,
                    "ClothWorking" => (int)eCraftingSkill.ClothWorking,
                    "GemCutting" => (int)eCraftingSkill.GemCutting,
                    "HerbalCrafting" => (int)eCraftingSkill.HerbalCrafting,
                    "Tailoring" => (int)eCraftingSkill.Tailoring,
                    "Fletching" => (int)eCraftingSkill.Fletching,
                    "SpellCrafting" => (int)eCraftingSkill.SpellCrafting,
                    "WoodWorking" => (int)eCraftingSkill.WoodWorking,
                    "BasicCrafting" => (int)eCraftingSkill.BasicCrafting,
                    _ => 0
                };

                return craftingSkillId != 0;
            }

            Dictionary<eCraftingSkill, int> GetCraftDict(DbCoreCharacter character)
            {
                Dictionary<eCraftingSkill, int> skills = new Dictionary<eCraftingSkill, int>();

                foreach (string skill in Util.SplitCSV(character.SerializedCraftingSkills))
                {
                    string[] values = skill.Split('|');
                    if (values.Length < 2 || !TryParseCraftingSkillId(values[0], out int craftingSkillId))
                        continue;

                    if (!IsCraftingSkillDefined(craftingSkillId))
                    {
                        log.Error("Tried to load invalid CraftingSkill :" + values[0]);
                        continue;
                    }

                    eCraftingSkill craftingSkill = (eCraftingSkill)craftingSkillId;
                    if (skills.ContainsKey(craftingSkill))
                        continue;

                    int skillValue = DOL.GS.ServerProperties.Properties.CRAFTING_MAX_SKILLS && !CharacterModeRules.IsRaceTo50(this)
                        ? AbstractCraftingSkill.subSkillCap
                        : Convert.ToInt32(values[1]);

                    skills.Add(craftingSkill, skillValue);
                }

                return skills;
            }

            void HandleCraftingSkills()
            {
                lock (_craftingLock)
                {
                    m_craftingSkills = new Dictionary<eCraftingSkill, int>();

                    if (CharacterModeRules.IsRaceTo50(this))
                    {
                        m_craftingSkills = GetCraftDict(DBCharacter);
                    }
                    else
                    {
                        bool includeI50Characters = CharacterModeRules.IsI50(this);
                        IEnumerable<DbCoreCharacter> accountCharacters = Client?.Account?.Characters?
                            .Where(character => character != null
                                && character.Realm == DBCharacter.Realm
                                && (includeI50Characters
                                    || ((CharacterMode)character.CharacterModes & CharacterMode.I50) == CharacterMode.None))
                            ?? Enumerable.Empty<DbCoreCharacter>();

                        foreach (DbCoreCharacter character in accountCharacters)
                        {
                            Dictionary<eCraftingSkill, int> characterSkills = GetCraftDict(character);
                            foreach (KeyValuePair<eCraftingSkill, int> skill in characterSkills)
                            {
                                if (!m_craftingSkills.TryGetValue(skill.Key, out int currentValue) || skill.Value > currentValue)
                                    m_craftingSkills[skill.Key] = skill.Value;
                            }
                        }
                    }

                    if (m_craftingSkills.Count == 0)
                        m_craftingSkills = GetCraftDict(DBCharacter);
                }

                SetPrimaryCraftingSkill(GetInitialPrimaryCraftingSkill());
            }

        void HandleQuests(IList<DbQuest> scriptedQuests, PlayerRewardQuestProgress[] dataQuests)
            {
                ClearActiveQuests();
                lock (_questListFinishedLock)
                {
                    _questListFinished.Clear();
                    _finishedRewardQuestsById.Clear();
                    _finishedRewardQuestsByIdentity.Clear();
                    _finishedRewardQuestsByDailyCategory.Clear();
                    _finishedRewardQuestsByName.Clear();
                }

                int activeQuestCount = 0;

                //---------
                foreach (DbQuest dbQuest in scriptedQuests)
                {
                    AbstractQuest quest = AbstractQuest.LoadFromDatabase(this, dbQuest);

                    if (quest == null)
                        continue;

                    if (quest.Step < 0)
                        AddFinishedQuest(quest);
                    else
                        SetActiveQuest(quest, (byte) activeQuestCount++);

                    switch (quest)
                    {
                        case Quests.DailyQuest dailyQuest:
                        {
                            dailyQuest.LoadQuestParameters();
                            break;
                        }
                        case Quests.WeeklyQuest weeklyQuest:
                        {
                            weeklyQuest.LoadQuestParameters();
                            break;
                        }
                        case Quests.MonthlyQuest monthlyQuest:
                        {
                            monthlyQuest.LoadQuestParameters();
                            break;
                        }
                        case Quests.AtlasQuest atlasQuest:
                        {
                            atlasQuest.LoadQuestParameters();
                            break;
                        }
                    }
                }

                foreach (PlayerRewardQuestProgress dataQuest in dataQuests)
                {
                    if (dataQuest == null) continue;
                    if (dataQuest.Step > 0)
                        SetActiveQuest(dataQuest, (byte) activeQuestCount++);
                    else if (dataQuest.Count > 0)
                        AddFinishedQuest(dataQuest);
                }

                
            }

            void HandleTasks(IList<DbTask> tasks)
            {
                if (tasks.Count == 1)
                    m_task = AbstractTask.LoadFromDatabase(this, tasks[0]);
                else if (tasks.Count > 1)
                {
                    if (log.IsErrorEnabled)
                        log.Error("More than one DBTask Object found for player " + Name);
                }
            }

            void HandleMasterLevels(IList<DbCharacterXMasterLevel> masterLevels)
            {
                foreach (DbCharacterXMasterLevel masterLevel in masterLevels)
                    m_mlSteps.Add(masterLevel);
            }

            void HandleLoginRewards(IList<DbCharacterLoginReward> loginRewards)
            {
                lock (_loginRewardsLock)
                {
                    _loginRewards.Clear();
                    foreach (DbCharacterLoginReward loginReward in loginRewards)
                    {
                        if (!loginReward.Deleted)
                        {
                            _loginRewards.Add(loginReward);
                            if (log.IsDebugEnabled)
                                log.Debug($"Loaded login reward for player {Name}: Type={loginReward.Type}, Message={loginReward.Message}");
                        }
                    }
                }
            }

            void HandleAccountAssistanceCrafting(IList<DbAccountAssistanceCrafting> assistanceRecords)
            {
                AccountAssistanceCraftingManager.Instance.LoadPlayerAssistanceData(AccountName, assistanceRecords);
            }

            void HandleStats()
            {
                m_charStat[eStat.STR - eStat._First] = (short) DBCharacter.Strength;
                m_charStat[eStat.DEX - eStat._First] = (short) DBCharacter.Dexterity;
                m_charStat[eStat.CON - eStat._First] = (short) DBCharacter.Constitution;
                m_charStat[eStat.QUI - eStat._First] = (short) DBCharacter.Quickness;
                m_charStat[eStat.INT - eStat._First] = (short) DBCharacter.Intelligence;
                m_charStat[eStat.PIE - eStat._First] = (short) DBCharacter.Piety;
                m_charStat[eStat.EMP - eStat._First] = (short) DBCharacter.Empathy;
                m_charStat[eStat.CHR - eStat._First] = (short) DBCharacter.Charisma;

                if (MaxSpeedBase == 0)
                    MaxSpeedBase = PLAYER_BASE_SPEED;

                if (DBCharacter.PlayedTime < 1)
                {
                    Health = MaxHealth;
                    Mana = MaxMana;
                    Endurance = MaxEndurance;
                }
                else
                {
                    Health = DBCharacter.Health;
                    Mana = DBCharacter.Mana;
                    Endurance = DBCharacter.Endurance;
                }

                if (Health <= 0)
                    Health = 1;

                if (RealmLevel == 0)
                    RealmLevel = CalculateRealmLevelFromRPs(RealmPoints);
            }

            void HandleTitles()
            {
                m_titles.Clear();

                foreach (IPlayerTitle title in PlayerTitleMgr.GetPlayerTitles(this))
                    m_titles.Add(title);

                m_currentTitle = PlayerTitleMgr.GetTitleByTypeName(DBCharacter.CurrentTitleType) ?? PlayerTitleMgr.ClearTitle;

                // End-game titles need a minimum level; one worn from before that rule is taken off.
                if (m_currentTitle is GameServerScripts.Titles.GenericEventPlayerTitle { MinimumLevel: > 0 } levelledTitle && Level < levelledTitle.MinimumLevel)
                {
                    m_currentTitle = PlayerTitleMgr.ClearTitle;
                    DBCharacter.CurrentTitleType = PlayerTitleMgr.ClearTitle.GetType().FullName;
                }

                // Race to 50 is permanent, so the Racer title is always shown.
                if (CharacterModeRules.IsRaceTo50(this))
                {
                    IPlayerTitle racerTitle = PlayerTitleMgr.GetTitleByTypeName(typeof(RacerTitle).FullName);

                    if (racerTitle != null)
                    {
                        m_titles.Add(racerTitle);
                        m_currentTitle = racerTitle;
                    }
                }
            }

            //bt
            void HandleFirstTimeMobKills()
            {
                lock (m_mobKillLock)
                {
                    m_firstTimeMobKills.Clear();

                    List<string> mobKills;

                    try
                    {
                        mobKills = RedisManager.GetList(GetFirstTimeMobKillsRedisKey());
                    }
                    catch (Exception ex)
                    {
                        if (log.IsWarnEnabled)
                            log.Warn($"Failed to load First Kill mob kills for player {Name} from Redis.", ex);

                        mobKills = [];
                    }

                    if (mobKills.Count > 0)
                    {
                        foreach (string kill in mobKills)
                            m_firstTimeMobKills.Add(kill);

                        if (log.IsDebugEnabled)
                            log.Debug($"Loaded {mobKills.Count} first-time mob kills for player {Name}");
                    }
                }
            }
            //bt
            void HandleMobTypeTaskProgress(DbCharacterXTaskProgress progress) 
            {
                m_mobTypeTaskProgress = progress;
                if (m_mobTypeTaskProgress == null)
                {
                    m_mobTypeTaskProgress = new DbCharacterXTaskProgress()
                    {
                        Character_ID = InternalID,
                        Task = "MobType",
                        Progress = "", 
                    }; 
                    GameServer.Database.AddObject(m_mobTypeTaskProgress);
                }
                MobTypeTaskProgressItems = new List<TaskCurrentTypeProgressItem>();
                if (!string.IsNullOrEmpty(m_mobTypeTaskProgress.Progress))
                {
                    try
                    {
                        MobTypeTaskProgressItems = JsonConvert.DeserializeObject<List<TaskCurrentTypeProgressItem>>(progress.Progress) ?? new List<TaskCurrentTypeProgressItem>();
                    }
                    catch (Exception ex)
                    {
                        log.Error($"MobTypeTaskProgressItems failed to load for {Name} - {ex.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// Loads this player from a character table slot
        /// </summary>
        /// <param name="obj">DOLCharacter</param>
        public override void LoadFromDatabase(DataObject obj)
        {
            GameLoopAsyncHelper.Wait(LoadFromDatabaseAsync(obj));
        }

        /// <summary>
        /// Save the player into the database
        /// </summary>
        public override void SaveIntoDatabase()
        {
            // [BT] Quest Director defers intermediate objective progress to the player save. Runs first
            // (with its own error handling) so a failure elsewhere in the save cannot skip it.
            global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.FlushPendingProgress(this);

            try
            {
                // [BT] GoldEvents
                /*
                if (GoldEvents != null)
                {
                    long tenMinsAgo = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (60 * 10);
                    var recentGoldEvents = GoldEvents.Where(a => a.Time >= tenMinsAgo).ToList();
                    var totalGoldMade = recentGoldEvents.Sum(a => a.Amount);

                    if (totalGoldMade >= Money.GetMoney(0, 0, 0, 0, 10))
                    {
                    }
                }*/

                lock (_moneyLock)
                {
                    if (!CharacterModeRules.IsRaceTo50(this))
                    {
                        DbAccountXMoney MoneyForRealm = DOLDB<DbAccountXMoney>.SelectObject(DB.Column("AccountID").IsEqualTo(this.Client.Account.ObjectId).And(DB.Column("Realm").IsEqualTo(this.Realm)));

                        if (MoneyForRealm == null)
                        {
                            DbAccountXMoney newMoney = new DbAccountXMoney();
                            newMoney.AccountId = this.Client.Account.ObjectId;
                            newMoney.Realm = (int)this.Realm;
                            newMoney.Copper = DBCharacter.Copper;
                            newMoney.Silver = DBCharacter.Silver;
                            newMoney.Gold = DBCharacter.Gold;
                            newMoney.Platinum = DBCharacter.Platinum;
                            newMoney.Mithril = DBCharacter.Mithril;
                            if (GameServer.Database.AddObject(newMoney))
                            {
                                RealmMoneyExchangeService.RecordWalletCreated(Realm,
                                    Money.GetMoney(newMoney.Mithril, newMoney.Platinum, newMoney.Gold,
                                        newMoney.Silver, newMoney.Copper));
                            }
                        }
                        else
                        {
                            MoneyForRealm.Copper = Copper;
                            MoneyForRealm.Silver = Silver;
                            MoneyForRealm.Gold = Gold;
                            MoneyForRealm.Platinum = Platinum;
                            MoneyForRealm.Mithril = Mithril;
                            GameServer.Database.SaveObject(MoneyForRealm);
                        }
                    }
                }

                // Must run before `SaveSkillsToCharacter`, which routes the backup style map into the active spec swap row.
                styleComponent.OnPlayerSaveIntoDatabase();

                SaveSkillsToCharacter();
                DBCharacter.PlayedTime = PlayedTime;  //We have to set the PlayedTime on the character before setting the LastPlayed
                DBCharacter.PlayedTimeSinceLevel = PlayedTimeSinceLevel;
                DBCharacter.LastLevelUp = DateTime.Now;
                DBCharacter.LastPlayed = DateTime.Now;
                DBCharacter.ActiveWeaponSlot = (byte)((byte)ActiveWeaponSlot | (byte)rangeAttackComponent.ActiveQuiverSlot);

                castingComponent.OnPlayerSaveIntoDatabase();

                SaveCraftingSkills();
                GameServer.Database.SaveObject(DBCharacter);
                GameServer.Database.SaveObject(RestedExperience);
                Inventory.SaveIntoDatabase(InternalID);

                // Save ELO data if dirty
                if (Properties.ENABLE_ELO_RATING_SYSTEM)
                {
                    EloRatingService.Instance.SavePlayerElo(this);
                }

                DbCoreCharacter cachedCharacter = null;

                foreach (DbCoreCharacter accountChar in Client.Account.Characters)
                {
                    if (accountChar.ObjectId == InternalID)
                    {
                        cachedCharacter = accountChar;
                        break;
                    }
                }

                if (cachedCharacter != null)
                    cachedCharacter = DBCharacter;

                SaveActiveQuestParameters();

                foreach (AbstractQuest quest in GetFinishedQuests())
                {
                    if (quest is PlayerRewardQuestProgress rewardQuest)
                        rewardQuest.SaveIntoDatabase();
                }

                if (m_mlSteps != null)
                    GameServer.Database.SaveObject(m_mlSteps.OfType<DbCharacterXMasterLevel>());

                if (m_mobTypeTaskProgressDirty)
                {
                    string serializedProgress;
                    lock (MobTypeTaskProgressLock)
                    {
                        serializedProgress = JsonConvert.SerializeObject(MobTypeTaskProgressItems);
                        m_mobTypeTaskProgressDirty = false;
                    }

                    m_mobTypeTaskProgress.Progress = serializedProgress;
                    GameServer.Database.SaveObject(m_mobTypeTaskProgress);
                }

                // First Kill kills are stored in Redis and loaded into a per-player cache on login.

                var achievements = Client.Account.GetAchievementsSnapshot();
                foreach (var achievement in achievements)
                {
                    if (achievement != null && achievement.Dirty)
                    {
                        if (achievement.AchievementID == 0)
                            GameServer.Database.AddObject(achievement);
                        else
                            GameServer.Database.SaveObject(achievement);
                    }
                }

                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.SaveIntoDatabase.CharacterSaved"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.ErrorFormat("Error saving player {0}! - {1}", Name, e);
            }
        }

        protected void SaveCraftingSkills()
		{
			if (DBCharacter == null)
				return;

            string serializedCraftingSkills = SerializeCraftingSkills();

            DBCharacter.CraftingPrimarySkill = (byte)CraftingPrimarySkill;
            DBCharacter.SerializedCraftingSkills = serializedCraftingSkills;

		}

        #endregion

        #region CustomDialog

        /// <summary>
        /// Holds the delegates that calls
        /// </summary>
        public CustomDialogResponse m_customDialogCallback;

        /// <summary>
        /// Gets/sets the custom dialog callback
        /// </summary>
        public CustomDialogResponse CustomDialogCallback
        {
            get { return m_customDialogCallback; }
            set { m_customDialogCallback = value; }
        }

        #endregion

        #region GetPronoun/GetExamineMessages

        /// <summary>
        /// Pronoun of this player in case you need to refer it in 3rd person
        /// http://webster.commnet.edu/grammar/cases.htm
        /// </summary>
        /// <param name="firstLetterUppercase"></param>
        /// <param name="form">0=Subjective, 1=Possessive, 2=Objective</param>
        /// <returns>pronoun of this object</returns>
        public override string GetPronoun(int form, bool firstLetterUppercase)
        {
            if (Gender == eGender.Male) // male
                switch (form)
                {
                    default:
                        // Subjective
                        if (firstLetterUppercase)
                            return "He";
                        else
                            return "he";
                    case 1:
                        // Possessive
                        if (firstLetterUppercase)
                            return "His";
                        else
                            return "his";
                    case 2:
                        // Objective
                        if (firstLetterUppercase)
                            return "Him";
                        else
                            return "him";
                }
            else
                // female
                switch (form)
                {
                    default:
                        // Subjective
                        if (firstLetterUppercase)
                            return "She";
                        else
                            return "she";
                    case 1:
                        // Possessive
                        if (firstLetterUppercase)
                            return "Her";
                        else
                            return "her";
                    case 2:
                        // Objective
                        if (firstLetterUppercase)
                            return "Her";
                        else
                            return "her";
                }
        }

        public string GetPronoun(GameClient Client, int form, bool capitalize)
        {
            if (Gender == eGender.Male)
                switch (form)
                {
                    default:
                        return Capitalize(capitalize, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Pronoun.Male.Subjective"));
                    case 1:
                        return Capitalize(capitalize, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Pronoun.Male.Possessive"));
                    case 2:
                        return Capitalize(capitalize, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Pronoun.Male.Objective"));
                }
            else
                switch (form)
                {
                    default:
                        return Capitalize(capitalize, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Pronoun.Female.Subjective"));
                    case 1:
                        return Capitalize(capitalize, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Pronoun.Female.Possessive"));
                    case 2:
                        return Capitalize(capitalize, LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.Pronoun.Female.Objective"));
                }
        }

        public string GetName(GamePlayer target)
        {
            return GameServer.ServerRules.GetPlayerName(this, target);
        }

        /// <summary>
        /// Adds messages to ArrayList which are sent when object is targeted
        /// </summary>
        /// <param name="player">GamePlayer that is examining this object</param>
        /// <returns>list with string messages</returns>
        public override IList GetExamineMessages(GamePlayer player)
        {
            // TODO: PvP & PvE messages
            IList list = base.GetExamineMessages(player);

            string message = string.Empty;
            if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                string realmRank = string.Format("RR{0}L{1}", RealmLevel / 10 + 1, RealmLevel % 10);
                message = string.Format("You examine {0}, {1} is a level {2} {3} {4} {5}",
                    player.GetName(this),
                    GetPronoun(Client, 0, false),
                    Level,
                    RaceName,
                    CharacterClass.Name,
                    realmRank);
                list.Add(message);
                foreach (string line in GetDetailedExamineLines())
                    list.Add(line);
                return list;
            }

            switch (GameServer.Instance.Configuration.ServerType)
            {//FIXME: Better extract this to a new function in ServerRules !!! (VaNaTiC)
                case EGameServerType.GST_Normal:
                {
                    if (Realm == player.Realm || Client.Account.PrivLevel > 1 || player.Client.Account.PrivLevel > 1)
                        message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.GetExamineMessages.RealmMember", player.GetName(this), GetPronoun(Client, 0, true), CharacterClass.Name);
                    else
                    {
                        message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.GetExamineMessages.EnemyRealmMember", player.GetName(this), GetPronoun(Client, 0, true));
                    }

                    break;
                }

                case EGameServerType.GST_PvP:
                {
                    if (Client.Account.PrivLevel > 1 || player.Client.Account.PrivLevel > 1)
                        message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.GetExamineMessages.YourGuildMember", player.GetName(this), GetPronoun(Client, 0, true), CharacterClass.Name);
                    else if (Guild == null)
                        message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.GetExamineMessages.NeutralMember", player.GetName(this), GetPronoun(Client, 0, true));
                    else if (Guild == player.Guild || Client.Account.PrivLevel > 1 || player.Client.Account.PrivLevel > 1)
                        message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.GetExamineMessages.YourGuildMember", player.GetName(this), GetPronoun(Client, 0, true), CharacterClass.Name);
                    else
                        message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.GetExamineMessages.OtherGuildMember", player.GetName(this), GetPronoun(Client, 0, true), GuildName);
                    break;
                }

                default:
                {
                    message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.GetExamineMessages.YouExamine", player.GetName(this));
                    break;
                }
            }

            list.Add(message);
            return list;
        }

        /// <summary>How far through the current level, 0-100; 100 at the level cap.</summary>
        public double ExperiencePercentToNextLevel
        {
            get
            {
                if (Level >= MAX_LEVEL)
                    return 100;
                long start = GetExperienceNeededForLevel(Level);
                long next = GetExperienceNeededForLevel(Level + 1);
                return next > start ? Math.Clamp((Experience - start) * 100.0 / (next - start), 0, 100) : 100;
            }
        }

        /// <summary>A played time as players write it: "3d 12h 12m", "1h 31m", "12m".</summary>
        public static string FormatPlayedTime(long seconds)
        {
            TimeSpan played = TimeSpan.FromSeconds(Math.Max(0, seconds));
            if (played.TotalDays >= 1)
                return $"{(int) played.TotalDays}d {played.Hours}h {played.Minutes}m";
            if (played.TotalHours >= 1)
                return $"{played.Hours}h {played.Minutes}m";
            return $"{played.Minutes}m";
        }

        /// <summary>The line examine shows about level progress.</summary>
        public string ExperienceExamineLine()
        {
            if (Level >= MAX_LEVEL)
                return $"Level {Level} (max level).";
            long start = GetExperienceNeededForLevel(Level);
            long next = GetExperienceNeededForLevel(Level + 1);
            return $"Level {Level}: {ExperiencePercentToNextLevel:0.0}% to level {Level + 1} ({Experience - start:N0} / {next - start:N0} xp).";
        }

        /// <summary>What a GM sees when examining a player, after the usual line.</summary>
        protected virtual IEnumerable<string> GetDetailedExamineLines()
        {
            yield return ExperienceExamineLine();
            yield return $"Played: {FormatPlayedTime(PlayedTime)}.";
            yield return $"Health {Health}/{MaxHealth} ({HealthPercent}%), power {Mana}/{MaxMana} ({ManaPercent}%), endurance {EndurancePercent}%{(IsAlive ? string.Empty : ", dead")}{(IsSitting ? ", sitting" : string.Empty)}{(InCombat ? ", in combat" : string.Empty)}.";
            yield return $"Realm points {RealmPoints:N0}, bounty points {BountyPoints:N0}, money {Money.GetString(GetCurrentMoney())}.";
            yield return $"Guild: {(string.IsNullOrEmpty(GuildName) ? "none" : GuildName)}; group: {(Group == null ? "none" : $"{Group.MemberCount} members, led by {Group.Leader?.Name}")}.";
            yield return $"In {CurrentZone?.Description ?? "?"} (region {CurrentRegionID}) at {X}, {Y}, {Z}; target: {TargetObject?.Name ?? "none"}.";
        }

        #endregion

        #region Stealth / Wireframe

        bool m_isWireframe = false;

        /// <summary>
        /// Player is drawn as a Wireframe.  Not sure why or when this is used.  -- Tolakram
        /// </summary>
        public bool IsWireframe
        {
            get { return m_isWireframe; }
            set
            {
                bool needUpdate = m_isWireframe != value;
                m_isWireframe = value;
                if (needUpdate && ObjectState == eObjectState.Active)
                    foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        if (player == null) continue;
                        player.Out.SendPlayerModelTypeChange(this, (byte)(value ? 1 : 0));
                    }
            }
        }

        private bool m_isTorchLighted = false;

        /// <summary>
        /// Is player Torch lighted ?
        /// </summary>
        public bool IsTorchLighted 
        {
            get { return m_isTorchLighted; }
            set { m_isTorchLighted = value; }
        }

        /// <summary>
        /// Property that holds tick when stealth state was changed last time
        /// </summary>
        public const string STEALTH_CHANGE_TICK = "StealthChangeTick";

        /// <summary>
        /// Property that holds tick when player last gathered frontier resources
        /// </summary>
        public const string RESOURCE_GATHER_TICK = "ResourceGatherTick";

        /// <summary>
        /// The stealth state of this player
        /// </summary>
        public override bool IsStealthed => effectListComponent.ContainsEffectForEffectType(eEffect.Stealth);

        public override void Stealth(bool goStealth)
        {
            if (IsStealthed == goStealth)
                return;

            if (goStealth)
            {
                if (CraftTimer != null && CraftTimer.IsAlive)
                {
                    Out.SendMessage("You can't stealth while crafting!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                DOL.GS.Tips.TipTriggers.OnStealth(this);

                if (effectListComponent.ContainsEffectForEffectType(eEffect.Pulse))
                {
                    Out.SendMessage("You currently have an active, pulsing spell effect and cannot hide!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (effectListComponent.ContainsEffectForEffectType(eEffect.StealthPrevention))
                {
                    Out.SendMessage("You cannot hide right now!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (IsOnHorse || IsSummoningMount)
                    IsOnHorse = false;

                ECSGameEffectFactory.Create(new(this, 0, 1), static (in i) => new StealthECSGameEffect(i));
                return;
            }

            ECSGameEffect effect = EffectListService.GetEffectOnTarget(this, eEffect.Stealth);
            effect?.End();
        }

        public override void OnMaxSpeedChange()
        {
            base.OnMaxSpeedChange();
            Out.SendUpdateMaxSpeed();
        }

        // UncoverStealthAction is what unstealths player if they are too close to mobs.
        public void StartStealthUncoverAction()
        {
            UncoverStealthAction action = TempProperties.GetProperty<UncoverStealthAction>(UNCOVER_STEALTH_ACTION_PROP);
            //start the uncover timer
            if (action == null)
                action = new UncoverStealthAction(this);
            action.Interval = 1000;
            action.Start(1000);
            TempProperties.SetProperty(UNCOVER_STEALTH_ACTION_PROP, action);
        }

        // UncoverStealthAction is what unstealths player if they are too close to mobs.
        public void StopStealthUncoverAction()
        {
            UncoverStealthAction action = TempProperties.GetProperty<UncoverStealthAction>(UNCOVER_STEALTH_ACTION_PROP);
            //stop the uncover timer
            if (action != null)
            {
                action.Stop();
                TempProperties.RemoveProperty(UNCOVER_STEALTH_ACTION_PROP);
            }
        }

        /// <summary>
        /// The temp property that stores the uncover stealth action
        /// </summary>
        protected const string UNCOVER_STEALTH_ACTION_PROP = "UncoverStealthAction";

        /// <summary>
        /// Uncovers the player if a mob is too close
        /// </summary>
        protected class UncoverStealthAction : ECSGameTimerWrapperBase, ILosCheckListener
        {
            /// <summary>
            /// Constructs a new uncover stealth action
            /// </summary>
            /// <param name="actionSource">The action source</param>
            public UncoverStealthAction(GamePlayer actionSource) : base(actionSource) { }

            /// <summary>
            /// Called on every timer tick
            /// </summary>
            protected override int OnTick(ECSGameTimer timer)
            {
                GamePlayer player = (GamePlayer) timer.Owner;

                if (player.Client.Account.PrivLevel > 1)
                    return 0;

                foreach (GameNPC npc in player.GetNPCsInRadius(1024))
                {
                    // Friendly mobs do not uncover stealthed players
                    if (!GameServer.ServerRules.IsAllowedToAttack(npc, player, true))
                        continue;

                    // Npc with player owner don't uncover
                    if (npc.Brain != null
                        && (npc.Brain as IControlledBrain) != null
                        && (npc.Brain as IControlledBrain).GetPlayerOwner() != null)
                        continue;

                    double npcLevel = Math.Max(npc.LevelToUse, 1.0);
                    double stealthLevel = Math.Max(0, player.GetModifiedSpecLevel(Specs.Stealth));
                    double detectRadius = 125.0 + ((npcLevel - stealthLevel) * 20.0);

                    // we have detect hidden and enemy don't = higher range
                    if (npc.HasAbility(Abilities.DetectHidden) &&
                        !player.HasAbility(Abilities.DetectHidden) &&
                        !player.effectListComponent.ContainsEffectForEffectType(eEffect.Camouflage) &&
                        !player.effectListComponent.ContainsEffectForEffectType(eEffect.Vanish))
                    {
                        detectRadius += 125;
                    }

                    if (detectRadius < 126) detectRadius = 126;

                    double distanceToPlayer = npc.GetDistanceTo(player);

                    if (distanceToPlayer > detectRadius)
                        continue;

                    double fieldOfView = 90.0;  //90 degrees  = standard FOV
                    double fieldOfListen = 120.0; //120 degrees = standard field of listening

                    if (npc.LevelToUse > 50)
                        fieldOfListen += (npc.LevelToUse - player.LevelToUse) * 3;

                    double angle = npc.GetAngle(player);

                    //player in front
                    fieldOfView /= 2.0;
                    bool canSeePlayer = (angle >= 360 - fieldOfView || angle < fieldOfView);

                    //If npc can not see nor hear the player, continue the loop
                    fieldOfListen /= 2.0;
                    if (canSeePlayer == false &&
                        !(angle >= (45 + 60) - fieldOfListen && angle < (45 + 60) + fieldOfListen) &&
                        !(angle >= (360 - 45 - 60) - fieldOfListen && angle < (360 - 45 - 60) + fieldOfListen))
                        continue;

                    double chanceMod = 1.0;

                    //Chance to detect player decreases after 125 coordinates!
                    if (distanceToPlayer > 125)
                        chanceMod = 1f - (distanceToPlayer - 125.0) / (detectRadius - 125.0);

                    double chanceToUncover = 0.1 + (npc.Level - stealthLevel) * 0.01 * chanceMod;

                    if (Util.Chance(chanceToUncover))
                    {
                        if (canSeePlayer)
                            player.Out.SendLosCheckRequest(player, npc, this);
                        else
                            npc.TurnTo(player, 10000);
                    }
                }

                return Interval;
            }

            public void HandleLosCheckResponse(GamePlayer player, LosCheckResponse response, ushort targetId)
            {
                GameObject target = Owner.CurrentRegion.GetObject(targetId);

                if (target == null || !player.IsStealthed)
                    return;

                if (response is LosCheckResponse.True)
                {
                    player.Out.SendMessage($"{target.GetName(0, true)} uncovers you!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.Stealth(false);
                }
            }
        }

        public virtual bool CanDetect(GameObject enemy)
        {
            if (!enemy.IsStealthed || Client.Account.PrivLevel > 1)
                return true;

            if (!IsAlive)
                return false;

            switch (enemy.GameObjectType)
            {
                case eGameObjectType.PLAYER:
                {
                    GamePlayer enemyPlayer = enemy as GamePlayer;

                    // Why is this still using the old effect list and vanish effect?
                    if (enemyPlayer.EffectList.GetOfType<VanishEffect>() != null || enemyPlayer.Client.Account.PrivLevel > 1)
                        return false;

                    // This ignores the hard cap.
                    if (effectListComponent.ContainsEffectForEffectType(eEffect.TrueSight))
                        return true;

                    /*
                     * http://www.critshot.com/forums/showthread.php?threadid=3142
                     * The person doing the looking has a chance to find them based on their level, minus the stealthed person's stealth spec.
                     *
                     * -Normal detection range = (enemy lvl  your stealth spec) * 20 + 125
                     * -Detect Hidden Range = (enemy lvl  your stealth spec) * 50 + 250
                     * -See Hidden range = 2700 - (38 * your stealth spec)
                     */

                    int enemyStealthLevel = Math.Min(50, Math.Max(0, enemyPlayer.GetModifiedSpecLevel(Specs.Stealth)));
                     int levelDiff = Math.Max(0, LevelToUse - enemyStealthLevel);
                     int range = 0;

                    // Detect Hidden works only if the enemy doesn't have it or camouflage or vanish.
                    // According to https://disorder.dk/daoc/stealth/, it's possible that the range per level difference is supposed to be 50 even when Detect Hidden is cancelled out.
                    if (HasAbility(Abilities.DetectHidden) &&
                        !enemyPlayer.HasAbility(Abilities.DetectHidden) &&
                        !enemyPlayer.effectListComponent.ContainsEffectForEffectType(eEffect.Camouflage) &&
                        !enemyPlayer.effectListComponent.ContainsEffectForEffectType(eEffect.Vanish))
                    {
                        range = levelDiff * 50 + 250;
                    }
                    else
                        range = levelDiff * 20 + 125;

                    // See Hidden only works against non assassin classes, if they don't have Camouflage enabled.
                    if (HasAbility(typeof(AtlasOF_SeeHidden)) &&
                        !enemyPlayer.CharacterClass.IsAssassin &&
                        !enemyPlayer.effectListComponent.ContainsEffectForEffectType(eEffect.Camouflage))
                    {
                        // https://forums.freddyshouse.com/threads/scouts-and-stealth.139740/
                        range = Math.Max(range, 2700 - 36 * enemyStealthLevel);
                    }

                    // Mastery of Stealth
                    // Disabled. This is NF MoS. OF Version does not add range, only movement speed.
                    /*RAPropertyEnhancer mos = GetAbility<MasteryOfStealthAbility>();
                    if (mos != null && !enemyHasCamouflage)
                    {
                        if (!HasAbility(Abilities.DetectHidden) || !enemy.HasAbility(Abilities.DetectHidden))
                            range += mos.GetAmountForLevel(CalculateSkillLevel(mos));
                    }*/

                    range += BaseBuffBonusCategory[eProperty.Skill_Stealth];

                    // //Buff (Stealth Detection)
                    // //Increases the target's ability to detect stealthed players and monsters.
                    // GameSpellEffect iVampiirEffect = SpellHandler.FindEffectOnTarget((GameLiving)this, "VampiirStealthDetection");
                    // if (iVampiirEffect != null)
                    //     range += (int)iVampiirEffect.Spell.Value;
                             //
                    // //Infill Only - Greater Chance to Detect Stealthed Enemies for 1 minute
                    // //after executing a klling blow on a realm opponent.
                    // GameSpellEffect HeightenedAwareness = SpellHandler.FindEffectOnTarget((GameLiving)this, "HeightenedAwareness");
                    // if (HeightenedAwareness != null)
                    //     range += (int)HeightenedAwareness.Spell.Value;
                    //
                    // //Nightshade Only - Greater chance of remaining hidden while stealthed for 1 minute
                    // //after executing a killing blow on a realm opponent.
                    // GameSpellEffect SubtleKills = SpellHandler.FindEffectOnTarget((GameLiving)enemy, "SubtleKills");
                    // if (SubtleKills != null)
                    // {
                    //     range -= (int)SubtleKills.Spell.Value;
                    //     if (range < 0) range = 0;
                    // }
                    //
                    // // Apply Blanket of camouflage effect
                    // GameSpellEffect iSpymasterEffect1 = SpellHandler.FindEffectOnTarget((GameLiving)enemy, "BlanketOfCamouflage");
                    // if (iSpymasterEffect1 != null)
                    // {
                    //     range -= (int)iSpymasterEffect1.Spell.Value;
                    //     if (range < 0) range = 0;
                    // }
                    //
                    // // Apply Lookout effect
                    // GameSpellEffect iSpymasterEffect2 = SpellHandler.FindEffectOnTarget((GameLiving)this, "Loockout");
                    // if (iSpymasterEffect2 != null)
                    //     range += (int)iSpymasterEffect2.Spell.Value;
                    //
                    // // Apply Prescience node effect
                    // GameSpellEffect iConvokerEffect = SpellHandler.FindEffectOnTarget((GameLiving)enemy, "Prescience");
                    // if (iConvokerEffect != null)
                    //     range += (int)iConvokerEffect.Spell.Value;

                    // Contender system: Add stealth detection bonus if observer/target are in a hunting pair
                    // This prevents stealthers from avoiding combat indefinitely
                    range += ContenderStealth.GetStealthDetectionBonus(this, enemyPlayer);

                    // Stealth Lore only helps players who cannot stealth themselves.
                    if (!HasSpecialization(Specs.Stealth) && effectListComponent.ContainsEffectForEffectType(eEffect.StealthLore))
                        range = Math.Max(range, StealthLoreECSEffect.GetDetectionRange(this));

                    // Hard cap.
                    if (range > 1900)
                        range = 1900;

                    return IsWithinRadius(enemy, range);
                }
                case eGameObjectType.NPC:
                {
                    // Custom feature to make stealthed NPCs actually invisible.
                    // Currently disabled.
                    return true;
                    int detectionRange = Math.Clamp(1500 + (Level - enemy.Level) * 50, 500, 3000);
                    return IsWithinRadius(enemy, detectionRange);
                }
                default:
                    return true;
            }
        }

        #endregion

        #region Task

        /// <summary>
        /// Holding tasks of player
        /// </summary>
        AbstractTask m_task = null;

        /// <summary>
        /// Gets the tasklist of this player
        /// </summary>
        public AbstractTask GameTask
        {
            get { return m_task; }
            set { m_task = value; }
        }

        #endregion

        #region Mission

        private AbstractMission m_mission = null;

        /// <summary>
        /// Gets the personal mission
        /// </summary>
        public AbstractMission Mission
        {
            get { return m_mission; }
            set
            {
                m_mission = value;
                this.Out.SendQuestListUpdate();
                if (value != null) Out.SendMessage(m_mission.Description, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        #endregion

        #region Quest

        /// <summary>
        /// In-memory cache of all mob names this character has killed (loaded from database on login)
        /// Uses HashSet for O(1) lookup performance
        /// </summary>
        private HashSet<string> m_firstTimeMobKills = new HashSet<string>();

        /// <summary>
        /// Lock for thread-safe access to mob kill tracking
        /// </summary>
        private readonly object m_mobKillLock = new object();

        private DbCharacterXTaskProgress m_mobTypeTaskProgress = null;
        private bool m_mobTypeTaskProgressDirty;
        private Lock m_mobTypeTaskProgressLock = new Lock();
        public Lock MobTypeTaskProgressLock => LazyInitializer.EnsureInitialized(ref m_mobTypeTaskProgressLock);
        public DbCharacterXTaskProgress MobTypeTaskProgress
        {
            get
            {
                return m_mobTypeTaskProgress;
            }
            set
            {
                m_mobTypeTaskProgress = value;
            }
        }
        public List<TaskCurrentTypeProgressItem> MobTypeTaskProgressItems
        {
            get;
            set;
        }

        public void MarkMobTypeTaskProgressDirty()
        {
            lock (MobTypeTaskProgressLock)
            {
                m_mobTypeTaskProgressDirty = true;
            }
        }

        public List<TaskCurrentTypeProgressItem> GetMobTypeTaskProgressSnapshot()
        {
            lock (MobTypeTaskProgressLock)
            {
                return new List<TaskCurrentTypeProgressItem>(MobTypeTaskProgressItems);
            }
        }
        /// <summary>
        /// Check if this player has killed a mob with the given name before
        /// Thread-safe with O(1) lookup performance
        /// </summary>
        /// <param name="name">The exact name of the mob</param>
        /// <returns>True if the player has killed this mob before, false otherwise</returns>
        public bool HasPlayerKilledMob(string name)
        {
            lock (m_mobKillLock)
            {
                return m_firstTimeMobKills.Contains(name);
            }
        }

        public HashSet<string> GetPlayerKilledMobNamesSnapshot()
        {
            lock (m_mobKillLock)
            {
                return new HashSet<string>(m_firstTimeMobKills);
            }
        }

        /// <summary>
        /// Record that this player has killed a mob with the given name.
        /// Persists to Redis and keeps the local cache hot for gameplay lookups.
        /// </summary>
        /// <param name="name">The exact name of the mob</param>
        public void AddPlayerKilledMob(string name)
        {
            bool added = false;

            lock (m_mobKillLock)
            {
                // Add to in-memory cache
                if (m_firstTimeMobKills.Add(name))
                    added = true;
            }

            if (added)
                SaveFirstTimeMobKillToRedis(name);
        }

        private void SaveFirstTimeMobKillToRedis(string name)
        {
            try
            {
                RedisManager.AddToListUniqueFront(GetFirstTimeMobKillsRedisKey(), name, fireAndForget: true);
            }
            catch (Exception ex)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Failed to save First Kill mob kill '{name}' for player {Name} to Redis.", ex);
            }
        }

        private string GetFirstTimeMobKillsRedisKey()
        {
            return $"FIRST_MOB_KILLS_{InternalID}";
        }

        internal static void DeleteFirstTimeMobKills(string characterId)
        {
            if (!string.IsNullOrEmpty(characterId))
                RedisManager.DeleteList($"FIRST_MOB_KILLS_{characterId}");
        }

        /// <summary>
        /// Get the player ID used for quests.  Usually InternalID, provided for customization
        /// </summary>
        public virtual string QuestPlayerID
        {
            get { return InternalID; }
        }

        private readonly Dictionary<AbstractQuest, byte> _questList = new(); // Value is the index to send to clients.
        private readonly Dictionary<int, PlayerRewardQuestProgress> _activeRewardQuestsById = new();
        private readonly Dictionary<string, PlayerRewardQuestProgress> _activeRewardQuestsByIdentity = new(StringComparer.Ordinal);
        private readonly Dictionary<string, AbstractQuest> _activeQuestsByInstanceIdentity = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Type, AbstractQuest> _activeQuestsByType = new();
        private readonly Lock _questListLock = new();
        private List<AbstractQuest> _questListFinished = new();
        private readonly Dictionary<int, List<PlayerRewardQuestProgress>> _finishedRewardQuestsById = new();
        private readonly Dictionary<string, List<PlayerRewardQuestProgress>> _finishedRewardQuestsByIdentity = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<PlayerRewardQuestProgress>> _finishedRewardQuestsByDailyCategory = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<PlayerRewardQuestProgress>> _finishedRewardQuestsByName = new(StringComparer.OrdinalIgnoreCase);
        private readonly Lock _questListFinishedLock = new();
        public ECSGameTimer QuestActionTimer;

        // The copy QuestList hands out, made once per change to the list instead of once per read: the kill and
        // trigger paths read it for every event. Set to null under _questListLock whenever _questList changes.
        private Dictionary<AbstractQuest, byte> _questListSnapshot;

        /// <summary>
        /// A snapshot of the active quests. It is shared between callers until the list next changes, so never modify it.
        /// </summary>
        public virtual Dictionary<AbstractQuest, byte> QuestList
        {
            get
            {
                lock (_questListLock)
                {
                    return _questListSnapshot ??= new Dictionary<AbstractQuest, byte>(_questList);
                }
            }
        }

        public List<AbstractQuest> GetActiveQuests()
        {
            lock (_questListLock)
            {
                return _questList.Keys.ToList();
            }
        }

        public List<TQuest> GetActiveQuests<TQuest>() where TQuest : AbstractQuest
        {
            lock (_questListLock)
            {
                return _questList.Keys.OfType<TQuest>().ToList();
            }
        }

        /// <summary>
        /// The first active quest of a type (that matches), read without copying the quest list:
        /// services that look through every online player use this.
        /// </summary>
        public TQuest FindActiveQuest<TQuest>(Func<TQuest, bool> match = null) where TQuest : AbstractQuest
        {
            lock (_questListLock)
            {
                foreach (AbstractQuest quest in _questList.Keys)
                {
                    if (quest is TQuest typed && (match == null || match(typed)))
                        return typed;
                }
            }

            return null;
        }

        public bool TryGetQuestIndex(AbstractQuest quest, out byte index)
        {
            lock (_questListLock)
            {
                return _questList.TryGetValue(quest, out index);
            }
        }

        public AbstractQuest GetQuestByIndex(int index)
        {
            lock (_questListLock)
            {
                foreach (KeyValuePair<AbstractQuest, byte> entry in _questList)
                {
                    if (entry.Value == index)
                        return entry.Key;
                }
            }

            return null;
        }

        public bool IsQuestActive(AbstractQuest quest)
        {
            lock (_questListLock)
            {
                return _questList.ContainsKey(quest);
            }
        }

        public bool NeedsQuestListRefreshAfterRemove(byte visibleQuestCount)
        {
            lock (_questListLock)
            {
                if (_questList.Count > visibleQuestCount)
                    return true;

                foreach (byte questIndex in _questList.Values)
                {
                    if (questIndex >= visibleQuestCount)
                        return true;
                }
            }

            return false;
        }

        internal PlayerRewardQuestProgress FindRewardQuestProgress(int id, bool finished)
        {
            if (finished)
            {
                lock (_questListFinishedLock)
                    return _finishedRewardQuestsById.TryGetValue(id, out var quests) && quests.Count > 0 ? quests[0] : null;
            }
            lock (_questListLock)
                return _activeRewardQuestsById.TryGetValue(id, out var quest) ? quest : null;
        }

        public bool IsDoingDataQuest(int id)
        {
            lock (_questListLock)
            {
                return _activeRewardQuestsById.ContainsKey(id);
            }
        }

        public bool IsDoingDataQuest(int id, int step)
        {
            lock (_questListLock)
            {
                return _activeRewardQuestsById.TryGetValue(id, out PlayerRewardQuestProgress progress) && progress.Step == step;
            }
        }

        /// <summary>
        /// True when any goal of an active reward quest has a trigger for <paramref name="action"/>.
        /// Walks the live list under its lock instead of copying it, for actions that fire per hit.
        /// </summary>
        public bool HasQuestGoalTriggerFor(EPlayerAction action)
        {
            lock (_questListLock)
            {
                foreach (AbstractQuest activeQuest in _questList.Keys)
                {
                    if (activeQuest is PlayerRewardQuestProgress quest && quest.HasGoalTriggerFor(action))
                        return true;
                }
            }

            return false;
        }

        public bool HasQuestToFinishAt(GameNPC npc)
        {
            lock (_questListLock)
            {
                foreach (AbstractQuest activeQuest in _questList.Keys)
                {
                    if (activeQuest is not PlayerRewardQuestProgress quest || quest.CurrentGoal == null || quest is AreaQuest)
                        continue;

                    if (quest.CheckGoalsCompleted() && quest.FinisherInternalIDs.Contains(npc.InternalID))
                        return true;

                    List<DQRQuestGoal> goals = quest.Goals;
                    if (goals.Count == 0)
                        continue;

                    int currentGoalId = quest.CurrentGoal.ID;
                    int matchingGoalCount = 0;
                    DQRQuestGoal lastGoal = goals[0];
                    for (int i = 0; i < goals.Count; i++)
                    {
                        DQRQuestGoal goal = goals[i];
                        // OrderBy is stable, so the later list entry wins equal indexes.
                        if (goal.GoalIndex >= lastGoal.GoalIndex)
                            lastGoal = goal;

                        if (goal.ID == currentGoalId)
                            matchingGoalCount++;
                    }

                    // FindIndex in the sorted list can be last only if this ID occurs once.
                    if (matchingGoalCount == 1 && lastGoal.ID == currentGoalId && quest.CanFinishQuestAtNPC(npc, this))
                        return true;
                }
            }

            return false;
        }

        public bool CommandActiveQuests(AbstractQuest.eQuestCommand command, AbstractArea area = null)
        {
            bool handled = false;
            AbstractQuest[] snapshot = RentActiveQuestSnapshot(out int count);

            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (snapshot[i].Command(this, command, area))
                        handled = true;
                }
            }
            finally
            {
                ReturnActiveQuestSnapshot(snapshot);
            }

            return handled;
        }

        public void SendQuestListUpdate(byte indexOffset, int visibleQuestCount, Action<AbstractQuest, byte> sendQuestPacket)
        {
            lock (_questListLock)
            {
                int lastIndex = visibleQuestCount + indexOffset;
                Span<bool> sentIndexes = stackalloc bool[visibleQuestCount];

                foreach (KeyValuePair<AbstractQuest, byte> entry in _questList)
                {
                    int adjustedQuestIndex = entry.Value + indexOffset;

                    if (adjustedQuestIndex < lastIndex)
                    {
                        sendQuestPacket(entry.Key, (byte) adjustedQuestIndex);
                        sentIndexes[adjustedQuestIndex - indexOffset] = true;
                    }
                }

                for (int questIndex = indexOffset; questIndex < lastIndex; questIndex++)
                {
                    int sentIndex = questIndex - indexOffset;

                    if (sentIndexes[sentIndex])
                        continue;

                    AbstractQuest quest = GetFirstQuestAtOrAboveIndexUnsafe(visibleQuestCount);

                    if (quest == null)
                        continue;

                    _questList[quest] = (byte) sentIndex;
                    _questListSnapshot = null;
                    sendQuestPacket(quest, (byte) questIndex);
                    sentIndexes[sentIndex] = true;
                }

                for (int questIndex = indexOffset; questIndex < lastIndex; questIndex++)
                {
                    if (!sentIndexes[questIndex - indexOffset])
                        sendQuestPacket(null, (byte) questIndex);
                }
            }
        }

        private void ClearActiveQuests()
        {
            lock (_questListLock)
            {
                _questList.Clear();
                _questListSnapshot = null;
                _activeRewardQuestsById.Clear();
                _activeRewardQuestsByIdentity.Clear();
                _activeQuestsByInstanceIdentity.Clear();
                _activeQuestsByType.Clear();
            }
        }

        private void SetActiveQuest(AbstractQuest quest, byte index)
        {
            lock (_questListLock)
            {
                _questList[quest] = index;
                _questListSnapshot = null;
                AddActiveQuestIndexesUnsafe(quest);
            }
        }

        private AbstractQuest IsDoingQuestUnsafe(AbstractQuest quest)
        {
            if (quest is IQuestInstanceIdentity identified && !string.IsNullOrWhiteSpace(identified.QuestInstanceIdentity))
            {
                if (_activeQuestsByInstanceIdentity.TryGetValue(identified.QuestInstanceIdentity, out AbstractQuest activeQuest) && activeQuest.IsDoingQuest())
                    return activeQuest;
            }
            else if (quest is RewardQuestBase rewardQuest)
            {
                string identityCode = PlayerRewardQuestProgress.GetQuestIdentityCode(rewardQuest);
                PlayerRewardQuestProgress progress;

                if ((!string.IsNullOrEmpty(identityCode)
                        ? _activeRewardQuestsByIdentity.TryGetValue(identityCode, out progress)
                        : _activeRewardQuestsById.TryGetValue(rewardQuest.ID, out progress))
                    && progress.IsDoingQuest())
                    return progress;
            }
            else if (_activeQuestsByType.TryGetValue(quest.GetType(), out AbstractQuest activeQuest) && activeQuest.IsDoingQuest())
                return activeQuest;

            return null;
        }

        private AbstractQuest GetFirstQuestAtOrAboveIndexUnsafe(int index)
        {
            foreach (KeyValuePair<AbstractQuest, byte> entry in _questList)
            {
                if (entry.Value >= index)
                    return entry.Key;
            }

            return null;
        }

        private void AddActiveQuestIndexesUnsafe(AbstractQuest quest)
        {
            if (quest is IQuestInstanceIdentity identified && !string.IsNullOrWhiteSpace(identified.QuestInstanceIdentity))
                _activeQuestsByInstanceIdentity[identified.QuestInstanceIdentity] = quest;
            else if (quest is PlayerRewardQuestProgress rewardQuest)
            {
                _activeRewardQuestsById[rewardQuest.ID] = rewardQuest;
                string identityCode = PlayerRewardQuestProgress.GetQuestIdentityCode(rewardQuest);

                if (!string.IsNullOrEmpty(identityCode))
                    _activeRewardQuestsByIdentity[identityCode] = rewardQuest;
            }
            else
                _activeQuestsByType[quest.GetType()] = quest;
        }

        private void RemoveActiveQuestIndexesUnsafe(AbstractQuest quest)
        {
            if (quest is IQuestInstanceIdentity identified && !string.IsNullOrWhiteSpace(identified.QuestInstanceIdentity))
            {
                if (_activeQuestsByInstanceIdentity.TryGetValue(identified.QuestInstanceIdentity, out AbstractQuest activeQuest) && ReferenceEquals(activeQuest, quest))
                    _activeQuestsByInstanceIdentity.Remove(identified.QuestInstanceIdentity);
            }
            else if (quest is PlayerRewardQuestProgress rewardQuest)
            {
                if (_activeRewardQuestsById.TryGetValue(rewardQuest.ID, out PlayerRewardQuestProgress progressById) && ReferenceEquals(progressById, rewardQuest))
                    _activeRewardQuestsById.Remove(rewardQuest.ID);

                string identityCode = PlayerRewardQuestProgress.GetQuestIdentityCode(rewardQuest);

                if (!string.IsNullOrEmpty(identityCode)
                    && _activeRewardQuestsByIdentity.TryGetValue(identityCode, out PlayerRewardQuestProgress progressByIdentity)
                    && ReferenceEquals(progressByIdentity, rewardQuest))
                    _activeRewardQuestsByIdentity.Remove(identityCode);
            }
            else
            {
                Type questType = quest.GetType();

                if (_activeQuestsByType.TryGetValue(questType, out AbstractQuest activeQuest) && ReferenceEquals(activeQuest, quest))
                    _activeQuestsByType.Remove(questType);
            }
        }

        private AbstractQuest[] RentActiveQuestSnapshot(out int count)
        {
            lock (_questListLock)
            {
                count = _questList.Count;

                if (count == 0)
                    return null;

                AbstractQuest[] snapshot = ArrayPool<AbstractQuest>.Shared.Rent(count);
                int index = 0;

                foreach (AbstractQuest quest in _questList.Keys)
                    snapshot[index++] = quest;

                return snapshot;
            }
        }

        private static void ReturnActiveQuestSnapshot(AbstractQuest[] snapshot)
        {
            if (snapshot == null)
                return;

            Array.Clear(snapshot, 0, snapshot.Length);
            ArrayPool<AbstractQuest>.Shared.Return(snapshot);
        }

        private void SaveActiveQuestParameters()
        {
            AbstractQuest[] snapshot = RentActiveQuestSnapshot(out int count);

            try
            {
                for (int i = 0; i < count; i++)
                {
                    AbstractQuest quest = snapshot[i];

                    if (quest is Quests.DailyQuest dq)
                        dq.SaveQuestParameters();

                    if (quest is Quests.WeeklyQuest wq)
                        wq.SaveQuestParameters();

                    if (quest is Quests.MonthlyQuest mq)
                        mq.SaveQuestParameters();

                    if (quest is Quests.AtlasQuest aq)
                        aq.SaveQuestParameters();

                    if (quest is PlayerRewardQuestProgress rewardQuest)
                        rewardQuest.SaveIntoDatabase();
                }
            }
            finally
            {
                ReturnActiveQuestSnapshot(snapshot);
            }
        }

        private bool TryGetNextQuestIndexUnsafe(out byte index)
        {
            Span<bool> usedIndexes = stackalloc bool[byte.MaxValue + 1];

            foreach (byte questIndex in _questList.Values)
                usedIndexes[questIndex] = true;

            for (int i = byte.MinValue; i <= byte.MaxValue; i++)
            {
                if (!usedIndexes[i])
                {
                    index = (byte) i;
                    return true;
                }
            }

            index = 0;
            return false;
        }

        /// <summary>
        /// List of login rewards to be processed when the player enters the world
        /// </summary>
        private List<DbCharacterLoginReward> _loginRewards = new();
        private readonly Lock _loginRewardsLock = new();

        public List<AbstractQuest> GetFinishedQuests()
        {
            lock (_questListFinishedLock)
            {
                return _questListFinished.ToList();
            }
        }

        /// <summary>
        /// Checks if a player has done a specific quest type
        /// This is used for scripted quests
        /// </summary>
        /// <param name="questType">The quest type</param>
        /// <returns>the number of times the player did this quest</returns>
        public int HasFinishedQuest(Type questType)
        {
            int counter = 0;

            lock (_questListFinishedLock)
            {
                foreach (AbstractQuest quest in _questListFinished)
                {
                    if (quest.GetType().Equals(questType))
                        counter++;
                    
                }
            }

            return counter;
        }

        public bool HasFinishedQuest(AbstractQuest quest)
        {
            lock (_questListFinishedLock)
            {
                return _questListFinished.Contains(quest);
            }
        }

        /// <summary>
        /// Add a quest to the players finished list
        /// </summary>
        /// <param name="quest"></param>
        public void AddFinishedQuest(AbstractQuest quest)
        {
            lock (_questListFinishedLock)
            {
                _questListFinished.Add(quest);
                AddFinishedRewardQuestIndexesUnsafe(quest);
            }
        }

        public void RemoveFinishedQuest(AbstractQuest quest)
        {
            lock (_questListFinishedLock)
            {
                if (_questListFinished.Remove(quest))
                    RemoveFinishedRewardQuestIndexesUnsafe(quest);
            }
        }

        public void RemoveFinishedQuests(Func<AbstractQuest, bool> match)
        {
            lock (_questListFinishedLock)
            {
                for (int i = _questListFinished.Count - 1; i >= 0; i--)
                {
                    AbstractQuest quest = _questListFinished[i];

                    if (match(quest))
                    {
                        _questListFinished.SwapRemoveAt(i);
                        RemoveFinishedRewardQuestIndexesUnsafe(quest);
                        quest.DeleteFromDatabase();
                    }
                }
            }
        }

        public void RemoveFinishedQuests<T>(Func<AbstractQuest, T, bool> match, T state)
        {
            lock (_questListFinishedLock)
            {
                for (int i = _questListFinished.Count - 1; i >= 0; i--)
                {
                    AbstractQuest quest = _questListFinished[i];

                    if (match(quest, state))
                    {
                        _questListFinished.SwapRemoveAt(i);
                        RemoveFinishedRewardQuestIndexesUnsafe(quest);
                        quest.DeleteFromDatabase();
                    }
                }
            }
        }

        /// <summary>
        /// Remove credit for this type of encounter.
        /// Used for scripted quests
        /// </summary>
        /// <param name="questType"></param>
        /// <returns></returns>
        public bool RemoveEncounterCredit(Type questType)
        {
            if (questType == null)
                return false;

            lock (_questListFinishedLock)
            {
                for (int i = _questListFinished.Count - 1; i >= 0; i--)
                {
                    AbstractQuest quest = _questListFinished[i];

                    if (quest.GetType().Equals(questType) && quest.Step == -1)
                    {
                        _questListFinished.SwapRemoveAt(i);
                        RemoveFinishedRewardQuestIndexesUnsafe(quest);
                        quest.DeleteFromDatabase();
                        return true;
                    }
                }
            }

            return false;
        }

        internal bool HasFinishedRewardQuestAtLimit(RewardQuestBase quest, int maxQuestCount)
        {
            if (quest == null)
                return false;

            lock (_questListFinishedLock)
            {
                string identityCode = PlayerRewardQuestProgress.GetQuestIdentityCode(quest);
                List<PlayerRewardQuestProgress> finishedQuests;

                if (!string.IsNullOrEmpty(identityCode))
                {
                    if (!_finishedRewardQuestsByIdentity.TryGetValue(identityCode, out finishedQuests))
                        return false;
                }
                else if (!_finishedRewardQuestsById.TryGetValue(quest.ID, out finishedQuests))
                {
                    return false;
                }

                foreach (PlayerRewardQuestProgress finishedQuest in finishedQuests)
                {
                    if (finishedQuest.IsDoingQuest() || finishedQuest.Count >= maxQuestCount)
                        return true;
                }

                return false;
            }
        }

        /// <summary>
        /// True when every name has a finished reward quest of that name, compared case-insensitively.
        /// Used for quest dependencies, which are authored as quest names.
        /// </summary>
        internal bool HasFinishedRewardQuestsNamed(string[] questNames)
        {
            lock (_questListFinishedLock)
            {
                foreach (string questName in questNames)
                {
                    if (!_finishedRewardQuestsByName.ContainsKey(questName))
                        return false;
                }

                return true;
            }
        }

        internal bool HasFinishedRewardQuest(int questId)
        {
            lock (_questListFinishedLock)
            {
                return _finishedRewardQuestsById.ContainsKey(questId);
            }
        }

        /// <summary>
        /// True when this character is currently carrying a quest from the given daily rotation
        /// category. A category holds one quest at a time, so the newly rotated-in quest is only
        /// offered once the carried one is dropped or turned in.
        /// </summary>
        internal bool IsDoingDailyRotationQuest(string category)
        {
            if (string.IsNullOrEmpty(category))
                return false;

            lock (_questListLock)
            {
                foreach (AbstractQuest quest in _questList.Keys)
                {
                    if (quest is PlayerRewardQuestProgress { IsDailyRotationQuest: true } rewardQuest
                        && string.Equals(rewardQuest.Category, category, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// How many quests belonging to the given daily rotation category this character completed
        /// inside the window starting at <paramref name="windowStartUtc"/>. Every quest in a category
        /// draws on the same allowance, whichever of them the player happened to be carrying, and a
        /// player holding Double Dailies may spend that allowance twice.
        /// </summary>
        internal int GetDailyRotationCompletionCount(string category, DateTime windowStartUtc)
        {
            if (string.IsNullOrEmpty(category))
                return 0;

            lock (_questListFinishedLock)
            {
                if (!_finishedRewardQuestsByDailyCategory.TryGetValue(category, out List<PlayerRewardQuestProgress> finishedQuests))
                    return 0;

                int completions = 0;

                foreach (PlayerRewardQuestProgress finishedQuest in finishedQuests)
                    completions += DailyQuestRotationManager.GetWindowCompletions(finishedQuest.CharDataQuest, windowStartUtc);

                return completions;
            }
        }

        private void AddFinishedRewardQuestIndexesUnsafe(AbstractQuest quest)
        {
            if (quest is not PlayerRewardQuestProgress rewardQuest)
                return;

            AddFinishedRewardQuestIndexEntry(_finishedRewardQuestsById, rewardQuest.ID, rewardQuest);

            string identityCode = PlayerRewardQuestProgress.GetQuestIdentityCode(rewardQuest);
            if (!string.IsNullOrEmpty(identityCode))
                AddFinishedRewardQuestIndexEntry(_finishedRewardQuestsByIdentity, identityCode, rewardQuest);

            if (rewardQuest.IsDailyRotationQuest && !string.IsNullOrEmpty(rewardQuest.Category))
                AddFinishedRewardQuestIndexEntry(_finishedRewardQuestsByDailyCategory, rewardQuest.Category, rewardQuest);

            if (!string.IsNullOrEmpty(rewardQuest.Name))
                AddFinishedRewardQuestIndexEntry(_finishedRewardQuestsByName, rewardQuest.Name, rewardQuest);
        }

        private void RemoveFinishedRewardQuestIndexesUnsafe(AbstractQuest quest)
        {
            if (quest is not PlayerRewardQuestProgress rewardQuest)
                return;

            RemoveFinishedRewardQuestIndexEntry(_finishedRewardQuestsById, rewardQuest.ID, rewardQuest);

            string identityCode = PlayerRewardQuestProgress.GetQuestIdentityCode(rewardQuest);
            if (!string.IsNullOrEmpty(identityCode))
                RemoveFinishedRewardQuestIndexEntry(_finishedRewardQuestsByIdentity, identityCode, rewardQuest);

            if (rewardQuest.IsDailyRotationQuest && !string.IsNullOrEmpty(rewardQuest.Category))
                RemoveFinishedRewardQuestIndexEntry(_finishedRewardQuestsByDailyCategory, rewardQuest.Category, rewardQuest);

            if (!string.IsNullOrEmpty(rewardQuest.Name))
                RemoveFinishedRewardQuestIndexEntry(_finishedRewardQuestsByName, rewardQuest.Name, rewardQuest);
        }

        private static void AddFinishedRewardQuestIndexEntry<TKey>(
            Dictionary<TKey, List<PlayerRewardQuestProgress>> index,
            TKey key,
            PlayerRewardQuestProgress quest) where TKey : notnull
        {
            if (!index.TryGetValue(key, out List<PlayerRewardQuestProgress> quests))
            {
                quests = new List<PlayerRewardQuestProgress>(1);
                index[key] = quests;
            }

            quests.Add(quest);
        }

        private static void RemoveFinishedRewardQuestIndexEntry<TKey>(
            Dictionary<TKey, List<PlayerRewardQuestProgress>> index,
            TKey key,
            PlayerRewardQuestProgress quest) where TKey : notnull
        {
            if (!index.TryGetValue(key, out List<PlayerRewardQuestProgress> quests))
                return;

            quests.Remove(quest);
            if (quests.Count == 0)
                index.Remove(key);
        }

        public bool RemoveQuest(AbstractQuest quest, bool notifyPlayer)
        {
            if (quest == null)
                return false;

            bool removed;
            byte index;

            lock (_questListLock)
            {
                removed = _questList.Remove(quest, out index);
                _questListSnapshot = null;

                if (removed)
                    RemoveActiveQuestIndexesUnsafe(quest);
            }

            if (!removed)
                return false;

            if (notifyPlayer)
            {
                if (quest is PlayerRewardQuestProgress)
                    Out.SendQuestListUpdate();
                else
                    Out.SendQuestRemove(index);
            }

            return true;
        }

        /// <summary>
        /// Adds a quest to the players questlist
        /// Can be used by both scripted quests and data quests
        /// </summary>
        /// <param name="quest">The quest to add</param>
        /// <returns>true if added, false if player is already doing the quest!</returns>
        public virtual bool AddQuest(AbstractQuest quest)
        {
            if (quest == null)
                return false;

            bool added;

            lock (_questListLock)
            {
                if (IsDoingQuestUnsafe(quest) != null)
                    return false;

                if (!TryGetNextQuestIndexUnsafe(out byte index))
                    return false;

                log.Info($"Attempting to refresh quest goals");
                if (quest is PlayerRewardQuestProgress dq && dq.Goals.Count > 0 && dq.Goals.Any(a => !a.IsActive))
                {
                    dq.RefreshActiveGoals();
                    log.Info($"Refreshed active goals for quest");
                }

                added = _questList.TryAdd(quest, index);
                _questListSnapshot = null;

                if (added)
                    AddActiveQuestIndexesUnsafe(quest);
            }

            if (!added)
                return false;

            quest.OnQuestAssigned(this);
            Out.SendQuestUpdate(quest);
            return true;
        }

        /// <summary>
        /// Checks if this player is currently doing the specified quest
        /// Can be used by scripted and data quests
        /// </summary>
        /// <returns>the quest if player is doing the quest or null if not</returns>
        public AbstractQuest IsDoingQuest(AbstractQuest quest)
        {
            lock (_questListLock)
            {
                return IsDoingQuestUnsafe(quest);
            }
        }

        /// <summary>
        /// Checks if this player is currently doing the specified quest type
        /// This is used for scripted quests
        /// </summary>
        /// <param name="questType">The quest type</param>
        /// <returns>the quest if player is doing the quest or null if not</returns>
        public AbstractQuest IsDoingQuest(Type questType)
        {
            lock (_questListLock)
            {
                _activeQuestsByType.TryGetValue(questType, out AbstractQuest quest);
                return quest;
            }
        }

        #endregion

        #region Notify
        public override void Notify(DOLEvent e, object sender, EventArgs args)
        {
            CharacterClass.Notify(e, sender, args);
            base.Notify(e, sender, args);

            //If its an autocomplete quest, auto give them the quest when theyre chosing a reward
            if (e == GamePlayerEvent.QuestRewardChosen)
            {
                /*
                QuestRewardChosenEventArgs qargs = args as QuestRewardChosenEventArgs;
                foreach (PlayerRewardQuestProgress quest in GameObject.DataQuestCache)
                {
                    if (quest.Autocomplete && (quest.ID + PlayerRewardQuestProgress.REWARD_QUEST_CLIENT_OFFSET) == qargs.QuestID && qargs.CountChosen > 0)
                    {

                        DbCharacterXRewardQuest charQuest = PlayerRewardQuestProgress.GetCharacterQuest(this, quest.ID, true);
                        List<DBRewardQuestStep> steps = GameObject.DQRewardStepsCache.Where(a => a.QuestID == quest.ID).ToList();
                        dq.Step = 1;
                        this.AddQuest(dq);
                
                        //this.Out.SendSoundEffect(7, 0, 0, 0, 0, 0);
                        //this.Out.SendMessage("You have acquired the quest: " + dq.Name, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
           
                    }
                }*/
            }

            AbstractQuest[] activeQuests = RentActiveQuestSnapshot(out int activeQuestCount);

            try
            {
                for (int i = 0; i < activeQuestCount; i++)
                {
                    // player forwards every single notify message to all active quests
                    activeQuests[i].Notify(e, sender, args);
                }
            }
            finally
            {
                ReturnActiveQuestSnapshot(activeQuests);
            }

            if (GameTask != null)
                GameTask.Notify(e, sender, args);

            if (Mission != null)
                Mission.Notify(e, sender, args);

            if (Group != null && Group.Mission != null)
                Group.Mission.Notify(e, sender, args);

            //Realm mission will be handled on the capture event args
        }

        public override void Notify(DOLEvent e, object sender)
        {
            Notify(e, sender, null);
        }

        public override void Notify(DOLEvent e)
        {
            Notify(e, null, null);
        }

        public override void Notify(DOLEvent e, EventArgs args)
        {
            Notify(e, null, args);
        }
        #endregion

        #region Crafting

        public readonly Lock _craftingLock = new();

        /// <summary>
        /// Store all player crafting skill and their value (eCraftingSkill => Value)
        /// </summary>
        protected Dictionary<eCraftingSkill, int> m_craftingSkills = new Dictionary<eCraftingSkill, int>();

        /// <summary>
        /// Store the player primary crafting skill
        /// </summary>
        protected eCraftingSkill m_craftingPrimarySkill = 0;

        private static readonly TimeSpan PrimaryCraftingSkillChangeCooldown = TimeSpan.FromHours(24);

        /// <summary>
        /// Get all player crafting skill and their value
        /// </summary>
        public Dictionary<eCraftingSkill, int> CraftingSkills
        {
            get { return m_craftingSkills; }
        }

        /// <summary>
        /// Store the player primary crafting skill
        /// </summary>
        public eCraftingSkill CraftingPrimarySkill
        {
            get => m_craftingPrimarySkill;
            private set => m_craftingPrimarySkill = value;
        }

        private eCraftingSkill GetInitialPrimaryCraftingSkill()
        {
            eCraftingSkill playerPrimarySkill = eCraftingSkill.BasicCrafting;

            if (DBCharacter != null && Enum.IsDefined(typeof(eCraftingSkill), DBCharacter.CraftingPrimarySkill))
                playerPrimarySkill = (eCraftingSkill)DBCharacter.CraftingPrimarySkill;

            if (playerPrimarySkill == eCraftingSkill.NoCrafting)
                playerPrimarySkill = eCraftingSkill.BasicCrafting;

            return playerPrimarySkill;
        }

        private string SerializeCraftingSkills()
        {
            lock (_craftingLock)
            {
                if (m_craftingSkills.Count == 0)
                    return string.Empty;

                StringBuilder builder = new StringBuilder();
                foreach (KeyValuePair<eCraftingSkill, int> craftingSkill in m_craftingSkills.OrderBy(entry => (int)entry.Key))
                {
                    if (builder.Length > 0)
                        builder.Append(';');

                    builder.Append((int)craftingSkill.Key);
                    builder.Append('|');
                    builder.Append(craftingSkill.Value);
                }

                return builder.ToString();
            }
        }

        public virtual bool IsLegendaryCraftingSkill(eCraftingSkill skill)
        {
            if (skill == eCraftingSkill.NoCrafting || skill == eCraftingSkill.BasicCrafting)
                return false;

            return GetCraftingSkillValue(skill) >= 1000;
        }

        public virtual bool HasPrimaryCraftingBenefits(eCraftingSkill skill)
        {
            if (skill == eCraftingSkill.NoCrafting)
                return false;

            return CraftingPrimarySkill == skill;
        }

        public virtual bool CanAccessCraftingOrdersFor(eCraftingSkill skill)
        {
            return skill != eCraftingSkill.NoCrafting && CraftingPrimarySkill == skill;
        }

        public virtual long GetPrimaryCraftingRespecCost(eCraftingSkill requestedSkill)
        {
            eCraftingSkill currentPrimarySkill = CraftingPrimarySkill;
            if (currentPrimarySkill == eCraftingSkill.NoCrafting || currentPrimarySkill == eCraftingSkill.BasicCrafting || currentPrimarySkill == requestedSkill)
                return 0;

            if (IsLegendaryCraftingSkill(currentPrimarySkill))
                return 0;

            int currentSkillValue = Math.Max(0, GetCraftingSkillValue(currentPrimarySkill));
            if (currentSkillValue <= 100)
                return 0;

            return Money.GetMoney(0, 0, currentSkillValue, 0, 0);
        }

        public virtual bool TryChangePrimaryCraftingSkill(eCraftingSkill requestedSkill, out string failureMessage, out long respecCost)
        {
            failureMessage = string.Empty;
            respecCost = 0;

            if (!Enum.IsDefined(typeof(eCraftingSkill), requestedSkill) || requestedSkill == eCraftingSkill.NoCrafting)
            {
                failureMessage = "That tradeskill cannot be selected as your primary tradeskill.";
                return false;
            }

            if (CraftingPrimarySkill == requestedSkill)
            {
                failureMessage = "Your primary crafting skill is already set to " + requestedSkill + ".";
                return false;
            }

            eCraftingSkill currentPrimarySkill = CraftingPrimarySkill;
            bool isSwitchingFromEstablishedPrimary = currentPrimarySkill != eCraftingSkill.NoCrafting && currentPrimarySkill != eCraftingSkill.BasicCrafting;
            bool legendaryPrimarySkill = IsLegendaryCraftingSkill(currentPrimarySkill);

            if (isSwitchingFromEstablishedPrimary && !legendaryPrimarySkill)
            {
                DateTime lastChange = DBCharacter?.LastPrimaryCraftingSkillChange ?? DateTime.MinValue;
                if (lastChange != DateTime.MinValue)
                {
                    TimeSpan remaining = lastChange.Add(PrimaryCraftingSkillChangeCooldown) - DateTime.UtcNow;
                    if (remaining > TimeSpan.Zero)
                    {
                        failureMessage = $"You may only switch your primary crafting skill once every 24 hours. Time remaining: {remaining.Hours:D2}h {remaining.Minutes:D2}m.";
                        return false;
                    }
                }
            }

            respecCost = GetPrimaryCraftingRespecCost(requestedSkill);
            if (respecCost > 0 && GetCurrentMoney() < respecCost)
            {
                failureMessage = "You need " + Money.GetString(respecCost) + " to change your primary crafting skill.";
                return false;
            }

            if (respecCost > 0 && !RemoveMoney(EMoneySink.Respec, "Primary crafting skill", respecCost))
            {
                failureMessage = "Unable to take the respec fee right now. Please try again.";
                return false;
            }

            if (!SetPrimaryCraftingSkill(requestedSkill))
            {
                failureMessage = "Unable to update your primary crafting skill right now.";
                return false;
            }

            if (DBCharacter != null)
            {
                if (isSwitchingFromEstablishedPrimary)
                    DBCharacter.LastPrimaryCraftingSkillChange = DateTime.UtcNow;
                else
                    DBCharacter.LastPrimaryCraftingSkillChange = DateTime.MinValue;

                GameServer.Database.SaveObject(DBCharacter);
            }

            return true;
        }

        public virtual bool SetPrimaryCraftingSkill(eCraftingSkill primaryCraftingSkill, bool sendUpdates = false, bool triggerCraftingAction = false)
        {
            if (!Enum.IsDefined(typeof(eCraftingSkill), primaryCraftingSkill))
                return false;

            CraftingPrimarySkill = primaryCraftingSkill;

            if (DBCharacter != null)
                DBCharacter.CraftingPrimarySkill = (byte)primaryCraftingSkill;

            if (sendUpdates)
            {
                Out.SendUpdatePlayer();
                Out.SendUpdateCraftingSkills();
            }

            if (triggerCraftingAction && this is BTPlayer btPlayer)
                btPlayer.OnDoAction(EPlayerAction.CraftItem, new ChooseCraftingSkillEventArgs(CraftingPrimarySkill));

            return true;
        }

        public virtual void ResetCraftingSkills(bool sendUpdates = false)
        {
            lock (_craftingLock)
            {
                for (int skillId = 1; skillId <= (int)eCraftingSkill._Last; skillId++)
                {
                    eCraftingSkill skill = (eCraftingSkill)skillId;
                    if (CraftingMgr.getSkillbyEnum(skill) != null)
                        m_craftingSkills[skill] = 0;
                }
            }

            SetPrimaryCraftingSkill(eCraftingSkill.BasicCrafting);

            if (DBCharacter != null)
            {
                DBCharacter.LastPrimaryCraftingSkillChange = DateTime.MinValue;
                SaveCraftingSkills();
            }

            if (sendUpdates)
            {
                Out.SendUpdatePlayer();
                Out.SendUpdateCraftingSkills();
            }
        }

        public virtual void InitializeRaceTo50FreshStart()
        {
            if (DBCharacter == null)
                return;

            Copper = 0;
            Silver = 0;
            Gold = 0;
            Platinum = 0;
            Mithril = 0;

            lock (_craftingLock)
            {
                m_craftingSkills = new Dictionary<eCraftingSkill, int>();

                for (int skillId = 1; skillId <= (int)eCraftingSkill._Last; skillId++)
                {
                    eCraftingSkill skill = (eCraftingSkill)skillId;
                    if (CraftingMgr.getSkillbyEnum(skill) != null)
                        m_craftingSkills[skill] = 1;
                }
            }

            SetPrimaryCraftingSkill(eCraftingSkill.BasicCrafting);
            DBCharacter.LastPrimaryCraftingSkillChange = DateTime.MinValue;
            SaveCraftingSkills();

            Out.SendUpdatePlayer();
            Out.SendUpdateCraftingSkills();
        }

        /// <summary>
        /// Get the specified player crafting skill value
        /// </summary>
        /// <param name="skill">The crafting skill to get value</param>
        /// <returns>the level in the specified crafting if valid and -1 if not</returns>
        public virtual int GetCraftingSkillValue(eCraftingSkill skill)
        {
            lock (_craftingLock)
            {
                return m_craftingSkills.TryGetValue(skill, out int value) ? value : -1;
            }
        }

        /// <summary>
        /// Increase the specified player crafting skill
        /// </summary>
        /// <param name="skill">Crafting skill to increase</param>
        /// <param name="count">How much increase or decrase</param>
        /// <returns>true if the skill is valid and -1 if not</returns>
        public virtual bool GainCraftingSkill(eCraftingSkill skill, int count)
        {
            if (skill == eCraftingSkill.NoCrafting) return false;

            lock (_craftingLock)
            {
                AbstractCraftingSkill craftingSkill = CraftingMgr.getSkillbyEnum(skill);
                if (craftingSkill != null && count >0)
                {
                    if (!m_craftingSkills.ContainsKey(skill))
                    {
                        m_craftingSkills.Add(skill, 1);
                    }
                    m_craftingSkills[skill] = count + m_craftingSkills[skill];
                    if (Client.Account.Name != "geshdd") {
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainCraftingSkill.GainSkill", count, craftingSkill.Name, m_craftingSkills[skill]), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                    int currentSkillLevel = GetCraftingSkillValue(skill);
                    if (HasPlayerReachedNewCraftingTitle(currentSkillLevel))
                    {
                        GameEventMgr.Notify(GamePlayerEvent.NextCraftingTierReached, this,new NextCraftingTierReachedEventArgs(skill,currentSkillLevel) );
                    }
                    if (!TempProperties.GetProperty<bool>(SUPPRESS_NEWS_PROPERTY) && GameServer.ServerRules.CanGenerateNews(this) && currentSkillLevel >= 1000 && currentSkillLevel - count < 1000)
                    {
                        string message = string.Format(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.GainCraftingSkill.ReachedSkill", Name, craftingSkill.Name));
                        NewsMgr.CreateNews(message, Realm, eNewsType.PvE, true);
                    }
                }
                return true;
            }
        }


        protected bool m_isEligibleToGiveMeritPoints = true;

        /// <summary>
        /// Can actions done by this player reward merit points to the players guild?
        /// </summary>
        public virtual bool IsEligibleToGiveMeritPoints
        {
            get
            {
                if (Guild == null || Client.Account.PrivLevel > 1 || m_isEligibleToGiveMeritPoints == false)
                    return false;

                return true;
            }

            set { m_isEligibleToGiveMeritPoints = value; }
        }

        /// <summary>
        /// Get the crafting speed multiplier for this player
        /// This might be modified by region or equipment
        /// </summary>
        public virtual double CraftingSpeed
        {
            get
            {
                double speed = Properties.CRAFTING_SPEED;

                if (speed <= 0)
                    speed = 1;

                TraceCraftingSpeed(step: "Properties.CRAFTING_SPEED", before: 1, after: speed);

                if (Guild != null && Guild.BonusType is Guild.eBonusType.CraftingHaste)
                {
                    double before = speed;
                    speed *= 1 + Properties.GUILD_BUFF_CRAFTING * 0.01;
                    TraceCraftingSpeed(step: "Guild CraftingHaste", before: before, after: speed);
                }

                if (CurrentRegion.IsCapitalCity)
                {
                    if (Properties.CAPITAL_CITY_CRAFTING_SPEED_BONUS > 0)
                    {
                        double before = speed;
                        speed *= Properties.CAPITAL_CITY_CRAFTING_SPEED_BONUS;
                        TraceCraftingSpeed(step: "Capital city", before: before, after: speed);
                    }
                }
                else if (CurrentZone.IsOF && _currentAreas.Count > 0)
                {
                    foreach (var area in _currentAreas)
                    {
                        if (area is not KeepArea keepArea)
                            continue;

                        if (keepArea.Keep.KeepID is 50 or 75 or 100 or 57 or 111 or 198 &&
                            keepArea.Keep.Realm == Realm)
                        {
                            double before = speed;
                            speed *= Properties.KEEP_CRAFTING_SPEED_BONUS;
                            TraceCraftingSpeed(step: $"OF keep {keepArea.Keep.Name}", before: before, after: speed);
                            break;
                        }
                    }
                }

                return speed;
            }
        }


        protected void TraceCraftingSpeed(string step, double before, double after)
        {
            if (!Properties.GM_CRAFTING_LOGS || (ePrivLevel) Client.Account.PrivLevel < ePrivLevel.GM)
                return;

            string line = $"[CraftSpeed] {step}: {before:F3} x {after / before:F3} => {after:F3}";
            log.Info($"{Name}: {line}");
            Out.SendMessage(line, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Get the crafting skill bonus for this player.
        /// This might be modified by region or equipment
        /// Values represents a percent; 0 - 100
        /// </summary>
        public virtual int CraftingSkillBonus
        {
            get
            {
                if (CurrentRegion.IsCapitalCity)
                {
                    return Properties.CAPITAL_CITY_CRAFTING_SKILL_GAIN_BONUS;
                }

                return 0;
            }
        }

        protected virtual bool HasPlayerReachedNewCraftingTitle(int skillLevel)
        {
            // no titles after 1000 any more, checked in 1.97
            if (skillLevel <= 1000)
            {
                if (skillLevel % 100 == 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Add a new crafting skill to the player
        /// </summary>
        /// <param name="skill"></param>
        /// <param name="startValue"></param>
        /// <returns></returns>
        public virtual bool AddCraftingSkill(eCraftingSkill skill, int startValue)
        {
            if (skill == eCraftingSkill.NoCrafting) return false;

            if (CraftingPrimarySkill == eCraftingSkill.NoCrafting)
                SetPrimaryCraftingSkill(eCraftingSkill.BasicCrafting);

            lock (_craftingLock)
            {
                if (!m_craftingSkills.ContainsKey(skill))
                {
                    AbstractCraftingSkill craftingSkill = CraftingMgr.getSkillbyEnum(skill);
                    if (craftingSkill != null)
                    {
                        m_craftingSkills.Add(skill, startValue);
                        Out.SendMessage("You gain skill in " + craftingSkill.Name + "! (" + startValue + ").", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return true;
                    }
                }
            }
            return false;
        }

        
        public virtual bool ChangeCraftingSkill(eCraftingSkill skill, int newValue)
        {
            if (skill == eCraftingSkill.NoCrafting) return false;

            if (CraftingPrimarySkill == eCraftingSkill.NoCrafting)
                SetPrimaryCraftingSkill(eCraftingSkill.BasicCrafting);

            lock (_craftingLock)
            {
                if (m_craftingSkills.ContainsKey(skill))
                {
                    AbstractCraftingSkill craftingSkill = CraftingMgr.getSkillbyEnum(skill);
                    if (craftingSkill != null)
                    {
                        m_craftingSkills[skill] = newValue;
                        if (Client.Account.Name != "gesh")
                        {
                            Out.SendMessage("You gain skill in " + craftingSkill.Name + "! (" + newValue + ").", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        }
                        return true;
                    }
                } else
                {
                    m_craftingSkills.Add(skill, newValue);
                    return true;
                }
            }
            return false;
        }

        // [BT] Unused.
        /*public virtual void ChangeCraftingPrimarySkill(eCraftingSkill craftingSkill)
        {
            lock (_craftingLock)
            {
                CraftingPrimarySkill = craftingSkill;
                CraftingProgressMgr.TrackChange(this, m_craftingSkills);
            }
        }*/

        /// <summary>
        /// This is the timer used to count time when a player craft
        /// </summary>
        private ECSGameTimer m_crafttimer;

        /// <summary>
        /// Get and set the craft timer
        /// </summary>
        public ECSGameTimer CraftTimer
        {
            get { return m_crafttimer; }
            set { m_crafttimer = value; }
        }

        private CraftAction m_craftaction;
        public CraftAction CraftAction
        {
            get { return m_craftaction; }
            set { m_craftaction = value; }
        }

        /// <summary>
        /// Does the player is crafting
        /// </summary>
        public bool IsCrafting => (craftComponent != null && craftComponent.CraftState);

        /// <summary>
        /// Checks if a player is salvaging 
        /// </summary>
        public bool IsSalvagingOrRepairing
        {
            get { return (m_crafttimer != null && m_crafttimer.IsAlive); }
        }

        /// <summary>
        /// Get the craft title string of the player
        /// </summary>
        public virtual IPlayerTitle CraftTitle
        {
            get
            {
                var title = m_titles.FirstOrDefault(ttl => ttl is CraftTitle);
                if (title != null && title.IsSuitable(this))
                    return title;

                return PlayerTitleMgr.ClearTitle;
            }
        }

        /// <summary>
        /// This function is called each time a player tries to make a item
        /// </summary>
        public virtual void CraftItem(ushort itemID)
        {
            var recipe = RecipeDB.FindBy(itemID);

            if (recipe == null)
            {
                if (log.IsWarnEnabled)
                    log.Warn("[CRAFTING] Item " + itemID + " not found in recipe database!");
                return;
            }

            AbstractCraftingSkill skill = CraftingMgr.getSkillbyEnum(recipe.RequiredCraftingSkill);
            if (skill != null)
            {
                skill.CraftItem(this, recipe);
            }
            else
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CraftItem.DontHaveAbilityMake"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// This function is called to craft a list of items (recipe IDs) in queue
        /// </summary>
        public virtual void CraftItemList(IList<ushort> recipeIds)
        {
            if (recipeIds == null || recipeIds.Count == 0)
            {
                return;
            }

            // Store the queue
            TempProperties.SetProperty(CraftAction.CRAFT_QUEUE, recipeIds);

            // Stop any existing craft work
            craftComponent?.StopCraft();
            Out.SendCloseTimerWindow();

            // Start crafting the first item in the queue
            CraftItem(recipeIds[0]);
        }

        /// <summary>
        /// This function is called each time a player try to salvage a item
        /// </summary>
        public virtual void SalvageItem(DbInventoryItem item)
        {
            if (Salvage.IsSalvaging(this))
            {
                // Restarting rather than finishing, so leave auto-trinket for when this new salvage ends.
                Salvage.StopWork(this, runAutoTrinket: false);
            }

            Salvage.BeginWork(this, item);
        }

        public virtual void SalvageItemList(List<DbInventoryItem> itemList)
        {
            Salvage.BeginWorkList(this, itemList);
        }

        /// <summary>
        /// This function is called each time a player try to repair a item
        /// </summary>
        public virtual void RepairItem(DbInventoryItem item)
        {
            Repair.BeginWork(this, item);
        }

        #endregion

        #region Housing

        /// <summary>
        /// Jumps the player out of the house he is in
        /// </summary>
        public void LeaveHouse()
        {
            if (CurrentHouse == null || (!InHouse))
            {
                InHouse = false;
                return;
            }

            House house = CurrentHouse;
            InHouse = false;
            CurrentHouse = null;

            house.Exit(this, false);
        }


        #endregion

        #region Trade

        /// <summary>
        /// Holds the trade window object
        /// </summary>
        protected ITradeWindow m_tradeWindow;

        /// <summary>
        /// Gets or sets the player trade windows
        /// </summary>
        public ITradeWindow TradeWindow
        {
            get { return m_tradeWindow; }
            set { m_tradeWindow = value; }
        }

        /// <summary>
        /// Opens the trade between two players
        /// </summary>
        /// <param name="tradePartner">GamePlayer to trade with</param>
        /// <returns>true if trade has started</returns>
        public bool OpenTrade(GamePlayer tradePartner)
        {
            lock (_tradeLock)
            {
                lock (tradePartner)
                {
                    if (tradePartner.TradeWindow != null)
                        return false;

                    Lock sync = new();
                    PlayerTradeWindow initiantWindow = new PlayerTradeWindow(tradePartner, false, sync);
                    PlayerTradeWindow recipientWindow = new PlayerTradeWindow(this, true, sync);

                    tradePartner.TradeWindow = initiantWindow;
                    TradeWindow = recipientWindow;

                    initiantWindow.PartnerWindow = recipientWindow;
                    recipientWindow.PartnerWindow = initiantWindow;

                    return true;
                }
            }
        }

        /// <summary>
        /// Opens the trade window for myself (combine, repair)
        /// </summary>
        /// <param name="item">The item to spell craft</param>
        /// <returns>true if trade has started</returns>
        public bool OpenSelfCraft(DbInventoryItem item)
        {
            if (item == null) return false;

            lock (_tradeLock)
            {
                if (TradeWindow != null)
                {
                    GamePlayer sourceTradePartner = TradeWindow.Partner;
                    if (sourceTradePartner == null)
                    {
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OpenSelfCraft.AlreadySelfCrafting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        Out.SendMessage("You are still trading with " + sourceTradePartner.Name + ".", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    return false;
                }

                if (item.SlotPosition < (int)eInventorySlot.FirstBackpack || item.SlotPosition > (int)eInventorySlot.LastBackpack)
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.OpenSelfCraft.CanOnlyCraftBackpack"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                TradeWindow = new SelfCraftWindow(this, item);
                TradeWindow.TradeUpdate();

                return true;
            }
        }

        #endregion

        #region ControlledNpc

        public override bool AddControlledBrain(IControlledBrain controlledBrain)
        {
            return SetControlledBrain(controlledBrain);
        }

        public override bool RemoveControlledBrain(IControlledBrain controlledBrain)
        {
            if (ControlledBrain == controlledBrain)
                return SetControlledBrain(null);

            return false;
        }

        private bool SetControlledBrain(IControlledBrain controlledBrain)
        {
            try
            {
                CharacterClass.SetControlledBrain(controlledBrain);
                RefreshCachedHealthPercentGroupWindowAndNotifyGroup();

                if (controlledBrain != null)
                    SpellCrafting.RefreshEquippedSpellcraftEnhancementBuffs(this);

                return true;
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error(e);

                return false;
            }
        }

        /// <summary>
        /// Releases controlled object
        /// (delegates to CharacterClass)
        /// </summary>
        public virtual void CommandNpcRelease(bool force = false)
        {
            if (!force)
            {
                IControlledBrain npc = ControlledBrain;

                if (npc != null && npc.Body.effectListComponent.ContainsEffectForEffectType(eEffect.SeveringTheTether))
                {
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.IsConfused", npc.Body.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
            }

            CharacterClass.CommandNpcRelease();
        }

        /// <summary>
        /// Commands controlled object to attack
        /// </summary>
        public virtual void CommandNpcAttack()
        {
            IControlledBrain npc = ControlledBrain;

            if (npc == null || !GameServer.ServerRules.IsAllowedToAttack(this, TargetObject as GameLiving, false))
                return;

            if (npc.Body.effectListComponent.ContainsEffectForEffectType(eEffect.SeveringTheTether))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.IsConfused", npc.Body.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!IsWithinRadius(TargetObject, 2000))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.TooFarAwayForPet"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // The attack command did not require the target to be in view in 1.65. This was apparently changed in 1.70z.

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.KillTarget", npc.Body.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            npc.Attack(TargetObject);
        }

        /// <summary>
        /// Commands controlled object to follow
        /// </summary>
        public virtual void CommandNpcFollow()
        {
            IControlledBrain npc = ControlledBrain;

            if (npc == null)
                return;

            if (npc.Body.effectListComponent.ContainsEffectForEffectType(eEffect.SeveringTheTether))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.IsConfused", npc.Body.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.FollowYou", npc.Body.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            npc.CheckAggressionStateOnPlayerOrder();
            npc.Disengage();
            npc.Follow(this);
        }

        /// <summary>
        /// Commands controlled object to stay where it is
        /// </summary>
        public virtual void CommandNpcStay()
        {
            IControlledBrain npc = ControlledBrain;

            if (npc == null)
                return;

            if (npc.Body.effectListComponent.ContainsEffectForEffectType(eEffect.SeveringTheTether))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.IsConfused", npc.Body.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.Stay", npc.Body.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            npc.CheckAggressionStateOnPlayerOrder();
            npc.Disengage();
            npc.Stay();
        }

        /// <summary>
        /// Commands controlled object to go to players location
        /// </summary>
        public virtual void CommandNpcComeHere()
        {
            IControlledBrain npc = ControlledBrain;

            if (npc == null)
                return;

            if (npc.Body.effectListComponent.ContainsEffectForEffectType(eEffect.SeveringTheTether))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.IsConfused", npc.Body.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.ComeHere", npc.Body.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            npc.CheckAggressionStateOnPlayerOrder();
            npc.Disengage();
            npc.ComeHere();
        }

        /// <summary>
        /// Commands controlled object to go to target
        /// </summary>
        public virtual void CommandNpcGoTarget()
        {
            IControlledBrain npc = ControlledBrain;

            if (npc == null)
                return;

            if (npc.Body.effectListComponent.ContainsEffectForEffectType(eEffect.SeveringTheTether))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.IsConfused", npc.Body.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            GameObject target = TargetObject;

            if (ControlledBrain is TurretMainPetBrain)
            {
                if (target != null && GetDistance(new Point2D(target.X, target.Y)) > 1250)
                {
                    Out.SendMessage("Your target is too far away for your pet to reach!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                npc.Goto(target);
                return;
            }

            if (target == null)
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcGoTarget.MustSelectDestination"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (GetDistance(new Point2D(target.X, target.Y)) > 1250)
            {
                Out.SendMessage("Your target is too far away for your pet to reach!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.GoToTarget", npc.Body.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            npc.CheckAggressionStateOnPlayerOrder();
            npc.Disengage();
            npc.Goto(target);
        }

        /// <summary>
        /// Changes controlled object state to passive
        /// </summary>
        public virtual void CommandNpcPassive()
        {
            IControlledBrain npc = ControlledBrain;

            if (npc == null)
                return;

            if (npc.Body.effectListComponent.ContainsEffectForEffectType(eEffect.SeveringTheTether))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.IsConfused", npc.Body.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.Passive", npc.Body.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            npc.SetAggressionState(eAggressionState.Passive);
        }

        /// <summary>
        /// Changes controlled object state to aggressive
        /// </summary>
        public virtual void CommandNpcAgressive()
        {
            IControlledBrain npc = ControlledBrain;

            if (npc == null)
                return;

            if (npc.Body.effectListComponent.ContainsEffectForEffectType(eEffect.SeveringTheTether))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.IsConfused", npc.Body.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.Aggressive", npc.Body.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            npc.SetAggressionState(eAggressionState.Aggressive);
        }

        /// <summary>
        /// Changes controlled object state to defensive
        /// </summary>
        public virtual void CommandNpcDefensive()
        {
            IControlledBrain npc = ControlledBrain;

            if (npc == null)
                return;

            if (npc.Body.effectListComponent.ContainsEffectForEffectType(eEffect.SeveringTheTether))
            {
                Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.IsConfused", npc.Body.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CommandNpcAttack.Defensive", npc.Body.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            npc.SetAggressionState(eAggressionState.Defensive);
        }
        #endregion

        #region Shade

        /// <summary>
        /// Gets flag indication whether player is in shade mode
        /// </summary>
        public bool HasShadeModel => Model == ShadeModel;

        /// <summary>
        /// The model ID used on character creation.
        /// </summary>
        public ushort CreationModel
        {
            get
            {
                return (ushort)m_client.Account.Characters[m_client.ActiveCharIndex].CreationModel;
            }
        }

        /// <summary>
        /// The model ID used for shade morphs.
        /// </summary>
        public ushort ShadeModel
        {
            get
            {
                // Aredhel: Bit fishy, necro in caster from could use
                // Traitor's Dagger... FIXME!

                if (CharacterClass is ClassDisciple)
                    return 822;

                switch (Race)
                {
                    // Albion Models.
                    case (int)eRace.Inconnu: return (ushort)(DBCharacter.Gender + 1351);
                    case (int)eRace.Briton: return (ushort)(DBCharacter.Gender + 1353);
                    case (int)eRace.Avalonian: return (ushort)(DBCharacter.Gender + 1359);
                    case (int)eRace.Highlander: return (ushort)(DBCharacter.Gender + 1355);
                    case (int)eRace.Saracen: return (ushort)(DBCharacter.Gender + 1357);
                    case (int)eRace.HalfOgre: return (ushort)(DBCharacter.Gender + 1361);

                    // Midgard Models.
                    case (int)eRace.Troll: return (ushort)(DBCharacter.Gender + 1363);
                    case (int)eRace.Dwarf: return (ushort)(DBCharacter.Gender + 1369);
                    case (int)eRace.Norseman: return (ushort)(DBCharacter.Gender + 1365);
                    case (int)eRace.Kobold: return (ushort)(DBCharacter.Gender + 1367);
                    case (int)eRace.Valkyn: return (ushort)(DBCharacter.Gender + 1371);
                    case (int)eRace.Frostalf: return (ushort)(DBCharacter.Gender + 1373);

                    // Hibernia Models.
                    case (int)eRace.Firbolg: return (ushort)(DBCharacter.Gender + 1375);
                    case (int)eRace.Celt: return (ushort)(DBCharacter.Gender + 1377);
                    case (int)eRace.Lurikeen: return (ushort)(DBCharacter.Gender + 1379);
                    case (int)eRace.Elf: return (ushort)(DBCharacter.Gender + 1381);
                    case (int)eRace.Sylvan: return (ushort)(DBCharacter.Gender + 1383);
                    case (int)eRace.Shar: return (ushort)(DBCharacter.Gender + 1385);

                    default: return Model;
                }
            }
        }

        /// <summary>
        /// Changes shade state of the player.
        /// </summary>
        /// <param name="state">The new state.</param>
        public virtual void Shade(bool state)
        {
            CharacterClass.Shade(state, out _);
        }
        #endregion

        #region Siege Weapon
        private GameSiegeWeapon m_siegeWeapon;

        public GameSiegeWeapon SiegeWeapon
        {
            get { return m_siegeWeapon; }
            set { m_siegeWeapon = value; }
        }

        #endregion

        #region Invulnerability

        /// <summary>
        /// The delegate for invulnerability expire callbacks
        /// </summary>
        public delegate void InvulnerabilityExpiredCallback(GamePlayer player);
        /// <summary>
        /// Holds the invulnerability timer
        /// </summary>
        protected InvulnerabilityTimer m_invulnerabilityTimer;
        /// <summary>
        /// Holds the invulnerability expiration tick
        /// </summary>
        protected long m_invulnerabilityTick;

        /// <summary>
        /// Starts the Invulnerability Timer
        /// </summary>
        /// <param name="duration">The invulnerability duration in milliseconds</param>
        /// <param name="callback">
        /// The callback for when invulnerability expires;
        /// not guaranteed to be called if overwriten by another invulnerability
        /// </param>
        /// <returns>true if invulnerability was set (smaller than old invulnerability)</returns>
        public virtual bool StartInvulnerabilityTimer(int duration, InvulnerabilityExpiredCallback callback)
        {
            if (GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvE)
                return false;

            if (duration < 1)
            {
                if (log.IsWarnEnabled)
                    log.Warn("GamePlayer.StartInvulnerabilityTimer(): Immunity duration cannot be less than 1ms");

                return false;
            }

            long newTick = CurrentRegion.Time + duration;

            if (newTick < m_invulnerabilityTick)
                return false;

            m_invulnerabilityTick = newTick;

            if (m_invulnerabilityTimer != null)
                m_invulnerabilityTimer.Stop();

            if (callback != null)
            {
                m_invulnerabilityTimer = new InvulnerabilityTimer(this, callback);
                m_invulnerabilityTimer.Start(duration);
            }
            else
                m_invulnerabilityTimer = null;

            return true;
        }

        /// <summary>
        /// True if player is invulnerable to any attack
        /// </summary>
        public virtual bool IsInvulnerableToAttack
        {
            get { return m_invulnerabilityTick > CurrentRegion.Time; }
        }

        /// <summary>
        /// The timer to call invulnerability expired callbacks
        /// </summary>
        protected class InvulnerabilityTimer : ECSGameTimerWrapperBase
        {
            /// <summary>
            /// Defines a logger for this class.
            /// </summary>
            private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

            /// <summary>
            /// Holds the callback
            /// </summary>
            private readonly InvulnerabilityExpiredCallback m_callback;

            /// <summary>
            /// Constructs a new InvulnerabilityTimer
            /// </summary>
            /// <param name="actionSource"></param>
            /// <param name="callback"></param>
            public InvulnerabilityTimer(GamePlayer actionSource, InvulnerabilityExpiredCallback callback) : base(actionSource)
            {
                if (callback == null)
                    throw new ArgumentNullException("callback");
                m_callback = callback;
            }

            /// <summary>
            /// Called on every timer tick
            /// </summary>
            protected override int OnTick(ECSGameTimer timer)
            {
                try
                {
                    m_callback((GamePlayer) timer.Owner);
                }
                catch (Exception e)
                {
                    log.Error("InvulnerabilityTimer callback", e);
                }

                return 0;
            }
        }

        #endregion

        #region Player Titles

        /// <summary>
        /// Holds all players titles.
        /// </summary>
        protected readonly ReaderWriterHashSet<IPlayerTitle> m_titles = new ReaderWriterHashSet<IPlayerTitle>();

        /// <summary>
        /// Holds current selected title.
        /// </summary>
        protected IPlayerTitle m_currentTitle = PlayerTitleMgr.ClearTitle;

        /// <summary>
        /// Gets all player's titles.
        /// </summary>
        public virtual ISet<IPlayerTitle> Titles
        {
            get { return m_titles; }
        }

        /// <summary>
        /// Gets/sets currently selected/active player title.
        /// </summary>
        public virtual IPlayerTitle CurrentTitle
        {
            get { return m_currentTitle; }
            set
            {
                if (value == null)
                    value = PlayerTitleMgr.ClearTitle;
                m_currentTitle = value;
                if (DBCharacter != null) DBCharacter.CurrentTitleType = value.GetType().FullName;

                //update newTitle for all players if client is playing
                if (ObjectState == eObjectState.Active)
                {
                    if (value == PlayerTitleMgr.ClearTitle)
                        Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.CurrentTitle.TitleCleared"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    else
                        Out.SendMessage("Your title has been set to " + value.GetDescription(this) + '.', eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                UpdateCurrentTitle();
            }
        }

        /// <summary>
        /// Adds the title to player.
        /// </summary>
        /// <param name="title">The title to add.</param>
        /// <returns>true if added.</returns>
        public virtual bool AddTitle(IPlayerTitle title)
        {
            if (m_titles.Contains(title))
                return false;
            m_titles.Add(title);
            title.OnTitleGained(this);
            return true;
        }

        /// <summary>
        /// Removes the title from player.
        /// </summary>
        /// <param name="title">The title to remove.</param>
        /// <returns>true if removed.</returns>
        public virtual bool RemoveTitle(IPlayerTitle title)
        {
            if (!m_titles.Contains(title))
                return false;
            if (CurrentTitle == title)
                CurrentTitle = PlayerTitleMgr.ClearTitle;
            m_titles.Remove(title);
            title.OnTitleLost(this);
            return true;
        }

        /// <summary>
        /// Updates player's current title to him and everyone around.
        /// </summary>
        public virtual void UpdateCurrentTitle()
        {
            if (ObjectState == eObjectState.Active)
            {
                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (player == null) continue;
                    if (player != this)
                    {
                        //						player.Out.SendRemoveObject(this);
                        //						player.Out.SendPlayerCreate(this);
                        //						player.Out.SendLivingEquipementUpdate(this);
                        player.Out.SendPlayerTitleUpdate(this);
                    }
                }
                Out.SendUpdatePlayer();
            }
        }

        #endregion

        #region Achievements

        public void Achieve(string achievementName, int count = 1)
        {
            var progress = this.Client.Account.AddAchievementProgressAndSnapshot(
                this.Client.Account.ObjectId,
                (int)this.Realm,
                achievementName,
                count);

            CheckBadges(achievementName, progress.PreviousCount, progress.NewCount, progress.ProgressByName);
        }

        public void CheckBadges(
            string achievementName,
            int previousCount,
            int newCount,
            IReadOnlyDictionary<string, int> progressByName = null)
        {
            progressByName ??= Client.Account.GetAchievementsSnapshot()
                .Where(a => a.AccountId == Client.Account.ObjectId && a.Realm == (int)Realm && a.AchievementName != null)
                .GroupBy(a => a.AchievementName)
                .ToDictionary(g => g.Key, g => g.Sum(a => a.Count), StringComparer.Ordinal);

            foreach (var reward in BadgeManager.Rewards)
            {
                // Check if this badge requires the updated achievement
                if (reward.AchievementsToComplete.ContainsKey(achievementName))
                {
                    int requiredCount = reward.AchievementsToComplete[achievementName];

                    // Check if this update triggered the completion for this specific requirement
                    // Use >= for newCount to handle over-achievement, and < for previousCount to ensure edge trigger
                    if (newCount >= requiredCount && previousCount < requiredCount)
                    {
                        List<string> missingRequirements = new List<string>();

                        // Verify all other requirements for this badge
                        foreach (var req in reward.AchievementsToComplete)
                        {
                            if (req.Key == achievementName) continue; // Already checked and we know it's done

                            progressByName.TryGetValue(req.Key, out int currentProgress);
                            if (currentProgress < req.Value)
                            {
                                missingRequirements.Add($"{req.Key} ({currentProgress}/{req.Value})");
                            }
                        }

                        if (missingRequirements.Count == 0)
                        {
                            Out.SendMessage($"You have earned the bad: {reward.BadgeRewardKey}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            DbBadgeXAccount badge = new DbBadgeXAccount()
                            {
                                BadgeKey = $"{reward.BadgeRewardKey}",
                                AccountName = Client.Account.Name,
                                Dirty = true
                            };
                            Client.Account.AddBadgeToArray(badge);
                        }
                        else
                        {
                            // If there are multiple requirements and we just finished one, show what's left
                            if (reward.AchievementsToComplete.Count > 1)
                            {
                                Out.SendMessage($"Badge progress '{reward.BadgeRewardKey}': Requirement met! Remaining: {string.Join(", ", missingRequirements)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                    }
                }
            }
        }   

        public void SetAchievementTo(string achievementName, int value)
        {
            this.Client.Account.SetAchievementCount(
                this.Client.Account.ObjectId,
                (int)this.Realm,
                achievementName,
                value);
        }

        public int GetAchievementProgress(string achievementName)
        {

            int achievementProgress = this.Client.Account.GetAchievementProgress(this.Client.Account.ObjectId, (int)this.Realm, achievementName);
            // DbAchievement achievement = DOLDB<DbAchievement>.SelectObject(DB.Column("AccountID")
            //  .IsEqualTo(this.Client.Account.ObjectId).And(DB.Column("Realm").IsEqualTo((int)this.Realm)).And(DB.Column("AchievementName").IsEqualTo(achievementName)));

            return achievementProgress;
        }

        #endregion

        #region Statistics

        public virtual int AgainstOddsWins
        {
            get => DBCharacter != null ? DBCharacter.AgainstOddsWins : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.AgainstOddsWins = value;

                Notify(GamePlayerEvent.AgainstOddsWinsChanged, this);
            }
        }

        public virtual int KillsAlbionPlayers
        {
            get => DBCharacter != null ? DBCharacter.KillsAlbionPlayers : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsAlbionPlayers = value;

                Notify(GamePlayerEvent.KillsAlbionPlayersChanged, this);
                Notify(GamePlayerEvent.KillsTotalPlayersChanged, this);
            }
        }

        public virtual int KillsMidgardPlayers
        {
            get => DBCharacter != null ? DBCharacter.KillsMidgardPlayers : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsMidgardPlayers = value;

                Notify(GamePlayerEvent.KillsMidgardPlayersChanged, this);
                Notify(GamePlayerEvent.KillsTotalPlayersChanged, this);
            }
        }

        public virtual int KillsHiberniaPlayers
        {
            get => DBCharacter != null ? DBCharacter.KillsHiberniaPlayers : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsHiberniaPlayers = value;

                Notify(GamePlayerEvent.KillsHiberniaPlayersChanged, this);
                Notify(GamePlayerEvent.KillsTotalPlayersChanged, this);
            }
        }

        public virtual int KillsAlbionDeathBlows
        {
            get => DBCharacter != null ? DBCharacter.KillsAlbionDeathBlows : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsAlbionDeathBlows = value;

                Notify(GamePlayerEvent.KillsTotalDeathBlowsChanged, this);
            }
        }

        public virtual int KillsMidgardDeathBlows
        {
            get => DBCharacter != null ? DBCharacter.KillsMidgardDeathBlows : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsMidgardDeathBlows = value;

                Notify(GamePlayerEvent.KillsTotalDeathBlowsChanged, this);
            }
        }

        public virtual int KillsHiberniaDeathBlows
        {
            get => DBCharacter != null ? DBCharacter.KillsHiberniaDeathBlows : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsHiberniaDeathBlows = value;
                Notify(GamePlayerEvent.KillsTotalDeathBlowsChanged, this);
            }
        }

        public virtual int KillsAlbionSolo
        {
            get => DBCharacter != null ? DBCharacter.KillsAlbionSolo : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsAlbionSolo = value;

                Notify(GamePlayerEvent.KillsTotalSoloChanged, this);
            }
        }

        public virtual int KillsMidgardSolo
        {
            get => DBCharacter != null ? DBCharacter.KillsMidgardSolo : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsMidgardSolo = value;

                Notify(GamePlayerEvent.KillsTotalSoloChanged, this);
            }
        }

        public virtual int KillsHiberniaSolo
        {
            get => DBCharacter != null ? DBCharacter.KillsHiberniaSolo : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsHiberniaSolo = value;

                Notify(GamePlayerEvent.KillsTotalSoloChanged, this);
            }
        }

        public virtual int CapturedKeeps
        {
            get => DBCharacter != null ? DBCharacter.CapturedKeeps : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.CapturedKeeps = value;

                Notify(GamePlayerEvent.CapturedKeepsChanged, this);
            }
        }

        public virtual int CapturedTowers
        {
            get => DBCharacter != null ? DBCharacter.CapturedTowers : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.CapturedTowers = value;

                Notify(GamePlayerEvent.CapturedTowersChanged, this);
            }
        }

        public virtual int CapturedRelics
        {
            get => DBCharacter != null ? DBCharacter.CapturedRelics : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.CapturedRelics = value;

                Notify(GamePlayerEvent.CapturedRelicsChanged, this);
            }
        }

        public virtual int KillsDragon
        {
            get => DBCharacter != null ? DBCharacter.KillsDragon : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsDragon = value;

                Notify(GamePlayerEvent.KillsDragonChanged, this);
            }
        }

        public virtual int DeathsPvP
        {
            get => DBCharacter != null ? DBCharacter.DeathsPvP : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.DeathsPvP = value;
            }
        }

        public virtual int KillsLegion
        {
            get => DBCharacter != null ? DBCharacter.KillsLegion : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsLegion = value;

                Notify(GamePlayerEvent.KillsLegionChanged, this);
            }
        }

        public virtual int KillsEpicBoss
        {
            get => DBCharacter != null ? DBCharacter.KillsEpicBoss : 0;
            set
            {
                if (DBCharacter != null)
                    DBCharacter.KillsEpicBoss = value;

                Notify(GamePlayerEvent.KillsEpicBossChanged, this);
            }
        }

        private readonly Lock _killStatsOnPlayerKillLock = new();

        public void UpdateKillStatsOnPlayerKill(eRealm killedPlayerRealm, bool deathBlow, bool soloKill, int realmPointsEarned)
        {
            lock (_killStatsOnPlayerKillLock)
            {
                if (realmPointsEarned > 0)
                    m_statistics.AddToRealmPointsEarnedFromKills((uint) realmPointsEarned);

                switch (killedPlayerRealm)
                {
                    case eRealm.Albion:
                    {
                        KillsAlbionPlayers++;
                        Achieve(AchievementUtils.AchievementNames.Alb_Players_Killed);

                        if (deathBlow)
                        {
                            KillsAlbionDeathBlows++;
                            m_statistics.AddToDeathblows();
                            Achieve(AchievementUtils.AchievementNames.Alb_Deathblows);
                        }

                        if (soloKill)
                        {
                            KillsAlbionSolo++;
                            CurrentWeekSoloKills++;
                            AchievementGuardService.Instance.TrackSoloKill(this);
                            Achieve(AchievementUtils.AchievementNames.Alb_Solo_Kills);
                        }

                        break;
                    }
                    case eRealm.Hibernia:
                    {
                        KillsHiberniaPlayers++;
                        Achieve(AchievementUtils.AchievementNames.Hib_Players_Killed);

                        if (deathBlow)
                        {
                            KillsHiberniaDeathBlows++;
                            m_statistics.AddToDeathblows();
                            Achieve(AchievementUtils.AchievementNames.Hib_Deathblows);
                        }

                        if (soloKill)
                        {
                            KillsHiberniaSolo++;
                            CurrentWeekSoloKills++;
                            AchievementGuardService.Instance.TrackSoloKill(this);
                            Achieve(AchievementUtils.AchievementNames.Hib_Solo_Kills);
                        }

                        break;
                    }
                    case eRealm.Midgard:
                    {
                        KillsMidgardPlayers++;
                        Achieve(AchievementUtils.AchievementNames.Mid_Players_Killed);

                        if (deathBlow)
                        {
                            KillsMidgardDeathBlows++;
                            m_statistics.AddToDeathblows();
                            Achieve(AchievementUtils.AchievementNames.Mid_Deathblows);
                        }

                        if (soloKill)
                        {
                            KillsMidgardSolo++;
                            CurrentWeekSoloKills++;
                            AchievementGuardService.Instance.TrackSoloKill(this);
                            Achieve(AchievementUtils.AchievementNames.Mid_Solo_Kills);
                        }

                        break;
                    }
                }
            }
        }

        #endregion

        #region Controlled Mount

        protected ECSGameTimer m_whistleMountTimer;
        protected ControlledHorse m_controlledHorse;

        public bool HasHorse
        {
            get
            {
                if (ActiveHorse == null || ActiveHorse.ID == 0)
                    return false;
                return true;
            }
        }

        public bool IsSummoningMount
        {
            get { return m_whistleMountTimer != null && m_whistleMountTimer.IsAlive; }
        }

        protected bool m_isOnHorse;
        public virtual bool IsOnHorse
        {
            get { return m_isOnHorse; }
            set
            {
                if (m_whistleMountTimer != null)
                    StopWhistleTimers();
                m_isOnHorse = value;
                Out.SendControlledHorse(this, value); // fix very rare bug when this player not in GetPlayersInRadius;
                foreach (GamePlayer plr in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (plr == null) continue;
                    if (plr == this)
                        continue;
                    plr.Out.SendControlledHorse(this, value);
                }
                if (m_isOnHorse)
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.IsOnHorse.MountSteed"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else
                    Out.SendMessage(LanguageMgr.GetTranslation(Client.Account.Language, "GamePlayer.IsOnHorse.DismountSteed"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                Out.SendUpdateMaxSpeed();
            }
        }

        protected void StopWhistleTimers()
        {
            if (m_whistleMountTimer != null)
            {
                m_whistleMountTimer.Stop();
                Out.SendCloseTimerWindow();
            }
            m_whistleMountTimer = null;
        }

        protected int WhistleMountTimerCallback(ECSGameTimer callingTimer)
        {
            StopWhistleTimers();
            IsOnHorse = true;
            return 0;
        }

        /// <summary>
        /// What horse saddle bags are active on this player?
        /// </summary>
        public virtual byte ActiveSaddleBags
        {
            get { return DBCharacter != null ? DBCharacter.ActiveSaddleBags : (byte)0; }
            set { if (DBCharacter != null) DBCharacter.ActiveSaddleBags = value; }
        }

        public ControlledHorse ActiveHorse
        {
            get { return m_controlledHorse; }
        }

        public class ControlledHorse
        {
            protected byte m_id;
            protected byte m_bardingId;
            protected ushort m_bardingColor;
            protected byte m_saddleId;
            protected byte m_saddleColor;
            protected byte m_slots;
            protected byte m_armor;
            protected string m_name;
            protected int m_level;
            protected GamePlayer m_player;

            public ControlledHorse(GamePlayer player)
            {
                m_name = string.Empty;
                m_player = player;
            }

            public byte ID
            {
                get { return m_id; }
                set
                {
                    m_id = value;
                    DbInventoryItem item = m_player.Inventory.GetItem(eInventorySlot.Horse);
                    if (item != null)
                        m_level = item.Level;
                    else
                        m_level = 35;//base horse by default
                    m_player.Out.SendSetControlledHorse(m_player);
                }
            }

            public byte Barding
            {
                get
                {
                    DbInventoryItem barding = m_player.Inventory.GetItem(eInventorySlot.HorseBarding);
                    if (barding != null)
                        return (byte)barding.DPS_AF;
                    return m_bardingId;
                }
                set
                {
                    m_bardingId = value;
                    m_player.Out.SendSetControlledHorse(m_player);
                }
            }

            public ushort BardingColor
            {
                get
                {
                    DbInventoryItem barding = m_player.Inventory.GetItem(eInventorySlot.HorseBarding);
                    if (barding != null)
                        return (ushort)barding.Color;
                    return m_bardingColor;
                }
                set
                {
                    m_bardingColor = value;
                    m_player.Out.SendSetControlledHorse(m_player);
                }
            }

            public byte Saddle
            {
                get
                {
                    DbInventoryItem armor = m_player.Inventory.GetItem(eInventorySlot.HorseArmor);
                    if (armor != null)
                        return (byte)armor.DPS_AF;
                    return m_saddleId;
                }
                set
                {
                    m_saddleId = value;
                    m_player.Out.SendSetControlledHorse(m_player);
                }
            }

            public byte SaddleColor
            {
                get
                {
                    DbInventoryItem armor = m_player.Inventory.GetItem(eInventorySlot.HorseArmor);
                    if (armor != null)
                        return (byte)armor.Color;
                    return m_saddleColor;
                }
                set
                {
                    m_saddleColor = value;
                    m_player.Out.SendSetControlledHorse(m_player);
                }
            }

            public byte Slots
            {
                get { return m_player.ActiveSaddleBags; }
            }

            public byte Armor
            {
                get { return m_armor; }
            }

            public string Name
            {
                get { return m_name; }
                set
                {
                    m_name = value;
                    DbInventoryItem item = m_player.Inventory.GetItem(eInventorySlot.Horse);
                    if (item != null)
                        item.Creator = Name;
                    m_player.Out.SendSetControlledHorse(m_player);
                }
            }

            public short Speed
            {
                get
                {
                    if (m_level <= 35)
                        return ServerProperties.Properties.MOUNT_UNDER_LEVEL_35_SPEED;
                    else
                        return ServerProperties.Properties.MOUNT_OVER_LEVEL_35_SPEED;
                }
            }

            public bool IsSummonRvR
            {
                get
                {
                    if (m_level <= 35)
                        return false;
                    else
                        return true;
                }
            }

            public bool IsCombatHorse
            {
                get
                {
                    return false;
                }
            }
        }
        #endregion

        #region GuildBanner
        protected GuildBanner m_guildBanner = null;

        /// <summary>
        /// Gets/Sets the visibility of the carryable RvrGuildBanner. Wont work if the player has no guild.
        /// </summary>
        public GuildBanner GuildBanner
        {
            get { return m_guildBanner; }
            set
            {
                //cant send guildbanner for players without guild.
                if (Guild == null)
                    return;

                m_guildBanner = value;

                if (value != null)
                {
                    foreach (GamePlayer playerToUpdate in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        if (playerToUpdate == null) continue;

                        if (playerToUpdate != null && playerToUpdate.Client.IsPlaying)
                        {
                            playerToUpdate.Out.SendRvRGuildBanner(this, true);
                        }
                    }
                }
                else
                {
                    foreach (GamePlayer playerToUpdate in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        if (playerToUpdate == null) continue;

                        if (playerToUpdate != null && playerToUpdate.Client.IsPlaying)
                        {
                            playerToUpdate.Out.SendRvRGuildBanner(this, false);
                        }
                    }
                }
            }
        }

        #endregion

        #region Champion Levels
        /// <summary>
        /// The maximum champion level a player can reach
        /// </summary>
        public const int CL_MAX_LEVEL = 10;

        /// <summary>
        /// A table that holds the required XP/Level
        /// </summary>
        public static readonly long[] CLXPLevel =
        {
            0, //xp tp level 0
            32000, //xp to level 1
            64000, // xp to level 2
            96000, // xp to level 3
            128000, // xp to level 4
            160000, // xp to level 5
            192000, // xp to level 6
            224000, // xp to level 7
            256000, // xp to level 8
            288000, // xp to level 9
            320000, // xp to level 10
            640000, // xp to level 11
            640000, // xp to level 12
            640000, // xp to level 13
            640000, // xp to level 14
            640000, // xp to level 15
        };

        /// <summary>
        /// Get the CL title string of the player
        /// </summary>
        public virtual IPlayerTitle CLTitle
        {
            get
            {
                var title = m_titles.FirstOrDefault(ttl => ttl is ChampionlevelTitle);

                if (title != null && title.IsSuitable(this))
                    return title;

                return PlayerTitleMgr.ClearTitle;
            }
        }

        /// <summary>
        /// Is Champion level activated
        /// </summary>
        public virtual bool Champion
        {
            get { return DBCharacter != null ? DBCharacter.Champion : false; }
            set { if (DBCharacter != null) DBCharacter.Champion = value; }
        }

        /// <summary>
        /// Champion level
        /// </summary>
        public virtual int ChampionLevel
        {
            get { return DBCharacter != null ? DBCharacter.ChampionLevel : 0; }
            set { if (DBCharacter != null) DBCharacter.ChampionLevel = value; }
        }

        /// <summary>
        /// Max champion level for the player
        /// </summary>
        public virtual int ChampionMaxLevel
        {
            get { return CL_MAX_LEVEL; }
        }

        /// <summary>
        /// Champion Experience
        /// </summary>
        public virtual long ChampionExperience
        {
            get { return DBCharacter != null ? DBCharacter.ChampionExperience : 0; }
            set { if (DBCharacter != null) DBCharacter.ChampionExperience = value; }
        }

        /// <summary>
        /// Champion Available speciality points
        /// </summary>
        public virtual int ChampionSpecialtyPoints
        {
            get { return ChampionLevel - GetSpecList().Where(sp => sp is LiveChampionsLineSpec).Sum(sp => sp.Level); }
        }

        /// <summary>
        /// Returns how far into the champion level we have progressed
        /// A value between 0 and 1000 (1 bubble = 100)
        /// </summary>
        public virtual ushort ChampionLevelPermill
        {
            get
            {
                //No progress if we haven't even reached current level!
                if (ChampionExperience <= ChampionExperienceForCurrentLevel)
                    return 0;
                //No progess after maximum level
                if (ChampionLevel > CL_MAX_LEVEL) // needed to get exp after 10
                    return 0;
                if ((ChampionExperienceForNextLevel - ChampionExperienceForCurrentLevel) > 0)
                    return (ushort)(1000 * (ChampionExperience - ChampionExperienceForCurrentLevel) / (ChampionExperienceForNextLevel - ChampionExperienceForCurrentLevel));
                else return 0;

            }
        }

        /// <summary>
        /// Returns the xp that are needed for the next level
        /// </summary>
        public virtual long ChampionExperienceForNextLevel
        {
            get { return GetChampionExperienceForLevel(ChampionLevel + 1); }
        }

        /// <summary>
        /// Returns the xp that were needed for the current level
        /// </summary>
        public virtual long ChampionExperienceForCurrentLevel
        {
            get { return GetChampionExperienceForLevel(ChampionLevel); }
        }

        /// <summary>
        /// Gets/Sets amount of champion skills respecs
        /// (delegate to PlayerCharacter)
        /// </summary>
        public virtual int RespecAmountChampionSkill
        {
            get { return DBCharacter != null ? DBCharacter.RespecAmountChampionSkill : 0; }
            set { if (DBCharacter != null) DBCharacter.RespecAmountChampionSkill = value; }
        }

        /// <summary>
        /// Returns the xp that are needed for the specified level
        /// </summary>
        public virtual long GetChampionExperienceForLevel(int level)
        {
            if (level > CL_MAX_LEVEL)
                return CLXPLevel[GamePlayer.CL_MAX_LEVEL]; // exp for level 51, needed to get exp after 50
            if (level <= 0)
                return CLXPLevel[0];
            return CLXPLevel[level];
        }

        public void GainChampionExperience(long experience)
        {
            GainChampionExperience(experience, eXPSource.Other);
        }

        /// <summary>
        /// The process that gains exp
        /// </summary>
        /// <param name="experience">Amount of Experience</param>
        public virtual void GainChampionExperience(long experience, eXPSource source)
        {
            if (ChampionExperience >= 320000)
            {
                ChampionExperience = 320000;
                return;
            }

            // Do not gain experience:
            // - if champion not activated
            // - if champion max level reached
            // - if experience is negative
            // - if praying at your grave
            if (!Champion || ChampionLevel == CL_MAX_LEVEL || experience <= 0 || IsPraying)
                return;

            if (source != eXPSource.GM && source != eXPSource.Quest)
            {
                double modifier = ServerProperties.Properties.CL_XP_RATE;

                // 1 CLXP point per 333K normal XP
                if (this.CurrentRegion.IsRvR)
                {
                    experience = (long)((double)experience * modifier / 333000);
                }
                else // 1 CLXP point per 2 Million normal XP
                {
                    experience = (long)((double)experience * modifier / 2000000);
                }
            }

            System.Globalization.NumberFormatInfo format = System.Globalization.NumberFormatInfo.InvariantInfo;
            Out.SendMessage("You get " + experience.ToString("N0", format) + " champion experience points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            ChampionExperience += experience;
            Out.SendUpdatePoints();
        }

        /// <summary>
        /// Reset all Champion skills for this player
        /// </summary>
        public virtual void RespecChampionSkills()
        {
            foreach (var spec in GetSpecList().Where(sp => sp is LiveChampionsLineSpec))
            {
                RemoveSpecialization(spec.KeyName);
            }

            RefreshSpecDependantSkills(false);
            Out.SendUpdatePlayer();
            Out.SendUpdatePoints();
            Out.SendUpdatePlayerSkills(true);
        }

        /// <summary>
        /// Remove all Champion levels and XP from this character.
        /// </summary>
        public virtual void RemoveChampionLevels()
        {
            ChampionExperience = 0;
            ChampionLevel = 0;

            RespecChampionSkills();
        }

        /// <summary>
        /// Holds what happens when your champion level goes up;
        /// </summary>
        public virtual void ChampionLevelUp()
        {
            ChampionLevel++;

            // If this is a pure tank then give them full power when reaching champ level 1
            if (ChampionLevel == 1 && CharacterClass.ClassType == eClassType.PureTank)
            {
                Mana = CalculateMaxMana(Level, 0);
            }

            RefreshSpecDependantSkills(true);
            Out.SendUpdatePlayerSkills(true);

            Notify(GamePlayerEvent.ChampionLevelUp, this);
            Out.SendMessage("You have gained one champion level!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            Out.SendUpdatePlayer();
            Out.SendUpdatePoints();
            _ = MaxHealth;
            _ = MaxMana;
            _ = MaxEndurance;
        }

        #endregion

        #region Master levels

        /// <summary>
        /// The maximum ML level a player can reach
        /// </summary>
        public const int ML_MAX_LEVEL = 10;

        /// <summary>
        /// Amount of MLXP required for ML validation. MLXP reset at every ML.
        /// </summary>
        private static readonly long[] MLXPLevel =
        {
            0, //xp tp level 0
            32000, //xp to level 1
            32000, // xp to level 2
            32000, // xp to level 3
            32000, // xp to level 4
            32000, // xp to level 5
            32000, // xp to level 6
            32000, // xp to level 7
            32000, // xp to level 8
            32000, // xp to level 9
            32000, // xp to level 10
        };

        /// <summary>
        /// Get the amount of XP needed for a ML
        /// </summary>
        /// <param name="ml"></param>
        /// <returns></returns>
        public virtual long GetXPForML(byte ml)
        {
            if (ml > MLXPLevel.Length - 1)
                return 0;

            return MLXPLevel[ml];
        }

        /// <summary>
        /// How many steps for each Master Level
        /// </summary>
        private static readonly byte[] MLStepsForLevel =
        {
            10, // ML0 == ML1
            10, // ML1
            11,
            11,
            11,
            11,
            11,
            11,
            11,
            11,
            5, // ML10
        };

        /// <summary>
        /// Get the number of steps required for a ML
        /// </summary>
        /// <param name="ml"></param>
        /// <returns></returns>
        public virtual byte GetStepCountForML(byte ml)
        {
            if (ml > MLStepsForLevel.Length - 1)
                return 0;

            return MLStepsForLevel[ml];
        }

        /// <summary>
        /// True if player has started Master Levels
        /// </summary>
        public virtual bool MLGranted
        {
            get { return DBCharacter != null ? DBCharacter.MLGranted : false; }
            set { if (DBCharacter != null) DBCharacter.MLGranted = value; }
        }

        /// <summary>
        /// What ML line has this character chosen
        /// </summary>
        public virtual byte MLLine
        {
            get { return DBCharacter != null ? DBCharacter.ML : (byte)0; }
            set { if (DBCharacter != null) DBCharacter.ML = value; }
        }

        /// <summary>
        /// Gets and sets the last ML the player has completed.
        /// MLLevel is advanced once all steps are completed.
        /// </summary>
        public virtual int MLLevel
        {
            get { return DBCharacter != null ? DBCharacter.MLLevel : 0; }
            set { if (DBCharacter != null) DBCharacter.MLLevel = value; }
        }

        /// <summary>
        /// Gets and sets ML Experience for the current ML level
        /// </summary>
        public virtual long MLExperience
        {
            get { return DBCharacter != null ? DBCharacter.MLExperience : 0; }
            set { if (DBCharacter != null) DBCharacter.MLExperience = value; }
        }

        /// <summary>
        /// Get the number of steps completed for a ML
        /// </summary>
        /// <param name="ml"></param>
        /// <returns></returns>
        public virtual byte GetCountMLStepsCompleted(byte ml)
        {
            byte count = 0;
            int steps = GetStepCountForML(ml);

            for (byte i = 1; i <= steps; i++)
            {
                if (HasFinishedMLStep(ml, i))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// Check ML step completition.
        /// Arbiter checks this to see if player is eligible to advance to the next Master Level.
        /// </summary>
        public virtual bool HasFinishedMLStep(int mlLevel, int step)
        {
            // No steps registered so false
            if (m_mlSteps == null) return false;

            // Current ML Level >= required ML, so true
            if (MLLevel >= mlLevel) return true;

            // Check current registered steps
            foreach (DbCharacterXMasterLevel mlStep in m_mlSteps)
            {
                // Found so return value
                if (mlStep.MLLevel == mlLevel && mlStep.MLStep == step)
                    return mlStep.StepCompleted;
            }

            // Not found so false
            return false;
        }

        /// <summary>
        /// Sets an ML step to finished or clears it
        /// </summary>
        /// <param name="mlLevel"></param>
        /// <param name="step"></param>
        /// <param name="setFinished">(optional) false will remove the finished entry for this step</param>
        public virtual void SetFinishedMLStep(int mlLevel, int step, bool setFinished = true)
        {
            // Check current registered steps in case of previous GM rollback command
            if (m_mlSteps != null)
            {
                foreach (DbCharacterXMasterLevel mlStep in m_mlSteps)
                {
                    if (mlStep.MLLevel == mlLevel && mlStep.MLStep == step)
                    {
                        mlStep.StepCompleted = setFinished;
                        return;
                    }
                }
            }

            if (setFinished)
            {
                // Register new step
                DbCharacterXMasterLevel newStep = new DbCharacterXMasterLevel();
                newStep.Character_ID = QuestPlayerID;
                newStep.MLLevel = mlLevel;
                newStep.MLStep = step;
                newStep.StepCompleted = true;
                newStep.ValidationDate = DateTime.Now;
                m_mlSteps.Add(newStep);

                // Add it in DB
                try
                {
                    GameServer.Database.AddObject(newStep);
                }
                catch (Exception e)
                {
                    if (log.IsErrorEnabled)
                        log.Error("Error adding player " + Name + " ml step!", e);
                }

                // Refresh Window
                Out.SendMasterLevelWindow((byte)mlLevel);
            }
        }

        /// <summary>
        /// Returns the xp that are needed for the specified level
        /// </summary>
        public virtual long GetMLExperienceForLevel(int level)
        {
            if (level >= ML_MAX_LEVEL)
                return MLXPLevel[GamePlayer.ML_MAX_LEVEL - 1]; // exp for level 9, needed to get exp after 9
            if (level <= 0)
                return MLXPLevel[0];
            return MLXPLevel[level];
        }

        /// <summary>
        /// Get the Masterlevel window text for a ML and Step
        /// </summary>
        /// <param name="ml"></param>
        /// <param name="step"></param>
        /// <returns></returns>
        public virtual string GetMLStepDescription(byte ml, int step)
        {
            string description = " ";

            if (HasFinishedMLStep(ml, step))
                description = LanguageMgr.GetTranslation(Client.Account.Language, String.Format("SendMasterLevelWindow.Complete.ML{0}.Step{1}", ml, step));
            else
                description = LanguageMgr.GetTranslation(Client.Account.Language, String.Format("SendMasterLevelWindow.Uncomplete.ML{0}.Step{1}", ml, step));

            return description;
        }

        /// <summary>
        /// Get the ML title string of the player
        /// </summary>
        public virtual IPlayerTitle MLTitle
        {
            get
            {
                var title = m_titles.FirstOrDefault(ttl => ttl is MasterlevelTitle);

                if (title != null && title.IsSuitable(this))
                    return title;

                return PlayerTitleMgr.ClearTitle;
            }
        }

        #endregion

        #region Minotaur Relics
        protected MinotaurRelic m_minoRelic = null;

        /// <summary>
        /// sets or sets the Minotaur Relic of this Player
        /// </summary>
        public MinotaurRelic MinotaurRelic
        {
            get { return m_minoRelic; }
            set { m_minoRelic = value; }
        }
        #endregion

        #region Constructors
        /// <summary>
        /// Returns the string representation of the GamePlayer
        /// </summary>
        /// <returns></returns>
        public override string ToString()
        {
            return new StringBuilder(base.ToString())
                .Append(" class=").Append(CharacterClass.Name)
                .Append('(').Append(CharacterClass.ID.ToString()).Append(')')
                .ToString();
        }

        public static GamePlayer CreateTestableGamePlayer() { return CreateTestableGamePlayer(new DefaultCharacterClass()); }

        public static GamePlayer CreateTestableGamePlayer(ICharacterClass charClass) { return new GamePlayer(charClass); }

        private GamePlayer(ICharacterClass charClass) : base()
        {
            m_characterClass = charClass;
        }

        /// <summary>
        /// Creates a new player
        /// </summary>
        /// <param name="client">The GameClient for this player</param>
        /// <param name="dbChar">The character for this player</param>
        public GamePlayer(GameClient client, DbCoreCharacter dbChar) : base()
        {
            movementComponent ??= base.movementComponent as PlayerMovementComponent;
            styleComponent ??= base.styleComponent as PlayerStyleComponent;
            craftComponent = new(this);

            m_steed = new WeakRef(null);
            m_client = client;
            m_dbCharacter = dbChar;
            m_controlledHorse = new ControlledHorse(this);

            CreateInventory();
            AccountVault = new(this, 0, AccountVaultKeeper.GetDummyVaultItem(this));
            LosCheckHandler = new(this);

            m_characterClass = new DefaultCharacterClass();
            m_groupIndex = 0xFF;
            m_saveInDB = true;

            CreateStatistics();

            m_combatTimer = new(this, _ =>
            {
                if (!InCombat)
                    SpellCrafting.RefreshEquippedSpellcraftEnhancementBuffs(this);

                Out.SendUpdateMaxSpeed();
                return 0;
            });

            m_holdBreathTimer = new(this, _ =>
            {
                UpdateWaterBreathState(eWaterBreath.Drowning);
                return 0;
            });

            m_drowningTimer = new(this, DrowningTimerCallback);

            _statsSenderOnEquipmentChange = new(this);
            _statusSenderOnResourceChange = new(this);
        }

		public override void OnZoneChanged(Zone oldZone, Zone newZone)
		{
			base.OnZoneChanged(oldZone, newZone);
			SpellCrafting.HandleZoneChanged(this, oldZone, newZone);
			GameServer.Instance?.WorldManager?.WeatherManager?.OnPlayerZoneChanged(this, oldZone, newZone);

			if (Client?.Account?.PrivLevel > (int) ePrivLevel.Player && newZone != null &&
				ServerProperties.Properties.SERVER_LOS_ENABLED && !ServerLineOfSight.HasZoneGeometry(newZone))
			{
				Out.SendMessage($"[Server LoS] {newZone.Description} (zone {newZone.ID}) has no collision assets; client line of sight is used here.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
			}
		}

        /// <summary>
        /// Create this players inventory
        /// </summary>
        protected virtual void CreateInventory()
        {
            m_inventory = new GamePlayerInventory(this);
        }
        #endregion

        #region Delving
        /// <summary>
        /// Player is delving an item
        /// </summary>
        /// <param name="item"></param>
        /// <param name="delveInfo"></param>
        /// <returns>false if delve not handled</returns>
        public virtual bool DelveItem<T>(T item, List<string> delveInfo)
        {
            if (item is IGameInventoryItem)
            {
                (item as IGameInventoryItem).Delve(delveInfo, this);
            }
            else if (item is DbInventoryItem)
            {
                GameInventoryItem tempItem = GameInventoryItem.Create(item as DbInventoryItem);
                tempItem.Delve(delveInfo, this);
            }
            else if (item is DbItemTemplate)
            {
                GameInventoryItem tempItem = GameInventoryItem.Create(item as DbItemTemplate);
                tempItem.Delve(delveInfo, this);
            }
            else
            {
                delveInfo.Add("Error, unable to delve this item!");
                log.ErrorFormat("Error delving item of ClassType {0}", item.GetType().FullName);
            }

            return true;
        }

        /// <summary>
        /// Player is delving a spell
        /// </summary>
        /// <param name="output"></param>
        /// <param name="spell"></param>
        /// <param name="spellLine"></param>
        /// <returns>false if not handled here, use default delve</returns>
        public virtual bool DelveSpell(IList<string> output, Spell spell, SpellLine spellLine)
        {
            return false;
        }

        ///// <summary>
        ///// Delve a weapon style for this player
        ///// </summary>
        ///// <param name="delveInfo"></param>
        ///// <param name="style"></param>
        ///// <returns></returns>
        //public virtual void DelveWeaponStyle(IList<string> delveInfo, Style style)
        //{
        //	StyleProcessor.DelveWeaponStyle(delveInfo, style, this);
        //}

        /// <summary>
        /// Get a list of bonuses that effect this player
        /// </summary>
        public virtual ICollection<string> GetBonuses()
        {
            return this.GetBonusesInfo();
        }
        #endregion

        public virtual void SendSystemMessage(string message)
            => Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);

        #region Bodyguard
        /// <summary>
        /// True, if the player has been standing still for at least 3 seconds,
        /// else false.
        /// </summary>
        private bool IsStandingStill
        {
            get
            {
                if (IsMoving)
                    return false;

                long lastMovementTick = TempProperties.GetProperty<long>("PLAYERPOSITION_LASTMOVEMENTTICK");
                return (CurrentRegion.Time - lastMovementTick > 3000);
            }
        }

        /// <summary>
        /// This player's bodyguard (ML ability) or null, if there is none.
        /// </summary>
        public GamePlayer Bodyguard
        {
            get
            {
                var bodyguardEffects = EffectList.GetAllOfType<BodyguardEffect>();

                BodyguardEffect bodyguardEffect = bodyguardEffects.FirstOrDefault();
                if (bodyguardEffect == null || bodyguardEffect.GuardTarget != this)
                    return null;

                GamePlayer guard = bodyguardEffect.GuardSource;
                GamePlayer guardee = this;

                return (guard.IsAlive && guard.IsWithinRadius(guardee, BodyguardAbilityHandler.BODYGUARD_DISTANCE) &&
                        !guard.IsCasting && guardee.IsStandingStill)
                    ? guard
                    : null;
            }
        }
        #endregion

        public virtual bool Bolstered
        {
            get
            {
                return BolsterType != EBolsterType.None;
            }
        }
        public virtual EBolsterType BolsterType
        {
            get
            {
                if (StaticEncounterLevel > 0) return EBolsterType.StaticEncounter;
                if (this.CurrentRegionID == OldThidranki.RegionId) return EBolsterType.Thidranki;
                if (ShouldApplyOFBolster()) return EBolsterType.OldFrontiers;
                if (HasActiveDownLevel) return EBolsterType.DownLevel;
                return EBolsterType.None;
            }
        }
        public override byte LevelToUse
        {
            get
            {
                if (Bolstered)
                {
                    return BolsterLevel;
                }
                return this.Level;
            }
        }

        public long MovementUpdates { get; internal set; }
        public ConcurrentDictionary<int, Spell> BolsterSpellMap { get; set; }
        public int ZonedCount { get; set; }
        public virtual long LastWeekRps
        {
            get => m_dbCharacter?.LastWeekRps ?? 0;
            set
            {
                if (m_dbCharacter != null)
                    m_dbCharacter.LastWeekRps = value;
            }
        }
        public virtual long CurrentWeekRps
        {
            get => m_dbCharacter?.CurrentWeekRps ?? 0;
            set
            {
                if (m_dbCharacter != null)
                    m_dbCharacter.CurrentWeekRps = value;
            }
        }
        public virtual long LastMonthRps
        {
            get => m_dbCharacter?.LastMonthRps ?? 0;
            set
            {
                if (m_dbCharacter != null)
                    m_dbCharacter.LastMonthRps = value;
            }
        }
        public virtual long CurrentMonthRps
        {
            get => m_dbCharacter?.CurrentMonthRps ?? 0;
            set
            {
                if (m_dbCharacter != null)
                    m_dbCharacter.CurrentMonthRps = value;
            }
        }
        public virtual int CurrentWeekSoloKills
        {
            get => m_dbCharacter?.CurrentWeekSoloKills ?? 0;
            set
            {
                if (m_dbCharacter != null)
                    m_dbCharacter.CurrentWeekSoloKills = value;
            }
        }

        private static readonly int[] ShardSkinIDArray = new[] { 62069, 62070, 62071, 62072 };


        public virtual void OnProgressQuestStep(PlayerRewardQuestProgress quest, DQRQuestGoal step) {  }

        public void CheckBadges()
        {
            if (Client == null || Client.Account == null)
                return;

            var achievements = DOLDB<DbAchievement>.SelectObjects(DB.Column("AccountID").IsEqualTo(Client.Account.ObjectId));
            if (achievements == null)
                return;

            foreach (var badge in BadgeManager.Rewards)
            {
                if (BadgeManager.HasBadge(this, badge.BadgeRewardKey))
                    continue;

                bool completed = true;
                foreach (var req in badge.AchievementsToComplete)
                {
                    // Check if we have this achievement with sufficient count.
                    // Note: AchievementUtils.AchievementNames are strings.
                    // DbAchievement has AchievementName.
                    // We sum up counts if there are multiple entries (e.g. cross-realm?) 
                    // or just find the First matching one. 
                    // Looking at AchievementUtils, it separates by Realm.
                    // Badge requirements likely target specific achievement names which might be realm specific 
                    // (e.g. "Albion Deathblows").
                    // So we sum counts of all achievements with that name for this account.
                    
                    var totalCount = achievements
                        .Where(a => a.AchievementName == req.Key)
                        .Sum(a => a.Count);

                    if (totalCount < req.Value)
                    {
                        completed = false;
                        break;
                    }
                }

                if (completed)
                {
                    BadgeManager.AwardBadge(this, badge.BadgeRewardKey);
                }
            }
        }
    }
    public enum EBolsterType : int
    {
        None = 0,
        Thidranki = 1,
        DownLevel = 2,
        OldFrontiers = 3,
        StaticEncounter = 4
    }

    public class PlayerObjectCache
    {
        public readonly Dictionary<GameNPC, ClientService.CachedNpcValues> NpcUpdateCache = new();
        public readonly Dictionary<GameStaticItem, ClientService.CachedItemValues> ItemUpdateCache = new();
        public readonly Dictionary<GameDoorBase, long> DoorUpdateCache = new();
        public readonly Dictionary<House, long> HouseUpdateCache = new();
        public readonly HashSet<GameNPC> NpcInRangeCache = new();
        public readonly HashSet<GameStaticItem> ItemInRangeCache = new();
        public readonly HashSet<GameDoorBase> DoorInRangeCache = new();
        public readonly HashSet<House> HouseInRangeCache = new();
        public readonly Lock NpcUpdateCacheLock = new();
        public readonly Lock ItemUpdateCacheLock = new();
        public readonly Lock DoorUpdateCacheLock = new();
        public readonly Lock HouseUpdateCacheLock = new();

        public void Clear()
        {
            NpcUpdateCache.Clear();
            ItemUpdateCache.Clear();
            DoorUpdateCache.Clear();
            HouseUpdateCache.Clear();
            NpcInRangeCache.Clear();
            ItemInRangeCache.Clear();
            DoorInRangeCache.Clear();
            HouseInRangeCache.Clear();
        }
    }
}
