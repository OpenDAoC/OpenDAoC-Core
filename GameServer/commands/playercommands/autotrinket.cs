using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&autotrinket",
		ePrivLevel.Player,
		"Turns the materials in your backpack into trinkets each time you finish salvaging.",
		"/autotrinket - explain what it does and show what each material is set to",
		"/autotrinket cloth | leather | metal | wood - turn that material on or off",
		"/autotrinket all - turn every material on, or off if they are all already on")]
	public class AutoTrinketCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			GamePlayer player = client.Player;

			if (player == null)
				return;

			if (AutoTrinket.TryGetLockedMessage(player, out string lockedMessage))
			{
				DisplayMessage(client, lockedMessage);
				return;
			}

			EAutoTrinketFlag flags = AutoTrinket.GetFlags(player);

			if (args.Length < 2)
			{
				DisplayHelp(player, flags);
				return;
			}

			if (!TryParseFlag(args[1], out EAutoTrinketFlag flag))
			{
				DisplaySyntax(client);
				return;
			}

			// "all" turns everything on unless everything is already on, in which case it turns everything off.
			bool enable = flag is EAutoTrinketFlag.All ? flags != EAutoTrinketFlag.All : (flags & flag) == 0;

			if (enable)
				flags |= flag;
			else
				flags &= ~flag;

			AutoTrinket.SetFlags(player, flags);
			DisplayMessage(client, $"Auto-trinket for {args[1].ToLower()} is now {(enable ? "on" : "off")}.");
			DisplaySummary(player, flags);
		}

		/// <summary>
		/// The bare command. A player typing it has either never used the feature or wants to know why
		/// it did nothing, so say what it does, what each switch is currently set to, whether the craft
		/// behind that switch can actually make anything, and how to change it.
		/// </summary>
		private static void DisplayHelp(GamePlayer player, EAutoTrinketFlag flags)
		{
			Send(player, "Auto-trinket turns salvaged materials into trinkets.");
			Send(player, "Whenever you finish a salvaging it turns the materials in your backpack into trinkets. It never uses a recipe that would con above red, and never touches a locked stack or anything outside your backpack.");
			Send(player, "Materials you already had before salvaging are used too.");

			DescribeFlag(player, flags, EAutoTrinketFlag.Cloth, "cloth");
			DescribeFlag(player, flags, EAutoTrinketFlag.Leather, "leather");
			DescribeFlag(player, flags, EAutoTrinketFlag.Metal, "metal");
			DescribeFlag(player, flags, EAutoTrinketFlag.Wood, "wood");

			Send(player, "Use /autotrinket cloth, leather, metal or wood to turn one on or off, or /autotrinket all for every one at once.");
		}

		/// <summary>One switch, its state, and the craft that decides what it can make.</summary>
		private static void DescribeFlag(GamePlayer player, EAutoTrinketFlag flags, EAutoTrinketFlag flag, string name)
		{
			eCraftingSkill skill = AutoTrinket.GetSkill(flag);
			int skillValue = player.GetCraftingSkillValue(skill);
			string skillName = CraftingMgr.getSkillbyEnum(skill)?.Name ?? CraftingMgr.GetSkillFriendlyName(skill);

			string detail = skillValue < 0
				? $"you have no {skillName}, so nothing would be made"
				: $"{skillName} {skillValue}";

			Send(player, $"  {name}: {State(flags, flag)} ({detail})");
		}

		private static void DisplaySummary(GamePlayer player, EAutoTrinketFlag flags)
		{
			Send(player, $"Auto-trinket: cloth {State(flags, EAutoTrinketFlag.Cloth)}, leather {State(flags, EAutoTrinketFlag.Leather)}, metal {State(flags, EAutoTrinketFlag.Metal)}, wood {State(flags, EAutoTrinketFlag.Wood)}.");
		}

		private static void Send(GamePlayer player, string message)
		{
			player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private static string State(EAutoTrinketFlag flags, EAutoTrinketFlag flag)
		{
			return (flags & flag) != 0 ? "on" : "off";
		}

		private static bool TryParseFlag(string arg, out EAutoTrinketFlag flag)
		{
			switch (arg.ToLower())
			{
				case "all":
					flag = EAutoTrinketFlag.All;
					return true;
				case "cloth":
					flag = EAutoTrinketFlag.Cloth;
					return true;
				case "leather":
					flag = EAutoTrinketFlag.Leather;
					return true;
				case "metal":
					flag = EAutoTrinketFlag.Metal;
					return true;
				case "wood":
					flag = EAutoTrinketFlag.Wood;
					return true;
				default:
					flag = EAutoTrinketFlag.None;
					return false;
			}
		}
	}
}
