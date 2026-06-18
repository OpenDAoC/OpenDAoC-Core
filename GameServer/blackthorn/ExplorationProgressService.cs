using System;
using System.Collections.Generic;
using System.Linq;
using Blackthorn.GS;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class ExplorationProgressService
    {
        public const string MobExaminedType = "mobexamine";
        public const string NpcSeenType = "npcnear";
        public const string NamedTomeType = "namedzonetome";

        public static string GetMobExaminedKey(GameNPC npc) => npc == null ? null : $"mobexamine_{npc.InternalID}";
        public static string GetNpcSeenKey(GameObject npc) => npc == null ? null : $"npcnear_{npc.InternalID}";
        public static string GetNamedTomeKey(ushort zoneId) => $"namedzonetome_{zoneId}";

        public static bool HasExplored(BTPlayer player, string key)
        {
            return player != null && !string.IsNullOrWhiteSpace(key) && player.ExploreList?.Contains(key) == true;
        }

        public static bool MarkExplored(BTPlayer player, string key, string type, bool accountWide = false)
        {
            if (player == null || string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            player.ExploreList ??= new HashSet<string>();
            if (player.ExploreList.Contains(key))
            {
                return false;
            }

            var dbEntity = new DBPlayerExplored
            {
                PlayerID = player.DBCharacter.ObjectId,
                EntityID = key,
                Type = type,
                Date = DateTime.UtcNow,
                Dirty = true
            };

            if (accountWide)
            {
                dbEntity.AccountName = player.DBCharacter.AccountName;
            }

            GameServer.Database.AddObject(dbEntity);
            player.ExploreList.Add(key);
            return true;
        }

        public static void MarkNpcSeenIfClose(BTPlayer player, GameObject npc, int range = 6000)
        {
            if (player == null || npc == null || npc.CurrentRegionID != player.CurrentRegionID)
            {
                return;
            }

            if (player.IsWithinRadius(npc, range) || npc.GetDistanceTo(player) <= range)
            {
                MarkExplored(player, GetNpcSeenKey(npc), NpcSeenType);
            }
        }

        public static void MarkMobExamined(GamePlayer player, GameNPC npc)
        {
            if (player is not BTPlayer btPlayer || npc == null || npc.Realm != eRealm.None)
            {
                return;
            }

            if (MarkExplored(btPlayer, GetMobExaminedKey(npc), MobExaminedType))
            {
                btPlayer.WebSocket?.SendPlayerInfo();
            }
        }

        public static (int current, int max) GetNamedProgress(BTPlayer player, ushort zoneId)
        {
            var named = GetNamedMobsForZone(zoneId);
            int killed = player == null
                ? 0
                : named.Select(npc => npc.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(player.HasPlayerKilledMob);

            return (killed, named.Select(npc => npc.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        public static GameNPC GetFirstUnkilledNamed(BTPlayer player, ushort zoneId)
        {
            if (player == null)
            {
                return null;
            }

            return GetNamedMobsForZone(zoneId)
                .GroupBy(npc => npc.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderBy(npc => npc.InternalID).First())
                .OrderBy(npc => npc.Name)
                .FirstOrDefault(npc => !player.HasPlayerKilledMob(npc.Name));
        }

        public static void SendNamedZoneTomeProgress(BTPlayer player, ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (player == null || zone == null)
            {
                return;
            }

            var progress = GetNamedProgress(player, zoneId);
            if (progress.max <= 0)
            {
                return;
            }

            if (progress.current >= progress.max)
            {
                player.Out.SendMessage($"Named Tome progress in {zone.Description}: {progress.current}/{progress.max}. You have slain every named creature in this zone.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage($"Named Tome progress in {zone.Description}: {progress.current}/{progress.max}. Kill every named creature in this zone to earn its Tome.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        public static void TryGrantNamedZoneTome(BTPlayer player, GameNPC killedNamed)
        {
            Zone zone = killedNamed?.CurrentZone;
            if (player == null || zone == null || killedNamed?.IsNamed != true || killedNamed.Realm != eRealm.None)
            {
                return;
            }

            var progress = GetNamedProgress(player, zone.ID);
            if (progress.max <= 0 || progress.current < progress.max)
            {
                return;
            }

            string rewardKey = GetNamedTomeKey(zone.ID);
            if (!MarkExplored(player, rewardKey, NamedTomeType))
            {
                return;
            }

            DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>($"zonetome_{zone.ID}");
            if (template == null)
            {
                player.Out.SendMessage($"You have mastered the named threats of {zone.Description}, but its Tome is missing.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            GameInventoryItem tome = GameInventoryItem.Create(template);
            if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, tome))
            {
                player.Out.SendMessage($"You have slain every named creature in {zone.Description} and earned the {template.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Zone Tome earned: {template.Name}", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendInventoryItemsUpdate(new[] { tome });
            }
            else
            {
                player.CreateItemOnTheGround(tome);
                player.Out.SendMessage($"Your pack is full, so the {template.Name} falls at your feet.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }

        public static bool HasExaminedNamed(BTPlayer player, GameNPC npc)
        {
            return HasExplored(player, GetMobExaminedKey(npc));
        }

        public static bool HasExaminedMonsterInPolygon(BTPlayer player, ushort zoneId, int zoneX, int zoneY)
        {
            if (player == null)
            {
                return false;
            }

            IReadOnlyList<GameNPC> mobs = GetExplorationPolygons.GetHostileMobsInPolygon(zoneId, zoneX, zoneY);
            return mobs.Any(mob => HasExplored(player, GetMobExaminedKey(mob)));
        }

        private static List<GameNPC> GetNamedMobsForZone(ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (zone == null)
            {
                return new List<GameNPC>();
            }

            return zone.GetNPCsOfZone(new[] { eRealm.None }, 0, 0, 0, 0, false)
                .Where(npc => npc.CurrentZone?.ID == zoneId && npc.IsNamed && npc.Realm == eRealm.None)
                .ToList();
        }
    }
}
