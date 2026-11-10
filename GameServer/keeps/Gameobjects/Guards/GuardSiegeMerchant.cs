using DOL.GS.PacketHandler;

namespace DOL.GS.Keeps
{
	/// <summary>
	/// Peaceful keep merchant that sells siege blueprints to the realm holding the keep.
	/// </summary>
	public class GuardSiegeMerchant : GameKeepGuard
	{
		public override eFlags Flags => eFlags.PEACE;

		protected override void SetRespawnTime()
		{
			RespawnInterval = 5000;
		}

		public override bool AddToWorld()
		{
			// This merchant is intentionally unarmed and unarmoured.
			Inventory = null;
			return base.AddToWorld();
		}

		protected override void SetModel()
		{
			switch (ModelRealm)
			{
				case eRealm.Midgard:
					Model = (ushort)(Gender == eGender.Male ? 503 : 507);
					break;

				case eRealm.Hibernia:
					Model = (ushort)(Gender == eGender.Male ? 302 : 310);
					break;

				default:
					Model = (ushort)(Gender == eGender.Male ? 32 : 35);
					break;
			}

			Size = 50;
		}

		protected override void SetName()
		{
			Name = $"{Component?.Keep?.Name ?? "Keep"}'s Quartermaster";
			GuildName = "Siege Merchant";
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (!IsBlueprintCustomer(player))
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

			if (source is not GamePlayer player || !IsBlueprintCustomer(player))
				return false;

			if (!SiegeBlueprintShop.TryPurchase(this, player, text))
				ShowBlueprintMenu(player);

			return true;
		}

		private bool IsBlueprintCustomer(GamePlayer player)
		{
			return player.Realm == Realm && FrontierResourceStore.IsStorageKeep(Component?.Keep);
		}

		private void ShowBlueprintMenu(GamePlayer player)
		{
			SayTo(player, "I keep the siege plans for this keep. Tell me which one you need.\n\n" +
				SiegeBlueprintShop.GetMenu());
		}
	}
}
