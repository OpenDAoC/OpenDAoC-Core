using System;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS;

/// <summary>Loads XML Director contracts after the world is ready, in dependency order.</summary>
public static class DirectorStartupService
{
    private static readonly Logger Log = LoggerManager.Create(typeof(DirectorStartupService));

    [GameServerStartedEvent]
    public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
    {
        string npcDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "npc-director");
        string questDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "quest-director");

        if (!NpcDirectorRegistry.Initialize(npcDirectory))
        {
            Log.Error($"NPC Director startup load failed from '{npcDirectory}'. Quest Director was not loaded because quests may reference NPC Director definitions.");
            return;
        }

        NpcDirectorRegistry.SpawnScriptOwned(out string spawnMessage);
        Log.Info(spawnMessage);

        if (!QuestDirectorRegistry.Initialize(questDirectory, new QuestDirectorDatabaseReferenceValidator(), new QuestDirectorDatabaseItemSynchronizer()))
            Log.Error($"Quest Director startup load failed from '{questDirectory}'. {QuestDirectorRegistry.LastDiagnostic}");
        else
            QuestDirectorPersistenceService.Initialize();
    }
}
