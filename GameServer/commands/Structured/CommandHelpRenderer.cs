using System.Text;

namespace DOL.GS.Commands.Structured
{
	public static class CommandHelpRenderer
	{
		public static void Render(GameClient client, CommandSpec command, CommandNode focus = null)
		{
			if (client == null || !client.IsPlaying || command == null)
			{
				return;
			}

			CommandNode node = focus ?? command.Root;
			if (!string.IsNullOrEmpty(command.Description))
			{
				ChatUtil.SendCommMessage(client, command.Description, null);
			}

			if (!string.IsNullOrEmpty(node.Syntax))
			{
				ChatUtil.SendSyntaxMessage(client, node.Syntax);
			}

			foreach (CommandNode child in node.Children)
			{
				string syntax = string.IsNullOrEmpty(child.Syntax) ? BuildSyntax(command.Name, child) : child.Syntax;
				ChatUtil.SendSyntaxMessage(client, syntax);

				if (!string.IsNullOrEmpty(child.Description))
				{
					ChatUtil.SendCommMessage(client, child.Description, null);
				}
			}
		}

		private static string BuildSyntax(string commandName, CommandNode node)
		{
			StringBuilder builder = new();
			builder.Append(commandName);
			builder.Append(' ');
			builder.Append(node.Name);

			foreach (CommandArgument argument in node.Arguments)
			{
				builder.Append(' ');
				builder.Append(argument.Optional ? '[' : '<');
				builder.Append(argument.Name);
				builder.Append(argument.Optional ? ']' : '>');
			}

			return builder.ToString();
		}
	}
}
