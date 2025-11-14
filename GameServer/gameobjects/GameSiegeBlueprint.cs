using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public class GameSiegeBlueprint : GameInventoryItem
	{
		public byte SiegeLevel { get; set; }

		public GameSiegeBlueprint() : base() { }

		public GameSiegeBlueprint(DbItemTemplate template) : base(template) { }

		public GameSiegeBlueprint(DbItemUnique template) : base(template) { }

		public override bool Use(GamePlayer player)
		{
			if (player == null || player.ObjectState != GameObject.eObjectState.Active)
				return false;

			if (!player.CurrentZone.IsOF || player.CurrentRegion.IsDungeon)
			{
				player.Out.SendMessage("You cannot use siege blueprints here!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			eObjectType siegeType = (eObjectType)Template.Object_Type;

			if (siegeType < eObjectType.SiegeBalista || siegeType > eObjectType.SiegeTrebuchet)
			{
				player.Out.SendMessage("Invalid siege blueprint!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			var buildSite = new GameSiegeBuildSite
			{
				SiegeType = siegeType,
				SiegeLevel = SiegeLevel,
				SuppliesRequired = GameSiegeBuildSite.GetSupplyCost(siegeType),
				ItemId = Template.Id_nb,
				Placer = player,
				CurrentRegion = player.CurrentRegion,
				Heading = player.Heading,
				X = player.X,
				Y = player.Y,
				Z = player.Z,
				Realm = player.Realm,
				Name = $"{Template.Name} Build Site"
			};

			buildSite.AddToWorld();

			player.Inventory.RemoveCountFromStack(this, 1);
			player.Out.SendMessage($"You placed a {Template.Name} build site. Players can now contribute supplies to build it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			return true;
		}
	}
}