using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;

namespace DOL.GS.GameEvents
{
    public class StartLocation
    {
        protected int m_x;
        protected int m_y;
        protected int m_z;
        protected int m_heading;
        protected int m_region;

        public int X
        {
            get { return m_x; }
        }

        public int Y
        {
            get { return m_y; }
        }

        public int Z
        {
            get { return m_z; }
        }

        public int Heading
        {
            get { return m_heading; }
        }
        public int Region
        {
            get { return m_region; }
        }

        public StartLocation(int x, int y, int z, int heading, int region)
        {
            m_x = x;
            m_y = y;
            m_z = z;
            m_heading = heading;
            m_region = region;
        }
    }

    /// <summary>
    /// Moves new created Characters to the starting location based on region, class and race
    /// </summary>
    public static class StartupLocations
	{
		/// <summary>
		/// Declare a logger for this class.
		/// </summary>
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		/// <summary>
		/// Cached DB Startup Location
		/// </summary>
		private static readonly List<StartupLocation> m_cachedLocations = new List<StartupLocation>();

		/// <summary>
		/// Current Game Request Tutorial Region ID.
		/// </summary>
		private const int TUTORIAL_REGIONID = 27;
		
		[ScriptLoadedEvent]
		public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
		{
			GameEventMgr.AddHandler(DatabaseEvent.CharacterCreated, new DOLEventHandler(CharacterCreation));
			GameEventMgr.AddHandler(DatabaseEvent.CharacterSelected, new DOLEventHandler(CharacterSelection));
			
			InitStartupLocation();
			
			if (log.IsInfoEnabled)
				log.Info("StartupLocations initialized");
		}

		[ScriptUnloadedEvent]
		public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
		{
			GameEventMgr.RemoveHandler(DatabaseEvent.CharacterCreated, new DOLEventHandler(CharacterCreation));
			GameEventMgr.RemoveHandler(DatabaseEvent.CharacterSelected, new DOLEventHandler(CharacterSelection));
		}
        public static int LocDirectionToHeading(int dir)
        {
            return (int)((dir + 180) % 360 * 4096.0 / 360.0);
        }

        /// <summary>
        /// Converts zone coordinate to region
        /// </summary>
        /// <param name="zone">zone coordinate</param>
        /// <param name="zoneOff">zone offset in the region</param>
        /// <returns>region coordinate</returns>
        public static int ZoneToRegion(int zone, int zoneOff)
        {
            return zone + zoneOff * 8192;
        }

        /// <summary>
        /// Gets the i50 event spawn location based on realm.
        /// </summary>
        /// <param name="realm">Realm ID (1=Albion, 2=Midgard, 3=Hibernia)</param>
        /// <returns>i50 spawn location or null if realm is not recognized</returns>
        private static StartLocation GetI50SpawnLocation(int realm)
        {
            return realm switch
            {
                (int)eRealm.Albion => new StartLocation(584176, 480125, 2496, 1633, 239),
                (int)eRealm.Midgard => new StartLocation(764990, 672370, 5736, 2006, 240),
                (int)eRealm.Hibernia => new StartLocation(336681, 422545, 5188, 1709, 241),
                _ => null
            };
        }

        public static HybridDictionary[] ClassicLocations = null;
        private static HybridDictionary[] ShroudedIslesLocations = null;
        public static HybridDictionary MainTownStartingLocations = null;
        public static bool InitLocationTables()
        {
            try
            {
                int size = (int)eRace._Last + 1;

                ClassicLocations = new HybridDictionary[size];
                ShroudedIslesLocations = new HybridDictionary[size];

                for (int i = 0; i < size; i++)
                {
                    ClassicLocations[i] = new HybridDictionary();
                    ShroudedIslesLocations[i] = new HybridDictionary();
                }

                int hibregion = 200;
                int midregion = 240;
                int albregion = 1;
                
                #region albion
                //Briton
                ClassicLocations[(int) eRace.Briton][(int) eCharacterClass.AlbionRogue] =
	                new StartLocation(559498, 510882, 2488, 3075, albregion);
                ClassicLocations[(int) eRace.Briton][(int) eCharacterClass.Acolyte] =
	                new StartLocation(574370, 529651, 2902, 2734, albregion);
                ClassicLocations[(int) eRace.Briton][(int) eCharacterClass.Fighter] =
	                new StartLocation(573886, 530605, 2933, 1042, albregion);
                ClassicLocations[(int) eRace.Briton][(int) eCharacterClass.Mage] =
	                new StartLocation(472934, 628136, 2048, 473, albregion);
                ClassicLocations[(int) eRace.Briton][(int) eCharacterClass.Elementalist] =
	                new StartLocation(561837, 512348, 2460, 146, albregion);
                ClassicLocations[(int) eRace.Briton][(int) eCharacterClass.Disciple] =
	                new StartLocation(508430, 476311, 2304, 3072, albregion);
                
                //Avalonian
                ClassicLocations[(int) eRace.Avalonian][(int) eCharacterClass.Mage] =
	                new StartLocation(497575, 587640, 2308, 2463, albregion);
                ClassicLocations[(int) eRace.Avalonian][(int) eCharacterClass.Elementalist] =
	                new StartLocation(497361, 587818, 2308, 524, albregion);
                ClassicLocations[(int) eRace.Avalonian][(int) eCharacterClass.Fighter] =
	                new StartLocation(472994, 628190, 2048, 460, albregion);
                ClassicLocations[(int) eRace.Avalonian][(int) eCharacterClass.Acolyte] =
	                new StartLocation(473049, 628250, 2048, 457, albregion);
                
                //Highlander
                ClassicLocations[(int) eRace.Highlander][(int) eCharacterClass.Acolyte] =
	                new StartLocation(503579, 474769, 2828, 3894, albregion);
                ClassicLocations[(int) eRace.Highlander][(int) eCharacterClass.Fighter] =
	                new StartLocation(508434, 476163, 2304, 3058, albregion);
                ClassicLocations[(int) eRace.Highlander][(int) eCharacterClass.AlbionRogue] =
	                new StartLocation(530618, 480784, 2202, 2264, albregion);

                //Saracen
                ClassicLocations[(int) eRace.Saracen][(int) eCharacterClass.AlbionRogue] =
	                new StartLocation(493534, 592776, 1948, 3531, albregion);
                ClassicLocations[(int) eRace.Saracen][(int) eCharacterClass.Fighter] =
	                new StartLocation(493434, 592693, 1948, 1646, albregion);
                ClassicLocations[(int) eRace.Saracen][(int) eCharacterClass.Mage] =
	                new StartLocation(530534, 479974, 2251, 2603, albregion);
                ClassicLocations[(int) eRace.Saracen][(int) eCharacterClass.Disciple] =
	                new StartLocation(508436, 476314, 2304, 3059, albregion);
                
                //Inconnu
                ClassicLocations[(int) eRace.Inconnu][(int) eCharacterClass.AlbionRogue] =
	                new StartLocation(559648, 511309, 2456, 2059, albregion);
                ClassicLocations[(int) eRace.Inconnu][(int) eCharacterClass.Fighter] =
	                new StartLocation(472984, 628203, 2048, 439, albregion);
                ClassicLocations[(int) eRace.Inconnu][(int) eCharacterClass.Mage] =
	                new StartLocation(530547, 479966, 2251, 2607, albregion);
                ClassicLocations[(int) eRace.Inconnu][(int) eCharacterClass.Disciple] =
	                new StartLocation(508430, 476311, 2304, 3072, albregion);
                
                //Halfogre
                ClassicLocations[(int) eRace.HalfOgre][(int) eCharacterClass.Mage] =
	                new StartLocation(497587, 587632, 2408, 2405, albregion);
                ClassicLocations[(int) eRace.HalfOgre][(int) eCharacterClass.Fighter] =
	                new StartLocation(472984, 628207, 2048, 450, albregion);
                ClassicLocations[(int) eRace.HalfOgre][(int) eCharacterClass.Elementalist] =
	                new StartLocation(497349, 587833, 2308, 529, albregion);
				
                #endregion
                
                #region hibernia
                //Celt
                ClassicLocations[(int) eRace.Celt][(int) eCharacterClass.Forester] =
	                new StartLocation(340932, 593613, 5464, 790, hibregion);
                ClassicLocations[(int) eRace.Celt][(int) eCharacterClass.Guardian] =
	                new StartLocation(296477, 641459, 4848, 2532, hibregion);
                ClassicLocations[(int) eRace.Celt][(int) eCharacterClass.Naturalist] =
	                new StartLocation(294770, 641654, 4848, 1815, hibregion);
                ClassicLocations[(int) eRace.Celt][(int) eCharacterClass.Stalker] =
	                new StartLocation(342450, 592632, 5456, 4033, hibregion);
                ClassicLocations[(int) eRace.Celt][(int) eCharacterClass.Magician] =
	                new StartLocation(341537, 592188, 5456, 3009, hibregion);
                
                //Firbolg
                ClassicLocations[(int) eRace.Firbolg][(int) eCharacterClass.Forester] =
	                new StartLocation(340932, 593613, 5464, 790, hibregion);
                ClassicLocations[(int) eRace.Firbolg][(int) eCharacterClass.Guardian] =
	                new StartLocation(341533, 467755, 5200, 1956, hibregion);
                ClassicLocations[(int) eRace.Firbolg][(int) eCharacterClass.Naturalist] =
	                new StartLocation(340874, 467148, 5200, 2045, hibregion);
                
                //Elf
                ClassicLocations[(int) eRace.Elf][(int) eCharacterClass.Guardian] =
	                new StartLocation(342085, 591629, 5456, 393, hibregion);
                ClassicLocations[(int) eRace.Elf][(int) eCharacterClass.Magician] =
	                new StartLocation(346071, 490866, 5200, 2991, hibregion);
                ClassicLocations[(int) eRace.Elf][(int) eCharacterClass.Stalker] =
	                new StartLocation(347576, 491271, 5235, 3090, hibregion);
                
                //Lurikeen
                ClassicLocations[(int) eRace.Lurikeen][(int) eCharacterClass.Guardian] =
	                new StartLocation(346359, 490660, 5318, 3061, hibregion);
                ClassicLocations[(int) eRace.Lurikeen][(int) eCharacterClass.Magician] =
	                new StartLocation(295660, 641635, 4848, 2126, hibregion);
                ClassicLocations[(int) eRace.Lurikeen][(int) eCharacterClass.Stalker] =
	                new StartLocation(341378, 468873, 5200, 3597, hibregion);

                //Sylvan
                ClassicLocations[(int) eRace.Sylvan][(int) eCharacterClass.Forester] =
	                new StartLocation(340932, 593613, 5464, 790, hibregion);
                ClassicLocations[(int) eRace.Sylvan][(int) eCharacterClass.Guardian] =
	                new StartLocation(341534, 467825, 5200, 2071, hibregion);
                ClassicLocations[(int) eRace.Sylvan][(int) eCharacterClass.Naturalist] =
	                new StartLocation(294773, 641657, 5200, 2071, hibregion);
                
                
                //Shar
                ClassicLocations[(int) eRace.Shar][(int) eCharacterClass.Stalker] =
	                new StartLocation(342448, 592618, 5456, 4077, hibregion);
                ClassicLocations[(int) eRace.Shar][(int) eCharacterClass.Magician] =
	                new StartLocation(341532, 592191, 5456, 3031, hibregion);
                ClassicLocations[(int) eRace.Shar][(int) eCharacterClass.Guardian] =
	                new StartLocation(296493, 641470, 4848, 2437, hibregion);
                
                #endregion
                
                #region midgard
                //Norseman
                ClassicLocations[(int) eRace.Norseman][(int) eCharacterClass.Viking] =
	                new StartLocation(774703, 753778, 4600, 2298, midregion);
                ClassicLocations[(int) eRace.Norseman][(int) eCharacterClass.Seer] =
	                new StartLocation(797841, 892733, 4744, 2155, midregion);
                ClassicLocations[(int) eRace.Norseman][(int) eCharacterClass.Mystic] =
	                new StartLocation(775526, 753979, 4600, 2316, midregion);
                ClassicLocations[(int) eRace.Norseman][(int) eCharacterClass.MidgardRogue] =
	                new StartLocation(774196, 757099, 4600, 726, midregion);
                
                //Troll
                ClassicLocations[(int) eRace.Troll][(int) eCharacterClass.Viking] =
	                new StartLocation(797622, 893745, 4744, 3458, midregion);
                ClassicLocations[(int) eRace.Troll][(int) eCharacterClass.Seer] =
	                new StartLocation(797840, 892735, 4744, 2115, midregion);
                ClassicLocations[(int) eRace.Troll][(int) eCharacterClass.Mystic] =
	                new StartLocation(775535, 753981, 4600, 2258, midregion);
                
                //Dwarf
                ClassicLocations[(int) eRace.Dwarf][(int) eCharacterClass.Viking] =
	                new StartLocation(805905, 724256, 4680, 2597, midregion);
                ClassicLocations[(int) eRace.Dwarf][(int) eCharacterClass.Seer] =
	                new StartLocation(773756, 755378, 4600, 1370, midregion);
                ClassicLocations[(int) eRace.Dwarf][(int) eCharacterClass.Mystic] =
	                new StartLocation(803371, 726986, 4680, 1251, midregion);
                ClassicLocations[(int) eRace.Dwarf][(int) eCharacterClass.MidgardRogue] =
	                new StartLocation(805797, 701907, 4960, 3825, midregion);
                
                //Kobold
                ClassicLocations[(int) eRace.Kobold][(int) eCharacterClass.Viking] =
	                new StartLocation(749859, 816955, 4418, 3544, midregion);
                ClassicLocations[(int) eRace.Kobold][(int) eCharacterClass.Seer] =
	                new StartLocation(805776, 701551, 4960, 2320, midregion);
                ClassicLocations[(int) eRace.Kobold][(int) eCharacterClass.Mystic] =
	                new StartLocation(749025, 814719, 4408, 2085, midregion);
                ClassicLocations[(int) eRace.Kobold][(int) eCharacterClass.MidgardRogue] =
	                new StartLocation(748750, 816393, 4408, 1001, midregion);
                
                //Valkyn
                ClassicLocations[(int) eRace.Valkyn][(int) eCharacterClass.Viking] =
	                new StartLocation(774705, 753760, 4600, 2250, midregion);
                ClassicLocations[(int) eRace.Valkyn][(int) eCharacterClass.Mystic] =
	                new StartLocation(749028, 814729, 4408, 2059, midregion);
                ClassicLocations[(int) eRace.Valkyn][(int) eCharacterClass.MidgardRogue] =
	                new StartLocation(803279, 725791, 4680, 1478, midregion);
                
                //Frostalf
                ClassicLocations[(int) eRace.Frostalf][(int) eCharacterClass.Viking] =
	                new StartLocation(774707, 753777, 4600, 2232, midregion);
                ClassicLocations[(int) eRace.Frostalf][(int) eCharacterClass.Seer] =
	                new StartLocation(748427, 815916, 4408, 652, midregion);
                ClassicLocations[(int) eRace.Frostalf][(int) eCharacterClass.Mystic] =
	                new StartLocation(775532, 753977, 4600, 2316, midregion);
				
                #endregion

            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error("InitLocationTables", e);
                return false;
            }

            return true;
        }


        /// <summary>
        /// Init Startup Location Static Cache
        /// </summary>
        [RefreshCommand]
		public static void InitStartupLocation()
		{
            InitLocationTables();

            m_cachedLocations.Clear();
			foreach (var obj in GameServer.Database.SelectAllObjects<StartupLocation>())
				m_cachedLocations.Add(obj);
		}

		/// <summary>
		/// Change location on character creation
		/// </summary>
		public static void CharacterCreation(DOLEvent ev, object sender, EventArgs args)
		{
			// Check Args
			var chArgs = args as CharacterEventArgs;

			if (chArgs == null)
				return;

			DbCoreCharacter ch = chArgs.Character;

			try
			{
				StartLocation loc = null;
				GameClient client = chArgs.GameClient;

				// During i50 event: auto-set i50 mode if not already set and apply i50 spawn location
				if (Properties.I50_EVENT_ACTIVE && ((CharacterMode)ch.CharacterModes & CharacterMode.I50) != CharacterMode.I50)
				{
					ch.CharacterModes = (int)CharacterMode.I50;
					loc = GetI50SpawnLocation(ch.Realm);
				}
				else if (ch.Region == 27) // tutorial all realms use the same region
                {
                    switch (ch.Realm)
                    {
                        case 1: // alb
                            loc = new StartLocation(95644, 101313, 5340, 1024, 27);
                            break;
                        case 2: // mid
                            loc = new StartLocation(226716, 232385, 5340, 1024, 27);
                            break;
                        case 3: // hib
                            loc = new StartLocation(357788, 363457, 5340, 1024, 27);
                            break;
                    }
                }
                else 
                {
                    loc = (StartLocation)ClassicLocations[ch.Race][ch.Class];
                }


                //i50 alpha
                /*
                switch (ch.Realm)
                {
                    case 1:
                        loc = new StartLocation(561195, 511534, 2360, 849, 239);
                        break;
                    case 2:
                        loc = new StartLocation(804565, 723119, 4680, 3946, 240);
                        break;
                    case 3:
                        loc = new StartLocation(344652, 490396, 5192, 3255, 241);
                        break;
                }*/


                if (loc == null)
                {
                    log.Warn("startup location not found: account=" + ch.AccountName + "; char name=" + ch.Name + "; region=" + ch.Region + "; realm=" + ch.Realm + "; class=" + ch.Class + " (" + (eCharacterClass)ch.Class + "); race=" + ch.Race + " (" + (eRace)ch.Race + ")");
                }
                else
                {
                    // can't change region on char creation, that is hardcoded in the client
                    ch.Xpos = loc.X;
                    ch.Ypos = loc.Y;
                    ch.Zpos = loc.Z;
                    if (ch.Realm == (int)eRealm.Albion)
                    {
                        ch.Region = (int)ERegion.AlbionMainland;
                    } else if (ch.Realm == (int)eRealm.Midgard)
                    {
                        ch.Region = (int)ERegion.MidgardMainland;
                    } else if (ch.Realm == (int)eRealm.Hibernia)
                    {
                        ch.Region = (int)ERegion.HiberniaMainland;
                    }
                    ch.Direction = loc.Heading;
                }

                BindCharacter(ch);
                /*
				var availableLocation = GetAllStartupLocationForCharacter(ch, chArgs.GameClient.Version);

				StartupLocation dbStartupLocation = null;
				
				// get the first entry according to Tutorial Enabling.
				foreach (var location in availableLocation)
				{
					dbStartupLocation = location;
					break;
				}

				if (dbStartupLocation == null)
				{
					log.WarnFormat("startup location not found: account={0}; char name={1}; region={2}; realm={3}; class={4} ({5}); race={6} ({7}); version={8}",
						ch.AccountName, ch.Name, ch.Region, ch.Realm, ch.Class, (eCharacterClass) ch.Class, ch.Race, (eRace)ch.Race, chArgs.GameClient.Version);
				}
				else
				{
					ch.Xpos = dbStartupLocation.XPos;
					ch.Ypos = dbStartupLocation.YPos;
					ch.Zpos = dbStartupLocation.ZPos;
					ch.Region = dbStartupLocation.Region;
					ch.Direction = dbStartupLocation.Heading;
					BindCharacter(ch);
				}*/
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.ErrorFormat("StartupLocations script: error changing location. account={0}; char name={1}; region={2}; realm={3}; class={4} ({5}); race={6} ({7}); version={8}; {9}",
						ch.AccountName, ch.Name, ch.Region, ch.Realm, ch.Class, (eCharacterClass) ch.Class, ch.Race, (eRace)ch.Race, chArgs.GameClient.Version, e);
			}
		}

		/// <summary>
		/// Change location on character selection if it has any wrong values...
		/// </summary>
		public static void CharacterSelection(DOLEvent ev, object sender, EventArgs args)
		{
			// Check Args
			var chArgs = args as CharacterEventArgs;

			if (chArgs == null)
				return;

			DbCoreCharacter ch = chArgs.Character;

				// During i50 event: auto-set i50 mode if not already set and apply i50 spawn location
				if (Properties.I50_EVENT_ACTIVE && ((CharacterMode)ch.CharacterModes & CharacterMode.I50) != CharacterMode.I50)
				{
					ch.CharacterModes = (int)CharacterMode.I50;
					StartLocation i50Loc = GetI50SpawnLocation(ch.Realm);
					if (i50Loc != null)
					{
						ch.Xpos = i50Loc.X;
						ch.Ypos = i50Loc.Y;
						ch.Zpos = i50Loc.Z;
						ch.Region = i50Loc.Region;
						ch.Direction = i50Loc.Heading;
						BindCharacter(ch);
						GameServer.Database.SaveObject(ch);
						return;
					}
				}

				// check if location looks ok.
				if (ch.Xpos == 0 && ch.Ypos == 0 && ch.Zpos == 0)
				{
					// This character needs to be fixed !
					CharacterCreation(ev, sender, args);
					GameServer.Database.SaveObject(ch);
					return;
				}

			// check if bind looks ok.
			if (ch.BindXpos == 0 && ch.BindYpos == 0 && ch.BindZpos == 0)
			{
				// This Bind needs to be fixed !
				BindCharacter(ch);
				GameServer.Database.SaveObject(ch);
			}
		}
		
		public static IList<StartupLocation> GetAllStartupLocationForCharacter(DbCoreCharacter ch, GameClient.eClientVersion cli)
		{
			return m_cachedLocations.Where(sl => sl.MinVersion <= (int)cli)
				.Where(sl => sl.ClassID == 0 || sl.ClassID == ch.Class)
				.Where(sl => sl.RaceID == 0 || sl.RaceID == ch.Race)
				.Where(sl => sl.RealmID == 0 || sl.RealmID == ch.Realm)
				.Where(sl => sl.ClientRegionID == 0 || sl.ClientRegionID == ch.Region)
				.OrderByDescending(sl => sl.MinVersion).ThenByDescending(sl => sl.ClientRegionID)
				.ThenByDescending(sl => sl.RealmID).ThenByDescending(sl => sl.ClassID)
				.ThenByDescending(sl => sl.RaceID).ToList();
		}
		
		public static StartupLocation GetNonTutorialLocation(GamePlayer player)
		{
			try
			{
				return GetAllStartupLocationForCharacter(player.Client.Account.Characters[player.Client.ActiveCharIndex], player.Client.Version).First(sl => sl.ClientRegionID != TUTORIAL_REGIONID);
			}
			catch
			{
				return null;
			}
				
		}

		/// <summary>
		/// Binds character to current location
		/// </summary>
		/// <param name="ch"></param>
		public static void BindCharacter(DbCoreCharacter ch)
		{
			ch.BindRegion = ch.Region;
			ch.BindHeading = ch.Direction;
			ch.BindXpos = ch.Xpos;
			ch.BindYpos = ch.Ypos;
			ch.BindZpos = ch.Zpos;
		}
	}
}
