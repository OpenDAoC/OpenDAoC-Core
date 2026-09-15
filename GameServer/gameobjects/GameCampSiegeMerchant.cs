using System;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Sells siege blueprints for gold to the realm that holds the supply camp, and defends the camp
    /// alongside its guard. Blueprints are built in memory by <see cref="GameSiegeBlueprint.Create"/>,
    /// so the purchase runs through a whisper menu rather than a database merchant window.
    /// It is also the camp's capture objective: it can only be attacked once the guards are dead,
    /// and slaying it flips the camp to the killer's realm.
    /// </summary>
    public class GameCampSiegeMerchant : GameNPC
    {
        public const int AGGRO_RADIUS = 400;

        private const ushort ENEMY_SCAN_RADIUS = 2500;

        private int _enemyCount = 1;

        public GameSupplyCamp Camp { get; }

        public GameCampSiegeMerchant(GameSupplyCamp camp)
        {
            Camp = camp;
            GuildName = "Siege Merchant";
            Level = 51;
            Strength = 50;
            Size = 50;
            MaxSpeedBase = 200;
            RespawnInterval = -1; // The camp owns the respawn timer
            SetOwnBrain(new CampDefenderBrain(AGGRO_RADIUS) { Body = this });
        }

        public override int MaxHealth => Properties.CAMP_MERCHANT_HEALTH * Math.Max(1, _enemyCount);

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
                _enemyCount = CountNearbyEnemies();
                Health = MaxHealth;
            }

            return success;
        }

        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            if (Camp == null || !IsAlive)
                return;

            GamePlayer attacker = ResolvePlayer(source);

            if (attacker != null && attacker.Realm == Camp.Realm)
            {
                attacker.Out.SendMessage("The siege merchant belongs to your realm.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return;
            }

            int immunity = Camp.GetCaptureImmunityRemaining();

            if (immunity > 0)
            {
                attacker?.Out.SendMessage($"The siege merchant is still being fortified and cannot be attacked for another {GameSupplyCamp.FormatDuration(immunity)}.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                damageAmount /= 100;
                criticalAmount /= 100;
            }

            if (Camp.IsGuardAlive)
            {
                attacker?.Out.SendMessage("The camp's guards shield the siege merchant from most of the damage.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                damageAmount = damageAmount * 5 / 100;
                criticalAmount = criticalAmount * 5 / 100;
            }

            RefreshEnemyCount();

            base.TakeDamage(source, damageType, damageAmount, criticalAmount);
        }

        public override void Die(GameObject killer)
        {
            base.Die(killer);

            RespawnInterval = -1;

            GamePlayer capturer = ResolvePlayer(killer);

            if (Camp != null && capturer != null && capturer.Realm != Camp.Realm)
            {
                SupplyCampService.Instance.OnCampMerchantKilled(Camp, killer);
                Camp.OnCaptured(capturer);
            }
            else
            {
                Camp?.OnMerchantKilled(killer);
            }

            if (killer is GamePlayer player)
            {
                player.Out.SendMessage("You have slain a supply camp siege merchant!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Damage already dealt is absolute, so an arriving attacker adds his share of health to what is left,
        /// and a leaving one only ever trims the merchant back down to its new maximum.
        /// </summary>
        private void RefreshEnemyCount()
        {
            int previousMaxHealth = MaxHealth;
            _enemyCount = CountNearbyEnemies();
            int gained = MaxHealth - previousMaxHealth;

            if (gained > 0)
                Health += gained;
            else if (Health > MaxHealth)
                Health = MaxHealth;
        }

        private int CountNearbyEnemies()
        {
            if (Camp == null)
                return 1;

            int count = 0;

            foreach (GamePlayer player in GetPlayersInRadius(ENEMY_SCAN_RADIUS))
            {
                if (player.IsAlive && player.Realm != Camp.Realm)
                    count++;
            }

            return Math.Max(1, count);
        }

        private static GamePlayer ResolvePlayer(GameObject source)
        {
            if (source is GamePlayer player)
                return player;

            if (source is GameNPC npc && npc.Brain is IControlledBrain brain)
                return brain.GetLivingOwner() as GamePlayer;

            return null;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            int immunity = Camp?.GetCaptureImmunityRemaining() ?? 0;

            if (immunity > 0)
                player.Out.SendMessage($"The siege merchant is still being fortified and cannot be attacked for another {GameSupplyCamp.FormatDuration(immunity)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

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
                $"[Mini Ram Blueprint] - {Money.GetString(GetPrice(player, eObjectType.SiegeRam, 0))}\n" +
                $"[Light Ram Blueprint] - {Money.GetString(GetPrice(player, eObjectType.SiegeRam, 1))}\n" +
                $"[Medium Ram Blueprint] - {Money.GetString(GetPrice(player, eObjectType.SiegeRam, 2))}\n" +
                $"[Heavy Ram Blueprint] - {Money.GetString(GetPrice(player, eObjectType.SiegeRam, 3))}\n\n" +
                "=== Ranged Siege ===\n" +
                $"[Ballista Blueprint] - {Money.GetString(GetPrice(player, eObjectType.SiegeBalista, 0))}\n" +
                $"[Catapult Blueprint] - {Money.GetString(GetPrice(player, eObjectType.SiegeCatapult, 0))}\n" +
                $"[Trebuchet Blueprint] - {Money.GetString(GetPrice(player, eObjectType.SiegeTrebuchet, 0))}");
        }

        private void PurchaseBlueprint(GamePlayer player, eObjectType siegeType, byte level)
        {
            long price = GetPrice(player, siegeType, level);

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

        /// <summary>
        /// What the blueprint costs this player. The menu and the sale both price through here,
        /// so a discounted player is quoted what they will actually be charged.
        /// </summary>
        private static long GetPrice(GamePlayer player, eObjectType siegeType, byte level)
        {
            return SiegeDiscountPolicy.ApplyDiscount(player, GetBasePrice(siegeType, level));
        }

        private static long GetBasePrice(eObjectType siegeType, byte level)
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
