using DOL.GS.Services;

namespace DOL.GS.Commands;

[CmdAttribute("&economyguard", ePrivLevel.Admin, "Inspect exploit monitoring or test staff/Discord delivery.",
    "/economyguard status", "/economyguard test")]
public sealed class EconomyGuardCommand : AbstractCommandHandler, ICommandHandler
{
    public void OnCommand(GameClient client, string[] args)
    {
        if (args.Length == 2 && args[1].Equals("test", System.StringComparison.OrdinalIgnoreCase))
            DisplayMessage(client, EconomyGuardService.TestAlert(client.Player)
                ? "Test alert submitted. Check staff chat, local audit logs, and the configured Discord channel."
                : "Economy monitoring is disabled; enable it and restart before testing.");
        else
            DisplayMessage(client, EconomyGuardService.Status);
    }
}
