using System;
using DOL.Events;
using DOL.GS;

// Temporary game-live pause. To restore, remove the startup script and service
// drop-in and re-enable the four definitions listed below before a normal restart.
// albion_hold_the_camp, hibernia_hold_the_camp, midgard_hold_the_camp,
// midgard_nisses_lair_clear
public static class TimeTrialsDisabled
{
    [ScriptLoadedEvent]
    public static void SuppressSpawns(DOLEvent e, object sender, EventArgs args)
    {
        GameEventMgr.RemoveHandler(GameServerEvent.Started, TimeTrialGuideNPC.SpawnGuides);
        GameEventMgr.RemoveHandler(GameServerEvent.Started, TimeTrialPortal.SpawnPortals);
        Console.WriteLine("TimeTrialsPause: startup guide and portal spawns suppressed.");
    }
}
