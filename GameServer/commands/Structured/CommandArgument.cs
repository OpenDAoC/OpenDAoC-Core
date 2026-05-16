using System;

namespace DOL.GS.Commands.Structured
{
	public enum CommandArgumentKind
	{
		String,
		Int,
		UInt,
		RemainingText
	}

	public sealed class CommandArgument
	{
		public CommandArgument(string name, CommandArgumentKind kind, bool optional)
		{
			Name = name ?? throw new ArgumentNullException(nameof(name));
			Kind = kind;
			Optional = optional;
		}

		public string Name { get; }
		public CommandArgumentKind Kind { get; }
		public bool Optional { get; }
	}
}
