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
    public class FMSBoss
    {
        public string Name
        {
            get;
            set;
        }public string LootListID
        {
            get;set;
        }
    }
    public static class FMSBosses
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);


        public static Dictionary<eRealm, List<FMSBoss>> BossesByRealm = new Dictionary<eRealm, List<FMSBoss>>() {
                { eRealm.None, new List<FMSBoss>() {
                }},
                { eRealm.Albion, new List<FMSBoss>() {
                }},
                { eRealm.Midgard, new List<FMSBoss>() {
                }},
                { eRealm.Hibernia, new List<FMSBoss>() {
                }},
            };
        public static void Generate()
        {
            log.Info("Starting FMSBosses.");


            foreach (var npc in WorldMgr.GetAllNPCs())
            {
                if (!npc.AfterAddToWorldHook)
                {
                    npc.OnAfterAddToWorld();
                }
                if (!npc.IsNamed) continue;
                if (npc.Level < 65) continue;
                if (npc.Realm != eRealm.None) continue;
                if (npc.Flags.HasFlag(GameNPC.eFlags.PEACE))
                {
                    continue;
                }
                var loot = LootGeneratorTemplateSets.GetLootTemplatesForName(npc.LootListID);
                if (loot == null) continue;

                eRealm realm = BTUtils.GetRealmFromRegionId(npc.CurrentRegionID);
           //     if (realm == eRealm.None) continue;
                BossesByRealm[realm].Add(new FMSBoss()
                {
                    LootListID = npc.LootListID,
                    Name = npc.Name
                });


            }

        }

    }
}