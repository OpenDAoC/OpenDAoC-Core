namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&whobot",
		ePrivLevel.Player,
		"Shows which autobots are online",
		"/whobot all - list online autobots",
		"/whobot <name> - list autobots with names starting with <name>",
		"/whobot <guild name> - list autobots in guilds starting with <guild name>",
		"/whobot <class name> - list autobots of class <class>",
		"/whobot <zone name> - list autobots in zones starting with <zone name>",
		"/whobot <level> - list autobots of level <level>",
		"/whobot <level> <level> - list autobots in given level range",
		"/whobot bg - list autobots leading a public battlegroup",
		"/whobot nogroup - list ungrouped autobots",
		"/whobot hc - list hardcore autobots"
	)]
	public class WhoBotCommandHandler : WhoCommandHandler
	{
		protected override bool AutobotsOnly => true;
	}
}
