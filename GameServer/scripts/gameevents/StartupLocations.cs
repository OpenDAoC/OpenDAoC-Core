/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */
/*
 * Author:	code by Noret, locations by Avatarius
 * Date:	19.07.2004
 * This script should be put in /scripts/gameevents directory.
 * This event script changes starting location of created characters
 * based on region, class and race
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using log4net;

using DOL.Database;
using DOL.Events;
using DOL.GS;
using System.Collections.Specialized;
using DOL.GS.API;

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
		private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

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
        private static HybridDictionary[] ClassicLocations = null;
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
                int midregion = 100;
                int albregion = 1;
                
                #region hibernia
                //Sylvan
                ClassicLocations[(int) eRace.Sylvan][(int) eCharacterClass.Forester] =
	                new StartLocation(340922, 593628, 5464, 896, hibregion);
                ClassicLocations[(int) eRace.Sylvan][(int) eCharacterClass.Guardian] =
	                new StartLocation(341534, 467825, 5200, 2071, hibregion);
                ClassicLocations[(int) eRace.Sylvan][(int) eCharacterClass.Naturalist] =
	                new StartLocation(294773, 641657, 5200, 2071, hibregion);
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
			
			DOLCharacters ch = chArgs.Character;
			
			try
			{
                StartLocation loc = null;
                GameClient client = chArgs.GameClient;
                if (ch.Region == 27) // tutorial all realms use the same region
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
                        ch.Region = 1;
                    } else if (ch.Realm == (int)eRealm.Midgard)
                    {
                        ch.Region = 100;
                    } else if (ch.Realm == (int)eRealm.Hibernia)
                    {
                        ch.Region = 200;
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
					if (ServerProperties.Properties.EVENT_THIDRANKI || ServerProperties.Properties.EVENT_PVP)
						continue;
					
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
					Console.WriteLine("startup location: account={0}; char name={1}; region={2}; realm={3}; class={4} ({5}); race={6} ({7}); version={8}",
						ch.AccountName, ch.Name, ch.Region, ch.Realm, ch.Class, (eCharacterClass) ch.Class, ch.Race, (eRace)ch.Race, chArgs.GameClient.Version); 
				}		*/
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
			
			DOLCharacters ch = chArgs.Character;
			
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
		
		public static IList<StartupLocation> GetAllStartupLocationForCharacter(DOLCharacters ch, GameClient.eClientVersion cli)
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
		public static void BindCharacter(DOLCharacters ch)
		{
			ch.BindRegion = ch.Region;
			ch.BindHeading = ch.Direction;
			ch.BindXpos = ch.Xpos;
			ch.BindYpos = ch.Ypos;
			ch.BindZpos = ch.Zpos;
		}
	}
}
