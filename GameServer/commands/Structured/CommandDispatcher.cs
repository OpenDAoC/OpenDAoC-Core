using System;

namespace DOL.GS.Commands.Structured
{
	public static class CommandDispatcher
	{
		public static CommandNode Resolve(CommandSpec command, string[] args, out int nextArgIndex)
		{
			CommandNode node = command.Root;
			nextArgIndex = 1;

			while (nextArgIndex < args.Length && node.TryGetChild(args[nextArgIndex], out CommandNode child))
			{
				node = child;
				nextArgIndex++;
			}

			return node;
		}

		public static void Execute(CommandSpec command, GameClient client, string[] args, object owner = null)
		{
			if (client == null || !client.IsPlaying || command == null)
			{
				return;
			}

			CommandNode node = Resolve(command, args, out int argIndex);

			if (node.Handler == null || !ValidateArguments(client, command, node, args, argIndex))
			{
				CommandHelpRenderer.Render(client, command, node == command.Root ? null : node);
				return;
			}

			node.Handler(new CommandContext(client, args, node, owner));
		}

		private static bool ValidateArguments(GameClient client, CommandSpec command, CommandNode node, string[] args, int argIndex)
		{
			CommandArgument[] arguments = node.Arguments;
			int current = argIndex;

			for (int i = 0; i < arguments.Length; i++)
			{
				CommandArgument argument = arguments[i];
				if (argument.Kind == CommandArgumentKind.RemainingText)
				{
					return current < args.Length || argument.Optional;
				}

				if (current >= args.Length)
				{
					return argument.Optional && RemainingArgumentsOptional(arguments, i + 1);
				}

				if (!ValidateArgument(args[current], argument.Kind))
				{
					ChatUtil.SendSystemMessage(client, $"Invalid {argument.Name}: {args[current]}");
					return false;
				}

				current++;
			}

			return current == args.Length;
		}

		private static bool RemainingArgumentsOptional(CommandArgument[] arguments, int startIndex)
		{
			for (int i = startIndex; i < arguments.Length; i++)
			{
				if (!arguments[i].Optional)
				{
					return false;
				}
			}

			return true;
		}

		private static bool ValidateArgument(string value, CommandArgumentKind kind)
		{
			return kind switch
			{
				CommandArgumentKind.Int => int.TryParse(value, out _),
				CommandArgumentKind.UInt => uint.TryParse(value, out _),
				_ => true
			};
		}
	}
}
