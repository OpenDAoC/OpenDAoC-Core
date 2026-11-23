using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Realtime;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// The BTUI Buyback window: lists what the player has sold to merchants this session
    /// (<see cref="GameMerchant.GetBuybackList"/>) and lets them buy it back for what they got.
    /// Opened by whispering [buy back] to a merchant. The window belongs to that merchant and
    /// closes itself when the player walks away from it.
    /// </summary>
    public static class BTUIBuybackWindow
    {
        public const string WINDOW_NAME = "Buyback";
        private const string SESSION_PROPERTY = "btui_buyback_session";
        private const int WATCH_INTERVAL_MS = 250;

        private sealed class Session
        {
            public GameMerchant Merchant;
            public ECSGameTimer Watch;
        }

        public static bool HasLauncher(GamePlayer player)
        {
            return player is BTPlayer && player.Client?.Account != null
                && LauncherHubConnectionStore.HasConnectionsForAccount(player.Client.Account.Name);
        }

        /// <summary>
        /// Opens the window for <paramref name="player"/> on <paramref name="merchant"/>. Returns
        /// false when the player has no launcher, so the caller can fall back to the native window.
        /// </summary>
        public static bool TryOpen(GameMerchant merchant, GamePlayer player)
        {
            if (merchant == null || !HasLauncher(player))
                return false;

            var list = GameMerchant.GetBuybackList(player);
            if (list == null || list.Count == 0)
            {
                merchant.SayTo(player, "You haven't sold me anything that I can sell back to you.");
                return true;
            }

            StopSession(player, false);
            var session = new Session { Merchant = merchant };
            session.Watch = new ECSGameTimer(player, timer => Watch(player, session), WATCH_INTERVAL_MS);
            player.TempProperties.SetProperty(SESSION_PROPERTY, session);

            ((BTPlayer)player).WebSocket.OpenWindow(WINDOW_NAME, BuildData(player, merchant));
            return true;
        }

        /// <summary>Pushes fresh data to an open window (after a sale, for example).</summary>
        public static void RefreshIfOpen(GamePlayer player)
        {
            GameMerchant merchant = GetMerchant(player);
            if (merchant != null && player is BTPlayer btPlayer)
                btPlayer.WebSocket.OpenWindow(WINDOW_NAME, BuildData(player, merchant));
        }

        public static GameMerchant GetMerchant(GamePlayer player)
        {
            return player?.TempProperties.GetProperty<Session>(SESSION_PROPERTY)?.Merchant;
        }

        public static void Close(GamePlayer player, bool closeWindow = true)
        {
            StopSession(player, closeWindow);
        }

        private static void StopSession(GamePlayer player, bool closeWindow)
        {
            Session session = player?.TempProperties.GetProperty<Session>(SESSION_PROPERTY);
            if (session == null)
                return;

            player.TempProperties.RemoveProperty(SESSION_PROPERTY);
            session.Watch?.Stop();

            if (closeWindow)
            {
                string token = BlackthornWebSocket.GetPlayerToken(player);
                BlackthornWebSocket.PushCloseWindow(token, WINDOW_NAME);
            }
        }

        private static int Watch(GamePlayer player, Session session)
        {
            if (!ReferenceEquals(player.TempProperties.GetProperty<Session>(SESSION_PROPERTY), session))
                return 0;

            GameMerchant merchant = session.Merchant;
            bool gone = player.ObjectState != GameObject.eObjectState.Active
                || merchant.ObjectState != GameObject.eObjectState.Active
                || merchant.CurrentRegion != player.CurrentRegion
                || !merchant.IsWithinRadius(player, ServerProperties.Properties.WORLD_PICKUP_DISTANCE);

            if (gone)
            {
                StopSession(player, true);
                return 0;
            }

            return WATCH_INTERVAL_MS;
        }

        public static object BuildData(GamePlayer player, GameMerchant merchant)
        {
            List<BuybackItem> list = GameMerchant.GetBuybackList(player) ?? new List<BuybackItem>();
            DateTime now = DateTime.Now;
            long money = player.GetCurrentMoney();

            return new
            {
                merchantId = merchant.ObjectID,
                merchantName = merchant.GetName(0, true),
                money,
                moneyText = Money.GetString(money),
                items = list
                    .Where(entry => entry?.Item != null)
                    .Select(entry => new
                    {
                        buybackId = entry.Id,
                        price = entry.SoldPrice,
                        priceText = Money.GetString(entry.SoldPrice),
                        soldSecondsAgo = (int)Math.Max(0, (now - entry.SoldTime).TotalSeconds),
                        item = new AppInventoryItem(entry.Item),
                    })
                    .ToList(),
            };
        }
    }
}
