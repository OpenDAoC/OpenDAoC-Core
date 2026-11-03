using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
	/// <summary>
	/// AbstractArea extend this if you wish to implement e new custom area.
	/// For examples see Area.Cricle, Area.Square
	/// </summary>
	public abstract class AbstractArea : IArea, ITranslatableObject
	{
		protected DbArea m_dbArea = null;
		/// <summary>Stable Area table ObjectId used by typed quest/runtime references.</summary>
		public string DatabaseObjectId => m_dbArea?.ObjectId;
		protected bool m_canBroadcast = false;
		/// <summary>
		/// Variable holding whether or not players can broadcast in this area
		/// </summary>
		public bool CanBroadcast
		{
			get { return m_canBroadcast; }
			set { m_canBroadcast = value; }
		}

		protected bool m_displayMessage = true;
		/// <summary>
		/// Display entered message
		/// </summary>
		public virtual bool DisplayMessage
		{
			get { return m_displayMessage; }
			set { m_displayMessage = value; }
		}

		protected bool m_safeArea = false;
		/// <summary>
		/// Can players be attacked by other players in this area
		/// </summary>
		public virtual bool IsSafeArea
		{
			get { return m_safeArea; }
			set { m_safeArea = value; }
		}

		/// <summary>
		/// Constant holding max number of areas per zone, increase if more ares are needed,
		/// this will slightly increase memory usage on server
		/// </summary>
		public const ushort MAX_AREAS_PER_ZONE = 100;

		/// <summary>
		/// The ID of the Area eg. 15 ( == index in Region.m_areas array)
		/// </summary>
		protected ushort m_ID;

        /// <summary>
        /// Holds the translation id
        /// </summary>
        protected string m_translationId;

		/// <summary>
		/// The description of the Area eg. "Camelot Hills"
		/// </summary>
		protected string m_Description;

		/// <summary>
		/// The area sound to play on enter/leave events
		/// </summary>
		protected byte m_sound;

		/// <summary>
		/// Constructs a new AbstractArea
		/// </summary>
		/// <param name="desc"></param>
		public AbstractArea(string desc)
		{
			m_Description = desc;
		}

		public AbstractArea()
			: base()
		{
		}

		/// <summary>
		/// Returns the ID of this Area
		/// </summary>
		public ushort ID
		{
			get { return m_ID; }
			set { m_ID = value; }
		}

        public virtual LanguageDataObject.eTranslationIdentifier TranslationIdentifier
        {
            get { return LanguageDataObject.eTranslationIdentifier.eArea; }
        }

        /// <summary>
        /// Gets or sets the translation id
        /// </summary>
        public string TranslationId
        {
            get { return m_translationId; }
            set { m_translationId = (value == null ? "" : value); }
        }

		/// <summary>
		/// Return the description of this Area
		/// </summary>
		public string Description
		{
			get { return m_Description; }
		}

		/// <summary>
		/// Gets or sets the area sound
		/// </summary>
		public byte Sound
		{
			get { return m_sound; }
			set { m_sound = value; }
		}

		#region Event handling

		public void UnRegisterPlayerEnter(DOLEventHandler callback)
		{
			GameEventMgr.RemoveHandler(this, AreaEvent.PlayerEnter, callback);
		}

		public void UnRegisterPlayerLeave(DOLEventHandler callback)
		{
			GameEventMgr.RemoveHandler(this, AreaEvent.PlayerLeave, callback);
		}

		public void RegisterPlayerEnter(DOLEventHandler callback)
		{
			GameEventMgr.AddHandler(this, AreaEvent.PlayerEnter, callback);
		}

		public void RegisterPlayerLeave(DOLEventHandler callback)
		{
			GameEventMgr.AddHandler(this, AreaEvent.PlayerLeave, callback);
		}
		#endregion

		/// <summary>
		/// Checks wether area intersects with given zone
		/// </summary>
		/// <param name="zone"></param>
		/// <returns></returns>
		public abstract bool IsIntersectingZone(Zone zone);

		/// <summary>
		/// Checks wether given spot is within areas boundaries or not
		/// </summary>
		/// <param name="spot"></param>
		/// <returns></returns>
		public abstract bool IsContaining(IPoint3D spot);

		public abstract bool IsContaining(IPoint3D spot, bool checkZ);

		public abstract bool IsContaining(int x, int y, int z);

		public abstract bool IsContaining(int x, int y, int z, bool checkZ);

		/// <summary>
		/// Called whenever a player leaves the given area
		/// </summary>
		/// <param name="player"></param>
		public virtual void OnPlayerLeave(GamePlayer player)
		{
            if (m_displayMessage && Description != null && Description != string.Empty)
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractArea.Left", Description),
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);

			player.Notify(AreaEvent.PlayerLeave, this, new AreaEventArgs(this, player));
		}

		/// <summary>
		/// Called whenever a player enters the given area
		/// </summary>
		/// <param name="player"></param>
		public virtual void OnPlayerEnter(GamePlayer player)
		{
			if (m_displayMessage && !string.IsNullOrEmpty(Description))
			{
                string description = Description;
                string screenDescription = description;

                var translation = LanguageMgr.GetTranslation(player, this) as DbLanguageArea;
                if (translation != null)
                {
                    if (!string.IsNullOrEmpty(translation.Description))
                        description = translation.Description;

                    if (!string.IsNullOrEmpty(translation.ScreenDescription))
                        screenDescription = translation.ScreenDescription;
                }

                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractArea.Entered", description),
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);

				//Changed by Apo 9. August 2010: Areas never send an screen description, but we will support it with an server property
                if (ServerProperties.Properties.DISPLAY_AREA_ENTER_SCREEN_DESC)
                    player.Out.SendMessage(screenDescription, eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
			}
			if (Sound != 0)
			{
				player.Out.SendRegionEnterSound(Sound);
			}
			player.Notify(AreaEvent.PlayerEnter, this, new AreaEventArgs(this, player));
		}

		public abstract void LoadFromDatabase(DbArea area);
	}
}
