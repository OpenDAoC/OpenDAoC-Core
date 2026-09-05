using System;
using System.Collections.Generic;
using System.Threading;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;

namespace DOL.GS
{
	[Flags]
	public enum EAutoTrinketFlag
	{
		None = 0,
		Cloth = 1,
		Leather = 2,
		Metal = 4,
		Wood = 8,
		All = Cloth | Leather | Metal | Wood
	}

	/// <summary>
	/// Turns salvaged crafting materials into the secondary-skill trinkets (brackets, hinges, jewelry boxes,
	/// dolls, pouches, ...) that vendor for more than the raw materials do. Runs once a salvage run is finished,
	/// consumes stacks greedily starting from the recipe that eats the most material per craft, and never
	/// uses a recipe that would con higher than red.
	/// </summary>
	public static class AutoTrinket
	{
		/// <summary>
		/// Highest recipe level above the player's skill that still cons red. Anything beyond this is purple.
		/// </summary>
		private const int MAX_CON_DIFFERENCE = 49;

		private sealed class TrinketRecipe
		{
			public DbItemTemplate Product;
			public eCraftingSkill Skill;
			public int Level;
			public int MaterialCount;
			public int Realm;
		}

		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		private static readonly Lock _cacheLock = new();
		private static Dictionary<string, List<TrinketRecipe>> _recipesByMaterial;

		#region Unlock

		/// <summary>
		/// Whether the player holds the <see cref="EStandingBonus.AutoTrinket"/> realm standing bonus.
		/// The flags are left alone when the bonus is given up, so they come back with the bonus.
		/// </summary>
		public static bool HasUnlock(GamePlayer player)
		{
			if (!RealmStandingService.IsEnabled)
				return true;

			return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.AutoTrinket, value: out _);
		}

		/// <summary>
		/// True when the player may not auto-trinket, with the reason phrased for them. False leaves
		/// <paramref name="message"/> null.
		/// </summary>
		public static bool TryGetLockedMessage(GamePlayer player, out string message)
		{
			if (HasUnlock(player))
			{
				message = null;
				return false;
			}

			message = "You have not unlocked auto-trinketing. It needs the Auto Trinket realm standing bonus, granted at realm standing rank 4.";
			return true;
		}

		#endregion

		#region Flags

		public static EAutoTrinketFlag GetFlags(GamePlayer player)
		{
			DBPlayerSettings settings = GetSettings(player);
			return settings == null ? EAutoTrinketFlag.None : (EAutoTrinketFlag) settings.AutoTrinketFlags & EAutoTrinketFlag.All;
		}

		public static void SetFlags(GamePlayer player, EAutoTrinketFlag flags)
		{
			DBPlayerSettings settings = GetSettings(player);

			if (settings == null)
				return;

			settings.AutoTrinketFlags = (int) (flags & EAutoTrinketFlag.All);
			settings.Dirty = true;
			GameServer.Database.SaveObject(settings);
		}

		public static eCraftingSkill GetSkill(EAutoTrinketFlag flag)
		{
			switch (flag)
			{
				case EAutoTrinketFlag.Cloth: return eCraftingSkill.ClothWorking;
				case EAutoTrinketFlag.Leather: return eCraftingSkill.LeatherCrafting;
				case EAutoTrinketFlag.Metal: return eCraftingSkill.MetalWorking;
				case EAutoTrinketFlag.Wood: return eCraftingSkill.WoodWorking;
				default: return eCraftingSkill.NoCrafting;
			}
		}

		private static EAutoTrinketFlag GetFlag(eCraftingSkill skill)
		{
			switch (skill)
			{
				case eCraftingSkill.ClothWorking: return EAutoTrinketFlag.Cloth;
				case eCraftingSkill.LeatherCrafting: return EAutoTrinketFlag.Leather;
				case eCraftingSkill.MetalWorking: return EAutoTrinketFlag.Metal;
				case eCraftingSkill.WoodWorking: return EAutoTrinketFlag.Wood;
				default: return EAutoTrinketFlag.None;
			}
		}

		private static DBPlayerSettings GetSettings(GamePlayer player)
		{
			if (player is not BTPlayer btPlayer || btPlayer.DBCharacter == null)
				return null;

			DBPlayerSettings settings = btPlayer.Settings;

			if (settings == null)
			{
				settings = new DBPlayerSettings
				{
					PlayerID = btPlayer.DBCharacter.ObjectId
				};

				if (!GameServer.Database.AddObject(settings))
					return null;

				btPlayer.Settings = settings;
			}

			return settings;
		}

		#endregion

		#region Recipe cache

		/// <summary>
		/// Every recipe of the four secondary crafting skills is a trinket recipe, so the cache is simply
		/// "material id_nb -> the recipes that eat it", ordered by material per craft descending and then by
		/// recipe level ascending so the easier con wins a tie.
		/// </summary>
		private static IReadOnlyDictionary<string, List<TrinketRecipe>> GetRecipesByMaterial()
		{
			Dictionary<string, List<TrinketRecipe>> cache = Volatile.Read(ref _recipesByMaterial);

			if (cache != null)
				return cache;

			lock (_cacheLock)
			{
				cache = Volatile.Read(ref _recipesByMaterial);

				if (cache != null)
					return cache;

				cache = BuildRecipesByMaterial();
				Volatile.Write(ref _recipesByMaterial, cache);
				return cache;
			}
		}

		/// <summary>
		/// Builds the cache ahead of time. The lazy build reads every crafted item ingredient row, which
		/// is not work to land on a game loop tick the first time someone finishes a salvage, so startup
		/// calls this once the crafted item cache is up. The lazy path stays as the fallback in case that
		/// ordering ever changes.
		/// </summary>
		public static void WarmCache()
		{
			GetRecipesByMaterial();
		}

		public static void ClearCache()
		{
			lock (_cacheLock)
				Volatile.Write(ref _recipesByMaterial, null);
		}

		private static Dictionary<string, List<TrinketRecipe>> BuildRecipesByMaterial()
		{
			Dictionary<string, List<DbCraftedXItem>> ingredientsByRecipe = new(StringComparer.OrdinalIgnoreCase);

			foreach (DbCraftedXItem ingredient in GameServer.Database.SelectAllObjects<DbCraftedXItem>())
			{
				if (ingredient == null || string.IsNullOrEmpty(ingredient.CraftedItemId_nb))
					continue;

				if (!ingredientsByRecipe.TryGetValue(ingredient.CraftedItemId_nb, out List<DbCraftedXItem> ingredients))
				{
					ingredients = new List<DbCraftedXItem>(1);
					ingredientsByRecipe.Add(ingredient.CraftedItemId_nb, ingredients);
				}

				ingredients.Add(ingredient);
			}

			Dictionary<string, List<TrinketRecipe>> result = new(StringComparer.OrdinalIgnoreCase);

			for (EAutoTrinketFlag flag = EAutoTrinketFlag.Cloth; flag <= EAutoTrinketFlag.Wood; flag = (EAutoTrinketFlag) ((int) flag << 1))
			{
				eCraftingSkill skill = GetSkill(flag);
				List<DbCraftedItem> recipes = CraftingMgr.FindCraftedItemsForSkillLevel(skill, int.MaxValue);

				foreach (DbCraftedItem dbRecipe in recipes)
				{
					if (dbRecipe == null || string.IsNullOrEmpty(dbRecipe.Id_nb))
						continue;

					// A trinket is always made from a single material; anything else is not one of these recipes.
					if (!ingredientsByRecipe.TryGetValue(dbRecipe.Id_nb, out List<DbCraftedXItem> ingredients) || ingredients.Count != 1)
						continue;

					DbCraftedXItem ingredient = ingredients[0];

					if (ingredient.Count < 1 || string.IsNullOrEmpty(ingredient.IngredientId_nb))
						continue;

					DbItemTemplate product = GameServer.Database.FindObjectByKey<DbItemTemplate>(dbRecipe.Id_nb);

					if (product == null)
						continue;

					if (!result.TryGetValue(ingredient.IngredientId_nb, out List<TrinketRecipe> forMaterial))
					{
						forMaterial = new List<TrinketRecipe>();
						result.Add(ingredient.IngredientId_nb, forMaterial);
					}

					forMaterial.Add(new TrinketRecipe
					{
						Product = product,
						Skill = skill,
						Level = dbRecipe.CraftingLevel,
						MaterialCount = ingredient.Count,
						Realm = product.Realm
					});
				}
			}

			foreach (List<TrinketRecipe> forMaterial in result.Values)
			{
				forMaterial.Sort(static (left, right) =>
				{
					int byCount = right.MaterialCount.CompareTo(left.MaterialCount);
					return byCount != 0 ? byCount : left.Level.CompareTo(right.Level);
				});
			}

			return result;
		}

		#endregion

		#region Execution

		public static void OnSalvageComplete(GamePlayer player)
		{
			if (player == null || player.ObjectState is not GameObject.eObjectState.Active)
				return;

			EAutoTrinketFlag flags = GetFlags(player);

			if (flags == EAutoTrinketFlag.None)
				return;

			// The flags survive losing the bonus, so the unlock has to be checked every time it fires.
			if (!HasUnlock(player))
				return;

			Run(player, flags);
		}

		public static void Run(GamePlayer player, EAutoTrinketFlag flags)
		{
			IReadOnlyDictionary<string, List<TrinketRecipe>> recipesByMaterial = GetRecipesByMaterial();

			if (recipesByMaterial.Count == 0)
				return;

			Dictionary<string, int> available = CollectMaterials(player, flags, recipesByMaterial);

			if (available == null)
				return;

			foreach (KeyValuePair<string, int> material in available)
				TrinketMaterial(player, material.Key, material.Value, recipesByMaterial[material.Key]);
		}

		/// <summary>
		/// Sums up the unlocked backpack stacks of every material that at least one enabled skill can trinket.
		/// </summary>
		private static Dictionary<string, int> CollectMaterials(GamePlayer player, EAutoTrinketFlag flags, IReadOnlyDictionary<string, List<TrinketRecipe>> recipesByMaterial)
		{
			Dictionary<string, int> available = null;

			lock (player.Inventory.Lock)
			{
				foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					if (item == null || item.IsLocked || item.Count < 1 || string.IsNullOrEmpty(item.Id_nb))
						continue;

					if (!recipesByMaterial.TryGetValue(item.Id_nb, out List<TrinketRecipe> recipes))
						continue;

					// Every recipe for a given material belongs to the same skill, so the first one decides.
					if ((flags & GetFlag(recipes[0].Skill)) == 0)
						continue;

					available ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
					available.TryGetValue(item.Id_nb, out int count);
					available[item.Id_nb] = count + item.Count;
				}
			}

			return available;
		}

		private static void TrinketMaterial(GamePlayer player, string materialId_nb, int available, List<TrinketRecipe> recipes)
		{
			int skillValue = player.GetCraftingSkillValue(recipes[0].Skill);

			if (skillValue < 0)
				return;

			string materialName = null;
			int crafted = 0;
			List<string> messages = null;

			// One lock for the whole material. The room check, the removal and the grant all read and
			// write the same stacks. Nothing but inventory work belongs in here, so the lines the player
			// sees are collected and sent once the lock is released.
			lock (player.Inventory.Lock)
			{
				for (int i = 0; i < recipes.Count && available > 0; i++)
				{
					TrinketRecipe recipe = recipes[i];

					// Red or lower only.
					if (recipe.Level - skillValue > MAX_CON_DIFFERENCE)
						continue;

					if (recipe.MaterialCount > available)
						continue;

					TrinketRecipe chosen = PreferRealmVariant(recipes, i, player.Realm);
					int packSize = chosen.Product.PackSize < 1 ? 1 : chosen.Product.PackSize;
					int crafts = available / chosen.MaterialCount;
					int room = GetRoomFor(player, chosen.Product);

					if (room / packSize < crafts)
						crafts = room / packSize;

					if (crafts < 1)
						continue;

					int used = crafts * chosen.MaterialCount;
					materialName ??= GetMaterialName(player, materialId_nb);
					int removed;
					int consumed;
					int placed = 0;

					player.Inventory.BeginChanges();

					try
					{
						removed = RemoveMaterial(player, materialId_nb, used);
						consumed = removed;

						// The inventory refused a removal from stacks it had just reported as present,
						// which is an owner mismatch rather than anything the player can do. Make
						// trinkets out of what it did take, and leave a record, because otherwise this
						// loses material silently.
						if (removed != used)
						{
							log.Error($"Auto-trinket took {removed} of {used} '{materialId_nb}' from {player.Name}; crafting only what was taken.");
							crafts = removed / chosen.MaterialCount;

							// What is left below one whole craft would just be destroyed, so put it
							// back. There is room by construction: the removal freed at least as much.
							int stranded = removed - (crafts * chosen.MaterialCount);

							if (stranded > 0)
							{
								DbItemTemplate material = StartDbCache.GetItemTemplate(materialId_nb);
								int returned = material == null ? 0 : AddToBackpack(player, material, stranded);
								consumed -= returned;

								if (returned < stranded)
									log.Error($"Auto-trinket could not return {stranded - returned} '{materialId_nb}' to {player.Name}.");
							}
						}

						if (crafts > 0)
						{
							int wanted = crafts * packSize;
							placed = AddToBackpack(player, chosen.Product, wanted);

							// The room check ran before the removal, which only frees slots, so this
							// should always fit. If the inventory refuses anyway the material is
							// already spent and cannot be uncrafted, so report what actually landed
							// rather than what was asked for.
							if (placed < wanted)
								log.Error($"Auto-trinket placed {placed} of {wanted} '{chosen.Product.Id_nb}' for {player.Name}; the material for the rest is already spent.");
						}
					}
					finally
					{
						player.Inventory.CommitChanges();
					}

					available -= consumed;

					if (crafts < 1)
						break;

					crafted += placed;

					if (placed > 0)
						(messages ??= new List<string>(4)).Add($"Auto-trinket: you make {placed} {chosen.Product.Name} from {crafts * chosen.MaterialCount} {materialName}.");

					// A short removal or a short grant leaves the inventory in a state this cannot
					// reason about, so stop rather than start another recipe on top of it.
					if (removed != used || placed < crafts * packSize)
						break;
				}
			}

			if (messages != null)
			{
				for (int i = 0; i < messages.Count; i++)
					player.Out.SendMessage(messages[i], eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

			if (crafted > 0 && available > 0)
				player.Out.SendMessage($"Auto-trinket: {available} {materialName} left over.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		/// <summary>
		/// Realm variants of the same trinket share a material, a level and a material count, so among an
		/// otherwise identical run of recipes pick the one that belongs to the player's realm.
		/// </summary>
		private static TrinketRecipe PreferRealmVariant(List<TrinketRecipe> recipes, int index, eRealm realm)
		{
			TrinketRecipe recipe = recipes[index];

			if (recipe.Realm == (int) realm)
				return recipe;

			for (int i = index + 1; i < recipes.Count; i++)
			{
				TrinketRecipe candidate = recipes[i];

				if (candidate.MaterialCount != recipe.MaterialCount || candidate.Level != recipe.Level)
					break;

				if (candidate.Realm == (int) realm)
					return candidate;
			}

			return recipe;
		}

		private static string GetMaterialName(GamePlayer player, string materialId_nb)
		{
			lock (player.Inventory.Lock)
			{
				foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					if (item != null && item.Id_nb.Equals(materialId_nb, StringComparison.OrdinalIgnoreCase))
						return item.Name;
				}
			}

			return materialId_nb;
		}

		/// <summary>
		/// How many more of this product the backpack can hold, counting partial stacks and empty slots.
		/// Crafting more than this would drop the surplus on the ground.
		/// </summary>
		private static int GetRoomFor(GamePlayer player, DbItemTemplate product)
		{
			int maxCount = product.MaxCount < 1 ? 1 : product.MaxCount;
			int room = 0;

			lock (player.Inventory.Lock)
			{
				if (maxCount > 1)
				{
					foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
					{
						if (item == null || !item.Id_nb.Equals(product.Id_nb, StringComparison.OrdinalIgnoreCase))
							continue;

						if (item.Count < item.MaxCount)
							room += item.MaxCount - item.Count;
					}
				}

				room += player.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) * maxCount;
			}

			return room;
		}

		/// <summary>
		/// Takes up to <paramref name="count"/> of the material out of unlocked backpack stacks and returns
		/// how much it actually took. A short return means the inventory refused a removal from a stack it
		/// had just reported as present, and the caller has to account for it: nothing here can put a
		/// material back once it is gone.
		/// </summary>
		private static int RemoveMaterial(GamePlayer player, string materialId_nb, int count)
		{
			int removed = 0;

			lock (player.Inventory.Lock)
			{
				foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					if (removed >= count)
						break;

					if (item == null || item.IsLocked || !item.Id_nb.Equals(materialId_nb, StringComparison.OrdinalIgnoreCase))
						continue;

					int toRemove = Math.Min(count - removed, item.Count);
					DbItemTemplate template = item.Template;

					if (toRemove >= item.Count)
					{
						if (!player.Inventory.RemoveItem(item))
							continue;
					}
					else if (!player.Inventory.RemoveCountFromStack(item, toRemove))
						continue;

					InventoryLogging.LogInventoryAction(player, "(autotrinket)", eInventoryActionType.Craft, template, toRemove);
					removed += toRemove;
				}
			}

			return removed;
		}

		/// <summary>
		/// Puts <paramref name="count"/> of a template into the backpack, filling partial stacks before
		/// taking empty slots, and returns how many it placed. Used both for the trinkets that were made
		/// and for handing back material a short removal stranded.
		/// </summary>
		private static int AddToBackpack(GamePlayer player, DbItemTemplate template, int count)
		{
			int added = 0;

			lock (player.Inventory.Lock)
			{
				foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					if (added >= count)
						break;

					if (item == null || !item.IsStackable || item.Count >= item.MaxCount)
						continue;

					if (!item.Id_nb.Equals(template.Id_nb, StringComparison.OrdinalIgnoreCase))
						continue;

					int toAdd = Math.Min(count - added, item.MaxCount - item.Count);

					if (!player.Inventory.AddCountToStack(item, toAdd))
						continue;

					InventoryLogging.LogInventoryAction("(autotrinket)", player, eInventoryActionType.Craft, item.Template, toAdd);
					added += toAdd;
				}

				int maxCount = template.MaxCount < 1 ? 1 : template.MaxCount;

				while (added < count)
				{
					int toAdd = Math.Min(count - added, maxCount);
					GameInventoryItem newItem = GameInventoryItem.Create(template);
					newItem.Count = toAdd;

					if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newItem))
						break;

					InventoryLogging.LogInventoryAction("(autotrinket)", player, eInventoryActionType.Craft, newItem.Template, toAdd);
					added += toAdd;
				}
			}

			return added;
		}

		#endregion
	}
}
