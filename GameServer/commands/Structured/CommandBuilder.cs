using System;
using System.Collections.Generic;

namespace DOL.GS.Commands.Structured
{
	public sealed class CommandBuilder
	{
		private readonly string _name;
		private readonly List<string> _aliases = new();
		private readonly List<CommandArgument> _arguments = new();
		private readonly List<CommandNode> _children = new();
		private string _description;
		private string _syntax;
		private Action<CommandContext> _handler;

		public CommandBuilder(string name)
		{
			_name = name ?? throw new ArgumentNullException(nameof(name));
		}

		public CommandBuilder Alias(params string[] aliases)
		{
			if (aliases != null)
			{
				_aliases.AddRange(aliases);
			}

			return this;
		}

		public CommandBuilder Description(string description)
		{
			_description = description;
			return this;
		}

		public CommandBuilder Syntax(string syntax)
		{
			_syntax = syntax;
			return this;
		}

		public CommandBuilder Arg(string name)
		{
			_arguments.Add(new CommandArgument(name, CommandArgumentKind.String, false));
			return this;
		}

		public CommandBuilder IntArg(string name)
		{
			_arguments.Add(new CommandArgument(name, CommandArgumentKind.Int, false));
			return this;
		}

		public CommandBuilder UIntArg(string name)
		{
			_arguments.Add(new CommandArgument(name, CommandArgumentKind.UInt, false));
			return this;
		}

		public CommandBuilder OptionalArg(string name, CommandArgumentKind kind = CommandArgumentKind.String)
		{
			_arguments.Add(new CommandArgument(name, kind, true));
			return this;
		}

		public CommandBuilder RemainingText(string name)
		{
			_arguments.Add(new CommandArgument(name, CommandArgumentKind.RemainingText, false));
			return this;
		}

		public CommandBuilder Handler(Action<CommandContext> handler)
		{
			_handler = handler;
			return this;
		}

		public CommandBuilder Subcommand(string name, Action<CommandBuilder> configure)
		{
			CommandBuilder child = new(name);
			configure(child);
			_children.Add(child.BuildNode());
			return this;
		}

		internal CommandNode BuildNode()
		{
			return new CommandNode(
				_name,
				_aliases.ToArray(),
				_description,
				_syntax,
				_arguments.ToArray(),
				_children.ToArray(),
				_handler);
		}

		public static CommandSpec Command(string name, ePrivLevel privLevel, string description, Action<CommandBuilder> configure)
		{
			CommandBuilder root = new(name);
			root.Description(description);
			configure(root);
			return new CommandSpec(name, privLevel, description, root.BuildNode());
		}
	}
}
