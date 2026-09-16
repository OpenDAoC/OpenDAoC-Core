using DOL.Database;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&keepforge",
        ePrivLevel.Admin,
        "Debug your own keep reforge orders.",
        "/keepforge list - List your active keep reforge orders",
        "/keepforge info <index|orderId> - Show details for one of your orders",
        "/keepforge give <alb|mid|hib|dust|realm> [count] - Give yourself resources for testing",
        "/keepforge fill <index|orderId> - Fill the initial 5/5/5 resource requirement and mark ready",
        "/keepforge cook <index|orderId> - Force your order into cooking",
        "/keepforge advance <index|orderId> [resources] - Reduce the active timer by 15 minutes per resource",
        "/keepforge complete <index|orderId> - Force your order complete so it can be claimed")]
public sealed class KeepForgeCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private delegate bool OrderMutation(BTPlayer player, DbKeepReforgeOrder order, out string error);

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player)
                return;

            if (!KeepReforgeService.IsEnabled)
            {
                DisplayMessage(client, "Keep reforging is not enabled.");
                return;
            }

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "list":
                    ShowList(client, player);
                    break;
                case "info":
                    ShowInfo(client, player, args);
                    break;
                case "give":
                    GiveResources(client, player, args);
                    break;
                case "fill":
                    MutateOrder(client, player, args, KeepReforgeService.DebugFillInitialResources, "filled initial resources");
                    break;
                case "cook":
                    MutateOrder(client, player, args, KeepReforgeService.DebugStartCooking, "started cooking");
                    break;
                case "advance":
                    Advance(client, player, args);
                    break;
                case "complete":
                    MutateOrder(client, player, args, KeepReforgeService.DebugComplete, "completed");
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private static void ShowList(GameClient client, BTPlayer player)
        {
            List<DbKeepReforgeOrder> orders = KeepReforgeService.GetDebugOrdersForOwner(player);
            if (orders.Count == 0)
            {
                client.Out.SendMessage("No keep reforge orders found for your character.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            List<string> lines = new()
            {
                "Use /keepforge info <index> for details.",
                string.Empty,
            };

            for (int i = 0; i < orders.Count; i++)
            {
                DbKeepReforgeOrder order = orders[i];
                lines.Add($"{i + 1}. {order.ItemName} at {order.KeepName} - {GetStatusName(order)} - completes {FormatDate(order.CompletesAt)} - id {ShortId(order.OrderId)}");
            }

            client.Out.SendCustomTextWindow("Keep Forge Orders", lines);
        }

        private static void ShowInfo(GameClient client, BTPlayer player, string[] args)
        {
            if (!TryResolveOrder(client, player, args, 2, out DbKeepReforgeOrder order))
                return;

            List<string> lines =
            [
                $"Item: {order.ItemName}",
                $"OrderId: {order.OrderId}",
                $"Keep: {order.KeepName} ({order.KeepId})",
                $"Status: {GetStatusName(order)}",
                $"Owner: {order.OwnerName}",
                $"Crafter: {(string.IsNullOrWhiteSpace(order.CrafterName) ? "(none)" : order.CrafterName)}",
                $"Resources: {order.AlbionResourcesStored}/{order.AlbionResourcesRequired} {KeepReforgeService.GetFrontierResourceInfo(eRealm.Albion).name}, {order.MidgardResourcesStored}/{order.MidgardResourcesRequired} {KeepReforgeService.GetFrontierResourceInfo(eRealm.Midgard).name}, {order.HiberniaResourcesStored}/{order.HiberniaResourcesRequired} {KeepReforgeService.GetFrontierResourceInfo(eRealm.Hibernia).name}",
                $"Craft material: {order.MaterialsRequired} {order.RequiredMaterialName}",
                $"Completes: {FormatDate(order.CompletesAt)}",
                $"Failure: {(string.IsNullOrWhiteSpace(order.FailureReason) ? "(none)" : order.FailureReason)}",
            ];

            client.Out.SendCustomTextWindow("Keep Forge Order Info", lines);
        }

        private static void GiveResources(GameClient client, BTPlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                client.Out.SendMessage("Usage: /keepforge give <alb|mid|hib|dust|realm> [count]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            EFrontierResource kind;
            if (args[2].Equals("dust", StringComparison.OrdinalIgnoreCase) || args[2].Equals("veil", StringComparison.OrdinalIgnoreCase))
            {
                kind = EFrontierResource.VeilDust;
            }
            else if (TryParseRealm(args[2], player.Realm, out eRealm resourceRealm))
            {
                kind = KeepReforgeService.GetFrontierResourceKind(resourceRealm);
            }
            else
            {
                client.Out.SendMessage("Unknown resource. Use alb, mid, hib, dust, or realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            int count = GetInt(args, 3, KeepReforgeService.FrontierResourceCarryCap, 1, 200);
            if (!KeepReforgeService.DebugGiveFrontierResources(player, kind, count, out string error))
            {
                client.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            FrontierResourceInfo info = KeepReforgeService.GetFrontierResourceInfo(kind);
            client.Out.SendMessage($"Added {count} {info.name} to your backpack.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void MutateOrder(GameClient client, BTPlayer player, string[] args, OrderMutation action, string actionText)
        {
            if (!TryResolveOrder(client, player, args, 2, out DbKeepReforgeOrder order))
                return;

            if (!action(player, order, out string error))
            {
                client.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage($"{order.ItemName}: {actionText}. Status is now {GetStatusName(order)}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void Advance(GameClient client, BTPlayer player, string[] args)
        {
            if (!TryResolveOrder(client, player, args, 2, out DbKeepReforgeOrder order))
                return;

            int resources = GetInt(args, 3, 1, 1, 200);
            if (!KeepReforgeService.DebugAdvanceFeedBlocks(player, order, resources, out string error))
            {
                client.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage($"{order.ItemName}: reduced by {resources * 15} minutes. Status is now {GetStatusName(order)}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static bool TryResolveOrder(GameClient client, BTPlayer player, string[] args, int index, out DbKeepReforgeOrder order)
        {
            order = null;
            List<DbKeepReforgeOrder> orders = KeepReforgeService.GetDebugOrdersForOwner(player);
            if (orders.Count == 0)
            {
                client.Out.SendMessage("No keep reforge orders found for your character.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (args.Length <= index)
            {
                client.Out.SendMessage("Missing order index or order id. Use /keepforge list first.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            string token = args[index];
            if (int.TryParse(token, out int orderIndex))
            {
                if (orderIndex < 1 || orderIndex > orders.Count)
                {
                    client.Out.SendMessage($"Order index must be between 1 and {orders.Count}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                order = orders[orderIndex - 1];
                return true;
            }

            order = orders.FirstOrDefault(item =>
                string.Equals(item.OrderId, token, StringComparison.OrdinalIgnoreCase)
                || item.OrderId.StartsWith(token, StringComparison.OrdinalIgnoreCase));

            if (order != null)
                return true;

            client.Out.SendMessage("Order not found for your character.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        private static bool TryParseRealm(string raw, eRealm playerRealm, out eRealm realm)
        {
            realm = eRealm.None;
            switch (raw.ToLowerInvariant())
            {
                case "realm":
                case "self":
                    realm = playerRealm;
                    return realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia;
                case "alb":
                case "albion":
                    realm = eRealm.Albion;
                    return true;
                case "mid":
                case "midgard":
                    realm = eRealm.Midgard;
                    return true;
                case "hib":
                case "hibernia":
                    realm = eRealm.Hibernia;
                    return true;
                default:
                    return false;
            }
        }

        private static int GetInt(string[] args, int index, int defaultValue, int min, int max)
        {
            if (args.Length <= index || !int.TryParse(args[index], out int value))
                return defaultValue;

            return Math.Clamp(value, min, max);
        }

        private static string GetStatusName(DbKeepReforgeOrder order)
        {
            return Enum.IsDefined(typeof(KeepReforgeOrderStatus), order.Status)
                ? KeepReforgeService.GetOrderStatusDisplayName((KeepReforgeOrderStatus)order.Status)
                : $"Unknown({order.Status})";
        }

        private static string ShortId(string orderId)
        {
            return string.IsNullOrWhiteSpace(orderId) || orderId.Length <= 8 ? orderId : orderId[..8];
        }

        private static string FormatDate(DateTime value)
        {
            return value == DateTime.MinValue ? "(unset)" : value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }
    }
}
