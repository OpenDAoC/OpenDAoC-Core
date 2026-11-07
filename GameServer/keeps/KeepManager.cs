using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;

namespace DOL.GS.Keeps
{
	/// <summary>
	/// The default KeepManager
	/// The manager that keeps track of the keeps and stuff.. in the future.
	/// Right now it just has some utilities.
	/// </summary>
	public class DefaultKeepManager : IKeepManager
	{
		/// <summary>
		/// list of all keeps
		/// </summary>
		protected Dictionary<int, AbstractGameKeep> m_keepList = new();
		private static readonly HashSet<int> DisabledKeepIds = new()
		{
			124, 126, 125, 134, 127, 128
			// Lamfhota, Dagda, Mjollner, Grallarhorn, Excalibur, Myrddin
		};

		public virtual Dictionary<int, AbstractGameKeep> Keeps => m_keepList;

		protected List<DbBattleground> m_battlegrounds = new List<DbBattleground>();
		private readonly Dictionary<string, List<DbKeepHookPoint>> m_hookPointDefinitions = new();

		public const int DEFAULT_FRONTIERS_REGION = 163; // New Frontiers

		public List<uint> m_frontierRegionsList = new List<uint>();

		public virtual List<uint> FrontierRegionsList
		{
			get { return m_frontierRegionsList; }
		}

		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		public Logging.Logger Log
		{
			get { return log; }
		}
        
        private static DefaultKeepManager _instance;
        
        public static DefaultKeepManager Instance 
		{ 
			get 
			{
				if (_instance == null)
					_instance = new DefaultKeepManager();
				return _instance;
			}
			private set { _instance = value; }
		}

		/// <summary>
		/// load all keeps from the DB
		/// </summary>
		/// <returns></returns>
		public virtual bool Load()
		{
			// first check the regions we manage
			foreach (Region r in WorldMgr.Regions.Values)
			{
				if (r.IsFrontier)
					m_frontierRegionsList.Add(r.ID);
			}

			// default to NF if no frontier regions found
			if (m_frontierRegionsList.Count == 0)
				m_frontierRegionsList.Add(DEFAULT_FRONTIERS_REGION);

			ClothingMgr.LoadTemplates();

			//Dinberg - moved this here, battlegrounds must be loaded before keepcomponents are.
			LoadBattlegroundCaps();

			if (!ServerProperties.Properties.LOAD_KEEPS)
				return true;

			m_keepList.Clear();

			var keeps = GameServer.Database.SelectAllObjects<DbKeep>();
			foreach (DbKeep datakeep in keeps)
			{
				if (DisabledKeepIds.Contains(datakeep.KeepID))
				{
					log.Info($"Skipping keep {datakeep.KeepID} ({datakeep.Name}) because it is hardcoded as disabled.");
					continue;
				}

				Region keepRegion = WorldMgr.GetRegion(datakeep.Region);
				if (keepRegion == null)
					continue;
				
				AbstractGameKeep keep;
				// if ((datakeep.KeepID >> 8) != 0 || ((datakeep.KeepID & 0xFF) > 150))
				// {
				// 	keep = keepRegion.CreateGameKeepTower();
				// }
				// else
				// {
					
				// set SkinType to 99 for relic keeps
				keep = datakeep.SkinType == 99 ? keepRegion.CreateRelicGameKeep() : keepRegion.CreateGameKeep();
						
				// }

				keep.Load(datakeep);
				RegisterKeep(datakeep.KeepID, keep);
			}

			// This adds owner keeps to towers / portal keeps
			// foreach (AbstractGameKeep keep in m_keepList.Values)
			// {
			// 	GameKeepTower tower = keep as GameKeepTower;
			// 	if (tower != null)
			// 	{
			// 		int index = tower.KeepID & 0xFF;
			// 		GameKeep ownerKeep = GetKeepByID(index) as GameKeep;
			// 		if (ownerKeep != null)
			// 		{
			// 			ownerKeep.AddTower(tower);
			// 		}
			// 		tower.Keep = ownerKeep;
			// 		tower.OwnerKeepID = index;
			//
			// 		if (tower.OwnerKeepID < 10)
			// 		{
			// 			log.WarnFormat("Tower.OwnerKeepID < 10 for KeepID {0}. Doors on this tower will not be targetable! ({0} & 0xFF < 10). Choose a different KeepID to correct this issue.", tower.KeepID);
			// 		}
			// 	}
			// }
			if (ServerProperties.Properties.USE_NEW_KEEPS == 2)
				log.ErrorFormat("ServerProperty USE_NEW_KEEPS is actually set to 2 but it is no longer used. Loading as if he were 0 but please set to 0 or 1 !");
				    
			// var keepcomponents = default(IList<DBKeepComponent>); Why was this done this way rather than being strictly typed?
			IList<DbKeepComponent> keepcomponents = null;

			if (ServerProperties.Properties.USE_NEW_KEEPS == 0 || ServerProperties.Properties.USE_NEW_KEEPS == 2)
				keepcomponents = DOLDB<DbKeepComponent>.SelectObjects(DB.Column("Skin").IsLessThan(20));
			else if (ServerProperties.Properties.USE_NEW_KEEPS == 1)
				keepcomponents = DOLDB<DbKeepComponent>.SelectObjects(DB.Column("Skin").IsGreaterThan(20));

			if (keepcomponents != null)
			{

				foreach (DbKeep datakeep in keeps)
				{
					var templateComponents = keepcomponents.Where(a => a.KeepTemplateID == datakeep.KeepTemplateID).ToList();
					foreach (var component in templateComponents)
					{
						AbstractGameKeep keep = GetKeepByID(datakeep.KeepID);
						if (keep == null)
						{
							//missingKeeps = true;
							continue;
						}

						component.Health = 34000;
						GameKeepComponent gamecomponent = keep.CurrentRegion.CreateGameKeepComponent();
						gamecomponent.LoadFromDatabase(component, keep);
						keep.KeepComponents.Add(gamecomponent);
					}
				}
				/*
				keepcomponents
				.GroupBy(x => x.KeepID)
				.AsParallel()
				.ForAll(components =>
				{
					foreach (DbKeepComponent component in components)
					{
						AbstractGameKeep keep = GetKeepByID(component.KeepID);
						if (keep == null)
						{
							//missingKeeps = true;
							continue;
						}

						GameKeepComponent gamecomponent = keep.CurrentRegion.CreateGameKeepComponent();
						gamecomponent.LoadFromDatabase(component, keep);
						keep.KeepComponents.Add(gamecomponent);
					}
				});*/
			}

			// The navmesh is initialized before keeps are loaded and starts on the
			// baked default appearance. Apply the live database level now that all
			// keep components have registered their wall claims.
			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				if (keep.KeepComponents.Count != 0)
					PathfindingProvider.Instance.UpdateKeepAppearance(keep);
			}

			/*if (missingKeeps && log.IsWarnEnabled)
			{
				log.WarnFormat("Some keeps not found while loading components, possibly old/new keeptypes.");
			}*/

			if (m_keepList.Count != 0)
			{
				foreach (AbstractGameKeep keep in m_keepList.Values)
				{
					if (keep.KeepComponents.Count != 0)
						keep.KeepComponents.Sort();
				}
			}
			LoadHookPoints();

			log.Info("Loaded " + m_keepList.Count + " keeps successfully");

			if (ServerProperties.Properties.USE_KEEP_BALANCING)
				UpdateBaseLevels();

			if (ServerProperties.Properties.USE_LIVE_KEEP_BONUSES)
				KeepBonusMgr.UpdateCounts();

			return true;
		}


		public virtual bool IsNewKeepComponent(int skin)
		{
			if (skin > 20) 
				return true;

			return false;
		}

		public virtual bool ShowAllHookPointsForDebug { get; private set; }

		public virtual void ReloadHookPointsFromDatabase(out int removedHookPointCount, out int loadedHookPointCount, out int loadedHookPointItemCount)
		{
			removedHookPointCount = 0;
			loadedHookPointCount = 0;
			loadedHookPointItemCount = 0;

			if (!ServerProperties.Properties.LOAD_KEEPS || !ServerProperties.Properties.LOAD_HOOKPOINTS)
				return;

			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				foreach (GameKeepComponent component in keep.KeepComponents)
				{
					foreach (GameKeepHookPoint hookPoint in component.HookPoints.Values)
					{
						if (hookPoint.Object == null)
							continue;

						if (hookPoint.Object is GameSiegeWeapon siegeWeapon)
							siegeWeapon.ReleaseControl();

						if (hookPoint.Object.ObjectState != GameObject.eObjectState.Deleted)
							hookPoint.Object.Delete();
					}

					removedHookPointCount += component.HookPoints.Count;
					component.HookPoints.Clear();
				}
			}

			LoadHookPoints();

			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				foreach (GameKeepComponent component in keep.KeepComponents)
				{
					loadedHookPointCount += component.HookPoints.Count;
					loadedHookPointItemCount += component.HookPoints.Values.Count(hp => hp.Object != null);
				}
			}
		}

		public virtual void SetShowAllHookPointsForDebug(bool enabled, out int addedCount, out int removedCount, out int skippedOccupiedCount)
		{
			ShowAllHookPointsForDebug = enabled;
			addedCount = 0;
			removedCount = 0;
			skippedOccupiedCount = 0;

			if (!ServerProperties.Properties.LOAD_KEEPS || !ServerProperties.Properties.LOAD_HOOKPOINTS)
				return;

			if (enabled)
			{
				foreach (AbstractGameKeep keep in m_keepList.Values)
				{
					foreach (GameKeepComponent component in keep.KeepComponents)
					{
						for (int type = 0; type <= 5; type++)
						{
							for (int index = 1; index <= 31; index++)
							{
								int hookpointId = (type << 5) | index;
								if (component.HookPoints.ContainsKey(hookpointId))
									continue;

								component.HookPoints[hookpointId] = new GameKeepHookPoint(hookpointId, component);
								addedCount++;
							}
						}
					}
				}

				return;
			}

			HashSet<string> dbHookpointKeys = new HashSet<string>();
			foreach (DbKeepHookPoint dbHookPoint in GameServer.Database.SelectAllObjects<DbKeepHookPoint>())
			{
				dbHookpointKeys.Add($"{dbHookPoint.KeepComponentSkinID}:{dbHookPoint.Height}:{dbHookPoint.HookPointID}");
			}

			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				foreach (GameKeepComponent component in keep.KeepComponents)
				{
					foreach (int hookpointId in component.HookPoints.Keys.ToList())
					{
						if (!IsShowAllHookPointId(hookpointId))
							continue;

						if (dbHookpointKeys.Contains($"{component.Skin}:{component.Height}:{hookpointId}"))
							continue;

						GameKeepHookPoint hookPoint = component.HookPoints[hookpointId];
						if (hookPoint.Object != null)
						{
							skippedOccupiedCount++;
							continue;
						}

						component.HookPoints.Remove(hookpointId);
						removedCount++;
					}
				}
			}
		}

		private static bool IsShowAllHookPointId(int hookpointId)
		{
			if (hookpointId <= 0)
				return false;

			int type = hookpointId >> 5;
			int index = hookpointId & 0x1F;

			return type <= 5 && index >= 1 && index <= 31;
		}

		private static string GetHookPointDefinitionKey(int skin, int height)
		{
			return skin + "H:" + height;
		}

		public virtual void RefreshHookPoints(GameKeepComponent component)
		{
			if (!ServerProperties.Properties.LOAD_KEEPS || !ServerProperties.Properties.LOAD_HOOKPOINTS)
				return;

			List<int> hookpointsToRemove = new();
			foreach (KeyValuePair<int, GameKeepHookPoint> entry in component.HookPoints)
			{
				if (entry.Value.IsFree && entry.Value.RequiredHeight > component.Height)
					hookpointsToRemove.Add(entry.Key);
			}

			foreach (int hookpointId in hookpointsToRemove)
				component.HookPoints.Remove(hookpointId);

			for (int height = component.Height; height >= 0; height--)
			{
				if (!m_hookPointDefinitions.TryGetValue(GetHookPointDefinitionKey(component.Skin, height), out List<DbKeepHookPoint> definitions))
					continue;

				foreach (DbKeepHookPoint definition in definitions)
				{
					if (component.HookPoints.TryGetValue(definition.HookPointID, out GameKeepHookPoint existingHookPoint))
					{
						if (existingHookPoint.RequiredHeight >= definition.Height || !existingHookPoint.IsFree)
							continue;

						component.HookPoints.Remove(definition.HookPointID);
					}

					component.HookPoints.Add(definition.HookPointID, new GameKeepHookPoint(definition, component));
				}
			}
		}

		protected virtual void LoadHookPoints()
		{
			if (!ServerProperties.Properties.LOAD_KEEPS || !ServerProperties.Properties.LOAD_HOOKPOINTS)
				return;

			m_hookPointDefinitions.Clear();

			var dbkeepHookPoints = GameServer.Database.SelectAllObjects<DbKeepHookPoint>();
			foreach (DbKeepHookPoint dbhookPoint in dbkeepHookPoints)
			{
				string key = GetHookPointDefinitionKey(dbhookPoint.KeepComponentSkinID, dbhookPoint.Height);

				if (!m_hookPointDefinitions.TryGetValue(key, out List<DbKeepHookPoint> definitions))
				{
					definitions = [];
					m_hookPointDefinitions.Add(key, definitions);
				}

				definitions.Add(dbhookPoint);
			}
			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				foreach (GameKeepComponent component in keep.KeepComponents)
				{
					RefreshHookPoints(component);

					//add this to keep hookpoint system until DB is not full
					//for (int i = 0; i < 38; i++)
					//	component.HookPoints.Add(i, new GameKeepHookPoint(i, component));

					//component.HookPoints.Add(65, new GameKeepHookPoint(0x41, component));
					//component.HookPoints.Add(97, new GameKeepHookPoint(0x61, component));
					//component.HookPoints.Add(129, new GameKeepHookPoint(0x81, component));

					/*if (ShowAllHookPointsForDebug)
					{
						for (int type = 0; type <= 5; type++)
						{
							for (int index = 1; index <= 31; index++)
							{
								int hookpointId = (type << 5) | index;
								component.HookPoints[hookpointId] = new GameKeepHookPoint(hookpointId, component);
							}
						}
					}*/
				}
			}

			// [BT] Guards and siege bought on hookpoints are cleared on server restart
			log.Info("Clearing HookPoint items (guards/siege despawn on server restart)");

			IList<DbKeepHookPointItem> items = GameServer.Database.SelectAllObjects<DbKeepHookPointItem>();
			if (items.Count > 0)
			{
				GameServer.Database.DeleteObject(items);
				log.Info($"Deleted {items.Count} stale HookPoint item(s) from database.");
			}

			/*
			log.Info("Loading HookPoint items");

			//fill existing hookpoints with objects
			IList<DbKeepHookPointItem> items = GameServer.Database.SelectAllObjects<DbKeepHookPointItem>();
			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				foreach (var component in keep.KeepComponents)
				{
					foreach (var hp in component.HookPoints.Values)
					{
						var item = items.FirstOrDefault(
							it => it.KeepID == component.Keep.KeepID && it.ComponentID == component.ID && it.HookPointID == hp.ID);
						if (item != null)
							HookPointItem.Invoke(component.HookPoints[hp.ID], item.ClassType);
					}
				}
			}
			*/
		}

		public virtual void RegisterKeep(int keepID, AbstractGameKeep keep)
		{
			m_keepList.Add(keepID, keep);

			// [BT]
			if (keepID == 129)
				m_thidrankiKeep = keep;

			if (log.IsDebugEnabled)
				log.Debug($"Registered keep: {keep.Name}");
		}

		public virtual void UnregisterKeep(int keepID)
		{
			bool removed = m_keepList.Remove(keepID, out AbstractGameKeep keep);

			if (log.IsDebugEnabled)
			{
				if (removed)
					log.Debug($"Unregistered keep: {keep.Name}");
				else
					log.Debug($"Failed to unregister keep with ID {keepID}, not found in keep list.");
			}
		}

        /// <summary>
        /// get keep by ID
        /// </summary>
        /// <param name="id">id of keep</param>
        /// <returns> Game keep object with keepid = id</returns>
        public virtual AbstractGameKeep GetKeepByID(int id)
		{
			return m_keepList.TryGetValue(id, out AbstractGameKeep keep) ? keep : null;
		}

		/// <summary>
		/// get the keep with minimum distance close to spot
		/// </summary>
		/// <param name="regionid"></param>
		/// <param name="point3d"></param>
		/// <param name="radius"></param>
		/// <returns></returns>
		public virtual AbstractGameKeep GetClosestKeepToSpot(ushort regionid, IPoint3D point3d, int radius)
		{
			return GetClosestKeepToSpot(regionid, point3d.X, point3d.Y, point3d.Z, radius);
		}

		/// <summary>
		/// Gets all keeps by a realm map /rw
		/// </summary>
		/// <param name="map"></param>
		/// <returns></returns>
		public virtual ICollection<IGameKeep> GetKeepsByRealmMap(int map)
		{
			List<IGameKeep> myKeeps = new List<IGameKeep>();
			SortedList keepsByID = new SortedList();
			foreach (IGameKeep keep in m_keepList.Values)
			{
				if (m_frontierRegionsList.Contains(keep.CurrentRegion.ID) == false)
					continue;
				
				if (((keep.KeepID & 0xFF) / 25 - 1) == map)
				{
					keepsByID.Add(keep.KeepID, keep);
				}
				else if (((keep.KeepID & 0xFF) > 150) && ((keep.KeepID & 0xFF) / 25 - 2) == map)
				{
					keepsByID.Add(keep.KeepID, keep);
				}
			}
			
			foreach (IGameKeep keep in keepsByID.Values)
				myKeeps.Add(keep);
			
			return myKeeps;
		}

		/// <summary>
		/// Get the battleground portal keep for a player
		/// </summary>
		/// <param name="player">The player</param>
		/// <returns>The battleground portal keep as AbstractGameKeep or null</returns>
		public virtual AbstractGameKeep GetBGPK(GamePlayer player)
		{
			//the temporary keep variable for use in this method
			AbstractGameKeep tempKeep = null;

			//iterate through keeps and find all those which we aren't capped out for
			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				// find keeps in the battlegrounds that arent portal keeps
				if (m_frontierRegionsList.Contains(keep.Region) == false && keep.IsPortalKeep == false) continue;
				DbBattleground bg = GetBattleground(keep.Region);
				if (bg == null) continue;
				if (player.Level >= bg.MinLevel &&
					player.Level <= bg.MaxLevel &&
					(bg.MaxRealmLevel == 0 || player.RealmLevel < bg.MaxRealmLevel))
					tempKeep = keep;
			}

			//if we haven't found a CK, we're not going to find a PK
			if (tempKeep == null)
				return null;

			//we now use the central keep we found, to find the portal keeps
			foreach (AbstractGameKeep keep in GetKeepsOfRegion((ushort)tempKeep.Region))
			{
				//match the region keeps to a portal keep, and realm
				if (keep.IsPortalKeep && keep.Realm == player.Realm)
					return keep;
			}

			return null;
		}
        
        
        public static ICollection<AbstractGameKeep> GetFrontierKeeps()
        {
            return Instance.GetFrontierKeepsInternal();
        }
        
        ICollection<AbstractGameKeep> IKeepManager.GetFrontierKeeps()
        {
            return GetFrontierKeepsInternal();
        }

		AbstractGameKeep m_thidrankiKeep = null;
        public AbstractGameKeep ThidrankiCK
        {
			get
			{
				return m_thidrankiKeep;
			}
        }



        private ICollection<AbstractGameKeep> GetFrontierKeepsInternal()
        {
            List<AbstractGameKeep> keepList = new List<AbstractGameKeep>();

            foreach (ushort regionID in m_frontierRegionsList)
            {
                keepList.AddRange(GetKeepsOfRegion(regionID));
            }

            return keepList;
        }

		public virtual ICollection<AbstractGameKeep> GetKeepsOfRegion(ushort region)
		{
			List<AbstractGameKeep> regionKeeps = new List<AbstractGameKeep>();
			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				if (keep.CurrentRegion.ID != region)
					continue;

				regionKeeps.Add(keep);
			}

			return regionKeeps;
        }

        public virtual ICollection<AbstractGameKeep> GetPortalKeepsOfRegion(ushort region)
        {
            List<AbstractGameKeep> regionKeeps = new List<AbstractGameKeep>();
            foreach (AbstractGameKeep keep in m_keepList.Values)
            {
                if (keep.CurrentRegion.ID != region)
                    continue;

                if (!keep.Name.Contains("Portal"))
                    continue;

                regionKeeps.Add(keep);
            }

            return regionKeeps;
        }

		/// <summary>
		/// get the keep with minimum distance close to spot
		/// </summary>
		/// <param name="regionid"></param>
		/// <param name="x"></param>
		/// <param name="y"></param>
		/// <param name="z"></param>
		/// <param name="radius"></param>
		/// <returns></returns>
		public virtual AbstractGameKeep GetClosestKeepToSpot(ushort regionid, int x, int y, int z, int radius)
		{
			AbstractGameKeep closestKeep = null;

			long radiussqrt = radius * radius;
			long lastKeepDistance = radiussqrt;

			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				if (keep == null || keep.DBKeep == null || keep.DBKeep.Region != regionid)
					continue;

				long xdiff = keep.DBKeep.X - x;
				long ydiff = keep.DBKeep.Y - y;
				long range = xdiff * xdiff + ydiff * ydiff;

				if (range > radiussqrt)
					continue;

				if (closestKeep == null || range <= lastKeepDistance)
				{
					closestKeep = keep;
					lastKeepDistance = range;
				}
			}

			return closestKeep;
		}

		/// <summary>
		/// get keep count controlled by realm to calculate keep bonus
		/// </summary>
		/// <param name="realm"></param>
		/// <returns></returns>
		public virtual int GetTowerCountByRealm(eRealm realm)
		{
			int index = 0;

			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				if (m_frontierRegionsList.Contains(keep.Region) == false) continue;
				if (((eRealm)keep.Realm == realm) && (keep is GameKeepTower))
					index++;
			}

			return index;
		}

		/// <summary>
		/// Get the tower count of each realm
		/// </summary>
		/// <returns></returns>
		public virtual Dictionary<eRealm, int> GetTowerCountAllRealm()
		{
			Dictionary<eRealm, int> realmXTower = new Dictionary<eRealm,int>(3);
			realmXTower.Add(eRealm.Albion, 0);
			realmXTower.Add(eRealm.Hibernia, 0);
			realmXTower.Add(eRealm.Midgard, 0);

			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				if (m_frontierRegionsList.Contains(keep.Region) && keep is GameKeepTower)
				{
					realmXTower[keep.Realm] += 1;
				}
			}

			return realmXTower;
		}

		/// <summary>
		/// Get the tower count of each realm
		/// </summary>
		/// <returns></returns>
		public virtual Dictionary<eRealm, int> GetTowerCountFromZones(List<int> zones)
		{
			Dictionary<eRealm, int> realmXTower = new Dictionary<eRealm, int>(4);
			realmXTower.Add(eRealm.Albion, 0);
			realmXTower.Add(eRealm.Hibernia, 0);
			realmXTower.Add(eRealm.Midgard, 0);
			realmXTower.Add(eRealm.None, 0);

			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				if (m_frontierRegionsList.Contains(keep.Region) && keep is GameKeepTower && zones.Contains(keep.CurrentZone.ID))
				{
					realmXTower[keep.Realm] += 1;
				}
			}

			return realmXTower;
		}

		/// <summary>
		/// get keep count by realm
		/// </summary>
		/// <param name="realm"></param>
		/// <returns></returns>
		public virtual int GetKeepCountByRealm(eRealm realm, bool debug = false)
		{
			int index = 0;

			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				if (!m_frontierRegionsList.Contains(keep.Region))
					continue;

				// Redundant battleground check?
				if (GetBattleground(keep.CurrentRegion.ID) != null || keep.Region is 250 or 251 or 252 or 253 or 165)
					continue;

				if (keep.Realm != realm || keep is not GameKeep || keep.IsPortalKeep)
					continue;

				if (keep.Name.Contains("dagda", StringComparison.OrdinalIgnoreCase) ||
					keep.Name.Contains("lamfhota", StringComparison.OrdinalIgnoreCase) ||
					keep.Name.Contains("grallarhorn", StringComparison.OrdinalIgnoreCase) ||
					keep.Name.Contains("mjollner", StringComparison.OrdinalIgnoreCase) ||
					keep.Name.Contains("myrddin", StringComparison.OrdinalIgnoreCase) ||
					keep.Name.Contains("excalibur", StringComparison.OrdinalIgnoreCase) ||
					keep.Name.Contains("portal", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				if (debug)
				{
					log.Info($"Counting {keep.Name} towards keepcount for {GlobalConstants.RealmToName(realm)}");
				}

				index++;
			}

			return index;
		}

		public virtual ICollection<AbstractGameKeep> GetAllKeeps()
		{
			List<AbstractGameKeep> myKeeps = new List<AbstractGameKeep>();
			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				myKeeps.Add(keep);
			}
			return myKeeps;
		}

		/// <summary>
		/// Main checking method to see if a player is an enemy of the keep
		/// </summary>
		/// <param name="keep">The keep checking</param>
		/// <param name="target">The target player</param>
		/// <param name="checkGroup">Do we check the players group for a friend</param>
		/// <returns>true if the player is an enemy of the keep</returns>
		public virtual bool IsEnemy(AbstractGameKeep keep, GamePlayer target, bool checkGroup)
		{
			if (target.Client.Account.PrivLevel != 1)
				return false;

			if (GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvP)
			{
				if (keep.Guild == null)
					return ServerProperties.Properties.PVP_UNCLAIMED_KEEPS_ENEMY;

				//friendly player in group
				if (checkGroup && target.Group != null)
				{
					foreach (GamePlayer player in target.Group.GetPlayersInTheGroup())
					{
						if (!IsEnemy(keep, target, false))
							return false;
					}
				}

				//guild alliance
				if (keep.Guild != null && keep.Guild.alliance != null)
				{
					if (keep.Guild.alliance.Guilds.Contains(target.Guild))
						return false;
				}

				return keep.Guild != target.Guild;
			}
			
			return keep.Realm != target.Realm;
		}

		/// <summary>
		/// Convinience method for checking if a player is an enemy of a keep
		/// This sets checkGroup to true in the main method
		/// </summary>
		/// <param name="keep">The keep checking</param>
		/// <param name="target">The target player</param>
		/// <returns>true if the player is an enemy of the keep</returns>
		public virtual bool IsEnemy(AbstractGameKeep keep, GamePlayer target)
		{
			return IsEnemy(keep, target, true);
		}

		/// <summary>
		/// Checks if a keep guard is an enemy of the player
		/// </summary>
		/// <param name="checker">The guard checker</param>
		/// <param name="target">The player target</param>
		/// <returns>true if the player is an enemy of the guard</returns>
		public virtual bool IsEnemy(GameKeepGuard checker, GamePlayer target)
		{
			if (checker.Component == null || checker.Component.Keep == null)
				return GameServer.ServerRules.IsAllowedToAttack(checker, target, true);
			return IsEnemy(checker.Component.Keep, target);
		}

		public virtual bool IsEnemy(GameKeepGuard checker, GamePlayer target, bool checkGroup)
		{
			if (checker.Component == null || checker.Component.Keep == null)
				return GameServer.ServerRules.IsAllowedToAttack(checker, target, true);
			return IsEnemy(checker.Component.Keep, target, checkGroup);
		}

		/// <summary>
		/// Checks if a keep door is an enemy of the player
		/// </summary>
		/// <param name="checker">The door checker</param>
		/// <param name="target">The player target</param>
		/// <returns>true if the player is an enemy of the door</returns>
		public virtual bool IsEnemy(GameKeepDoor checker, GamePlayer target)
		{
			return IsEnemy(checker.Component?.Keep, target);
		}

		/// <summary>
		/// Checks if a keep component is an enemy of the player
		/// </summary>
		/// <param name="checker">The component checker</param>
		/// <param name="target">The player target</param>
		/// <returns>true if the player is an enemy of the component</returns>
		public virtual bool IsEnemy(GameKeepComponent checker, GamePlayer target)
		{
			return IsEnemy(checker.Keep, target);
		}

		/// <summary>
		/// Gets a component height from a level
		/// </summary>
		/// <param name="level">The level</param>
		/// <returns>The height</returns>
		public virtual byte GetHeightFromLevel(byte level)
		{
			if (level > 15)
				return 5;
			if (level > 10)
				return 4;
			if (level > 7)
				return 3;
			if (level > 4)
				return 2;
			if (level > 1)
				return 1;
			
			return 0;
		}

		public virtual bool GetBorderKeepLocation(int keepid, out int x, out int y, out int z, out ushort heading)
		{
			x = 0;
			y = 0;
			z = 0;
			heading = 0;

			switch (keepid)
			{
				case 1: // Castle Sauvage.
				{
					x = 653811;
					y = 616998;
					z = 9560;
					heading = 2040;
					return true;
				}
				case 2: // Snowdonia Fortress.
				{
					x = 616149;
					y = 679042;
					z = 9560;
					heading = 1611;
					return true;
				}
				case 3: // Svasud Faste.
				{
					x = 651460;
					y = 313758;
					z = 9432;
					heading = 1004;
					return true;
				}
				case 4: // Vindsaul Faste.
				{
					x = 715179;
					y = 365101;
					z = 9432;
					heading = 314;
					return true;
				}
				case 5: // Druim Ligen.
				{
					x = 396519;
					y = 618017;
					z = 9838;
					heading = 2159;
					return true;
				}
				case 6: // Druim Cain.
				{
					x = 432841;
					y = 680032;
					z = 9747;
					heading = 2585;
					return true;
				}
			}

			return false;
		}

		public virtual int GetRealmKeepBonusLevel(eRealm realm)
		{
			int keep = 7 - GetKeepCountByRealm(realm);
			return (int)(keep * ServerProperties.Properties.KEEP_BALANCE_MULTIPLIER);
		}

		public virtual int GetRealmTowerBonusLevel(eRealm realm)
		{
			int tower = 28 - GetTowerCountByRealm(realm);
			return (int)(tower * ServerProperties.Properties.TOWER_BALANCE_MULTIPLIER);
		}

		public virtual void UpdateBaseLevels()
		{
			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				if (m_frontierRegionsList.Contains(keep.Region) == false) 
					continue;

				byte newLevel = keep.BaseLevel;

				if (ServerProperties.Properties.BALANCE_TOWERS_SEPARATE)
				{
					if (keep is GameKeepTower)
						newLevel = (byte)(keep.DBKeep.BaseLevel + GameServer.KeepManager.GetRealmTowerBonusLevel((eRealm)keep.Realm));
					else
						newLevel = (byte)(keep.DBKeep.BaseLevel + GameServer.KeepManager.GetRealmKeepBonusLevel((eRealm)keep.Realm));
				}
				else
				{
					newLevel = (byte)(keep.DBKeep.BaseLevel + GameServer.KeepManager.GetRealmKeepBonusLevel((eRealm)keep.Realm) + GameServer.KeepManager.GetRealmTowerBonusLevel((eRealm)keep.Realm));
				}

				if (keep.BaseLevel != newLevel)
				{
					keep.BaseLevel = newLevel;

					foreach (GameKeepGuard guard in keep.Guards.Values)
					{
						guard.SetLevel();
					}
				}
			}
		}

		protected virtual void LoadBattlegroundCaps()
		{
			m_battlegrounds.AddRange(GameServer.Database.SelectAllObjects<DbBattleground>());
		}

		public virtual DbBattleground GetBattleground(ushort region)
		{
			foreach (DbBattleground bg in m_battlegrounds)
			{
				if (bg.RegionID == region)
					return bg;
			}
			return null;
		}

		public virtual void ExitBattleground(GamePlayer player)
		{
			string location = string.Empty;
			switch (player.Realm)
			{
				case eRealm.Albion: location = "Castle Sauvage"; break;
				case eRealm.Midgard: location = "Svasudheim Faste"; break;
				case eRealm.Hibernia: location = "Druim Ligen"; break;
			}

			if (location != string.Empty)
			{
				DbTeleport t = DOLDB<DbTeleport>.SelectObject(DB.Column("TeleportID").IsEqualTo(location));
				if (t != null)
					player.MoveTo((ushort)t.RegionID, t.X, t.Y, t.Z, (ushort)t.Heading);
			}
		}

		public virtual List<DbBattleground> Battlegrounds => m_battlegrounds;
		
		public virtual AbstractGameKeep GetKeepByShortName(string shortname)
		{
			return GetKeepsShortName(shortname);
		}

		public virtual AbstractGameKeep GetKeepsShortName(string shortname)
		{
			foreach (AbstractGameKeep keep in m_keepList.Values)
			{
				if (keep.DBKeep == null || keep.Name.ToLower() != shortname.ToLower())
					continue;

				return keep;
			}

			return null;
		}
	}
}
