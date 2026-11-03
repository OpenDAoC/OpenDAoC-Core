using System;
using System.Collections.Generic;
using System.Text;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Opt-in native tooltip protocol. Only the patched client's private detail request receives
    /// these records; ordinary clients keep their existing delve behaviour. Values describe an
    /// entire stack at a standard coin merchant, not a special vendor or a market listing.
    /// </summary>
    internal static class NativeItemTooltipPrice
    {
        internal const ushort RequestType = 0x4254;
        internal const ushort InfoRequestType = 0x4255;
        internal const ushort StatsRequestType = 0x4256;
        internal const int MaxDescriptionBytes = 600;
        internal const int MaxStatsDescriptionBytes = 300;
        internal const int MaxStatsBytes = 600;
        private const string LastRequestProperty = "NativeItemTooltipPrice.LastRequest";

        internal static bool IsSupportedSlot(int slot) =>
            (slot >= 10 && slot <= 13) || (slot >= 21 && slot <= 38) || (slot >= 40 && slot <= 79);

        internal static void HandleRequest(GameClient client, uint nonce, ushort slot, bool includeDescription = false,
            bool includeStats = false)
        {
            if (nonce == 0 || !IsSupportedSlot(slot) || client.Player == null)
                return;

            // No database access or inventory enumeration on the hover path.
            long now = Environment.TickCount64;
            long previous = client.Player.TempProperties.GetProperty<long>(LastRequestProperty, -100);
            if (now - previous < 100)
                return;
            client.Player.TempProperties.SetProperty(LastRequestProperty, now);
            DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
            client.Out.SendDelveInfo(includeStats
                    ? BuildStatsResponse(nonce, slot, item, ServerProperties.Properties.ITEM_SELL_RATIO, client)
                    : includeDescription
                    ? BuildInfoResponse(nonce, slot, item, ServerProperties.Properties.ITEM_SELL_RATIO)
                    : BuildResponse(nonce, slot, item, ServerProperties.Properties.ITEM_SELL_RATIO),
                includeStats ? "native_item_info_v3" : includeDescription ? "native_item_info_v2" : "native_item_price_v1");
        }

        // Shared with the real standard merchant appraisal, including integer rounding order
        // and the one-copper exception. Housing refunds are handled by OnPlayerSell separately.
        internal static long CalculateAppraisal(DbInventoryItem item, int sellRatio)
        {
            if (item == null || !item.IsDropable)
                return 0;
            int count = Math.Max(1, item.Count);
            int packSize = Math.Max(1, item.PackSize);
            long value = item.Price * count / packSize * sellRatio / 100;
            if (item.Price == 1 && value == 0)
                value = item.Price * count / packSize;
            return value;
        }

        internal static string BuildResponse(uint nonce, ushort slot, DbInventoryItem item, int sellRatio)
            => BuildResponseCore(nonce, slot, item, sellRatio, false);

        internal static string BuildInfoResponse(uint nonce, ushort slot, DbInventoryItem item, int sellRatio)
            => BuildResponseCore(nonce, slot, item, sellRatio, true);

        internal static string BuildStatsResponse(uint nonce, ushort slot, DbInventoryItem item, int sellRatio,
            GameClient client)
            => BuildResponseCore(nonce, slot, item, sellRatio, true, client);

        private static string BuildResponseCore(uint nonce, ushort slot, DbInventoryItem item, int sellRatio,
            bool includeDescription, GameClient statsClient = null)
        {
            // Status: 0 unavailable/empty; 1 sellable; 2 cannot sell; 3 locked; 4 no value.
            int status = 0;
            int count = item == null ? 0 : Math.Max(1, item.Count);
            long value = 0;
            if (item != null)
            {
                if (item.IsLocked)
                    status = 3;
                else if (!item.IsDropable)
                    status = 2;
                else
                {
                    value = item.PackageID == "PlayerHousing" ? item.Template.Price : CalculateAppraisal(item, sellRatio);
                    status = value > 0 ? 1 : 4;
                    value = Math.Max(0, value);
                }
            }

            // Numeric ASCII only, bounded well below the 2048-byte delve carrier. Splitting
            // denominations avoids a 64-bit runtime dependency in the injected x86 payload.
            string fields = FormattableString.Invariant($"{nonce} {slot} {status} {count} {value / 10000000000L} {value / 10000000L % 1000} {value / 10000L % 1000} {value / 100L % 100} {value % 100}");
            if (!includeDescription)
                return "(BTItemPrice1 " + fields + ")";

            // Description is the cached inventory field used by GameInventoryItem.Delve.
            // Encode it as data, never native text markup or protocol delimiters. The client
            // decodes UTF-8 and sanitizes markup/control characters before rendering.
            if (statsClient == null)
                return "(BTItemInfo2 " + fields + EncodeText(item?.Description, MaxDescriptionBytes) + ")";

            string stats = null;
            if (item != null)
            {
                var lines = new List<string>(16);
                // Inventory normally already contains GameInventoryItem; wrapping the cached
                // record for other implementations does not load anything from the database.
                (item as GameInventoryItem ?? new GameInventoryItem(item)).WriteNativeTooltipStats(lines, statsClient);
                stats = string.Join("\n", lines);
            }
            return "(BTItemInfo3 " + fields + EncodeText(item?.Description, MaxStatsDescriptionBytes)
                + EncodeText(stats, MaxStatsBytes, true) + ")";
        }

        private static string EncodeText(string text, int maxBytes, bool wholeLines = false)
        {
            if (string.IsNullOrWhiteSpace(text))
                return " 0 -";

            Span<byte> bytes = stackalloc byte[maxBytes];
            Encoding.UTF8.GetEncoder().Convert(text.AsSpan(), bytes, true,
                out _, out int bytesUsed, out bool completed);
            if (!completed && wholeLines)
            {
                // Never display a partial numeric stat or enhancement sentence as complete.
                while (bytesUsed > 0 && bytes[bytesUsed - 1] != (byte)'\n')
                    bytesUsed--;
            }
            // Encoder.Convert leaves a complete UTF-8 prefix, including surrogate pairs.
            // The explicit truncation flag lets the client show an ellipsis when necessary.
            return (completed ? " 0 " : " 1 ")
                + (bytesUsed == 0 ? "-" : Convert.ToHexString(bytes.Slice(0, bytesUsed)));
        }
    }
}
