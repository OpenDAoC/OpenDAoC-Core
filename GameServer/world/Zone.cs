using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Language;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// This class represents one Zone in DAoC. It holds all relevant information that is needed to do different calculations.
    /// </summary>
    public class Zone : ITranslatableObject
    {
        #region Fields and Properties

        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private const ushort SUBZONE_NBR_ON_ZONE_SIDE = 32; // MUST BE A POWER OF 2 (current implementation limit is 128 inclusive).
        private const ushort SUBZONE_NBR = SUBZONE_NBR_ON_ZONE_SIDE * SUBZONE_NBR_ON_ZONE_SIDE;
        private const ushort SUBZONE_SIZE = 65536 / SUBZONE_NBR_ON_ZONE_SIDE;
        private static readonly ushort SUBZONE_SHIFT = (ushort)Math.Round(Math.Log(SUBZONE_SIZE) / Math.Log(2)); // To get log in base 2.
        private static readonly ushort SUBZONE_ARRAY_Y_SHIFT = (ushort)Math.Round(Math.Log(SUBZONE_NBR_ON_ZONE_SIDE) / Math.Log(2));

        public virtual LanguageDataObject.eTranslationIdentifier TranslationIdentifier => LanguageDataObject.eTranslationIdentifier.eZone;
        public string TranslationId { get => ID.ToString(); set { } }
        public eRealm Realm { get; }
        public Region ZoneRegion { get; set; }
        public ushort ID { get; }
        public ushort ZoneSkinID { get; } // The ID we send to the client, for client-side positioning of gameobjects and npcs.
        public string Description { get; set; }
        public int XOffset { get; }
        public int YOffset { get; }
        public int Width { get; }
        public int Height { get; }
        public int Waterlevel { get; set; }
        public bool IsDivingEnabled { get; set; }
        public virtual bool IsLava { get; set; }
        public virtual bool InGame
        {
            get;
            set;
        }
        public bool IsPathfindingEnabled { get; set; }
        public int ObjectCount => _objectCount;

        public bool IsDungeon
        {
            get
            {
                switch (ZoneRegion.ID)
                {
                    case 20:
                    case 21:
                    case 22:
                    case 23:
                    case 24:
                    case 50:
                    case 60:
                    case 61:
                    case 65:
                    case 66:
                    case 67:
                    case 68:
                    case 69:
                    case 92:
                    case 93:
                    case 98:
                    case 109:
                    case 125:
                    case 126:
                    case 127:
                    case 128:
                    case 129:
                    case 149:
                    case 150:
                    case 160:
                    case 161:
                    case 180:
                    case 188:
                    case 190:
                    case 191:
                    case 196:
                    case 220:
                    case 221:
                    case 222:
                    case 223:
                    case 224:
                    case 227:
                    case 228:
                    case 229:
                    case 244:
                    case 245:
                    case 246:
                    case 247:
                    case 248:
                    case 249:
                    case 276:
                    case 277:
                    case 296:
                    case 297:
                    case 298:
                    case 326:
                    case 340:
                    // case 335:
                    case 352:
                    case 356:
                    case 376:
                    case 377:
                    case 379:
                    case 382:
                    case 383:
                    case 386:
                    case 387:
                    case 388:
                    case 390:
                    case 395:
                    case 396:
                    case 397:
                    case 415:
                    case 443:
                    case 489://lvl5-9 Demons breach
                        return true;
                    default:
                        return false;
                }
            }
        }

        public bool IsRvR
        {
            get
            {
                switch (ID)
                {
                    case 11://forest sauvage
                    case 12://snowdonia
                    case 14://pennine mountains
                    case 15://hadrian's wall
                    case 111://uppland
                    case 112://yggdra forest
                    case 113://jamtland mountains
                    case 115://odin's gate
                    case 210://mount collory
                    case 211://cruachan gorge
                    case 212://breifine
                    case 214://emain macha
                    //case 233://summoner's hall
                    case 248: //summoner's hall BT
                    case 244://passage of conflict
                    case 246://dodens gruva
                    case 250://caledonia
                    case 251://murdaigean
                    case 252://thidranki (not BT's Thidranki)
                    case 253://abermenai
                    case OldThidranki.ZoneId: // old thidranki bt
                    case 249://darkness falls
                    case 276://marfach caverns
                    case 277://hall of the corrupt
                        return true;
                    default:
                        return false;
                }
            }
        }

        public bool IsOF
        {
            get
            {
                switch (ID)
                {
                    case 11://forest sauvage
                    case 12://snowdonia
                    case 14://pennine mountains
                    case 15://hadrian's wall
                    case 111://uppland
                    case 112://yggdra forest
                    case 113://jamtland mountains
                    case 115://odin's gate
                    case 210://mount collory
                    case 211://cruachan gorge
                    case 212://breifine
                    case 214://emain macha
                    //case 233://summoner's hall
                    case 248: //summoner's hall BT
                    case 244://passage of conflict
                    case 246://dodens gruva
                    case 276://marfach caverns
                    case 277://hall of the corrupt
                        return true;
                    default:
                        return false;
                }
            }
        }

        public bool IsBG
        {
            get
            {
                switch (ID)
                {
                    case 250://caledonia
                    case 251://murdaigean
                    case 252://thidranki
                    case 253://abermenai
                    case OldThidranki.ZoneId: // old thidranki bt
                        return true;
                    default:
                        return false;
                }
            }
        }

        public int BonusExperience { get; set; } = 0;
        public int BonusRealmpoints { get; set; } = 0;
        public int BonusBountypoints { get; set; } = 0;
        public int BonusCoin { get; set; } = 0;

        private SubZone[] _subZones = new SubZone[SUBZONE_NBR];
        private int _objectCount;

        #endregion

        #region Constructor

        /// <summary>
        /// Creates a new Zone object.
        /// </summary>
        /// <param name="region">the parent region</param>
        /// <param name="id">the zone id (eg. 15)</param>
        /// <param name="desc">the zone description (eg. "Camelot Hills")</param>
        /// <param name="xoff">the X offset of this zone inside the region</param>
        /// <param name="yoff">the Y offset of this zone inside the region</param>
        /// <param name="width">the Width of this zone</param>
        /// <param name="height">the Height of this zone</param>
        /// <param name="zoneskinID">For clientside positioning in instances: The 'fake' zoneid we send to clients.</param>
        public Zone(Region region, ushort id, string desc, int xoff, int yoff, int width, int height, ushort zoneskinID, bool isDivingEnabled, int waterlevel, bool islava, int xpBonus, int rpBonus, int bpBonus, int coinBonus, byte realm, bool inGame)
        {
            ZoneRegion = region;
            ID = id;
            Description = desc;
            XOffset = xoff;
            YOffset = yoff;
            Width = width;
            Height = height;
            ZoneSkinID = zoneskinID;
            Waterlevel = waterlevel;
            IsDivingEnabled = isDivingEnabled;
            IsLava = islava;
            BonusExperience = xpBonus;
            BonusRealmpoints = rpBonus;
            BonusBountypoints = bpBonus;
            BonusCoin = coinBonus;
            Realm = (eRealm)realm;
            InGame = inGame;

            for (int i = 0; i < SUBZONE_NBR; i++)
                _subZones[i] = new SubZone(this);
        }

        public void Delete()
        {
            Bots.BotZoneNavigation.Invalidate(this);
            _subZones = null;
            ZoneRegion = null;
            Events.GameEventMgr.RemoveAllHandlersForObject(this);
        }

        #endregion

        #region Subzone Management

        private static short GetSubZoneOffset(int lineSubZoneIndex, int columnSubZoneIndex)
        {
            return (short)(columnSubZoneIndex + (lineSubZoneIndex << SUBZONE_ARRAY_Y_SHIFT));
        }

        /// <summary>
        /// Returns the SubZone index using a position in the zone.
        /// </summary>
        /// <param name="x">X position</param>
        /// <param name="y">Y position</param>
        /// <returns>The SubZoneIndex</returns>
        private short GetSubZoneIndex(int x, int y)
        {
            int xDiff = x - XOffset;
            int yDiff = y - YOffset;

            // Is the object out of the zone?
            if ((xDiff < 0) || (xDiff > 65535) || (yDiff < 0) || (yDiff > 65535))
                return -1;
            else
            {
                xDiff >>= SUBZONE_SHIFT;
                yDiff >>= SUBZONE_SHIFT;

                return GetSubZoneOffset(yDiff, xDiff);
            }
        }

        private SubZone GetSubZone(int subZoneIndex)
        {
            return subZoneIndex < _subZones.Length && subZoneIndex > -1 ? _subZones[subZoneIndex] : null;
        }

        public bool AddObject(GameObject gameObject)
        {
            SubZone subZone = GetSubZone(GetSubZoneIndex(gameObject.X, gameObject.Y));

            if (subZone == null)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Couldn't find a valid subzone (Object: {gameObject})");

                return false;
            }

            gameObject.SubZoneObject?.InitiateSubZoneTransition(this, subZone);
            return true;
        }

        /// <summary>
        /// Gets the lists of objects, located in the current Zone and of the given type, that are at most at a 'radius' distance from an observer.
        /// The found objects are appended to the given list.
        /// </summary>
        /// <param name="listToAppendTo">a non-null list</param>
        public void GetObjectsInRadius<T>(Point3D point, eGameObjectType objectType, int radius, List<T> listToAppendTo) where T : GameObject
        {
            GetObjectsInRadius(point.X, point.Y, point.Z, objectType, radius, listToAppendTo);
        }

        /// <summary>
        /// Gets the lists of objects, located in the current Zone and of the given type, that are at most at a 'radius' distance from an observer.
        /// The found objects are appended to the given list.
        /// </summary>
        /// <param name="listToAppendTo">a non-null list</param>
        public void GetObjectsInRadius<T>(int x, int y, int z, eGameObjectType objectType, int radius, List<T> listToAppendTo) where T : GameObject
        {
            uint sqRadius = (uint)(radius * radius);

            int xInZone = x - XOffset; // x in zone coordinates.
            int yInZone = y - YOffset; // y in zone coordinates.

            int cellNbr = (radius >> SUBZONE_SHIFT) + 1; // Radius in terms of subzone number.
            int xInCell = xInZone >> SUBZONE_SHIFT; // xInZone in terms of subzone coord.
            int yInCell = yInZone >> SUBZONE_SHIFT; // yInZone in terms of subzone coord.

            int minColumn = xInCell - cellNbr;
            if (minColumn < 0)
                minColumn = 0;

            int maxColumn = xInCell + cellNbr;
            if (maxColumn > (SUBZONE_NBR_ON_ZONE_SIDE - 1))
                maxColumn = SUBZONE_NBR_ON_ZONE_SIDE - 1;

            int minLine = yInCell - cellNbr;
            if (minLine < 0)
                minLine = 0;

            int maxLine = yInCell + cellNbr;
            if (maxLine > (SUBZONE_NBR_ON_ZONE_SIDE - 1))
                maxLine = SUBZONE_NBR_ON_ZONE_SIDE - 1;

            int referenceSubZoneIndex = GetSubZoneIndex(x, y);

            int subZoneIndex;
            SubZone subZone;
            bool ignoreDistance;

            for (int line = minLine; line <= maxLine; ++line)
            {
                for (int column = minColumn; column <= maxColumn; ++column)
                {
                    subZoneIndex = GetSubZoneOffset(line, column);
                    subZone = _subZones[subZoneIndex];

                    WriteLockedLinkedList<GameObject> objects = subZone.GetObjectsIfAllocated(objectType);
                    if (objects == null || objects.Count == 0)
                        continue;

                    int xLeft = column << SUBZONE_SHIFT;
                    int xRight = xLeft + SUBZONE_SIZE;
                    int yTop = line << SUBZONE_SHIFT;
                    int yBottom = yTop + SUBZONE_SIZE;

                    // Filter out subzones that are too far away.
                    if (referenceSubZoneIndex != subZoneIndex && !CheckSubZoneMinDistance(xInZone, yInZone, xLeft, xRight, yTop, yBottom, sqRadius))
                        continue;

                    // If the subzone being checked is fully enclosed within the radius and we don't care about Z, add all objects without checking the distance.
                    ignoreDistance = CheckSubZoneMaxDistance(xInZone, yInZone, xLeft, xRight, yTop, yBottom, sqRadius);

                    foreach (LinkedListNode<GameObject> node in objects)
                    {
                        GameObject gameObject = node.Value;

                        if (ignoreDistance || IsWithinSquaredRadius(x, y, z, gameObject, sqRadius))
                            listToAppendTo.Add(gameObject as T);
                    }
                }
            }
        }

        #region Relocation

        public void CheckForRelocation(LinkedListNode<GameObject> node)
        {
            GameObject gameObject = node.Value;
            SubZoneObject subZoneObject = gameObject.SubZoneObject;
            SubZone subZone = subZoneObject.CurrentSubZone;

            if (subZone == null)
                return;

            short subZoneIndex = GetSubZoneIndex(gameObject.X, gameObject.Y);

            // Are we still in the correct subzone?
            if (subZoneIndex != -1 && _subZones[subZoneIndex] == subZone)
                return;

            Relocate(node, subZoneIndex);
            return;
        }

        private void Relocate(LinkedListNode<GameObject> node, int newSubZoneIndex)
        {
            GameObject gameObject = node.Value;
            SubZoneObject subZoneObject = gameObject.SubZoneObject;

            // Does the current object exist, is active and still in the region where this zone is located?
            if (gameObject.ObjectState is GameObject.eObjectState.Active && gameObject.CurrentRegion == ZoneRegion)
            {
                // Has the object moved to another zone in the same region, or to another subzone in the same zone?
                if (newSubZoneIndex == -1)
                {
                    Zone newZone = ZoneRegion.GetZone(gameObject.X, gameObject.Y);

                    if (newZone == null)
                    {
                        if (log.IsErrorEnabled)
                            log.Error($"Tried to relocate object to a non-existent zone (Object: {gameObject})");

                        AbortRelocation(gameObject);
                        return;
                    }

                    newSubZoneIndex = newZone.GetSubZoneIndex(gameObject.X, gameObject.Y);

                    if (newSubZoneIndex == -1)
                    {
                        if (log.IsErrorEnabled)
                            log.Error($"Tried to relocate object to a non-existent subzone (Object: {gameObject})");

                        AbortRelocation(gameObject);
                        return;
                    }

                    SubZone newSubZone = newZone.GetSubZone(newSubZoneIndex);
                    subZoneObject.InitiateSubZoneTransition(newZone, newSubZone);
                }
                else
                    subZoneObject.InitiateSubZoneTransition(this, _subZones[newSubZoneIndex]);
            }
            else
                subZoneObject.InitiateSubZoneTransition(null, null);

            static void AbortRelocation(GameObject gameObject)
            {
                if (gameObject is GamePlayer player)
                    player.MoveToBind();
                else
                    gameObject.RemoveFromWorld();
            }
        }

        public void OnObjectAddedToZone()
        {
            Interlocked.Increment(ref _objectCount);
        }

        public void OnObjectRemovedFromZone()
        {
            Interlocked.Decrement(ref _objectCount);
        }

        #endregion

        private static bool IsWithinSquaredRadius(int x, int y, int z, GameObject gameObject, uint sqDistance)
        {
            long xDiff = x - gameObject.X;
            long dist = xDiff * xDiff;

            if (dist > sqDistance)
                return false;

            long yDiff = y - gameObject.Y;
            dist += yDiff * yDiff;

            if (dist > sqDistance)
                return false;

            long zDiff = z - gameObject.Z;
            dist += zDiff * zDiff;

            return dist <= sqDistance;
        }

        /// <summary>
        /// Checks that the minimal distance between a point and a subzone (defined by the four position of the sides) is lower or equal to the distance (given as a square distance).
        /// PRECONDITION: The point is not in the tested subzone.
        /// </summary>
        /// <param name="x">X position of the point</param>
        /// <param name="y">Y position of the square</param>
        /// <param name="xLeft">X value of the left side of the square</param>
        /// <param name="xRight">X value of the right side of the square</param>
        /// <param name="yTop">Y value of the top side of the square</param>
        /// <param name="yBottom">Y value of the bottom side of the square</param>
        /// <param name="squareRadius">the square of the radius to check for</param>
        /// <returns>The distance</returns>
        private static bool CheckSubZoneMinDistance(int x, int y, int xLeft, int xRight, int yTop, int yBottom, uint squareRadius)
        {
            long distance;

            if ((y >= yTop) && (y <= yBottom))
            {
                int xdiff = Math.Min(Math.Abs(x - xLeft), Math.Abs(x - xRight));
                distance = (long)xdiff * xdiff;
            }
            else
            {
                if ((x >= xLeft) && (x <= xRight))
                {
                    int ydiff = Math.Min(Math.Abs(y - yTop), Math.Abs(y - yBottom));
                    distance = (long)ydiff * ydiff;
                }
                else
                {
                    int xdiff = Math.Min(Math.Abs(x - xLeft), Math.Abs(x - xRight));
                    int ydiff = Math.Min(Math.Abs(y - yTop), Math.Abs(y - yBottom));
                    distance = (long)xdiff * xdiff + (long)ydiff * ydiff;
                }
            }

            return distance <= squareRadius;
        }

        /// <summary>
        /// Checks that the maximal distance between a point and a subzone (defined by the four position of the sides) is lower or equal to the distance (given as a square distance).
        /// </summary>
        /// <param name="x">X position of the point</param>
        /// <param name="y">Y position of the square</param>
        /// <param name="xLeft">X value of the left side of the square</param>
        /// <param name="xRight">X value of the right side of the square</param>
        /// <param name="yTop">Y value of the top side of the square</param>
        /// <param name="yBottom">Y value of the bottom side of the square</param>
        /// <param name="squareRadius">the square of the radius to check for</param>
        /// <returns>The distance</returns>
        private static bool CheckSubZoneMaxDistance(int x, int y, int xLeft, int xRight, int yTop, int yBottom, uint squareRadius)
        {
            int xdiff = Math.Max(Math.Abs(x - xLeft), Math.Abs(x - xRight));
            int ydiff = Math.Max(Math.Abs(y - yTop), Math.Abs(y - yBottom));
            long distance = (long) xdiff * xdiff + (long) ydiff * ydiff;
            return distance <= squareRadius;
        }

        #endregion

        #region Area

        /// <summary>
        /// Convenient method for Region.GetAreasOfZone(), since zone.Region.getAreasOfZone(zone,x,y,z) is a bit confusing.
        /// </summary>
        public List<IArea> GetAreasOfSpot(IPoint3D spot)
        {
            return GetAreasOfSpot(spot, true);
        }

        public List<IArea> GetAreasOfSpot(int x, int y, int z)
        {
            return ZoneRegion.GetAreasOfZone(this, x, y, z);
        }

        public List<IArea> GetAreasOfSpot(IPoint3D spot, bool checkZ)
        {
            return ZoneRegion.GetAreasOfZone(this, spot, checkZ);
        }

        #endregion

        #region Get random NPC

        /// <summary>
        /// Get a random NPC belonging to a realm.
        /// </summary>
        public GameNPC GetRandomNPC(eRealm realm)
        {
            return GetRandomNPC([realm], 0, 0);
        }

        /// <summary>
        /// Get a random NPC belonging to a realm between levels minlevel and maxlevel.
        /// </summary>
        public GameNPC GetRandomNPC(eRealm realm, int minLevel, int maxLevel)
        {
            return GetRandomNPC([realm], minLevel, maxLevel);
        }

        /// <summary>
        /// Get a random npc from zone with given realms.
        /// </summary>
        public GameNPC GetRandomNPC(eRealm[] realms)
        {
            return GetRandomNPC(realms, 0, 0);
        }

        /// <summary>
        /// Get a random npc from zone with given realms.
        /// </summary>
        public GameNPC GetRandomNPC(eRealm[] realms, int minLevel, int maxLevel)
        {
            List<GameNPC> npcs = GetNPCsOfZone(realms, minLevel, maxLevel, 0, 0, false);
            GameNPC randomNPC = npcs.Count == 0 ? null : npcs[Util.Random(npcs.Count - 1)];
            return randomNPC;
        }

        /// <summary>
        /// Gets all NPC's in zone.
        /// </summary>
        public List<GameNPC> GetNPCsOfZone(eRealm realm)
        {
            return GetNPCsOfZone([realm], 0, 0, 0, 0, false);
        }

        /// <summary>
        /// Get NPCs of a zone given various parameters.
        /// </summary>
        public List<GameNPC> GetNPCsOfZone(eRealm[] realms, int minLevel, int maxLevel, int compareLevel, int conLevel, bool firstOnly)
        {
            List<GameNPC> list = new();
            GameNPC currentNPC;
            bool addToList;

            try
            {
                foreach (SubZone subZone in _subZones)
                {
                    WriteLockedLinkedList<GameObject> objects = subZone.GetObjectsIfAllocated(eGameObjectType.NPC);
                    if (objects == null) continue;
                    foreach (LinkedListNode<GameObject> node in objects)
                    {
                        currentNPC = (GameNPC) node.Value;

                        for (int i = 0; i < realms.Length; i++)
                        {
                            if (currentNPC.Realm == realms[i])
                            {
                                addToList = true;

                                if (compareLevel > 0 && conLevel > 0)
                                    addToList = GameObject.GetConLevel(compareLevel, currentNPC.Level) == conLevel;
                                else
                                {
                                    if (minLevel > 0 && currentNPC.Level < minLevel)
                                        addToList = false;
                                    if (maxLevel > 0 && currentNPC.Level > maxLevel)
                                        addToList = false;
                                }

                                if (addToList)
                                {
                                    list.Add(currentNPC);

                                    if (firstOnly)
                                        return list;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error("GetNPCsOfZone: Caught Exception for zone " + Description + ".", ex);
            }

            return list;
        }

        #endregion

        public bool IsPointInZone(Vector3 position)
        {
            return IsPointInZone((int) position.X, (int) position.Y);
        }

        public bool IsPointInZone(int x, int y)
        {
            return XOffset <= x && YOffset <= y && (XOffset + Width) > x && (YOffset + Height) > y;
        }

        public bool IsUnderwater(int x, int y, int z)
        {
            // Special land areas below the waterlevel in NF
            if (ZoneRegion.ID == 163)
            {
                // Mount Collory
                if ((y > 664000) && (y < 670000) && (x > 479000) && (x < 488000)) return false;
                if ((y > 656000) && (y < 664000) && (x > 472000) && (x < 488000)) return false;
                if ((y > 624000) && (y < 654000) && (x > 468500) && (x < 488000)) return false;
                if ((y > 659000) && (y < 683000) && (x > 431000) && (x < 466000)) return false;
                if ((y > 646000) && (y < 659001) && (x > 431000) && (x < 460000)) return false;
                if ((y > 624000) && (y < 646001) && (x > 431000) && (x < 455000)) return false;
                if ((y > 671000) && (y < 683000) && (x > 431000) && (x < 471000)) return false;
                // Breifine
                if ((y > 558000) && (y < 618000) && (x > 456000) && (x < 479000)) return false;
                // Cruachan Gorge
                if ((y > 586000) && (y < 618000) && (x > 360000) && (x < 424000)) return false;
                if ((y > 563000) && (y < 578000) && (x > 360000) && (x < 424000)) return false;
                // Emain Macha
                if ((y > 505000) && (y < 555000) && (x > 428000) && (x < 444000)) return false;
                // Hadrian's Wall
                if ((y > 500000) && (y < 553000) && (x > 603000) && (x < 620000)) return false;
                // Snowdonia
                if ((y > 633000) && (y < 678000) && (x > 592000) && (x < 617000)) return false;
                if ((y > 662000) && (y < 678000) && (x > 581000) && (x < 617000)) return false;
                // Sauvage Forrest
                if ((y > 584000) && (y < 615000) && (x > 626000) && (x < 681000)) return false;
                // Uppland
                if ((y > 297000) && (y < 353000) && (x > 610000) && (x < 652000)) return false;
                // Yggdra
                if ((y > 408000) && (y < 421000) && (x > 671000) && (x < 693000)) return false;
                if ((y > 364000) && (y < 394000) && (x > 674000) && (x < 716000)) return false;
            }

            return z < Waterlevel;
        }

        public List<GamePlayer> GetPlayersOfZone()
        {
            List<GamePlayer> list = new(); 

            GamePlayer currentPlayer;
            try
            {
                foreach (SubZone subZone in _subZones)
                {
                    WriteLockedLinkedList<GameObject> objects = subZone.GetObjectsIfAllocated(eGameObjectType.PLAYER);
                    if (objects == null) continue;
                    foreach (LinkedListNode<GameObject> node in objects)
                    {
                        currentPlayer = (GamePlayer)node.Value;
                        list.Add(currentPlayer);

                    }
                }
            }
            catch (Exception ex)
            {
                log.Error("GetPlayersOfZone: Caught Exception for zone " + Description + ".", ex);
            }

            return list;
        }

        /// <summary>
        /// Cached for 30s
        /// </summary>
        public int PlayerCount
        {
            get
            {
                return BTCache.GetOrUpdate($"zone_{this.ID}_playercount", () => GetPlayersOfZone().Count, 30);
            }
        }

        public int GetMaxLevelEnemyCount(eRealm homeRealm)
        {
            //this does not work when trying to use BTCache.GetOrUpdate
            return GetPlayersOfZone().Count(p => p.Realm != homeRealm && p.Level == 50);
        }

    }
}
