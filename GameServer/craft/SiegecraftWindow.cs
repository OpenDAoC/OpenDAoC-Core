using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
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

		private const string OPEN_PROPERTY = "SiegecraftWindowOpen";
		public const eMerchantWindowType WINDOW_TYPE = eMerchantWindowType.Normal;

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

			player.Out.SendMerchantWindow(window, WINDOW_TYPE);
			player.TempProperties.SetProperty(OPEN_PROPERTY, true);
			player.Out.SendMessage("Siegecraft: buy an engine or ammo in the window to build it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		/// <summary>
		/// Any other merchant window replaces this one on the client, so buys go to that window's owner again.
		/// </summary>
		public static void Close(GamePlayer player)
		{
			player?.TempProperties.RemoveProperty(OPEN_PROPERTY);
		}

		/// <summary>
		/// Handles a buy from this window. Returns false if this window isn't the one the player has open.
		/// </summary>
		public static bool OnPlayerBuy(GamePlayer player, int slot)
		{
			if (!player.TempProperties.GetProperty<bool>(OPEN_PROPERTY))
				return false;

			ushort[] ids = IsPlayerRealm(player.Realm) ? _recipeIds[(int) player.Realm] : null;

			if (ids != null && slot >= 0 && slot < ids.Length)
				Craft(player, ids[slot]);

			return true;
		}

		// The craft's own reasons go to the system and chat windows, away from where the player clicked,
		// so a craft that doesn't start also gets a dialog.
		private static void Craft(GamePlayer player, ushort recipeId)
		{
			bool wasCrafting = player.IsCrafting;
			player.CraftItem(recipeId);

			if (wasCrafting || player.IsCrafting)
				return;

			Recipe recipe = RecipeDB.FindBy(recipeId);
			StringBuilder missing = new();

			foreach (Ingredient ingredient in recipe.Ingredients)
			{
				int count = 0;

				foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					if (item != null && item.Name == ingredient.Material.Name)
						count += item.Count;
				}

				if (count < ingredient.Count)
					missing.Append($"\n({ingredient.Count - count}) {ingredient.Material.Name}");
			}

			string message = missing.Length > 0
				? $"You can't build the {recipe.Product.Name}. You are missing:{missing}"
				: $"You can't build the {recipe.Product.Name} right now. See the system window for the reason.";
			player.Out.SendCustomDialog(message, null);
		}
	}
}
