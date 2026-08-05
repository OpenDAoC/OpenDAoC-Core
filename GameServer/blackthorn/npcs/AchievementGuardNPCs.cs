using System;
using System.Reflection;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.GS
{
    //   Blackthorn.GS.AchievementGuardLWRP  — top guilds by weekly RP
    //   Blackthorn.GS.AchievementGuardSolo   — top players by weekly solo kills
    //   Blackthorn.GS.AchievementGuardFairFight — top players by rolling Against the Odds victories

    public class AchievementGuardLWRP : GameNPC
    {
        private static readonly DOL.Logging.Logger log =
            DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        protected override bool SupportsTownNpcCraftedSupply => false;

        internal static string GetFixedTemplateId(eRealm realm) => realm switch
        {
            eRealm.Albion   => "bt_achievement_lwrp_alb",
            eRealm.Midgard  => "bt_achievement_lwrp_mid",
            eRealm.Hibernia => "bt_achievement_lwrp_hib",
            _               => null,
        };

        public override bool AddToWorld()
        {
            Level = 65;
            Size  = 55;
            Flags |= eFlags.PEACE;
            MaxSpeedBase = 0;
            RespawnInterval = -1;

            switch (Realm)
            {
                case eRealm.Albion:   Name = "Aldric Stonewatch"; Model = 40;  break;
                case eRealm.Midgard:  Name = "Erik Hrothvein";    Model = 176; break;
                case eRealm.Hibernia: Name = "Caelan Mossguard";  Model = 335; break;
                default: log.Warn($"AchievementGuardLWRP '{Name}' has no valid realm set in Mob table."); break;
            }

            string fixedTpl = GetFixedTemplateId(Realm);

            // if DB loaded a valid inventory already, don't rebuild it — would wipe the emblem data
            bool dbStateValid = fixedTpl != null
                && EquipmentTemplateID == fixedTpl
                && Inventory           != null;

            if (!dbStateValid)
            {
                // first spawn, build default gear
                switch (Realm)
                {
                    case eRealm.Albion:
                        var albInv = new GameNpcInventoryTemplate();
                        albInv.AddNPCEquipment(eInventorySlot.Cloak,          676);
                        albInv.AddNPCEquipment(eInventorySlot.HeadArmor,       95);
                        albInv.AddNPCEquipment(eInventorySlot.TorsoArmor,     662);
                        albInv.AddNPCEquipment(eInventorySlot.LegsArmor,      663);
                        albInv.AddNPCEquipment(eInventorySlot.ArmsArmor,      664);
                        albInv.AddNPCEquipment(eInventorySlot.HandsArmor,     665);
                        albInv.AddNPCEquipment(eInventorySlot.FeetArmor,      666);
                        albInv.AddNPCEquipment(eInventorySlot.RightHandWeapon, 10);
                        albInv.AddNPCEquipment(eInventorySlot.LeftHandWeapon,  60);
                        albInv = albInv.CloseTemplate();
                        albInv.GetItem(eInventorySlot.LeftHandWeapon).Object_Type = (int)eObjectType.Shield;
                        Inventory = albInv;
                        break;

                    case eRealm.Midgard:
                        var midInv = new GameNpcInventoryTemplate();
                        midInv.AddNPCEquipment(eInventorySlot.Cloak,          677);
                        midInv.AddNPCEquipment(eInventorySlot.HeadArmor,     2874);
                        midInv.AddNPCEquipment(eInventorySlot.TorsoArmor,     668);
                        midInv.AddNPCEquipment(eInventorySlot.LegsArmor,     2943);
                        midInv.AddNPCEquipment(eInventorySlot.ArmsArmor,     2944);
                        midInv.AddNPCEquipment(eInventorySlot.HandsArmor,    2945);
                        midInv.AddNPCEquipment(eInventorySlot.FeetArmor,     2946);
                        midInv.AddNPCEquipment(eInventorySlot.RightHandWeapon, 313);
                        midInv.AddNPCEquipment(eInventorySlot.LeftHandWeapon,   60);
                        midInv = midInv.CloseTemplate();
                        midInv.GetItem(eInventorySlot.LeftHandWeapon).Object_Type = (int)eObjectType.Shield;
                        Inventory = midInv;
                        break;

                    case eRealm.Hibernia:
                        var hibInv = new GameNpcInventoryTemplate();
                        hibInv.AddNPCEquipment(eInventorySlot.Cloak,          678);
                        hibInv.AddNPCEquipment(eInventorySlot.HeadArmor,     1207);
                        hibInv.AddNPCEquipment(eInventorySlot.TorsoArmor,     667);
                        hibInv.AddNPCEquipment(eInventorySlot.LegsArmor,      989);
                        hibInv.AddNPCEquipment(eInventorySlot.ArmsArmor,      990);
                        hibInv.AddNPCEquipment(eInventorySlot.HandsArmor,     991);
                        hibInv.AddNPCEquipment(eInventorySlot.FeetArmor,      992);
                        hibInv.AddNPCEquipment(eInventorySlot.RightHandWeapon, 897);
                        hibInv.AddNPCEquipment(eInventorySlot.LeftHandWeapon,   79);
                        hibInv = hibInv.CloseTemplate();
                        hibInv.GetItem(eInventorySlot.LeftHandWeapon).Object_Type = (int)eObjectType.Shield;
                        Inventory = hibInv;
                        break;
                }
                EquipmentTemplateID = fixedTpl;
                GuildName = string.Empty;
            }

            bool added = base.AddToWorld();
            if (added)
            {
                AchievementGuardService.Instance.RegisterLwrpNpc(this);
                SwitchWeapon(eActiveWeaponSlot.Standard);
            }
            return added;
        }

        public override bool RemoveFromWorld()
        {
            bool removed = base.RemoveFromWorld();
            if (removed)
                AchievementGuardService.Instance.UnregisterLwrpNpc(this);
            return removed;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player, 5000);

            var snap = AchievementGuardService.Instance.GetSnapshot(Realm);
            string realmName = Realm switch
            {
                eRealm.Albion   => "Albion",
                eRealm.Midgard  => "Midgard",
                eRealm.Hibernia => "Hibernia",
                _               => "Unknown",
            };

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Hail, brave defenders of {realmName}! The realm sings of your deeds and the glory you bring to the battlefield.");
            sb.AppendLine();
            sb.AppendLine("Here are the top guilds who have scored the most realm points over the past seven days:");
            sb.AppendLine();

            if (snap.LwrpTop.Count == 0)
            {
                sb.AppendLine("No guilds have earned realm points yet this week.");
            }
            else
            {
                for (int i = 0; i < snap.LwrpTop.Count; i++)
                    sb.AppendLine($"{i + 1}. [{snap.LwrpTop[i].Name}] - {snap.LwrpTop[i].Score:N0} RP");
            }

            sb.AppendLine();
            DateTime nextReset = RolloverSchedulerService.Instance.GetNextRollover(RolloverSchedulerService.IntervalKey.Weekly);
            sb.Append("Next weekly reset: ");
            sb.AppendLine(nextReset == DateTime.MinValue ? "unknown" : nextReset.ToString("dddd, MMMM d 'at' HH:mm"));

            player.Out.SendMessage(sb.ToString(), eChatType.CT_System, eChatLoc.CL_PopupWindow);
            return true;
        }
    }

    // -------------------------------------------------------------------------

    public class AchievementGuardSolo : GameNPC
    {
        private static readonly DOL.Logging.Logger log =
            DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        protected override bool SupportsTownNpcCraftedSupply => false;

        internal static string GetFixedTemplateId(eRealm realm) => realm switch
        {
            eRealm.Albion   => "bt_achievement_solo_alb",
            eRealm.Midgard  => "bt_achievement_solo_mid",
            eRealm.Hibernia => "bt_achievement_solo_hib",
            _               => null,
        };

        public override bool AddToWorld()
        {
            Name            = DefaultNameForRealm(Realm);
            Level           = 65;
            Size            = 55;
            Flags          |= eFlags.PEACE;
            MaxSpeedBase    = 0;
            RespawnInterval = -1;

            string fixedTpl = GetFixedTemplateId(Realm);

            // if DB loaded a valid inventory already, keep it — restores the persisted leader appearance
            bool dbStateValid = fixedTpl != null
                && EquipmentTemplateID == fixedTpl
                && Inventory           != null;

            if (!dbStateValid)
            {
                // no leader yet, set default gear in memory
                var tpl = BuildDefaultTemplate(Realm, out ushort defaultModel);
                if (tpl == null) return base.AddToWorld(); // unknown realm

                GuildName           = string.Empty;
                Model               = defaultModel;
                EquipmentTemplateID = fixedTpl; // set now so SaveIntoDatabase works when leader changes
                Inventory           = tpl.CloseTemplate();
            }

            bool added = base.AddToWorld();
            if (added)
            {
                AchievementGuardService.Instance.RegisterSoloNpc(this);
                InitializeActiveWeaponFromInventory();
            }
            return added;
        }

        public override bool RemoveFromWorld()
        {
            bool removed = base.RemoveFromWorld();
            if (removed)
                AchievementGuardService.Instance.UnregisterSoloNpc(this);
            return removed;
        }

        // Resets to realm-default gear and saves to DB. Called on weekly rollover.
        public void RestoreDefaultAppearance()
        {
            var tpl = BuildDefaultTemplate(Realm, out ushort defaultModel);
            if (tpl == null) return;

            GuildName = string.Empty;
            Model     = defaultModel;
            Inventory = tpl.CloseTemplate();
            InitializeActiveWeaponFromInventory();
            UpdateNPCEquipmentAppearance();

            // save to DB async
            if (EquipmentTemplateID != null)
            {
                string tplId = EquipmentTemplateID;
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        tpl.SaveIntoDatabase(tplId);
                        SaveIntoDatabase();
                    }
                    catch (Exception ex)
                    {
                        log.Error($"AchievementGuardSolo.RestoreDefaultAppearance save failed: {ex}");
                    }
                });
            }
        }

        private static string DefaultNameForRealm(eRealm realm) => realm switch
        {
            eRealm.Albion   => "Captain Hale",
            eRealm.Midgard  => "Bjorn Torfinn",
            eRealm.Hibernia => "Brien Silverleaf",
            _               => "Achievement Guard",
        };

        internal static GameNpcInventoryTemplate BuildDefaultTemplate(eRealm realm, out ushort model)
        {
            switch (realm)
            {
                case eRealm.Albion:
                    model = 40;
                    var alb = new GameNpcInventoryTemplate();
                    alb.AddNPCEquipment(eInventorySlot.Cloak,         676);
                    alb.AddNPCEquipment(eInventorySlot.HeadArmor,      95);
                    alb.AddNPCEquipment(eInventorySlot.TorsoArmor,    662);
                    alb.AddNPCEquipment(eInventorySlot.LegsArmor,     663);
                    alb.AddNPCEquipment(eInventorySlot.ArmsArmor,     664);
                    alb.AddNPCEquipment(eInventorySlot.HandsArmor,    665);
                    alb.AddNPCEquipment(eInventorySlot.FeetArmor,     666);
                    alb.AddNPCEquipment(eInventorySlot.TwoHandWeapon, 649);
                    return alb;

                case eRealm.Midgard:
                    model = 176;
                    var mid = new GameNpcInventoryTemplate();
                    mid.AddNPCEquipment(eInventorySlot.Cloak,          677);
                    mid.AddNPCEquipment(eInventorySlot.HeadArmor,     2874);
                    mid.AddNPCEquipment(eInventorySlot.TorsoArmor,     668);
                    mid.AddNPCEquipment(eInventorySlot.LegsArmor,     2943);
                    mid.AddNPCEquipment(eInventorySlot.ArmsArmor,     2944);
                    mid.AddNPCEquipment(eInventorySlot.HandsArmor,    2945);
                    mid.AddNPCEquipment(eInventorySlot.FeetArmor,     2946);
                    mid.AddNPCEquipment(eInventorySlot.TwoHandWeapon,  572);
                    return mid;

                case eRealm.Hibernia:
                    model = 335;
                    var hib = new GameNpcInventoryTemplate();
                    hib.AddNPCEquipment(eInventorySlot.Cloak,          678);
                    hib.AddNPCEquipment(eInventorySlot.HeadArmor,     1207);
                    hib.AddNPCEquipment(eInventorySlot.TorsoArmor,     667);
                    hib.AddNPCEquipment(eInventorySlot.LegsArmor,      989);
                    hib.AddNPCEquipment(eInventorySlot.ArmsArmor,      990);
                    hib.AddNPCEquipment(eInventorySlot.HandsArmor,     991);
                    hib.AddNPCEquipment(eInventorySlot.FeetArmor,      992);
                    hib.AddNPCEquipment(eInventorySlot.TwoHandWeapon,  476);
                    return hib;

                default:
                    log.Warn($"AchievementGuardSolo has no valid realm set in Mob table (realm={realm}).");
                    model = 0;
                    return null;
            }
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player, 5000);

            var snap = AchievementGuardService.Instance.GetSnapshot(Realm);
            string realmName = Realm switch
            {
                eRealm.Albion   => "Albion",
                eRealm.Midgard  => "Midgard",
                eRealm.Hibernia => "Hibernia",
                _               => "Unknown",
            };

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Hail, brave defenders of {realmName}! The realm sings of your deeds and the glory you bring to the battlefield.");
            sb.AppendLine();
            sb.AppendLine("Here are the top warriors who have scored the most solo kills over the past seven days:");
            sb.AppendLine();

            if (snap.SoloTop.Count == 0)
            {
                sb.AppendLine("No solo kills have been recorded yet this week.");
            }
            else
            {
                for (int i = 0; i < snap.SoloTop.Count; i++)
                    sb.AppendLine($"{i + 1}. [{snap.SoloTop[i].Name}] - {snap.SoloTop[i].Kills} solo kills");
            }

            sb.AppendLine();
            DateTime nextReset = RolloverSchedulerService.Instance.GetNextRollover(RolloverSchedulerService.IntervalKey.Weekly);
            sb.Append("Next weekly reset: ");
            sb.AppendLine(nextReset == DateTime.MinValue ? "unknown" : nextReset.ToString("dddd, MMMM d 'at' HH:mm"));

            player.Out.SendMessage(sb.ToString(), eChatType.CT_System, eChatLoc.CL_PopupWindow);
            return true;
        }
    }

    // Displays the equipment of the player with the most successful Against the Odds victories
    // in the rolling seven-day window.
    public class AchievementGuardFairFight : GameNPC
    {
        protected override bool SupportsTownNpcCraftedSupply => false;

        internal static string GetFixedTemplateId(eRealm realm) => realm switch
        {
            eRealm.Albion   => "bt_achievement_fairfight_alb",
            eRealm.Midgard  => "bt_achievement_fairfight_mid",
            eRealm.Hibernia => "bt_achievement_fairfight_hib",
            _               => null,
        };

        private static string GetGuardName(eRealm realm) => realm switch
        {
            eRealm.Albion   => "Sir Tristam",
            eRealm.Midgard  => "Ketill Ironhand",
            eRealm.Hibernia => "Fionn mac Cian",
            _               => "Renegade Against the Odds",
        };

        public override bool AddToWorld()
        {
            Name            = GetGuardName(Realm);
            Level           = 65;
            Size            = 55;
            Flags          |= eFlags.PEACE;
            MaxSpeedBase    = 0;
            RespawnInterval = -1;

            string fixedTpl = GetFixedTemplateId(Realm);
            bool dbStateValid = fixedTpl != null
                && EquipmentTemplateID == fixedTpl
                && Inventory           != null;

            if (!dbStateValid)
            {
                var tpl = AchievementGuardSolo.BuildDefaultTemplate(Realm, out ushort defaultModel);
                if (tpl == null) return base.AddToWorld();

                GuildName           = string.Empty;
                Model               = defaultModel;
                EquipmentTemplateID = fixedTpl;
                Inventory           = tpl.CloseTemplate();
            }

            bool added = base.AddToWorld();
            if (added)
            {
                InitializeActiveWeaponFromInventory();
                AchievementGuardService.Instance.RegisterFairFightNpc(this);
            }
            return added;
        }

        public override bool RemoveFromWorld()
        {
            bool removed = base.RemoveFromWorld();
            if (removed)
                AchievementGuardService.Instance.UnregisterFairFightNpc(this);
            return removed;
        }

        public void RestoreDefaultAppearance()
        {
            var tpl = AchievementGuardSolo.BuildDefaultTemplate(Realm, out ushort defaultModel);
            if (tpl == null) return;

            GuildName = string.Empty;
            Model     = defaultModel;
            Inventory = tpl.CloseTemplate();
            InitializeActiveWeaponFromInventory();
            UpdateNPCEquipmentAppearance();
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player, 5000);

            var snap = AchievementGuardService.Instance.GetSnapshot(Realm);
            string realmName = Realm switch
            {
                eRealm.Albion   => "Albion",
                eRealm.Midgard  => "Midgard",
                eRealm.Hibernia => "Hibernia",
                _               => "Unknown",
            };

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Hail, brave defenders of {realmName}! I bear the image of the warrior who has prevailed most often when fighting Against the Odds.");
            sb.AppendLine();
            sb.AppendLine("Against the Odds victories recorded during the past seven days:");
            sb.AppendLine();

            if (snap.FairFightTop.Count == 0)
            {
                sb.AppendLine("No successful Against the Odds victories have been recorded in the past seven days.");
            }
            else
            {
                for (int i = 0; i < snap.FairFightTop.Count; i++)
                    sb.AppendLine($"{i + 1}. [{snap.FairFightTop[i].Name}] - {snap.FairFightTop[i].Victories} Against the Odds victories");
            }

            sb.AppendLine();
            DateTime nextReset = RolloverSchedulerService.Instance.GetNextRollover(RolloverSchedulerService.IntervalKey.Weekly);
            sb.Append("Next weekly reset: ");
            sb.AppendLine(nextReset == DateTime.MinValue ? "unknown" : nextReset.ToString("dddd, MMMM d 'at' HH:mm"));

            player.Out.SendMessage(sb.ToString(), eChatType.CT_System, eChatLoc.CL_PopupWindow);
            return true;
        }
    }
}


// Wanne add probably PvE, Exploration etc...
