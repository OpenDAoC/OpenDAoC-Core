using System;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Zone exploration tome item that unlocks zones in player's ExploreList when used
    /// </summary>
    public class ZoneTome : GameInventoryItem
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public ZoneTome() : base() { }
        public ZoneTome(DbItemTemplate template) : base(template) { }
        public ZoneTome(DbItemUnique template) : base(template) { }
        public ZoneTome(DbInventoryItem item) : base(item)
        {
            OwnerID = item.OwnerID;
            ObjectId = item.ObjectId;
        }

        /// <summary>
        /// Zone tomes cannot be equipped, they can only be used
        /// </summary>
        public override bool CanEquip(GamePlayer player)
        {
            return false;
        }

        /// <summary>
        /// Use the tome to unlock a zone in the player's ExploreList
        /// </summary>
        public override bool Use(GamePlayer player)
        {
            if (player == null)
                return false;

            // Extract zone ID from PackageID (format: "ZoneTome_{zoneID}")
            if (string.IsNullOrEmpty(PackageID) || !PackageID.StartsWith("ZoneTome_"))
            {
                player.Out.SendMessage("This tome appears to be corrupted and cannot be used.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                log.Error($"ZoneTome {Id_nb} has invalid PackageID: {PackageID}");
                return false;
            }

            string zoneIdStr = PackageID.Substring("ZoneTome_".Length);
            if (!ushort.TryParse(zoneIdStr, out ushort zoneId))
            {
                player.Out.SendMessage("This tome appears to be corrupted and cannot be used.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                log.Error($"ZoneTome {Id_nb} has invalid zone ID in PackageID: {PackageID}");
                return false;
            }

            // Get the zone to verify it exists
            Zone zone = WorldMgr.GetZone(zoneId);
            if (zone == null)
            {
                player.Out.SendMessage("This tome references an unknown zone and cannot be used.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                log.Error($"ZoneTome {Id_nb} references non-existent zone ID: {zoneId}");
                return false;
            }

            // Cast to BTPlayer to access ExploreList
            if (player is not BTPlayer btPlayer)
            {
                player.Out.SendMessage("You cannot use this item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Check if player already has this zone unlocked
            string zoneKey = ExplorationProgressService.GetZoneTomeKey(zoneId: zone.ID);
            if (ExplorationProgressService.HasExplored(player: btPlayer, key: zoneKey))
            {
                player.Out.SendMessage($"You have already unlocked the secrets of {zone.Description}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (!ExplorationProgressService.MarkExplored(player: btPlayer, key: zoneKey, type: ExplorationProgressService.ZoneTomeType, accountWide: true))
            {
                player.Out.SendMessage("The tome's knowledge could not be recorded. Please try again.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (zone.IsDungeon)
            {
                ExplorationProgressService.RefreshZoneExploreProgress(player: btPlayer, zone: zone);

            }

            btPlayer.WebSocket?.SendRefetchExplorationPolygons(zoneId: zone.ID);
            btPlayer.WebSocket?.SendAllMapObjects();
            btPlayer.WebSocket?.SendRefetchQuests();
            btPlayer.WebSocket?.SendPlayerInfo();


            // Send success message
            player.Out.SendMessage($"You have unlocked the secrets of {zone.Description}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"You have unlocked the secrets of {zone.Description}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
             
            // Remove the tome from inventory
            player.Inventory.RemoveItem(this);

            // Play a sound effect
            player.Out.SendPlaySound(eSoundType.Craft, 0x04);

            log.Info($"Player {player.Name} used {Name} to unlock zone {zone.Description} (ID: {zoneId})");

            return true;
        }
    }
}
