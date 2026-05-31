using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using static DOL.GS.GameObject;

namespace DOL.GS.Commands
{
    [Cmd(
        "&lootrolltest",
        ePrivLevel.Admin,
        "/lootrolltest [utility] [count], /lootrolltest <mob name>, /lootrolltest pity <value> [utility|item name], /lootrolltest cooldown reset")]
    public class LootRollTestCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player)
                return;

            if (args.Length >= 2 && string.Equals(args[1], "pity", StringComparison.OrdinalIgnoreCase))
            {
                int pity = args.Length >= 3 && int.TryParse(args[2], out int parsedPity) ? parsedPity : 0;
                string itemName = args.Length >= 4
                    ? BuildPityTestItemName(args.Skip(3))
                    : BuildTestItemName(75, 1);

                GroupLootRollService.SetPityBonus(player, itemName, pity);
                DisplayMessage(client, $"Loot roll pity for {itemName} set to {pity}.");
                return;
            }

            if (args.Length >= 3 &&
                string.Equals(args[1], "cooldown", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(args[2], "reset", StringComparison.OrdinalIgnoreCase))
            {
                GroupLootRollService.ResetCooldown(player);
                DisplayMessage(client, "Loot roll cooldown reset.");
                return;
            }

            if (args.Length >= 2 && !int.TryParse(args[1], out _))
            {
                StartMobLootRollTest(client, player, string.Join(" ", args.Skip(1)).Trim());
                return;
            }

            int utility = args.Length >= 2 && int.TryParse(args[1], out int parsedUtility)
                ? Math.Max(GroupLootRollService.MinimumUtility, parsedUtility)
                : 75;
            int count = args.Length >= 3 && int.TryParse(args[2], out int parsedCount)
                ? Math.Max(1, Math.Min(5, parsedCount))
                : 1;

            List<GamePlayer> eligiblePlayers = GetEligiblePlayers(player);
            if (eligiblePlayers.Count <= 1)
            {
                DisplayMessage(client, "You must be in a group or battlegroup with at least one other eligible player.");
                return;
            }

            for (int i = 0; i < count; i++)
            {
                WorldInventoryItem worldItem = CreateTestWorldItem(player, utility, i + 1);
                foreach (GamePlayer eligiblePlayer in eligiblePlayers)
                    worldItem.AddOwner(eligiblePlayer);

                worldItem.AddToWorld();
                GroupLootRollService.TryStartTestRoll(player, worldItem, eligiblePlayers, "Admin Test");
            }

            DisplayMessage(client, $"Started {count} loot roll test item(s) at utility {utility}.");
        }

        private void StartMobLootRollTest(GameClient client, BTPlayer player, string mobName)
        {
            if (string.IsNullOrWhiteSpace(mobName))
            {
                DisplayMessage(client, "Usage: /lootrolltest <mob name>");
                return;
            }

            List<GamePlayer> eligiblePlayers = GetEligiblePlayers(player);
            if (eligiblePlayers.Count <= 1)
            {
                DisplayMessage(client, "You must be in a group or battlegroup with at least one other eligible player.");
                return;
            }

            GameNPC targetMob = FindMob(player, mobName);
            if (targetMob == null)
            {
                DisplayMessage(client, $"Could not find a mob named '{mobName}'.");
                return;
            }

            foreach (GamePlayer eligiblePlayer in eligiblePlayers)
                targetMob.AddXPGainer(eligiblePlayer, 1);

            LootRollTestOwner rollOwner = new(player, eligiblePlayers, targetMob.Name);
            SortedSet<IGameStaticItemOwner.ItemOwnerTotalDamagePair> itemOwners = [new(rollOwner, 1)];
            List<DbItemTemplate> chestRoutedLoot = GameServer.ServerRules.DropLoot(targetMob, player, itemOwners, null);
            int chestRoutedRolls = 0;
            int chestRoutedSkipped = 0;

            foreach (DbItemTemplate itemTemplate in chestRoutedLoot)
            {
                WorldInventoryItem worldItem = CreateMobLootWorldItem(targetMob, itemTemplate);
                foreach (GamePlayer eligiblePlayer in eligiblePlayers)
                    worldItem.AddOwner(eligiblePlayer);

                if (GroupLootRollService.TryStartTestRoll(player, worldItem, eligiblePlayers, targetMob.Name))
                {
                    worldItem.AddToWorld();
                    chestRoutedRolls++;
                }
                else
                {
                    chestRoutedSkipped++;
                }
            }

            DisplayMessage(
                client,
                $"Generated loot from {targetMob.Name}: started {rollOwner.StartedRolls + chestRoutedRolls} loot roll(s) ({chestRoutedRolls} chest-routed), skipped {rollOwner.SkippedItems + chestRoutedSkipped} non-qualifying item(s).");
        }

        private static List<GamePlayer> GetEligiblePlayers(BTPlayer player)
        {
            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
            {
                return battleGroup.Members.Keys
                    .OfType<GamePlayer>()
                    .Where(member => member.ObjectState is eObjectState.Active && member.CanSeeObject(player))
                    .ToList();
            }

            if (player.Group != null)
                return player.Group.GetPlayersInTheGroup()
                    .Where(member => member.ObjectState is eObjectState.Active && member.CanSeeObject(player))
                    .ToList();

            return new List<GamePlayer>();
        }

        private static WorldInventoryItem CreateTestWorldItem(BTPlayer player, int utility, int index)
        {
            GeneratedUniqueItem template = new(player.Realm, (eCharacterClass)player.CharacterClass.ID, Math.Max((byte)1, player.Level), eObjectType.Magical, eInventorySlot.RightRing, utility)
            {
                AllowAdd = true,
                IsTradable = true,
                Price = 1,
                Quality = 100,
                Utility = utility,
                Name = BuildTestItemName(utility, index),
            };
            GameServer.Database.AddObject(template);

            DbInventoryItem item = GameInventoryItem.Create<DbItemUnique>(template);
            item.Utility = utility;
            item.Creator = "LootRollTest";
            item.IsCrafted = false;

            return new WorldInventoryItem(item)
            {
                X = player.X,
                Y = player.Y,
                Z = player.Z,
                Heading = player.Heading,
                CurrentRegion = player.CurrentRegion,
                Name = item.Name,
            };
        }

        private static WorldInventoryItem CreateMobLootWorldItem(GameNPC killedMob, DbItemTemplate itemTemplate)
        {
            GameInventoryItem inventoryItem;
            if (itemTemplate is DbItemUnique itemUnique)
            {
                inventoryItem = GameInventoryItem.Create(itemUnique);
                if (itemUnique is GeneratedUniqueItem)
                    inventoryItem.IsROG = true;
            }
            else
            {
                inventoryItem = GameInventoryItem.Create(itemTemplate);
            }

            inventoryItem.IsCrafted = false;
            inventoryItem.Creator = killedMob.Name;

            if (inventoryItem.PackSize > 1 && inventoryItem.MaxCount >= inventoryItem.PackSize)
                inventoryItem.Count = inventoryItem.PackSize;

            return new WorldInventoryItem(inventoryItem)
            {
                X = killedMob.X,
                Y = killedMob.Y,
                Z = killedMob.Z,
                Heading = killedMob.Heading,
                CurrentRegion = killedMob.CurrentRegion,
                Name = inventoryItem.Name,
            };
        }

        private static string BuildPityTestItemName(IEnumerable<string> args)
        {
            string value = string.Join(" ", args).Trim();
            return int.TryParse(value, out int utility) ? BuildTestItemName(utility, 1) : value;
        }

        private static string BuildTestItemName(int utility, int index)
        {
            return index == 1 ? $"Admin Test Loot Roll {utility}" : $"Admin Test Loot Roll {utility} #{index}";
        }

        private static GameNPC FindMob(BTPlayer player, string mobName)
        {
            GameNPC[] nearbyExact = player.GetNPCsInRadius(50000)
                .Where(npc => string.Equals(npc.Name, mobName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(player.GetDistanceTo)
                .ToArray();
            if (nearbyExact.Length > 0)
                return nearbyExact[0];

            GameNPC[] globalExact = WorldMgr.GetNPCsByName(mobName, eRealm.None);
            if (globalExact?.Length > 0)
                return globalExact.OrderBy(player.GetDistanceTo).FirstOrDefault();

            return player.GetNPCsInRadius(50000)
                .Where(npc => npc.Name?.IndexOf(mobName, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(player.GetDistanceTo)
                .FirstOrDefault();
        }

        private sealed class LootRollTestOwner : IGameStaticItemOwner
        {
            private readonly BTPlayer m_source;
            private readonly List<GamePlayer> m_eligiblePlayers;
            private readonly string m_sourceName;

            public LootRollTestOwner(BTPlayer source, List<GamePlayer> eligiblePlayers, string sourceName)
            {
                m_source = source;
                m_eligiblePlayers = eligiblePlayers;
                m_sourceName = sourceName;
            }

            public string Name => "loot roll test";
            public object GameStaticItemOwnerComparand => this;
            public int StartedRolls { get; private set; }
            public int SkippedItems { get; private set; }

            public TryPickUpResult TryAutoPickUpMoney(GameMoney money)
            {
                return TryPickUpResult.Success;
            }

            public TryPickUpResult TryAutoPickUpItem(WorldInventoryItem item)
            {
                foreach (GamePlayer eligiblePlayer in m_eligiblePlayers)
                    item.AddOwner(eligiblePlayer);

                if (GroupLootRollService.TryStartTestRoll(m_source, item, m_eligiblePlayers, m_sourceName))
                {
                    StartedRolls++;
                    return TryPickUpResult.Blocked;
                }

                SkippedItems++;
                return TryPickUpResult.Success;
            }

            public TryPickUpResult TryPickUpMoney(GamePlayer source, GameMoney money)
            {
                return TryPickUpResult.DoesNotWant;
            }

            public TryPickUpResult TryPickUpItem(GamePlayer source, WorldInventoryItem item)
            {
                return TryPickUpResult.DoesNotWant;
            }
        }
    }
}
