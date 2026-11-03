using System;
using System.Collections.Generic;

namespace DOL.GS.Commands.Structured
{
	public sealed class CommandNode
	{
		private readonly Dictionary<string, CommandNode> _children;

		internal CommandNode(
			string name,
			string[] aliases,
			string description,
			string syntax,
			CommandArgument[] arguments,
			CommandNode[] children,
			Action<CommandContext> handler)
		{
			Name = name ?? throw new ArgumentNullException(nameof(name));
			Aliases = aliases ?? Array.Empty<string>();
			Description = description;
			Syntax = syntax;
			Arguments = arguments ?? Array.Empty<CommandArgument>();
			Children = children ?? Array.Empty<CommandNode>();
			Handler = handler;

			_children = new Dictionary<string, CommandNode>(StringComparer.OrdinalIgnoreCase);
			foreach (CommandNode child in Children)
			{
				_children[child.Name] = child;
				foreach (string alias in child.Aliases)
				{
					_children[alias] = child;
				}
			}
		}

		public string Name { get; }
		public string[] Aliases { get; }
		public string Description { get; }
		public string Syntax { get; }
		public CommandArgument[] Arguments { get; }
		public CommandNode[] Children { get; }
		public Action<CommandContext> Handler { get; }

		public bool TryGetChild(string name, out CommandNode child)
		{
			return _children.TryGetValue(name, out child);
		}
	}
}
