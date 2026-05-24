namespace DOL.GS.Commands.Structured
{
	public abstract class StructuredCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		protected abstract CommandSpec Command { get; }

		public void OnCommand(GameClient client, string[] args)
		{
			CommandDispatcher.Execute(Command, client, args, this);
		}

		public override void DisplaySyntax(GameClient client)
		{
			CommandHelpRenderer.Render(client, Command);
		}
	}
}
