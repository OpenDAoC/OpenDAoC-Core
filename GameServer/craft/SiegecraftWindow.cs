using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Logging;

namespace DOL.GS
{
	/// <summary>
	/// The siege recipes of a realm in a merchant window, opened by /siegecraft. The client's recipe book has no
	/// siege recipes, so a player picks one here; buying an entry starts that craft.
	/// </summary>
	public static class SiegecraftWindow
	{
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		// Per realm, built at server start: the window, and the recipe id behind each of its slots.
		private static readonly MerchantTradeItems[] _windows = new MerchantTradeItems[(int) RealmRange.LastPlayer + 1];
		private static readonly ushort[][] _recipeIds = new ushort[(int) RealmRange.LastPlayer + 1][];

		[GameServerStartedEvent]
		public static void OnServerStarted(DOLEvent e, object sender, EventArgs arguments)
		{
			Load();
		}

		public static void Load()
		{
			List<(ushort Id, Recipe Recipe)>[] recipes = new List<(ushort, Recipe)>[_windows.Length];

			for (eRealm realm = RealmRange.FirstPlayer; realm <= RealmRange.LastPlayer; realm++)
				recipes[(int) realm] = [];

			foreach (DbCraftedItem row in DOLDB<DbCraftedItem>.SelectObjects(DB.Column("CraftingSkillType").IsEqualTo((int) eCraftingSkill.SiegeCrafting)))
			{
				if (!ushort.TryParse(row.CraftedItemID, out ushort id))
					continue;

				Recipe recipe;

				try
				{
					recipe = RecipeDB.FindBy(id);
				}
				catch (KeyNotFoundException)
				{
					continue; // Invalid recipe, already logged.
				}

				eRealm realm = (eRealm) (recipe?.Product?.Realm ?? 0);

				if (realm is >= RealmRange.FirstPlayer and <= RealmRange.LastPlayer)
					recipes[(int) realm].Add((id, recipe));
			}

			for (eRealm realm = RealmRange.FirstPlayer; realm <= RealmRange.LastPlayer; realm++)
			{
				List<(ushort Id, Recipe Recipe)> list = recipes[(int) realm];
				list.Sort(static (a, b) =>
				{
					int result = a.Recipe.Level.CompareTo(b.Recipe.Level);
					return result != 0 ? result : string.Compare(a.Recipe.Product.Name, b.Recipe.Product.Name, StringComparison.Ordinal);
				});

				int count = Math.Min(list.Count, MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS * MerchantTradeItems.MAX_PAGES_IN_TRADEWINDOWS);
				MerchantTradeItems window = count > 0 ? new(null) : null;
				ushort[] ids = new ushort[count];

				for (int i = 0; i < count; i++)
				{
					// A copy with no price, so the window doesn't show the product's merchant value.
					window.AddTradeItem(i / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS, (eMerchantWindowSlot) (i % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS), new DbItemTemplate(list[i].Recipe.Product) { Price = 0 });
					ids[i] = list[i].Id;
				}

				_windows[(int) realm] = window;
				_recipeIds[(int) realm] = ids;
			}

			if (log.IsInfoEnabled)
				log.Info($"Siegecraft window: {recipes[(int) eRealm.Albion].Count} Albion, {recipes[(int) eRealm.Midgard].Count} Midgard, {recipes[(int) eRealm.Hibernia].Count} Hibernia recipes");
		}

		private static bool IsPlayerRealm(eRealm realm)
		{
			return realm is >= RealmRange.FirstPlayer and <= RealmRange.LastPlayer;
		}

		public static void Open(GamePlayer player)
		{
			MerchantTradeItems window = IsPlayerRealm(player.Realm) ? _windows[(int) player.Realm] : null;

			if (window == null)
			{
				player.Out.SendMessage("There are no siege recipes for your realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			player.Out.SendMerchantWindow(window, eMerchantWindowType.Siegecraft);
			player.Out.SendMessage("Siegecraft: buy an engine or ammo in the window to build it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		/// <summary>
		/// Handles a buy from this window: starts the craft, which tells the player what is missing if it can't.
		/// </summary>
		public static void OnPlayerBuy(GamePlayer player, int slot)
		{
			ushort[] ids = IsPlayerRealm(player.Realm) ? _recipeIds[(int) player.Realm] : null;

			if (ids != null && slot >= 0 && slot < ids.Length)
				player.CraftItem(ids[slot]);
		}
	}
}
