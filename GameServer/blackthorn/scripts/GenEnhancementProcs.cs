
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

namespace DOL.GS.GameEvents
{
    public static class GenEnhancementProcs
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public static void Start()
        {

            log.Info($"generatnig enhancement spells");
            string PACKAGE_ID = "ENHANCEMENT_PROCS";
            List<DbSpell> allSpells = GameServer.Database.SelectAllObjects<DbSpell>().ToList();
            List<DbSpell> existingEnhancementSpells = allSpells.Where(A => A.PackageID == PACKAGE_ID).ToList();
            log.Info($"Got {existingEnhancementSpells} existing enhancement spells");
            for (int i = 1; i < 125; i++)
            {
                int level = i;
                int value = i;
                DbSpell spell = existingEnhancementSpells.Where(A => A.Type == "Heal" && A.Value == value).FirstOrDefault();

                if (spell == null)
                { 
                    int spellID = FindFreeSpellID(allSpells);
                    log.Info($"free spellid {spellID}");
                    if (spellID == -1)
                    {
                        log.Error($"Issue generating spell, can't find a free spellid");
                        continue;
                    }
                    spell = new DbSpell()
                    {
                        PackageID = PACKAGE_ID,
                        SpellID = spellID,
                        Value = value,
                        Type = "Heal",
                        Target = "Self",
                        Name = "Heal",
                        Description = $"Heals the target",
                        ClientEffect = 8054,
                        Icon = 8054,
                        AllowAdd = true,
                    };
                    allSpells.Add(spell);
                    existingEnhancementSpells.Add(spell);
                    GameServer.Database.AddObject(spell);
                    log.Info($"Created value {value} heal");
                }
            }

            for (int i = 1; i < 125; i++)
            {
                int level = i;
                int value = i;
                DbSpell spell = existingEnhancementSpells.Where(A => A.Type == "Lifedrain" && A.Damage == value).FirstOrDefault();
                if (spell == null)
                {
                    int spellID = FindFreeSpellID(allSpells);
                    if (spellID == -1)
                    {
                        log.Error($"Issue generating spell, can't find a free spellid");
                        continue;
                    }
                    spell = new DbSpell()
                    {
                        PackageID = PACKAGE_ID,
                        SpellID = spellID,
                        Damage = value,
                        DamageType = 10,
                        Value = -50,
                        Type = "Lifedrain",
                        Target = "Enemy",
                        Name = "Lifedrain",
                        Description = $"Drains life from the enemy",
                        ClientEffect = 9191,
                        Icon = 662,
                        Message1 = "Your life energy is stolen!",
                        AllowAdd = true,
                    };
                    allSpells.Add(spell);
                    existingEnhancementSpells.Add(spell);
                    GameServer.Database.AddObject(spell);
                    log.Info($"Created {value} lifetap");
                }
            }

            for (int i = 1; i < 125; i++)
            {
                int level = i;
                int value = i;
                List<eDamageType> damageTypes = new List<eDamageType>() 
                { 
                    eDamageType.Cold,
                    eDamageType.Heat,
                    eDamageType.Spirit,
                    eDamageType.Energy,
                };
                foreach (eDamageType type in damageTypes)
                {
                    DbSpell spell = existingEnhancementSpells.Where(A => A.Type == "DirectDamage" && A.Damage == value && A.DamageType == (int)type).FirstOrDefault();
                    if (spell == null)
                    {
                        DbSpell templateSpell = allSpells.Where(A => A.Type == "DirectDamage" && A.Damage > 0 && A.DamageType == (int)type).FirstOrDefault();
                        int spellID = FindFreeSpellID(allSpells);
                        if (spellID == -1)
                        {
                            log.Error($"Issue generating spell, can't find a free spellid");
                            continue;
                        }
                        spell = new DbSpell()
                        {
                            PackageID = PACKAGE_ID,
                            SpellID = spellID,
                            Damage = value,
                            DamageType = (int)type,
                            Type = "DirectDamage",
                            Range = 1500,
                            Target = "Enemy",
                            Name = "Direct damage",
                            Description = $"Directly damages the enemy",
                            ClientEffect = templateSpell.ClientEffect,
                            Icon = templateSpell.Icon,
                            AllowAdd = true,
                        };
                        allSpells.Add(spell);
                        existingEnhancementSpells.Add(spell);
                        GameServer.Database.AddObject(spell);
                        log.Info($"Created {value} {type} dd");
                    }
                }
            }

            for (int i = 1; i < 125; i++)
            {
                int level = i;
                int value = i;
                List<eDamageType> damageTypes = new List<eDamageType>()
                {
                    eDamageType.Matter,
                };
                foreach (eDamageType type in damageTypes)
                {
                    DbSpell spell = existingEnhancementSpells.Where(A => A.Type == "DamageOverTime" && A.Damage == value && A.DamageType == (int)type).FirstOrDefault();
                    if (spell == null)
                    {
                        DbSpell templateSpell = allSpells.Where(A => A.Type == "DamageOverTime" && A.Damage > 0 && A.DamageType == (int)type).FirstOrDefault();
                        int spellID = FindFreeSpellID(allSpells);
                        if (spellID == -1)
                        {
                            log.Error($"Issue generating spell, can't find a free spellid");
                            continue;
                        }
                        spell = new DbSpell()
                        {
                            PackageID = PACKAGE_ID,
                            SpellID = spellID,
                            Damage = value,
                            DamageType = (int)type,
                            Type = "DamageOverTime",
                            Range = 1500,
                            Target = "Enemy",
                            Name = "Damage over time",
                            Description = $"Damages the enemy over time",
                            ClientEffect = templateSpell.ClientEffect,
                            Icon = templateSpell.Icon,
                            Frequency = 40,
                            Duration = 20,
                            AllowAdd = true,
                        };
                        allSpells.Add(spell);
                        existingEnhancementSpells.Add(spell);
                        GameServer.Database.AddObject(spell);
                        log.Info($"Created {value} {type} dot");
                    }
                }
            }
            for (int i = 1; i < 125; i++)
            {
                int level = i;
                int value = i;

                DbSpell spell = existingEnhancementSpells.Where(A => A.Type == "AblativeArmor" && A.Value == value).FirstOrDefault();
                if (spell == null)
                {
                    DbSpell templateSpell = allSpells.Where(A => A.Type == "AblativeArmor").FirstOrDefault();
                    int spellID = FindFreeSpellID(allSpells);
                    if (spellID == -1)
                    {
                        log.Error($"Issue generating spell, can't find a free spellid");
                        continue;
                    }
                    spell = new DbSpell()
                    {
                        PackageID = PACKAGE_ID,
                        SpellID = spellID,
                        DamageType = 0,
                        Value = value,
                        Type = "AblativeArmor",
                        Range = 1500,
                        Target = "Self",
                        Name = "Ablative",
                        Description = $"Adds a shield to recipient which will temporarily absorb some damage.",
                        ClientEffect = templateSpell.ClientEffect,
                        Icon = templateSpell.Icon,
                        Duration = 600,
                        AllowAdd = true,
                    };
                    allSpells.Add(spell);
                    existingEnhancementSpells.Add(spell);
                    GameServer.Database.AddObject(spell);
                    log.Info($"Created {value} AblativeArmor");
                }
                
            }


            string existingEnhancementSpellsJson = Newtonsoft.Json.JsonConvert.SerializeObject(existingEnhancementSpells);
            File.WriteAllText("existingEnhancementSpells.json", existingEnhancementSpellsJson);


        }

        public static int FindFreeSpellID(List<DbSpell> allSpells)
        {
            for (int id = 100000; id < 1000000; id++)
            {
                if (!allSpells.Exists(a => a.SpellID == id))
                {
                    return id;
                }
            }
            return -1;
        }

        /// <summary>
        /// Register Character Creation Events
        /// </summary>
        /// <param name="e"></param>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("GenEnhancementProcs");
            Start();

        }
    }
}