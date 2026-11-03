/*
 * 
 * ATLAS Events
 *
 */
using System;
using System.Reflection;
using log4net;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.RealmAbilities;
using System.Dynamic;
using DOL.GS.SalvageCalc;
using DOL.GS.PacketHandler;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Primitives;
using System.IO;
using System.Runtime.CompilerServices;
using Blackthorn.GS;
using DOL.GS.Realm;
using DOL.GS.Spells;

namespace DOL.GS.GameEvents
{
    /// <summary>
    /// This class hold the Character Creation Custom Settings
    /// This is the best example on how to change Characters parameters on Creation.
    /// </summary>
    ///
    public static class GenStaticData
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly HashSet<eCharacterClass> ExcludedClasses = new()
        {
            eCharacterClass.Bainshee,
            eCharacterClass.Warlock,
            eCharacterClass.Vampiir,
            eCharacterClass.Valkyrie,
            eCharacterClass.Heretic,
            eCharacterClass.MaulerAlb,
            eCharacterClass.MaulerHib,
            eCharacterClass.MaulerMid,
        };

        private static eRealm GetClassRealm(ICharacterClass charClass)
        {
            List<PlayerRace> races = charClass.EligibleRaces;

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

        private static void AddRealmBit(Dictionary<eProperty, int> realmMasks, eProperty property, int realmBit)
        {
            if (property is eProperty.Undefined)
                return;

            realmMasks.TryGetValue(property, out int mask);
            realmMasks[property] = mask | realmBit;
        }

        /// <summary>
        /// Maps each spec-backed property to a bitmask of the realms whose playable classes can train it.
        /// </summary>
        private static Dictionary<eProperty, int> GetPropertyRealmMasks()
        {
            Dictionary<eProperty, int> realmMasks = new();

            foreach (eCharacterClass classVal in Enum.GetValues(typeof(eCharacterClass)))
            {
                if (ExcludedClasses.Contains(classVal))
                    continue;

                ICharacterClass charClass = ScriptMgr.FindCharacterClass((int)classVal);

                if (charClass == null)
                    continue;

                eRealm realm = GetClassRealm(charClass);

                if (realm is < eRealm._FirstPlayerRealm or > eRealm._LastPlayerRealm)
                    continue;

                int realmBit = 1 << ((int)realm - 1);

                foreach (Specialization spec in SkillBase.GetSpecializationCareer(charClass.ID).Keys)
                {
                    AddRealmBit(realmMasks, SkillBase.SpecToSkill(spec.KeyName), realmBit);
                    AddRealmBit(realmMasks, SkillBase.SpecToFocus(spec.KeyName), realmBit);
                }
            }

            if (realmMasks.Count == 0)
                log.Warn("GenStaticData found no trainable specs, every skill and focus property will be dropped from property_data.json");

            return realmMasks;
        }

        private static int RealmMaskToRealm(int realmMask)
        {
            return realmMask switch
            {
                1 => (int)eRealm.Albion,
                2 => (int)eRealm.Midgard,
                4 => (int)eRealm.Hibernia,
                _ => (int)eRealm.None,
            };
        }

        public static void FixBrokenWeapons(List<DbItemTemplate> items) {

            //disabled 15th april 2026
            return;

            List<DbItemTemplate> brokenItems = items.Where(a => a.SPD_ABS == 0 && ((a.Object_Type >= 2 && a.Object_Type <= 28) || a.Object_Type == 42)).ToList();

            List<eCharacterClass> allClasses = new List<eCharacterClass>();
            foreach (eCharacterClass eCharacterClass in Enum.GetValues(typeof(eCharacterClass)))
            {
                allClasses.Add(eCharacterClass);
            }
            allClasses = allClasses.OrderBy(A => System.Guid.NewGuid().ToString()).ToList();

            //fix spd_abs
            int fixeditems = 0;
            foreach (DbItemTemplate brokenItem in brokenItems) {
                int attempts = 0;
                while (true) {
                    attempts += 1;
                    eCharacterClass randomClass = allClasses.OrderBy(A => System.Guid.NewGuid().ToString()).FirstOrDefault();
                    GeneratedUniqueItem gennedItem = AtlasROGManager.GetROG(false, (byte)brokenItem.Level, (eRealm)brokenItem.Realm, randomClass);
                    if (gennedItem.Object_Type == brokenItem.Object_Type && gennedItem.Item_Type == brokenItem.Item_Type && gennedItem.Hand == brokenItem.Hand) {
                        brokenItem.SPD_ABS = gennedItem.SPD_ABS;
                        brokenItem.Dirty = true;
                        GameServer.Database.ExecuteNonQuery($"update ItemTemplate set SPD_ABS = {gennedItem.SPD_ABS} where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                        //GameServer.Database.SaveObject(brokenItem);
                        fixeditems += 1;
                        break;
                    }

                    if (attempts % 500 == 0 ){
                    }
                    if (attempts >= 500)
                    {
                        break;
                    }
                }
            }


            fixeditems = 0;
            List<DbItemTemplate> aiGeneratedItems = items.Where(a => (a.Id_nb.StartsWith("BT_") || a.Id_nb.Contains("dbe_"))).ToList();
            foreach (DbItemTemplate brokenItem in aiGeneratedItems)
            {
                if (brokenItem.Realm == 0) continue;
                bool needsFix = brokenItem.Weight <= 0 || brokenItem.Price == 0 || brokenItem.Price == 100 || brokenItem.IsTradable == false;
                if (!needsFix) continue;

                int attempts = 0;
                while (true)
                {
                    attempts += 1;
                    eCharacterClass randomClass = allClasses.OrderBy(A => System.Guid.NewGuid().ToString()).FirstOrDefault();
                    GeneratedUniqueItem gennedItem = AtlasROGManager.GetROG(false, (byte)brokenItem.Level, (eRealm)brokenItem.Realm, randomClass);

                    bool inLevelRange = (int)Math.Abs(gennedItem.Level - brokenItem.Level) <= 4;
                    if (gennedItem.Object_Type == brokenItem.Object_Type && gennedItem.Item_Type == brokenItem.Item_Type && gennedItem.Hand == brokenItem.Hand && gennedItem.Realm == brokenItem.Realm && inLevelRange)
                    {

                        GameServer.Database.ExecuteNonQuery($"update itemtemplate set Weight = {gennedItem.Weight}, IsTradable = 1 where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                        //GameServer.Database.SaveObject(brokenItem);
                        fixeditems += 1;
                        break;
                    }

                    if (attempts % 500 == 0)
                    {
                    }

                    if (attempts >= 500)
                    {
                        break;
                    }
                }
            }
            //fix all items with 0 price set, but they're weps/armor
            fixeditems = 0;
            List<DbItemTemplate> brokenitems = items.Where(a => (a.Object_Type >= (int)eObjectType._FirstArmor && a.Object_Type <= (int)eObjectType._LastArmor) || (a.Object_Type >= (int)eObjectType._FirstWeapon && a.Object_Type <= (int)eObjectType._LastWeapon)).ToList();
            foreach (DbItemTemplate brokenItem in brokenitems)
            {
                if (brokenItem.Realm == 0) continue;
                bool needsFix =  brokenItem.Price == 0 || brokenItem.IsTradable == false;
                if (!needsFix) continue;

                int attempts = 0;
                while (true)
                {
                    attempts += 1;
                    eCharacterClass randomClass = allClasses.OrderBy(A => System.Guid.NewGuid().ToString()).FirstOrDefault();
                    GeneratedUniqueItem gennedItem = AtlasROGManager.GetROG(false, (byte)brokenItem.Level, (eRealm)brokenItem.Realm, randomClass);

                    bool inLevelRange = (int)Math.Abs(gennedItem.Level - brokenItem.Level) <= 4;
                    if (gennedItem.Object_Type == brokenItem.Object_Type && gennedItem.Item_Type == brokenItem.Item_Type && gennedItem.Hand == brokenItem.Hand && gennedItem.Realm == brokenItem.Realm && inLevelRange)
                    {

                        GameServer.Database.ExecuteNonQuery($"update itemtemplate set Weight = {gennedItem.Weight}, Price = {gennedItem.Price}, IsTradable = 1 where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                        //GameServer.Database.SaveObject(brokenItem);
                        fixeditems += 1;
                        break;
                    }

                    if (attempts % 500 == 0)
                    {
                    }

                    if (attempts >= 500)
                    {
                        break;
                    }
                }
            }

            //now fix all normal items with no weight
            fixeditems = 0;
            foreach (DbItemTemplate brokenItem in items)
            {
                if (brokenItem.Realm == 0) continue;
                bool needsFix = brokenItem.Weight <= 0;
                if (!needsFix) continue;

                if (brokenItem.Object_Type == 0) continue;
                if (brokenItem.Object_Type > 38) continue;

                int attempts = 0;
                while (true)
                {
                    attempts += 1;
                    eCharacterClass randomClass = allClasses.OrderBy(A => System.Guid.NewGuid().ToString()).FirstOrDefault();
                    GeneratedUniqueItem gennedItem = AtlasROGManager.GetROG(false, (byte)brokenItem.Level, (eRealm)brokenItem.Realm, randomClass);

                    bool inLevelRange = (int)Math.Abs(gennedItem.Level - brokenItem.Level) <= 4;
                    if (gennedItem.Object_Type == brokenItem.Object_Type && gennedItem.Item_Type == brokenItem.Item_Type && gennedItem.Hand == brokenItem.Hand && gennedItem.Realm == brokenItem.Realm && inLevelRange)
                    {

                        GameServer.Database.ExecuteNonQuery($"update itemtemplate set Weight = {gennedItem.Weight} where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                        //GameServer.Database.SaveObject(brokenItem);
                        fixeditems += 1;
                        break;
                    }

                    if (attempts % 500 == 0)
                    {
                    }
                    if (attempts >= 500)
                    {
                        break;
                    }
                }

            }



            List<DbItemTemplate> brokenDescriptionItems = items.Where(a => a.Description != null && a.Description.Contains("Generated using")).ToList();

            foreach (DbItemTemplate brokenItem in brokenItems)
            {
                 GameServer.Database.ExecuteNonQuery($"update itemtemplate set Description = '' where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");

            }

        }


        //Focus level issue
        public static void FixBrokenStaffs(List<DbItemTemplate> items)
        { 

            List<DbItemTemplate> brokenItems = items.Where(a => a.Object_Type == (int)eObjectType.Staff).ToList();


            int fixeditems = 0;
            foreach (DbItemTemplate brokenItem in brokenItems)
            {
                for (int i = 0; i < 10; i++)
                {
                    int statType = brokenItem.GetBonusType2(i);

                    bool fix = statType >= 120 && statType <= 144;
                    if (statType == 165)
                    {
                        fix = true;
                    }
                    if (fix)
                    {
                        int amount = brokenItem.GetBonusAmount(i);
                        int max = Math.Min(50, brokenItem.Level);
                        if (amount < max)
                        {

                            GameServer.Database.ExecuteNonQuery($"update DbItemTemplate set Bonus{(i + 1)} = {max} where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                            fixeditems += 1;
                        }
                    }
                }
            }


        }
        private static string GetCostTypeName(SpellCostType costType)
        {
            switch (costType)
            {
                case SpellCostType.Health:
                    return "health";
                case SpellCostType.Endurance:
                    return "endurance";
                default:
                    return "power";
            }
        }

        /// <summary>
        /// Dumps every spell's tooltip data so the launcher can render effect mouseovers from a local file instead of
        /// asking the server. The game client gets the same information as a delve string it caches per session
        /// (see PacketLib1110.SendUpdateIcons and GameClient.CanSendTooltip); none of it depends on who cast the
        /// spell, so a snapshot taken at startup stays correct until the spell tables change.
        /// </summary>
        private static void GenerateSpellData(GamePlayer player)
        {
            Dictionary<int, KeyValuePair<Spell, SpellLine>> spellsById = new();

            // Line spells first. Their Level is the level the spell is actually trained at, while the global spell
            // index holds every spell at level 1.
            foreach (SpellLine line in SkillBase.GetAllSpellLines())
            {
                foreach (Spell lineSpell in SkillBase.GetSpellList(line.KeyName))
                {
                    if (!spellsById.ContainsKey(lineSpell.ID))
                        spellsById[lineSpell.ID] = new KeyValuePair<Spell, SpellLine>(lineSpell, line);
                }
            }

            // Everything that isn't on a line: item procs, charges, mob spells.
            foreach (Spell indexedSpell in SkillBase.GetAllSpells())
            {
                if (!spellsById.ContainsKey(indexedSpell.ID))
                    spellsById[indexedSpell.ID] = new KeyValuePair<Spell, SpellLine>(indexedSpell, null);
            }

            List<object> spellData = new(spellsById.Count);
            HashSet<int> seenTooltipIds = new(spellsById.Count);
            int sharedTooltipIds = 0;
            int missingHandlers = 0;

            foreach (var pair in spellsById)
            {
                Spell spell = pair.Value.Key;

                // Only spells that can sit on the effect bar are worth shipping. Everything else (direct damage,
                // heals, teleports) never produces an icon for the launcher to describe.
                if (spell.Duration <= 0 && spell.Concentration <= 0 && !spell.IsFocus && !spell.IsPulsing)
                    continue;

                string description = spell.Description;
                string costType = "power";

                try
                {
                    ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(player, spell, pair.Value.Value);

                    if (spellHandler != null)
                    {
                        // The same text that goes to the game client as the delve string.
                        description = spellHandler.ShortDescription;
                        costType = GetCostTypeName(spellHandler.CostType);
                    }
                    else
                        missingHandlers++;
                }
                catch (Exception e)
                {
                    missingHandlers++;

                    if (log.IsDebugEnabled)
                        log.Debug($"GenStaticData could not build a handler for spell {spell.ID} ({spell.Name})", e);
                }

                if (spell.InternalID != 0 && !seenTooltipIds.Add(spell.InternalID))
                    sharedTooltipIds++;

                spellData.Add(new
                {
                    tooltipId = spell.InternalID,
                    spellId = spell.ID,
                    icon = spell.Icon,
                    name = spell.Name,
                    description,
                    spellType = spell.SpellType.ToString(),
                    level = spell.Level,
                    powerCost = spell.Power,
                    costType,
                    castTime = spell.CastTime,
                    isInstant = spell.CastTime == 0,
                    range = spell.Range,
                    radius = spell.Radius,
                    duration = spell.Duration / 1000.0,
                    recastDelay = spell.RecastDelay / 1000.0,
                    frequency = spell.Frequency,
                    concentration = spell.Concentration,
                    damageType = spell.DamageTypeToString(),
                    target = spell.Target.ToString(),
                    isFocus = spell.IsFocus,
                    isPulsing = spell.IsPulsing
                });
            }

            File.WriteAllText("spell_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(spellData));
            log.Info($"GenStaticData wrote spell_data.json with {spellData.Count} spells ({sharedTooltipIds} sharing a tooltip id with another spell, {missingHandlers} without a spell handler)");
        }

        /// <summary>
        /// Dumps the ability table plus the icons the ability-based effects report. Protect, Guard, Intercept and
        /// friends reach the client through the same icon packet as spells, but they carry no spell, so
        /// ECSGameEffect.TooltipId falls back to the icon the effect class hardcodes. That icon is the only thing
        /// tying an effect on the bar back to a row in the ability table.
        /// </summary>
        private static void GenerateAbilityData()
        {
            List<DbAbility> abilities = GameServer.Database.SelectAllObjects<DbAbility>().ToList();
            List<object> abilityData = new(abilities.Count);

            foreach (DbAbility ability in abilities)
            {
                abilityData.Add(new
                {
                    keyName = ability.KeyName,
                    name = ability.Name,
                    description = ability.Description,
                    abilityId = ability.AbilityID,
                    internalId = ability.InternalID,
                    icon = ability.IconID,
                    implementation = ability.Implementation
                });
            }

            List<object> effectIcons = new();
            Type[] types;

            try
            {
                types = typeof(ECSGameAbilityEffect).Assembly.GetTypes();
            }
            catch (Exception e)
            {
                log.Error("GenStaticData could not enumerate ability effect types", e);
                types = Array.Empty<Type>();
            }

            foreach (Type type in types)
            {
                if (type.IsAbstract || !type.IsSubclassOf(typeof(ECSGameAbilityEffect)))
                    continue;

                try
                {
                    // These icon getters are either constants or only branch on the owner, so an instance that was
                    // never constructed is enough to read the value a player would see.
                    ECSGameAbilityEffect effect = (ECSGameAbilityEffect) RuntimeHelpers.GetUninitializedObject(type);
                    ushort icon = effect.Icon;

                    if (icon == 0)
                        continue;

                    effectIcons.Add(new
                    {
                        effectClass = type.Name,
                        icon
                    });
                }
                catch (Exception e)
                {
                    if (log.IsDebugEnabled)
                        log.Debug($"GenStaticData could not read the icon of {type.Name}", e);
                }
            }

            File.WriteAllText("ability_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                abilities = abilityData,
                effectIcons
            }));

            log.Info($"GenStaticData wrote ability_data.json with {abilityData.Count} abilities and {effectIcons.Count} ability effect icons");
        }

        /// <summary>
        /// Register Character Creation Events
        /// </summary>
        /// <param name="e"></param>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        [ScriptLoadedEvent]
        public static void Initialize(List<DbItemTemplate> allItems)
        {
            log.Info("Generating static data");


            foreach (eCharacterClass cl in Enum.GetValues(typeof(eCharacterClass)))
            {
                var cli = ScriptMgr.FindCharacterClass((int)cl);
                if (cli != null)
                { 
                }
            }

            Dictionary<int, Dictionary<int, string>> realmXZones = new Dictionary<int, Dictionary<int, string>>()
            {
                { 1, new Dictionary<int, string>() },
                { 2, new Dictionary<int, string>() },
                { 3, new Dictionary<int, string>() },
            };
            List<DbZone> allDbZones = GameServer.Database.SelectAllObjects<DbZone>().ToList();

            log.Info("Generating static data got zones");
            foreach (DbZone zone in allDbZones)
            {
                if (zone.Name == "Wilton" || zone.Name == "Molvik" || zone.Name == "Leirvik") continue;
                int realm = 0;
                switch (zone.RegionID)
                {
                    case 239:
                    case 26:
                        realm = 1;
                        break;
                    case 101:   
                    case 240:
                        realm = 2;
                        break;
                    case 241:
                    case 209:
                        realm = 3;
                        break;
                }
                if (realm > 0)
                {
                    realmXZones[realm].Add(zone.ZoneID, zone.Name);
                }
            }
            string mapsOutput = "";
            foreach (var kvp in realmXZones)
            {
                foreach (var kvpkvp in kvp.Value.OrderBy(a => a.Value))
                {
                    var zoneGen = QuestGenTimer.QuestGenZones.FirstOrDefault(a => a.ZoneID == kvpkvp.Key); 
                    mapsOutput += $"state.RealmXZones[{kvp.Key}].Add({kvpkvp.Key}, new Zone(\"{kvpkvp.Value}\", {(zoneGen != null ? zoneGen.MinLevel : 1)}));\n";
                }
            }
            File.WriteAllText($"zonesdata.txt", mapsOutput);

            //FixBrokenStaffs();
            log.Info("Generating static data fixing broken weapons");
            FixBrokenWeapons(allItems);
            log.Info("Generating static data fixed broken weapons");

            string[] ClothSalvageList = new string[30];
            #region Cloth Squares
            //Albion
            ClothSalvageList[0] = "woolen_cloth_squares";
            ClothSalvageList[1] = "linen_cloth_squares";
            ClothSalvageList[2] = "brocade_cloth_squares";
            ClothSalvageList[3] = "silk_cloth_squares";
            ClothSalvageList[4] = "gossamer_cloth_squares";
            ClothSalvageList[5] = "sylvan_cloth_squares";
            ClothSalvageList[6] = "seamist_cloth_squares";
            ClothSalvageList[7] = "nightshade_cloth_squares";
            ClothSalvageList[8] = "wyvernskin_cloth_squares";
            ClothSalvageList[9] = "silksteel_cloth_squares";
            //Midgard
            ClothSalvageList[10] = "woolen_cloth_squares";
            ClothSalvageList[11] = "linen_cloth_squares";
            ClothSalvageList[12] = "brocade_cloth_squares";
            ClothSalvageList[13] = "silk_cloth_squares";
            ClothSalvageList[14] = "gossamer_cloth_squares";
            ClothSalvageList[15] = "sylvan_cloth_squares";
            ClothSalvageList[16] = "seamist_cloth_squares";
            ClothSalvageList[17] = "nightshade_cloth_squares";
            ClothSalvageList[18] = "wyvernskin_cloth_squares";
            ClothSalvageList[19] = "silksteel_cloth_squares";
            //Hibernia
            ClothSalvageList[20] = "woolen_cloth_squares";
            ClothSalvageList[21] = "linen_cloth_squares";
            ClothSalvageList[22] = "brocade_cloth_squares";
            ClothSalvageList[23] = "silk_cloth_squares";
            ClothSalvageList[24] = "gossamer_cloth_squares";
            ClothSalvageList[25] = "sylvan_cloth_squares";
            ClothSalvageList[26] = "seamist_cloth_squares";
            ClothSalvageList[27] = "nightshade_cloth_squares";
            ClothSalvageList[28] = "wyvernskin_cloth_squares";
            ClothSalvageList[29] = "silksteel_cloth_squares";
            #endregion
            string[] LeatherSalvageList = new string[30];
            #region Leather Squares
            //Albion
            LeatherSalvageList[0] = "rawhide_leather_squares";
            LeatherSalvageList[1] = "tanned_leather_squares";
            LeatherSalvageList[2] = "cured_leather_squares";
            LeatherSalvageList[3] = "hard_leather_squares";
            LeatherSalvageList[4] = "rigid_leather_squares";
            LeatherSalvageList[5] = "embossed_leather_squares";
            LeatherSalvageList[6] = "imbued_leather_squares";
            LeatherSalvageList[7] = "runed_leather_squares";
            LeatherSalvageList[8] = "eldritch_leather_squares";
            LeatherSalvageList[9] = "tempered_leather_squares";
            //Midgard
            LeatherSalvageList[10] = "rawhide_leather_squares";
            LeatherSalvageList[11] = "tanned_leather_squares";
            LeatherSalvageList[12] = "cured_leather_squares";
            LeatherSalvageList[13] = "hard_leather_squares";
            LeatherSalvageList[14] = "rigid_leather_squares";
            LeatherSalvageList[15] = "embossed_leather_squares";
            LeatherSalvageList[16] = "imbued_leather_squares";
            LeatherSalvageList[17] = "runed_leather_squares";
            LeatherSalvageList[18] = "eldritch_leather_squares";
            LeatherSalvageList[19] = "tempered_leather_squares";
            //Hibernia
            LeatherSalvageList[20] = "rawhide_leather_squares";
            LeatherSalvageList[21] = "tanned_leather_squares";
            LeatherSalvageList[22] = "cured_leather_squares";
            LeatherSalvageList[23] = "hard_leather_squares";
            LeatherSalvageList[24] = "rigid_leather_squares";
            LeatherSalvageList[25] = "embossed_leather_squares";
            LeatherSalvageList[26] = "imbued_leather_squares";
            LeatherSalvageList[27] = "runed_leather_squares";
            LeatherSalvageList[28] = "eldritch_leather_squares";
            LeatherSalvageList[29] = "tempered_leather_squares";
            #endregion
            string[] StripsSalvageList = new string[30];
            #region Strips Metal Combo
            //Albion
            StripsSalvageList[0] = "bronze_metal_bars";
            StripsSalvageList[1] = "iron_metal_bars";
            StripsSalvageList[2] = "steel_metal_bars";
            StripsSalvageList[3] = "alloy_metal_bars";
            StripsSalvageList[4] = "fine_alloy_metal_bars";
            StripsSalvageList[5] = "mithril_metal_bars";
            StripsSalvageList[6] = "adamantium_metal_bars";
            StripsSalvageList[7] = "asterite_metal_bars";
            StripsSalvageList[8] = "netherium_metal_bars";
            StripsSalvageList[9] = "arcanium_metal_bars";
            //Midgard
            StripsSalvageList[10] = "bronze_metal_bars";
            StripsSalvageList[11] = "iron_metal_bars";
            StripsSalvageList[12] = "steel_metal_bars";
            StripsSalvageList[13] = "alloy_metal_bars";
            StripsSalvageList[14] = "fine_alloy_metal_bars";
            StripsSalvageList[15] = "mithril_metal_bars";
            StripsSalvageList[16] = "adamantium_metal_bars";
            StripsSalvageList[17] = "asterite_metal_bars";
            StripsSalvageList[18] = "netherium_metal_bars";
            StripsSalvageList[19] = "arcanium_metal_bars";
            //Hibernia
            StripsSalvageList[20] = "leaf_strips";
            StripsSalvageList[21] = "bone_strips";
            StripsSalvageList[22] = "vine_strips";
            StripsSalvageList[23] = "shell_strips";
            StripsSalvageList[24] = "fossil_strips";
            StripsSalvageList[25] = "amber_strips";
            StripsSalvageList[26] = "coral_strips";
            StripsSalvageList[27] = "chitin_strips";
            StripsSalvageList[28] = "petrified_strips";
            StripsSalvageList[29] = "crystalized_strips";

            #endregion
            string[] WoodSalvageList = new string[30];
            #region Wooden Boards
            //Albion
            WoodSalvageList[0] = "rowan_wooden_boards";
            WoodSalvageList[1] = "elm_wooden_boards";
            WoodSalvageList[2] = "oaken_wooden_boards";
            WoodSalvageList[3] = "ironwood_wooden_boards";
            WoodSalvageList[4] = "heartwood_wooden_boards";
            WoodSalvageList[5] = "runewood_wooden_boards";
            WoodSalvageList[6] = "stonewood_wooden_boards";
            WoodSalvageList[7] = "ebonwood_wooden_boards";
            WoodSalvageList[8] = "dyrwood_wooden_boards";
            WoodSalvageList[9] = "duskwood_wooden_boards";
            //Midgard
            WoodSalvageList[10] = "rowan_wooden_boards";
            WoodSalvageList[11] = "elm_wooden_boards";
            WoodSalvageList[12] = "oaken_wooden_boards";
            WoodSalvageList[13] = "ironwood_wooden_boards";
            WoodSalvageList[14] = "heartwood_wooden_boards";
            WoodSalvageList[15] = "runewood_wooden_boards";
            WoodSalvageList[16] = "stonewood_wooden_boards";
            WoodSalvageList[17] = "ebonwood_wooden_boards";
            WoodSalvageList[18] = "dyrwood_wooden_boards";
            WoodSalvageList[19] = "duskwood_wooden_boards";
            //Hibernia
            WoodSalvageList[20] = "rowan_wooden_boards";
            WoodSalvageList[21] = "elm_wooden_boards";
            WoodSalvageList[22] = "oaken_wooden_boards";
            WoodSalvageList[23] = "ironwood_wooden_boards";
            WoodSalvageList[24] = "heartwood_wooden_boards";
            WoodSalvageList[25] = "runewood_wooden_boards";
            WoodSalvageList[26] = "stonewood_wooden_boards";
            WoodSalvageList[27] = "ebonwood_wooden_boards";
            WoodSalvageList[28] = "dyrwood_wooden_boards";
            WoodSalvageList[29] = "duskwood_wooden_boards";
            #endregion
            string[] MetalSalvageList = new string[30];
            #region Metal Bars
            //Albion
            MetalSalvageList[0] = "bronze_metal_bars";
            MetalSalvageList[1] = "iron_metal_bars";
            MetalSalvageList[2] = "steel_metal_bars";
            MetalSalvageList[3] = "alloy_metal_bars";
            MetalSalvageList[4] = "fine_alloy_metal_bars";
            MetalSalvageList[5] = "mithril_metal_bars";
            MetalSalvageList[6] = "adamantium_metal_bars";
            MetalSalvageList[7] = "asterite_metal_bars";
            MetalSalvageList[8] = "netherium_metal_bars";
            MetalSalvageList[9] = "arcanium_metal_bars";
            //Midgard
            MetalSalvageList[10] = "bronze_metal_bars";
            MetalSalvageList[11] = "iron_metal_bars";
            MetalSalvageList[12] = "steel_metal_bars";
            MetalSalvageList[13] = "alloy_metal_bars";
            MetalSalvageList[14] = "fine_alloy_metal_bars";
            MetalSalvageList[15] = "mithril_metal_bars";
            MetalSalvageList[16] = "adamantium_metal_bars";
            MetalSalvageList[17] = "asterite_metal_bars";
            MetalSalvageList[18] = "netherium_metal_bars";
            MetalSalvageList[19] = "arcanium_metal_bars";
            //Hibernia
            MetalSalvageList[20] = "copper_metal_bars";
            MetalSalvageList[21] = "ferrite_metal_bars";
            MetalSalvageList[22] = "quartz_metal_bars";
            MetalSalvageList[23] = "dolomite_metal_bars";
            MetalSalvageList[24] = "cobalt_metal_bars";
            MetalSalvageList[25] = "carbide_metal_bars";
            MetalSalvageList[26] = "sapphire_metal_bars";
            MetalSalvageList[27] = "diamond_metal_bars";
            MetalSalvageList[28] = "netherite_metal_bars";
            MetalSalvageList[29] = "arcanite_metal_bars";
            #endregion


            

            string salvageMatsOutput = "";
            for (int i = 0; i < 30; i++)
            {
                string realmName = "Albion";
                int tier = i;

                if (i < 10)
                {
                    realmName = "Albion";
                    tier = i - 0;
                } else if (i < 20)
                {
                    realmName = "Midgard";
                    tier = i - 10;
                } else
                {
                    realmName = "Hibernia";
                    tier = i - 20;
                }
                //tier += 1;

                salvageMatsOutput += $"new SalvageMaterial(eRealm.{realmName}, SalvageMaterialType.Cloth, \"{ClothSalvageList[i]}\", {tier}),\n";
                salvageMatsOutput += $"new SalvageMaterial(eRealm.{realmName}, SalvageMaterialType.Leather, \"{LeatherSalvageList[i]}\", {tier}),\n";
                salvageMatsOutput += $"new SalvageMaterial(eRealm.{realmName}, SalvageMaterialType.Wood, \"{WoodSalvageList[i]}\", {tier}),\n";
                salvageMatsOutput += $"new SalvageMaterial(eRealm.{realmName}, SalvageMaterialType.Metal, \"{MetalSalvageList[i]}\", {tier}),\n";
                salvageMatsOutput += $"new SalvageMaterial(eRealm.{realmName}, SalvageMaterialType.Strips, \"{StripsSalvageList[i]}\", {tier}),\n";
            }
            File.WriteAllText($"salvagemats.txt", salvageMatsOutput);

            List<DbClassXRealmAbility> classxra = GameServer.Database.SelectAllObjects<DbClassXRealmAbility>().ToList();
            List<DbAbility> abilities = GameServer.Database.SelectAllObjects<DbAbility>().ToList();

            List<object> output = new List<object>();
            foreach (DbClassXRealmAbility ra in classxra)
            {
                var ability = abilities.Where(a => a.KeyName == ra.AbilityKey).FirstOrDefault();
                if (ability == null)
                {
                    log.Info($"GenData couldn't find {ra.AbilityKey}");
                    continue;
                }
                var instance = SkillBase.GetNewAbilityInstance(ability.KeyName, 1) as RealmAbility;
                if (instance == null)
                {
                    log.Info($"{ability.Implementation} not found");
                    continue;
                }
                List<int> values = new List<int>();
                List<int> costs = new List<int>();
                for (int i = 1; i <= instance.MaxLevel; i++)
                {
                    int cost = instance.CostForUpgrade(i - 1);
                    costs.Add(cost);

                    if (instance is RAStatEnhancer)
                    {
                        values.Add(((RAStatEnhancer)instance).GetAmountForLevel(i));
                    }
                    if (instance is RAPropertyEnhancer)
                    {
                        values.Add(((RAPropertyEnhancer)instance).GetAmountForLevel(i));
                    }
                }

                string delve = string.Join("\n", instance.DelveInfo);
                object obj = new
                {
                    name = ability.Name,
                    classId = ra.CharClass,
                    delve = delve,
                    costs = costs,
                    values = values, 
                    isActive = instance is TimedRealmAbility
                };
                output.Add(obj);

            }
            if (System.IO.Directory.Exists("D:\\Projects\\React\\daoc-shard-player-explorer\\data"))
            {
            }
            Dictionary<eProperty, int> propertyRealmMasks = GetPropertyRealmMasks();
            HashSet<eProperty> specBackedProperties = new(SkillBase.SpecToSkillTable.Values);
            specBackedProperties.UnionWith(SkillBase.SpecToFocusTable.Values);

            List<object> propertyNames = new List<object>();
            foreach (var kvp in SkillBase.PropertyNames)
            {
                int realm = (int)eRealm.None;

                if (specBackedProperties.Contains(kvp.Key))
                {
                    // No playable class trains the spec behind this property, so it only exists for an excluded class.
                    if (!propertyRealmMasks.TryGetValue(kvp.Key, out int realmMask))
                        continue;

                    realm = RealmMaskToRealm(realmMask);
                }

                propertyNames.Add(new
                {
                    name = kvp.Key,
                    value = kvp.Value,
                    realm = realm,
                });
            }

            List<object> classData = new List<object>();
            foreach (eCharacterClass classVal in Enum.GetValues(typeof(eCharacterClass)))
            {
                if (ExcludedClasses.Contains(classVal)) continue;

                var charClass = ScriptMgr.FindCharacterClass((int)classVal);
                if (charClass == null) continue;

                List<string> raceNames = charClass.EligibleRaces.Select(a => a.ID.ToString()).ToList();
                classData.Add(new
                {
                    name = charClass.Name,
                    id = charClass.ID,
                    specMultiplier = charClass.SpecPointsMultiplier,
                    isBaseClass = !charClass.HasAdvancedFromBaseClass(),
                    primaryStat = charClass.PrimaryStat,
                    secondaryStat = charClass.SecondaryStat,   
                    tertiaryStat = charClass.TertiaryStat,
                    playableRaces = raceNames

                });
            }
            string realmAbilityData = Newtonsoft.Json.JsonConvert.SerializeObject(output);
            if (OperatingSystem.IsLinux())
            {
                string linuxDataDirectory = Environment.GetEnvironmentVariable("BLACKTHORN_STATIC_DATA_DIR");
                if (string.IsNullOrWhiteSpace(linuxDataDirectory))
                    linuxDataDirectory = System.IO.Path.Combine(Environment.CurrentDirectory, "generated-data");

                string realmAbilityDataPath = System.IO.Path.Combine(linuxDataDirectory, "ra_data.json");
                string temporaryRealmAbilityDataPath = realmAbilityDataPath + ".tmp";
                try
                {
                    System.IO.Directory.CreateDirectory(linuxDataDirectory);
                    System.IO.File.WriteAllText(temporaryRealmAbilityDataPath, realmAbilityData);
                    System.IO.File.Move(temporaryRealmAbilityDataPath, realmAbilityDataPath, true);
                }
                catch (Exception e)
                {
                    log.Error($"GenStaticData could not write {realmAbilityDataPath}", e);
                }
            }

            if (System.IO.Directory.Exists("D:\\Projects\\React\\blackthorn-website\\data"))
            {
                System.IO.File.WriteAllText($"D:\\Projects\\React\\blackthorn-website\\data\\property_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(propertyNames));
                System.IO.File.WriteAllText($"D:\\Projects\\React\\blackthorn-website\\data\\ra_data.json", realmAbilityData);
                System.IO.File.WriteAllText($"D:\\Projects\\React\\blackthorn-website\\data\\class_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(classData));
            }
            List<object> salvageOutput = new List<object>();


            Dictionary<string, object> properties = new Dictionary<string, object>();
            var sCalc = new SalvageCalculator(); 
            List<string> done = new List<string>();

            int itemsDone = 0;

            List<string> doneList = new List<string>();


            string clothSquareTrashloot = @"
            484 silver coin
485 brass coin
509 decorated brooch
581 fishing hooks
582 can of bait
592 polished mirror
584 silver key
609 pile of old coins
620 golden earring
621 silver earring
111 amber nugget
117 pearl
117 moonstone
509 decorated brooch
581 fishing hooks
582 can of bait
586 drinking horn
625 rusted animal trap
111 amber
112 heliodor
112 yellow tourmaline
117 moonstone
585 bronze key
118 polished onyx
118 black diamond
118 onyx
118 obsidian
110 blood red ruby
118 polished onyx
509 decorated brooch
583 golden key
110 red spinel
116 purple amethyst
117 rough diamond
118 black opal
113 green emerald
110 zircon
116 kunzite
117 cat eye�s apatite
118 polished onyx
116 violet diamond
110 red diamond
110 blood red ruby
113 green tourmaline
113 choprase
118 black diamond
111 topaz
112 heliodor
118 obsidian
110 rhodolite
615 broken tusk
518 damaged hoof
625 rusted animal trap
625 rusted animal trap
112 heliodor
114 turquoise
115 azurite
118 obsidian
113 kornerupine
116 alexandrite
111 carnelian
119 sphene
609 pile of old coins
115 lapis lazuli
116 purple amethyst
112 yellow tourmaline
112 yellow topaz
118 onyx
117 moonstone
113 jade
113 aventurine
117 pearl
111 peridot
116 alexandrite
111 carnelian
119 sphene
609 pile of old coins
112 yellow tourmaline
115 azurite
111 topaz
113 jade
113 chyroprase
113 malachite
113 aventurine
116 violet diamond
110 red diamond
117 cat eye�s apatite
111 peridot
113 kornerupine
110 rhodolite
116 kunzite
113 chrome diopside
110 zircon
626 chitin leg tip
516 dented carapace
517 thick carapace

            ";
            /*
            var spll = clothSquareTrashloot.Split("\n");
            foreach (string ll in spll)
            {
                string line = ll.Trim();
                if (line.Length < 5) continue;
                string numb = Regex.Match(line, @"\d+").Value;
                string itemName = line.Replace(numb + " ", "").Replace("\r", "");

                foreach (var item in items.Where(a => a.Name.ToLower() == itemName))
                {
                    item.Bonus = 4;
                    GameServer.Database.ExecuteNonQuery($"update DbItemTemplate set `Bonus` = {item.Bonus} where Id_nb = '{item.Id_nb}'");
                }

            }
            */
            string ggg = "";

            DbAccount acc = new DbAccount()
            {
                Language = "EN",
                Name = "test",
                Password = "tt",
                
            };
            GameClient client = new GameClient(null);
            client.Out = new DummyPacketLib();
            client.Account = acc;
            client.Account.Characters = new List<DbCoreCharacter>().ToArray();
            GamePlayer player = new GamePlayer(client, new DbCoreCharacter());
            player.AddCraftingSkill(eCraftingSkill.MetalWorking, 500);
            player.AddCraftingSkill(eCraftingSkill.ClothWorking, 500);
            player.AddCraftingSkill(eCraftingSkill.WoodWorking, 500);

            // These will get saved to /Debug/ or whatever your configuration is
            //GenerateSpellData(player);
            //GenerateAbilityData();

            /*
            foreach (var item in items.OrderByDescending(a => a.Level))
            {
                if (item.Object_Type >= (int)eObjectType._FirstArmor && item.Object_Type <= (int)eObjectType._LastArmor)
                {
                    if (item.Item_Type != (int)eInventorySlot.HeadArmor) continue;
                    if (item.Realm == 0) continue;
                    if (item.Price == 0) continue;

                    GameInventoryItem DbInventoryItem = new GameInventoryItem(item);
                    int craftSkill = (int)CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(DbInventoryItem);
                    string key = $"{item.Realm}_{item.Level}_{craftSkill}";
                    if (doneList.Contains(key)) continue;

                    player.Realm = (eRealm)item.Realm;

                    var response = sCalc.GetSalvage(player, DbInventoryItem, true);

                    //ggg += $"b:({item.Level}, {item.Realm}, {response.ID}, {response.Count}),\n";
                    if (item.Level >= 40)
                    {
                        response.Count = (int)(response.Count / 2);
                    }
                    //ggg += $"({item.Level}, {item.Realm}, {craftSkill}, \"{response.ID}\", {response.Count}, \"{item.Id_nb}\"),\n";
                    ggg += $"new SalvageInfoData({item.Level}, {item.Realm}, {craftSkill}, \"{response.ID}\", {response.Count}, \"{item.Id_nb}\"),\n";

                    DbInventoryItem = null;
                    doneList.Add(key);

                }
            }

            
            for (int level = 1; level <= 51; level++)
            {

                for (int objectType = (int)eObjectType._FirstArmor + 1; objectType <= (int)eObjectType._LastArmor; objectType++)
                {
                    for (int realm = 1; realm <= 3; realm++)
                    {
                        GameInventoryItem DbInventoryItem = new GameInventoryItem();
                        DbInventoryItem.Object_Type = objectType;
                        DbInventoryItem.Level = level;
                        DbInventoryItem.Price = 100;
                        DbInventoryItem.SalvageYieldID = 0;
                        DbInventoryItem.Item_Type = (int)eInventorySlot.HeadArmor;
                        DbInventoryItem.Realm = realm;
                        player.Realm = (eRealm)DbInventoryItem.Realm;
                        int craftSkill = (int)CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(DbInventoryItem);
                        string key = $"{DbInventoryItem.Realm}_{DbInventoryItem.Level}_{craftSkill}";
                        if (doneList.Contains(key)) continue;


                        var response = sCalc.GetSalvage(player, DbInventoryItem, false);
                        response.Count = (int)(response.Count / 2);
                        ggg += $"new SalvageInfoData({DbInventoryItem.Level}, {DbInventoryItem.Realm}, {craftSkill}, \"{response.ID}\", {response.Count}, \"{DbInventoryItem.Id_nb}\"),\n";

                        DbInventoryItem = null;
                        doneList.Add(key);
                    }

                    for (int realm = 1; realm <= 3; realm++)
                    {
                        GameInventoryItem DbInventoryItem = new GameInventoryItem();
                        DbInventoryItem.Object_Type = (int)eObjectType.Staff;
                        DbInventoryItem.Level = level;
                        DbInventoryItem.Price = 100;
                        DbInventoryItem.SalvageYieldID = 0;
                        DbInventoryItem.Item_Type = (int)eInventorySlot.TwoHandWeapon;
                        DbInventoryItem.Realm = realm;
                        int craftSkill = (int)CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(DbInventoryItem);
                        string key = $"{DbInventoryItem.Realm}_{DbInventoryItem.Level}_{craftSkill}";
                        if (doneList.Contains(key)) continue;

                        player.Realm = (eRealm)DbInventoryItem.Realm;

                        var response = sCalc.GetSalvage(player, DbInventoryItem, false);

                        response.Count = (int)(response.Count / 2);
                        ggg += $"new SalvageInfoData({DbInventoryItem.Level}, {DbInventoryItem.Realm}, {craftSkill}, \"{response.ID}\", {response.Count}, {response.Tier}, \"staff_{DbInventoryItem.Id_nb}\"),\n";

                        DbInventoryItem = null;
                        doneList.Add(key);
                    }
                }
            }*/
            System.IO.File.WriteAllText($"sssssssss.txt", ggg);
            /*
            foreach (var item in items.OrderByDescending(a => a.Level))
            {
                //( int ObjectType, int ItemType, int Extension, int Level, int SPD_ABS, int Item_Type, int Type_Damage, int Price, bool IsCrafted)
                string key = $"l{item.Level}r{item.Realm}it{item.Item_Type}e{item.Extension}spd{item.SPD_ABS}td{item.Type_Damage}pr{item.Price}";
                //if (done.Contains(key)) continue;

                SalvageOutput salv = new SalvageOutput()
                {
                    ObjectType = item.Object_Type,
                    ItemType = item.Item_Type,
                    Extension = item.Extension,
                    Level = item.Level,
                    SPD_ABS = item.SPD_ABS,
                    Type_Damage = item.Type_Damage,
                    Price = item.Price,
                    IsCrafted = false
                };

                var response = sCalc.GetSalvage2((eRealm)item.Realm, salv.ObjectType, salv.Extension, salv.Level, salv.SPD_ABS, salv.ItemType, salv.Type_Damage, salv.Price, false);

                string prior = item.GeneratedSalvage;

                item.GeneratedSalvage = Newtonsoft.Json.JsonConvert.SerializeObject(new
                {
                    Count = response.Count,
                    Material = response.ID
                });

                if (prior != item.GeneratedSalvage)
                {
                    item.Dirty = true;
                    GameServer.Database.ExecuteNonQuery($"update DbItemTemplate set GeneratedSalvage = '{item.GeneratedSalvage}' where Id_nb = '{item.Id_nb}'");
                    itemsDone += 1;

                    if (itemsDone % 50 == 0)
                    {
                        
                    }
                }

                salvageOutput.Add(new
                {
                    Key = key,
                    Object_Type = item.Object_Type,
                    ItemType = item.Item_Type,
                    Extension = item.Extension,
                    Level = item.Level,
                    SPD_ABS = item.SPD_ABS,
                    Type_Damage = item.Type_Damage,
                    Price = item.Price,
                    IsCrafted = false
                });
                done.Add(key);
            }*/
            if (System.IO.Directory.Exists("D:\\Projects\\React\\daoc-shard-player-explorer\\data"))
            {
                System.IO.File.WriteAllText($"D:\\Projects\\React\\daoc-shard-player-explorer\\data\\salvage_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(salvageOutput));
            }


            List<DbMerchantItem> merchantItems = GameServer.Database.SelectAllObjects<DbMerchantItem>().ToList(); 
            /*
            foreach (MerchantItem merchantItem in merchantItems)
            {
                var exists = allItems.Where(a => a.Id_nb == merchantItem.ItemTemplateID).FirstOrDefault();
                if (exists != null) continue;


                var matchingItems = allItems.Where(item => item.Id_nb.Substring(0, item.Id_nb.Length - 1) == merchantItem.ItemTemplateID).ToList();
                if (matchingItems.Count == 0)
                {
                    matchingItems = allItems.Where(item => item.Id_nb == merchantItem.ItemTemplateID.Substring(0, merchantItem.ItemTemplateID.Length - 1)).ToList();
                }
                if (matchingItems.Count == 0)
                {
                    continue;
                }
                if (matchingItems.Count > 1)
                {
                    continue;
                }
                if (matchingItems.Count == 1)
                {
                    DbItemTemplate item = matchingItems.FirstOrDefault();
                    merchantItem.ItemTemplateID = item.Id_nb;
                    merchantItem.Dirty = true;
                    GameServer.Database.SaveObject(merchantItem);

                }
            }
            */
            
            /*
            List<string> doneKeys = new List<string>();
            foreach (MerchantItem merchantItem in merchantItems.ToList())
            {
                string key = $"{merchantItem.ItemListID}_{merchantItem.ItemTemplateID}_{merchantItem.PageNumber}_{merchantItem.SlotPosition}";
                if (doneKeys.Contains(key))
                {
                    continue;
                }
                var sameSlots = merchantItems.Where(a => a.ItemListID == merchantItem.ItemListID && a.PageNumber == merchantItem.PageNumber && a.SlotPosition == merchantItem.SlotPosition && a.ObjectId != merchantItem.ObjectId).ToList();
                if (sameSlots.Count > 0)
                {
                    foreach (var slot in sameSlots)
                    {
                        GameServer.Database.ExecuteNonQuery($"delete from merchantitem where MerchantItem_ID = '{slot.ObjectId}'");
                    }
                }
                doneKeys.Add(key);

            }*/
        }
    }

    class SalvageOutput
    {
        public int ObjectType;
        public int ItemType;
        public int Extension;
        public int Level;
        public int SPD_ABS;
        public int Type_Damage;
        public long Price;
        public bool IsCrafted;
    }

}
