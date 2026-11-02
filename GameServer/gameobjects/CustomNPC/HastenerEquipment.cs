namespace DOL.GS
{
	/// <summary>
	/// Applies the forced default appearance equipment for hasteners.
	/// </summary>
	internal static class HastenerEquipment
	{
		private static readonly GameNpcInventoryTemplate MidgardDefaultTemplate = CreateMidgardDefaultTemplate();

		public static void ApplyDefaultModel(GameNPC npc)
		{
			if (npc == null)
				return;

			switch (npc.Realm)
			{
				case eRealm.None:
				case eRealm.Albion:
					npc.Model = (ushort)eLivingModel.AlbionHastener;
					npc.Size = 45;
					break;
				case eRealm.Midgard:
					npc.Model = (ushort)eLivingModel.MidgardHastener;
					npc.Size = 50;
					break;
				case eRealm.Hibernia:
					npc.Model = (ushort)eLivingModel.HiberniaHastener;
					npc.Size = 45;
					break;
			}
		}

		public static void ApplyDefault(GameNPC npc)
		{
			if (npc == null)
				return;

			if (npc.Realm == eRealm.Midgard)
				npc.Inventory = new GameNPCInventory(MidgardDefaultTemplate);
			else
				npc.Inventory = new GameNPCInventory(GameNpcInventoryTemplate.EmptyTemplate);

			npc.UpdateNPCEquipmentAppearance();
		}

		private static GameNpcInventoryTemplate CreateMidgardDefaultTemplate()
		{
			BlackthornNpcInventory template = new BlackthornNpcInventory();
			template.AddNPCEquipment(eInventorySlot.TorsoArmor, 230);
			return template.CloseTemplate();
		}
	}
}
