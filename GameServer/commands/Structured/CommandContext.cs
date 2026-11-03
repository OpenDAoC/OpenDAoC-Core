namespace DOL.GS.Commands.Structured
{
	public sealed class CommandContext
	{
		internal CommandContext(GameClient client, string[] rawArgs, CommandNode node, object owner)
		{
			Client = client;
			RawArgs = rawArgs;
			Node = node;
			Owner = owner;
		}

		public GameClient Client { get; }
		public GamePlayer Player => Client.Player;
		public string[] RawArgs { get; }
		public CommandNode Node { get; }
		public object Owner { get; }
	}
}
