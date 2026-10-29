using DOL.Database;
using DOL.GS;
using DOL.Timing;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public static class BTUtils
    {
        public static bool IS_BETA = true;
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly Dictionary<string, DbItemTemplate> _questItemTemplates = new Dictionary<string, DbItemTemplate>();
        private static readonly object _questItemTemplateLock = new object();
        /// <summary>
        /// Will get the string value for a given enums value, this will
        /// only work if you assign the StringValue attribute to
        /// the items in your enum.
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Enum, string> _enumStringValues = new();

        public static string GetStringValue(this Enum value)
        {
            if (_enumStringValues.TryGetValue(value, out string cached))
                return cached;

            // Get the type
            Type type = value.GetType();

            // Get fieldinfo for this type
            FieldInfo fieldInfo = type.GetField(value.ToString());

            // Get the stringvalue attributes
            StringValueAttribute[] attribs = fieldInfo.GetCustomAttributes(
                typeof(StringValueAttribute), false) as StringValueAttribute[];

            // Return the first if there was a match.
            string stringValue = attribs.Length > 0 ? attribs[0].StringValue : null;
            _enumStringValues.TryAdd(value, stringValue);
            return stringValue;
        }

        /// <summary>
        /// Reverse lookup for [StringValue] enums, built once per enum type. Keeps the old
        /// linear scan's rule that the first value in Enum.GetValues order wins.
        /// </summary>
        private static class EnumFromStringValue<TEnum> where TEnum : struct, Enum
        {
            private static readonly Dictionary<string, TEnum> ByString = new();
            private static readonly bool HasNullValue;
            private static readonly TEnum NullValue;

            static EnumFromStringValue()
            {
                foreach (TEnum value in Enum.GetValues<TEnum>())
                {
                    string stringValue = value.GetStringValue();
                    if (stringValue != null)
                    {
                        ByString.TryAdd(stringValue, value);
                    }
                    else if (!HasNullValue)
                    {
                        HasNullValue = true;
                        NullValue = value;
                    }
                }
            }

            public static TEnum Parse(string str, TEnum fallback)
            {
                if (str == null)
                    return HasNullValue ? NullValue : fallback;

                return ByString.TryGetValue(str, out TEnum value) ? value : fallback;
            }
        }

        public static EPlayerAction PlayerActionFromString(string actionStr)
        {
            return EnumFromStringValue<EPlayerAction>.Parse(actionStr, EPlayerAction.None);
        }
        public static ETriggerResult TriggerResultFromString(string actionStr)
        {
            return EnumFromStringValue<ETriggerResult>.Parse(actionStr, ETriggerResult.None);
        }

        public static ETriggerOwnerType TriggerOwnerTypeFromString(string str)
        {
            return EnumFromStringValue<ETriggerOwnerType>.Parse(str, ETriggerOwnerType.None);
        }

        /// <summary>
        /// Converts a region ID to its corresponding realm ID
        /// </summary>
        /// <param name="regionId">The region ID to convert</param>
        /// <returns>The realm ID (1=Albion, 2=Midgard, 3=Hibernia) or -1 if not found</returns>
        public static eRealm GetRealmFromRegionId(int regionId)
        {
            // Specific region mappings
            switch (regionId)
            {
                case 239:
                    return eRealm.Albion; // Albion
                case 240:
                    return eRealm.Midgard; // Midgard
                case 241:
                    return eRealm.Hibernia; // Hibernia
            }

            // Region ranges
            if (regionId >= 0 && regionId <= 29)
            {
                return eRealm.Albion; // Albion
            }

            if (regionId >= 100 && regionId <= 129)
            {
                return eRealm.Midgard; // Midgard
            }

            if (regionId >= 200 && regionId <= 225) // Fixed range from original JS which had a duplicate condition
            {
                return eRealm.Hibernia; // Hibernia
            }

            return eRealm.None; // Unknown realm
        }   
        public static bool IsRegionInGame(int regionId)
        {
            if (GetRealmFromRegionId(regionId) != eRealm.None)
            {
                return true;
            }
            switch (regionId)
            {
                case 299: // thidranki
                case 249: //df
                //case 245: //hall of corrupt old
                case 246: //dodens gruva 
                //case 247: //marfach caverns old
                case 248: //summoners hall
                case 276: //marfach caverns
                case 277: //hall of the corrupt
                    return true;
            }
            return false;
        }
        public static string GetDirectionFromHeading(ushort heading)
        {
            if (heading < 0)
                heading += 4096;
            if (heading >= 3840 || heading <= 256)
                return "south";
            else if (heading > 256 && heading < 768)
                return "southwest";
            else if (heading >= 768 && heading <= 1280)
                return "west";
            else if (heading > 1280 && heading < 1792)
                return "northwest";
            else if (heading >= 1792 && heading <= 2304)
                return "north";
            else if (heading > 2304 && heading < 2816)
                return "northeast";
            else if (heading >= 2816 && heading <= 3328)
                return "east";
            else if (heading > 3328 && heading < 3840)
                return "southeast";
            return "";
        }


        /// <summary>
        /// Creates a quest item with the specified model and name, and adds it to the database.
        /// The item is stackable and suitable for use in quests.
        /// </summary>
        /// <param name="model">The model ID for the item</param>
        /// <param name="name">The name of the item</param>
        /// <returns>The created item template</returns>
        public static DbItemTemplate CreateQuestItem(int model, string name)
        {
            // Generate a unique ID for the item based on name (lowercase, spaces replaced with underscores)
            string itemId = "quest_" + name.ToLower().Replace(" ", "_");

            lock (_questItemTemplateLock)
            {
                if (_questItemTemplates.TryGetValue(itemId, out DbItemTemplate cached))
                    return cached;

                DbItemTemplate ensured = CreateQuestItem(model, name, itemId);

                if (ensured != null)
                    _questItemTemplates[itemId] = ensured;

                return ensured;
            }
        }

        private static DbItemTemplate CreateQuestItem(int model, string name, string itemId)
        {
            // Check if item already exists in database
            DbItemTemplate existingItem = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsEqualTo(itemId)).FirstOrDefault();
            if (existingItem != null)
            {
                return existingItem;
            }

            // Create a new item template
            DbItemTemplate item = new DbItemTemplate();

            // Set basic properties
            item.Id_nb = itemId;
            item.Name = name;
            item.Level = 1;
            
            // Set model
            item.Model = model;
            
            // Make it stackable (quest items are typically stackable)
            item.MaxCount = 100;
            
            // Set item type to generic item
            item.Object_Type = (int)eObjectType.GenericItem;
            item.Item_Type = (int)eInventorySlot.FirstBackpack;
            
            // Set other properties for a typical quest item
            item.Weight = 1;      // Light weight
            item.Quality = 100;    // Good quality
            item.Price = 0;        // No value (quest item)
            
            // Make it tradable, droppable, and pickable
            item.IsDropable = true;
            item.IsPickable = true;
            item.IsTradable = true;
            
            // Save to database
            if (!GameServer.Database.AddObject(item) || !item.IsPersisted)
            {
                log.Error($"Could not create the quest item template. (TemplateId: {itemId})");
                return null;
            }

            GameServer.Database.UpdateInCache<DbItemTemplate>(itemId);

            return item;
        }

        public static bool DoesNPCMatchStartCriteriao(this GameNPC npc, Dictionary<string, object> startObjectCriteria, string questId)
        {
            if (startObjectCriteria == null) return false;
            try
            { 

                // Check InternalID - if specified, must match
                if (TryGetStartCriteriaValue(startObjectCriteria, "InternalID", out object internalIdValue))
                {
                    string targetInternalID = internalIdValue.ToString();
                    List<string> allowedInternalIds = targetInternalID
                        .Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(id => id.Trim())
                        .Where(id => !string.IsNullOrWhiteSpace(id))
                        .ToList();
                    if (allowedInternalIds.Count == 0 || !allowedInternalIds.Contains(npc.InternalID, StringComparer.OrdinalIgnoreCase))
                        return false;
                }

                // Check RegionID - if specified, must match
                if (startObjectCriteria.ContainsKey("RegionID"))
                {
                    if (int.TryParse(startObjectCriteria["RegionID"].ToString(), out int targetRegionID))
                    {
                        if (npc.CurrentRegionID != targetRegionID)
                            return false;
                    }
                }

                // Check Name - if specified, must match
                if (startObjectCriteria.ContainsKey("Name"))
                {
                    string targetName = startObjectCriteria["Name"].ToString();
                    if (!string.Equals(npc.Name, targetName, StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                if (startObjectCriteria.ContainsKey("ClassType"))
                {
                    string targetClass = startObjectCriteria["ClassType"].ToString();
                    if (!string.Equals(npc.GetType().FullName, targetClass, StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                if (startObjectCriteria.ContainsKey("AssignableClassType"))
                {
                    string targetClass = startObjectCriteria["AssignableClassType"].ToString();
                    Type classType = ResolveType(targetClass);
                    if (classType == null || !classType.IsAssignableFrom(npc.GetType()))
                        return false;
                }

                // If we get here, all specified criteria matched
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error parsing StartObject JSON for quest {questId}: {ex.Message}");
            }

            return false;
        }

        public static bool DoesNPCMatchStartCriteria(Dictionary<string, object> startObjectCriteria, string npcName, string internalId, string classType, int regionId, string questId)
        {
            if (startObjectCriteria == null) return false;
            if (startObjectCriteria.Count <= 0) return false;
           //startObjectCriteria = startObjectCriteria.Where(a => !string.IsNullOrEmpty(a.Value.ToString())).ToDictionary(x => x, Xaga => )
           //probably very slow
            foreach (var key in startObjectCriteria.ToList())
            {
                if  (key.Value == null || string.IsNullOrEmpty(key.Value.ToString()))
                {
                    if (startObjectCriteria.Count <= 0) return false;
                    startObjectCriteria.Remove(key.Key); 
                }
            }
            try
            {
                // Check InternalID - if specified, must match
                if (TryGetStartCriteriaValue(startObjectCriteria, "InternalID", out object internalIdValue))
                {
                    string targetInternalID = internalIdValue.ToString();
                    List<string> allowedInternalIds = targetInternalID
                        .Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(id => id.Trim())
                        .Where(id => !string.IsNullOrWhiteSpace(id))
                        .ToList();
                    if (allowedInternalIds.Count == 0 || !allowedInternalIds.Contains(internalId, StringComparer.OrdinalIgnoreCase))
                        return false;
                }

                // Check RegionID - if specified, must match
                if (startObjectCriteria.ContainsKey("RegionID"))
                {
                    if (int.TryParse(startObjectCriteria["RegionID"].ToString(), out int targetRegionID))
                    {
                        if (regionId!= targetRegionID)
                            return false;
                    }
                }

                // Check Name - if specified, must match
                if (startObjectCriteria.ContainsKey("Name"))
                {
                    string targetName = startObjectCriteria["Name"].ToString();
                    if (!string.Equals(npcName, targetName, StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                if (startObjectCriteria.ContainsKey("ClassType"))
                {
                    string targetClass = startObjectCriteria["ClassType"].ToString();
                    if (!string.Equals(classType, targetClass, StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                if (startObjectCriteria.ContainsKey("AssignableClassType"))
                {
                    string targetClass = startObjectCriteria["AssignableClassType"].ToString();
                    Type assignableClassType = ResolveType(targetClass);
                    Type npcType = ResolveType(classType);
                    if (assignableClassType == null || npcType == null || !assignableClassType.IsAssignableFrom(npcType))
                        return false;
                }

                // If we get here, all specified criteria matched
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error parsing StartObject JSON for quest {questId}: {ex.Message}");
            }

            return false;
        }

        public static bool TryGetStartCriteriaValue(Dictionary<string, object> startObjectCriteria, string key, out object value)
        {
            value = null;
            if (startObjectCriteria == null)
            {
                return false;
            }

            if (startObjectCriteria.TryGetValue(key, out value))
            {
                return true;
            }

            if (string.Equals(key, "InternalID", StringComparison.OrdinalIgnoreCase))
            {
                return startObjectCriteria.TryGetValue("strInternalID", out value);
            }

            return false;
        }

        private static Type ResolveType(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
                return null;

            Type type = Type.GetType(typeName, false, true);
            if (type != null)
                return type;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType(typeName, false, true);
                if (type != null)
                    return type;
            }

            return null;
        }

        public static DbItemData GetItemData(this DbInventoryItem item)
        {
            if (item == null)
                return null;

            if (item.ItemData != null)
                return item.ItemData;

            if (!string.IsNullOrEmpty(item.ObjectId))
            {
                DbItemData itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.ObjectId);
                if (itemData != null)
                    return itemData;
            }
            return null;
        }

        public static DbItemUnique CreateItemUnique(DbItemTemplate template, int quality = 100)
        {
            ArgumentNullException.ThrowIfNull(template);

            DbItemUnique uniqueItem = new(template)
            {
                Quality = quality
            };

            return uniqueItem;
        }

        public static BTPlayer GetRequestor(this DbLfgJoinRequest request)
        {
            return ClientService.Instance.GetPlayerByDBID(request.CharacterId) as BTPlayer;
        }

        /// <summary>
        /// Gets a character record by its database ID, preferring the record already
        /// attached to an online player, then the one cached on a connected client's
        /// account, before falling back to the database.
        /// </summary>
        public static DbCoreCharacter GetPlayer(string characterId)
        {
            if (string.IsNullOrWhiteSpace(characterId))
                return null;

            GamePlayer onlinePlayer = ClientService.Instance.GetPlayerByDBID(characterId);

            if (onlinePlayer?.DBCharacter != null)
                return onlinePlayer.DBCharacter;

            foreach (GameClient client in ClientService.Instance.GetClients())
            {
                DbCoreCharacter[] characters = client.Account?.Characters;

                if (characters == null)
                    continue;

                foreach (DbCoreCharacter character in characters)
                {
                    if (character?.ObjectId == characterId)
                        return character;
                }
            }

            return GameServer.Database.FindObjectByKey<DbCoreCharacter>(characterId);
        }

        // Does not count savage

        public static bool IsDualWielder(BTPlayer player)
        {
            return IsDualWielder((eCharacterClass)player.CharacterClass.ID);
        }

        public static bool IsDualWielder(eCharacterClass characterClass)
        {
            switch (characterClass)
            {
                case eCharacterClass.Infiltrator:
                case eCharacterClass.Mercenary:
                case eCharacterClass.Shadowblade:
                case eCharacterClass.Berserker:
                case eCharacterClass.Nightshade:
                case eCharacterClass.Blademaster:
                case eCharacterClass.Ranger:
                    return true;
            }

            return false;
        }

        public static bool IsDualWielderWithoutTwoHandSlot(eCharacterClass characterClass)
        {
            return characterClass != eCharacterClass.Shadowblade &&
                   characterClass != eCharacterClass.Berserker &&
                   IsDualWielder(characterClass: characterClass);
        }

        // For a skald, this'll only return true for Chain etc, but not Studded.
        public static bool IsItemGoodForPlayer(BTPlayer player, DbItemTemplate item)
        {
            return IsItemGoodForRealmClass(player.Realm, (eCharacterClass)player.CharacterClass.ID, player.Level, item);
        }

        public static bool IsItemGoodForClass(int characterClass, DbItemTemplate item)
        {
            eCharacterClass playerClass = (eCharacterClass)characterClass;
            eRealm realm = GetRealmForClass(playerClass);
            if (realm is < eRealm._FirstPlayerRealm or > eRealm._LastPlayerRealm)
                return false;

            // No player context, so evaluate against the class's max-level armor set.
            return IsItemGoodForRealmClass(realm, playerClass, 50, item);
        }

        private static bool IsItemGoodForRealmClass(eRealm realm, eCharacterClass characterClass, int level, DbItemTemplate item)
        {
            if (item.Object_Type == 0) return false;
            if (GlobalConstants.IsArmor(item.Object_Type))
            {
                eObjectType armorType = LootGeneratorUniqueItem.GetArmorType(realm, characterClass, (byte)level);
                return armorType == (eObjectType)item.Object_Type;
            }
            else if (GlobalConstants.IsInstrument(item.Object_Type) 
                     && characterClass != eCharacterClass.Minstrel && characterClass != eCharacterClass.Bard)
            {
                return false;
            }
            else if (GlobalConstants.IsWeapon(item.Object_Type))
            {
                List<eObjectType> weaponTypes = new();
                switch (realm)
                {
                    case eRealm.Albion:
                        weaponTypes = GeneratedUniqueItem.GetAlbionWeaponTypes(characterClass);
                        break;
                    case eRealm.Midgard:
                        weaponTypes = GeneratedUniqueItem.GetMidgardWeaponTypes(characterClass);
                        break;
                    case eRealm.Hibernia:
                        weaponTypes = GeneratedUniqueItem.GetHiberniaWeaponTypes(characterClass);
                        break;
                }
                // Left axes use Axe proficiency when wielded in the main hand.
                // The loot generator only rolls them for Left Axe classes, so its
                // list alone is not an equipment entitlement check.
                eObjectType weaponType = (eObjectType)item.Object_Type;
                if (weaponType == eObjectType.LeftAxe)
                    weaponType = eObjectType.Axe;
                if (!weaponTypes.Contains(weaponType))
                    return false;

                return item.Object_Type != (int)eObjectType.Shield ||
                       item.Type_Damage <= GeneratedUniqueItem.GetMaxShieldSizeFromClass(charClass: characterClass);
            }
            return true;
        }

        private static eRealm GetRealmForClass(eCharacterClass characterClass)
        {
            ICharacterClass charClass = ScriptMgr.FindCharacterClass((int)characterClass);
            if (charClass == null)
                return eRealm.None;

            var races = charClass.EligibleRaces;
            if (races == null || races.Count == 0)
                return eRealm.None;

            eRealm realm = races[0].Realm;
            for (int i = 1; i < races.Count; i++)
            {
                if (races[i].Realm != realm)
                    return eRealm.None;
            }

            return realm;
        }

        public static void MeasurePerformance(
        Action action,
        [CallerArgumentExpression("action")] string actionName = "")
        {
            if (action == null) throw new ArgumentNullException(nameof(action));

            var stopwatch = Stopwatch.StartNew();
            action();
            stopwatch.Stop();


            log.Info($"[Performance] {actionName} took {stopwatch.ElapsedMilliseconds} ms to execute.");
        }

        public static PerformanceMeasurer MeasurePerformance(string operationName, long minMsToPrint = 0)
        {
            return PerformanceMeasurer.Rent(operationName, minMsToPrint);
        }

        // Used to lookup an offline accounts crafting skill
        public static int GetDbCharacterTradeSkill(DbCoreCharacter character, eCraftingSkill craftSkill)
        {
            foreach (string skill in Util.SplitCSV(character.SerializedCraftingSkills))
            {
                string[] values = skill.Split('|');
                int dbCraftSkill = Convert.ToInt32(values[0]);
                if (Enum.IsDefined(typeof(eCraftingSkill), dbCraftSkill) && dbCraftSkill == (int)craftSkill)
                {
                    return Convert.ToInt32(values[1]);
                }
            }

            return 1;
        }
        public static int eRealmToID(eRealm realm)
        {
            switch (realm)
            {
                case eRealm.None: return 0;
                case eRealm.Albion: return 1;
                case eRealm.Midgard: return 2;
                case eRealm.Hibernia: return 3;
                default: return 0;
            }
        }
    }
    public class PerformanceMeasurer : IDisposable
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int InitialMeasurementCapacity = 8;
        private const int MaxPooledMeasurers = 64;
        private static readonly Stack<PerformanceMeasurer> _pool = new Stack<PerformanceMeasurer>();
        private static readonly object _poolLock = new object();

        private struct Measurement
        {
            public string Name;
            public long Start;
            public long End;

            public long Duration => End - Start;
        }

        private string _operationName;
        private Measurement[] _measurements;
        private int _measurementCount;
        private bool _disposed = false;
        private bool _pooled = false;
        private long _minMsToPrint = 0;
        public string ExtraData
        {
            get;
            set;
        }
        public PerformanceMeasurer(string operationName, long minMsToPrint)
        {
            _measurements = new Measurement[InitialMeasurementCapacity];
            Reset(operationName, minMsToPrint);
        }

        public static PerformanceMeasurer Rent(string operationName, long minMsToPrint)
        {
            PerformanceMeasurer measurer = null;
            lock (_poolLock)
            {
                if (_pool.Count > 0)
                {
                    measurer = _pool.Pop();
                }
            }

            measurer ??= new PerformanceMeasurer(operationName, minMsToPrint);
            measurer._pooled = true;
            measurer.Reset(operationName, minMsToPrint);
            return measurer;
        }

        private void Reset(string operationName, long minMsToPrint)
        {
            Array.Clear(_measurements, 0, _measurementCount);
            _measurementCount = 0;
            _operationName = operationName;
            _minMsToPrint = minMsToPrint;
            _disposed = false;
            ExtraData = null;

            // Automatically start the main stopwatch with the operation name
            StartMeasurement(_operationName, MonotonicTime.NowMs);
        }

        public void Start(string name)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(PerformanceMeasurer));

            StartMeasurement(name, MonotonicTime.NowMs);
        }

        public void End(string name)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(PerformanceMeasurer));

            int index = IndexOf(name);
            if (index >= 0)
            {
                _measurements[index].End = MonotonicTime.NowMs;
            }
        }

        public void Print()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(PerformanceMeasurer));


            if (_measurementCount > 0 && _measurements[0].Duration < _minMsToPrint)
            {
                return;
            }
            if (_measurementCount == 0)
            {
                log.Info($"[PerformanceNew] {_operationName} - No measurements recorded.");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"[PerformanceNew] {_operationName} measurements:");
            if (!string.IsNullOrEmpty(ExtraData))
            {
                sb.AppendLine($"ExtraData: {ExtraData}");
            }

            for (int i = 0; i < _measurementCount; i++)
            {
                Measurement measurement = _measurements[i];
                sb.AppendLine($"  {measurement.Name}: {measurement.Duration} ms");
            }

            log.Info(sb.ToString().TrimEnd());
        }

        public void Dispose()
        {
            if (!_disposed)
            { 
                // Stop the main stopwatch first if it's running
                if (_measurementCount > 0 && _measurements[0].End == 0)
                {
                    _measurements[0].End = MonotonicTime.NowMs;
                }

                // Stop any other running stopwatches
                long now = MonotonicTime.NowMs;
                for (int i = 0; i < _measurementCount; i++)
                {
                    if (_measurements[i].End == 0)
                    {
                        _measurements[i].End = now;
                    }
                }
                Print();

                _disposed = true;
                if (_pooled)
                {
                    lock (_poolLock)
                    {
                        if (_pool.Count < MaxPooledMeasurers)
                        {
                            _pool.Push(this);
                        }
                    }
                }
            }
        }

        private void StartMeasurement(string name, long start)
        {
            int index = IndexOf(name);
            if (index >= 0)
            {
                _measurements[index].Start = start;
                _measurements[index].End = 0;
                return;
            }

            if (_measurementCount == _measurements.Length)
            {
                Array.Resize(ref _measurements, _measurements.Length * 2);
            }

            _measurements[_measurementCount++] = new Measurement
            {
                Name = name,
                Start = start,
            };
        }

        private int IndexOf(string name)
        {
            for (int i = 0; i < _measurementCount; i++)
            {
                if (_measurements[i].Name == name)
                {
                    return i;
                }
            }

            return -1;
        }

        public long GetYellowsOfExperience(int level)
        {
            long exp = GameServer.ServerRules.GetExperienceForLiving(level);
            if (level >= 40 && level <= 44)
            {
                exp *= 2;
            } else if (level >= 45)
            {
                exp *= 3;
            }
            return exp;
        }
    }
}
