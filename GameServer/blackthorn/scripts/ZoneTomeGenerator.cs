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
using System.Threading.Tasks;
using DOL.GS.Scripts;
using Newtonsoft.Json;

namespace DOL.GS.GameEvents
{ 
    public static class ZoneTomeGenerator
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static bool TomeExists(string tomeId)
        {
            return GameServer.Database.FindObjectByKey<DbItemTemplate>(tomeId) != null;
        }

        public static void GenerateZoneTomes()
        {
            log.Info("Starting zone tome generation...");

            int regularTomesCreated = 0;
            int gildedTomesCreated = 0;
            int skipped = 0;

            // Get all zones from WorldMgr
            var allZones = WorldMgr.Zones.Values.ToList();

            foreach (var zone in allZones)
            {
                // Skip zones without descriptions or with generic names
                if (string.IsNullOrEmpty(zone.Description) || zone.Description == "default")
                {
                    log.Debug($"Skipping zone {zone.ID} (no description)");
                    skipped++;
                    continue;
                }

                // Create regular tome
                string regularTomeId = $"zonetome_{zone.ID}";
                if (!TomeExists(regularTomeId))
                {
                    CreateTome(zone, false);
                    regularTomesCreated++;
                }
                else
                {
                    log.Debug($"Regular tome for zone {zone.Description} already exists");
                } 
            }

            log.Info($"Zone tome generation complete!");
            log.Info($"  Regular tomes created: {regularTomesCreated}");
            log.Info($"  Gilded tomes created: {gildedTomesCreated}");
            log.Info($"  Zones skipped: {skipped}");
            log.Info($"  Total zones processed: {allZones.Count}");
        }
        private static void CreateTome(Zone zone, bool isGilded)
        {
            string prefix = isGilded ? "Gilded " : "";
            string idPrefix = isGilded ? "zonetome_gilded_" : "zonetome_";

            DbItemTemplate tome = new DbItemTemplate
            {
                Id_nb = $"{idPrefix}{zone.ID}",
                Name = $"{prefix}Tome of {zone.Description}",
                Level = 1,
                Model = 499, // Book model
                Object_Type = (int)eObjectType.GenericItem,
                Item_Type = (int)eInventorySlot.FirstBackpack,
                Weight = 5,
                Quality = isGilded ? 100 : 90,
                Condition = 50000,
                MaxCondition = 50000,
                Durability = 50000,
                MaxDurability = 50000,
                IsDropable = true,
                IsPickable = true,
                IsTradable = true,
                CanDropAsLoot = true,
                Price = isGilded ? 5000 : 1000,
                MaxCount = 1,
                PackSize = 1,
                ClassType = "DOL.GS.ZoneTome",
                PackageID = $"ZoneTome_{zone.ID}",
                Description = isGilded
                    ? $"A beautifully gilded tome containing the secrets of {zone.Description}. Using this tome will unlock the zone and grant bonus experience."
                    : $"An ancient tome containing the secrets of {zone.Description}. Using this tome will unlock the zone.",
                Realm = 0, // Available to all realms
                AllowAdd = true
            };

            // Set color based on type
            if (isGilded)
            {
                tome.Color = 44; // Gold color
            }
            else
            {
                tome.Color = 0; // Default color
            }

            // Save to database
            GameServer.Database.AddObject(tome);
            log.Info($"Created {tome.Name} (ID: {tome.Id_nb})");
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
            log.Info("GenerateZoneTomes");
              GenerateZoneTomes();


        }
    }
}