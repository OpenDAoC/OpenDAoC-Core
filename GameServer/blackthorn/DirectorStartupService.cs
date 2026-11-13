using System;
using System.Diagnostics;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;
using Blackthorn.GS.SpellDirector;
using DOL.Events;
using DOL.Logging;
using DOL.GS.ServerProperties;

namespace DOL.GS;

/// <summary>Loads XML Director contracts after the world is ready, in dependency order.</summary>
public static class DirectorStartupService
{
    private static readonly Logger Log = LoggerManager.Create(typeof(DirectorStartupService));

    [GameServerStartedEvent]
    public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
    {
        if (!Properties.DIRECTOR_ENABLED)
        {
            Log.Info("NPC, Spell, and Quest Directors are disabled by server property 'blackthorn:director_enabled'.");
            return;
        }

        string npcDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "npc-director");
        string questDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "quest-director");
        string spellDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "spell-director");
        Stopwatch stage = Stopwatch.StartNew();
        long spellMs, npcMs, spawnMs, questMs, persistenceMs = 0;

        if (!SpellDirectorRegistry.Initialize(spellDirectory))
        {
            Log.Error($"Spell Director startup load failed from '{spellDirectory}'. NPC and Quest Directors were not loaded because they may reference authored spells.");
            return;
        }
        spellMs = stage.ElapsedMilliseconds; stage.Restart();

        if (!NpcDirectorRegistry.Initialize(npcDirectory))
        {
            Log.Error($"NPC Director startup load failed from '{npcDirectory}'. Quest Director was not loaded because quests may reference NPC Director definitions.");
            return;
        }
        npcMs = stage.ElapsedMilliseconds; stage.Restart();

        NpcDirectorRegistry.SpawnScriptOwned(out string spawnMessage);
        Log.Info(spawnMessage);
        DirectorObjectRegistry.Initialize(System.IO.Path.Combine(AppContext.BaseDirectory, "object-director"), out _);
        spawnMs = stage.ElapsedMilliseconds; stage.Restart();

        bool questsLoaded = QuestDirectorRegistry.Initialize(questDirectory, new QuestDirectorDatabaseReferenceValidator(), new QuestDirectorDatabaseItemSynchronizer());
        questMs = stage.ElapsedMilliseconds; stage.Restart();
        if (!questsLoaded)
            Log.Error($"Quest Director startup load failed from '{questDirectory}'. {QuestDirectorRegistry.LastDiagnostic}");
        else
        {
            QuestDirectorPersistenceService.Initialize();
            persistenceMs = stage.ElapsedMilliseconds;
        }

        Log.Info($"Director startup timings: spells {spellMs}ms, NPC definitions {npcMs}ms, NPC spawns {spawnMs}ms, quest definitions {questMs}ms, quest persistence {persistenceMs}ms.");
    }
}
