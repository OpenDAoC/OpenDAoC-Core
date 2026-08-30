using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Sells siege blueprints for gold to the realm that holds the supply camp, and defends the camp
    /// alongside its guard. Blueprints are built in memory by <see cref="GameSiegeBlueprint.Create"/>,
    /// so the purchase runs through a whisper menu rather than a database merchant window.
    /// </summary>
    public class GameCampSiegeMerchant : GameNPC
    {
        public const int AGGRO_RADIUS = 400;

        public GameSupplyCamp Camp { get; }

        public GameCampSiegeMerchant(GameSupplyCamp camp)
        {
            Camp = camp;
            GuildName = "Siege Merchant";
            Level = 51;
            Size = 50;
            MaxSpeedBase = 200;
            RespawnInterval = -1; // The camp owns the respawn timer
            SetOwnBrain(new CampDefenderBrain(AGGRO_RADIUS) { Body = this });
        }

        public void ConfigureForRealm(eRealm realm)
        {
            Realm = realm;
            string campName = Camp?.CampName ?? "Frontier";

            switch (realm)
            {
                case eRealm.Midgard:
                    Name = $"{campName}'s Huskarl";
                    Model = (ushort)(Gender == eGender.Male ? 503 : 507);
                    break;

                case eRealm.Hibernia:
                    Name = $"{campName}'s Warden";
                    Model = (ushort)(Gender == eGender.Male ? 302 : 310);
                    break;

                default:
                    Name = $"{campName}'s Quartermaster";
                    Model = (ushort)(Gender == eGender.Male ? 32 : 35);
                    break;
            }

            GameSupplyCamp.EquipDefender(this, realm);
        }

        public override bool AddToWorld()
        {
            bool success = base.AddToWorld();

            if (success)
            {
                RespawnInterval = -1;
            }

            return success;
        }

        public override void Die(GameObject killer)
        {
            base.Die(killer);

            RespawnInterval = -1;

            Camp?.OnMerchantKilled(killer);

            if (killer is GamePlayer player)
            {
                player.Out.SendMessage("You have slain a supply camp siege merchant!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (!IsCustomer(player))
            {
                player.Out.SendMessage($"{Name} ignores you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            ShowBlueprintMenu(player);
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (source is not GamePlayer player || !IsCustomer(player))
                return false;

            switch (text.ToLower())
            {
                case "mini ram blueprint":
                    PurchaseBlueprint(player, eObjectType.SiegeRam, 0);
                    break;
                case "light ram blueprint":
                    PurchaseBlueprint(player, eObjectType.SiegeRam, 1);
                    break;
                case "medium ram blueprint":
                    PurchaseBlueprint(player, eObjectType.SiegeRam, 2);
                    break;
                case "heavy ram blueprint":
                    PurchaseBlueprint(player, eObjectType.SiegeRam, 3);
                    break;
                case "ballista blueprint":
                    PurchaseBlueprint(player, eObjectType.SiegeBalista, 0);
                    break;
                case "catapult blueprint":
                    PurchaseBlueprint(player, eObjectType.SiegeCatapult, 0);
                    break;
                case "trebuchet blueprint":
                    PurchaseBlueprint(player, eObjectType.SiegeTrebuchet, 0);
                    break;
                default:
                    ShowBlueprintMenu(player);
                    break;
            }

            return true;
        }

        private bool IsCustomer(GamePlayer player)
        {
            return Camp != null && player.Realm == Camp.Realm;
        }

        private void ShowBlueprintMenu(GamePlayer player)
        {
            SayTo(player, "I keep the siege plans for this camp. Tell me which one you need.\n\n" +
                "=== Battering Rams ===\n" +
                $"[Mini Ram Blueprint] - {Money.GetString(GetPrice(eObjectType.SiegeRam, 0))}\n" +
                $"[Light Ram Blueprint] - {Money.GetString(GetPrice(eObjectType.SiegeRam, 1))}\n" +
                $"[Medium Ram Blueprint] - {Money.GetString(GetPrice(eObjectType.SiegeRam, 2))}\n" +
                $"[Heavy Ram Blueprint] - {Money.GetString(GetPrice(eObjectType.SiegeRam, 3))}\n\n" +
                "=== Ranged Siege ===\n" +
                $"[Ballista Blueprint] - {Money.GetString(GetPrice(eObjectType.SiegeBalista, 0))}\n" +
                $"[Catapult Blueprint] - {Money.GetString(GetPrice(eObjectType.SiegeCatapult, 0))}\n" +
                $"[Trebuchet Blueprint] - {Money.GetString(GetPrice(eObjectType.SiegeTrebuchet, 0))}");
        }

        private void PurchaseBlueprint(GamePlayer player, eObjectType siegeType, byte level)
        {
            long price = GetPrice(siegeType, level);

            if (price <= 0)
            {
                SayTo(player, "I have no plans for that.");
                return;
            }

            if (player.GetCurrentMoney() < price)
            {
                SayTo(player, $"That blueprint costs {Money.GetString(price)}.");
                return;
            }

            if (player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == eInventorySlot.Invalid)
            {
                SayTo(player, "Your inventory is full!");
                return;
            }

            GameSiegeBlueprint blueprint = GameSiegeBlueprint.Create(siegeType, level);

            if (blueprint == null)
            {
                SayTo(player, "I could not find those plans.");
                return;
            }

            if (!player.RemoveMoney(price, $"You buy a {blueprint.Name} for {Money.GetString(price)}."))
            {
                SayTo(player, "I could not complete that sale.");
                return;
            }

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, blueprint);
            SayTo(player, "Use the blueprint where you want the engine built.");
        }

        private static long GetPrice(eObjectType siegeType, byte level)
        {
            return siegeType switch
            {
                eObjectType.SiegeRam => level switch
                {
                    0 => Properties.CAMP_SIEGE_PRICE_RAM_MINI,
                    1 => Properties.CAMP_SIEGE_PRICE_RAM_LIGHT,
                    2 => Properties.CAMP_SIEGE_PRICE_RAM_MEDIUM,
                    _ => Properties.CAMP_SIEGE_PRICE_RAM_HEAVY
                },
                eObjectType.SiegeBalista => Properties.CAMP_SIEGE_PRICE_BALLISTA,
                eObjectType.SiegeCatapult => Properties.CAMP_SIEGE_PRICE_CATAPULT,
                eObjectType.SiegeTrebuchet => Properties.CAMP_SIEGE_PRICE_TREBUCHET,
                _ => 0
            };
        }
    }
}
