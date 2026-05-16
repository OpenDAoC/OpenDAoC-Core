using System;

namespace DOL.GS.Commands.Structured
{
	public sealed class CommandSpec
	{
		public CommandSpec(string name, ePrivLevel privLevel, string description, CommandNode root)
		{
			Name = name ?? throw new ArgumentNullException(nameof(name));
			PrivLevel = privLevel;
			Description = description;
			Root = root ?? throw new ArgumentNullException(nameof(root));
		}

		public string Name { get; }
		public ePrivLevel PrivLevel { get; }
		public string Description { get; }
		public CommandNode Root { get; }
	}
}
