using System;
using System.Collections.Generic;
using System.Threading;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.Movement;
using DOL.Database;

namespace DOL.GS.GameEvents
{
    public class RelicGuardManager
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly Lock _lock = new();
        private static int _albAddedGuardsCount = 0;
        private static int _midAddedGuardsCount = 0;
        private static int _hibAddedGuardsCount = 0;
        private static bool _firstRun = true;
        private static Dictionary<eRealm, List<GuardPair>> _guards = new()
        {
            { eRealm.Albion, new() },
            { eRealm.Midgard, new() },
            { eRealm.Hibernia, new() }
        };

        [GameServerStartedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs arguments)
        {
            CreateGuards();
            Init();
            GameEventMgr.AddHandler(KeepEvent.KeepTaken, new DOLEventHandler(Notify));
            GameEventMgr.AddHandler(RelicPadEvent.RelicMounted, new DOLEventHandler(NotifyRelic));
            GameEventMgr.AddHandler(RelicPadEvent.RelicStolen, new DOLEventHandler(NotifyRelic));
            log.Info("Relic Guards System initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnload(DOLEvent e, object sender, EventArgs args)
        {
            foreach (List<GuardPair> realmGuards in _guards.Values)
            {
                foreach (GuardPair guardPair in realmGuards)
                {
                    guardPair.Guard1?.Delete();
                    guardPair.Guard2?.Delete();

                    foreach (GameKeepGuard squadGuard in guardPair.Squad1)
                        squadGuard?.Delete();

                    foreach (GameKeepGuard squadGuard in guardPair.Squad2)
                        squadGuard?.Delete();
                }
            }
        }

        private static void CreateGuards()
        {
            log.Info("Creating Relic Guards...");
            AddGuard(eRealm.Albion,   "Renaris Knight",     "Chevalier.de.Caer.Renaris",    239,   56,  (601963, 427836, 4528, 2012), null);
            AddGuard(eRealm.Albion,   "Hurbury Knight",     "Chevalier.de.Caer.Hurbury",    239,   55,  null, (507160, 310067, 6832, 3531));
            AddGuard(eRealm.Albion,   "Berkstaed Knight",  "Chevalier.de.Caer.Berkstead", 239,   51,  (601960, 428186, 4532, 2012), (507101, 309410, 6832, 3505));
            AddGuard(eRealm.Albion,   "Sursbrooke Knight",  "Chevalier.de.Caer.Sursbrooke", 239,   54,  (601527, 428233, 4528, 2062), (506881, 309722, 6832, 3505));
            AddGuard(eRealm.Albion,   "Boldiam Knight",     "Chevalier.de.Caer.Boldiam",    239,   53,  (601523, 427823, 4528, 2029), (507318, 309152, 6832, 3575));
            AddGuard(eRealm.Albion,   "Erasleigh Knight",   "Chevalier.de.Caer.Erasleigh",  239,   52,  (601096, 428255, 4528, 2035), (506644, 310034, 6832, 3475));
            AddGuard(eRealm.Albion,   "Benowyc Knight",     "Chevalier.de.Caer.Benowyc",    239,   50,  (601069, 427848, 4528, 2029), (507418, 309765, 6832, 3551));
            AddGuard(eRealm.Midgard,  "Fensalir Jarl",      "Jarl.de.Fensalir.Faste",       240, 80,  null,(770822, 628226, 5904, 328)); 
            AddGuard(eRealm.Midgard,  "Arvakr Jarl",        "Jarl.de.Arvakr.Faste",         240, 81,  (677557, 712557, 6496, 4093), null);//
            AddGuard(eRealm.Midgard,  "Glenlock Jarl",      "Jarl.de.Glenlock.Faste",       240, 79,  (677208, 712601, 6496, 3977), (770494, 628152, 5904, 283));//
            AddGuard(eRealm.Midgard,  "Blendrake Jarl",     "Jarl.de.Blendrake.Faste",      240, 78,  (677948, 712563, 6496, 12), (771191, 628440, 5904, 160));//
            AddGuard(eRealm.Midgard,  "Hlidskialf Jarl",    "Jarl.de.Hlidskialf.Faste",     240, 77,  (677563, 712859, 6496, 40), (770379, 628391, 5904, 248));//
            AddGuard(eRealm.Midgard,  "Nottmoor Jarl",      "Jarl.de.Nottmoor.Faste",       240, 76,  (677913, 712814, 6496, 3946), (770709, 628506, 5904, 230));//
            AddGuard(eRealm.Midgard,  "Bledmeer Jarl",      "Jarl.de.Bledmeer.Faste",       240, 75,  (677206, 712824, 6496, 49), (771045, 628683, 5904, 227));
            AddGuard(eRealm.Hibernia, "Ailinne Sentinel",   "Sentinelle.de.Dun.Ailinne",    241, 113, (347468, 370300, 3587, 1809), null);
            AddGuard(eRealm.Hibernia, "Scathaig Sentinel",  "Sentinelle.de.Dun.Scathaig",   241, 112, null, (401452, 463081, 1749, 2170));
            AddGuard(eRealm.Hibernia, "nGed Sentinel",      "Sentinelle.de.Dun.nGed",       241, 110, (347759, 370186, 3586, 1817), (401113, 462986, 1744, 2238));
            AddGuard(eRealm.Hibernia, "Bolg Sentinel",      "Sentinelle.de.Dun.Bolg",       241, 109, (348034, 370087, 3584, 1829), (401792, 463128, 1751, 2180));
            AddGuard(eRealm.Hibernia, "Behnn Sentinel",     "Sentinelle.de.Dun.Behnn",      241, 104, (348128, 370305, 3584, 1779), (401851, 462904, 1745, 2182));
            AddGuard(eRealm.Hibernia, "Crimthain Sentinel", "Sentinelle.de.Dun.Crimthain",  241, 101, (347566, 370545, 3586, 1765), (401538, 462818, 1739, 2278));
            AddGuard(eRealm.Hibernia, "Crauchon Sentinel",  "Sentinelle.de.Dun.Crauchon",   241, 100, (347855, 370431, 3574, 1820), (401187, 462709, 1735, 2237)); 
            log.Info($"Created {_guards[eRealm.Albion].Count} Albion guards, {_guards[eRealm.Midgard].Count} Midgard guards, {_guards[eRealm.Hibernia].Count} Hibernia guards");
        }

        private static void AddGuard(eRealm realm, string name, string translationId, ushort regionId, int keepId, (int x, int y, int z, ushort heading)? position1, (int x, int y, int z, ushort heading)? position2)
        {
            // Get the keep reference directly using the keepId we already have
            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepId);

            GuardFighterRK guard1 = position1.HasValue ? CreateGuard(position1.Value, keep) : null;
            GuardFighterRK guard2 = position2.HasValue ? CreateGuard(position2.Value, keep) : null;
            _guards[realm].Add(new(keepId, guard1, guard2, name));

            GuardFighterRK CreateGuard(in (int x, int y, int z, ushort heading) position, AbstractGameKeep keep)
            {
                GuardFighterRK guard = new()
                {
                    X = position.x,
                    Y = position.y,
                    Z = position.z,
                    Heading = position.heading,
                    CurrentRegionID = regionId
                };

                // Assign the guard to this keep directly
                if (keep != null)
                {
                    guard.Component = new()
                    {
                        Keep = keep
                    };
                }
                else
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"Keep ID {keepId} not found for {name}");
                }

                // Refresh template sets up stats, model, level, etc. but will overwrite name
                GuardTemplateMgr.RefreshTemplate(guard);

                // Explicitly ensure realm is set from the keep (should be set by RefreshTemplate, but being explicit)
                if (keep != null)
                {
                    guard.Realm = keep.Realm;
                }

                // Set custom name and translation after template refresh to preserve them
                guard.Name = name;
                guard.TranslationId = translationId;

                // Ensure relic guard has proper realm and aggression
                if (log.IsDebugEnabled)
                    log.Debug($"Created relic guard: {name} (Level: {guard.Level}, Model: {guard.Model}, Realm: {guard.Realm}, Keep: {keep?.Name}, KeepRealm: {keep?.Realm})");

                return guard;
            }
        }

        private static void CreateSquadGuards(GuardFighterRK relicGuard, AbstractGameKeep keep, List<GameKeepGuard> squad)
        {
            if (relicGuard == null || keep == null)
                return;

            // Clear existing squad
            foreach (GameKeepGuard squadGuard in squad)
                squadGuard?.Delete();
            squad.Clear();

            // Create 6 guards in a circular formation around the relic guard
            const int squadSize = 6;
            const int radius = 100; // Distance from relic guard
            double angleStep = (2 * Math.PI) / squadSize;

            // Mix of guard types: 3 fighters, 2 archers, 1 caster
            Type[] guardTypes = new Type[]
            {
                typeof(GuardFighter),  // 0
                typeof(GuardFighter),  // 60
                typeof(GuardArcher),   // 120
                typeof(GuardFighter),  // 180
                typeof(GuardArcher),   // 240
                typeof(GuardCaster)    // 300
            };

            for (int i = 0; i < squadSize; i++)
            {
                double angle = i * angleStep;
                int offsetX = (int)(radius * Math.Cos(angle));
                int offsetY = (int)(radius * Math.Sin(angle));

                // Calculate position around relic guard
                int guardX = relicGuard.X + offsetX;
                int guardY = relicGuard.Y + offsetY;
                int guardZ = relicGuard.Z;
                ushort guardHeading = (ushort)((angle * 180 / Math.PI + 180) % 360 * 4096 / 360); // Face outward

                // Create guard of appropriate type
                GameKeepGuard squadGuard = (GameKeepGuard)Activator.CreateInstance(guardTypes[i]);
                squadGuard.X = guardX;
                squadGuard.Y = guardY;
                squadGuard.Z = guardZ;
                squadGuard.Heading = guardHeading;
                squadGuard.CurrentRegionID = relicGuard.CurrentRegionID;
                squadGuard.Component = relicGuard.Component;

                // Force position update to get areas
                squadGuard.movementComponent.ForceUpdatePosition();

                // Refresh template to set stats, model, etc.
                GuardTemplateMgr.RefreshTemplate(squadGuard);

                // Explicitly ensure realm is set from the keep (should be set by RefreshTemplate, but being explicit)
                if (keep != null)
                {
                    squadGuard.Realm = keep.Realm;
                }

                // Replace the brain with a RelicSquadGuardBrain that knows how to follow the leader
                DOL.AI.Brain.RelicSquadGuardBrain squadBrain = new DOL.AI.Brain.RelicSquadGuardBrain(relicGuard, offsetX, offsetY);
                squadGuard.SetOwnBrain(squadBrain);
                squadBrain.Body = squadGuard;

                // Set aggressive behavior with large aggro radius to match relic guard
                squadBrain.SetAggression(99, 2000);

                // Inherit movement speed from the relic knight leader
                squadGuard.MaxSpeedBase = relicGuard.MaxSpeedBase;

                squad.Add(squadGuard);

                if (log.IsDebugEnabled)
                    log.Debug($"Created squad guard {i + 1}/{squadSize} for {relicGuard.Name}: {squadGuard.GetType().Name} (Realm: {squadGuard.Realm}, Speed: {squadGuard.MaxSpeedBase}) at offset ({offsetX}, {offsetY})");
            }
        }

        public static void Init()
        {
            log.Info("Initializing Relic Guard spawning...");
            int albRelicCount = 0;
            int midRelicCount = 0;
            int hibRelicCount = 0;
            int albGuardPercentRelic = 100;
            int midGuardPercentRelic = 100;
            int hibGuardPercentRelic = 100;
            int albMaxGuards = 12;
            int midMaxGuards = 12;
            int hibMaxGuards = 12;

            lock (_lock)
            {
                try
                {
                    foreach (GameRelic relic in RelicMgr.getNFRelics())
                    {
                        switch (relic.Realm)
                        {
                            case eRealm.Albion:
                                albRelicCount++;
                                break;
                            case eRealm.Midgard:
                                midRelicCount++;
                                break;
                            case eRealm.Hibernia:
                                hibRelicCount++;
                                break;
                        }
                    }

                    log.Info($"Relic counts - Albion: {albRelicCount}, Midgard: {midRelicCount}, Hibernia: {hibRelicCount}");

                    if (albRelicCount > 2)
                    {
                        for (int i = 2; i < albRelicCount; i++)
                            albGuardPercentRelic -= 25;
                    }

                    if (midRelicCount > 2)
                    {
                        for (int i = 2; i < midRelicCount; i++)
                            midGuardPercentRelic -= 25;
                    }

                    if (hibRelicCount > 2)
                    {
                        for (int i = 2; i < hibRelicCount; i++)
                            hibGuardPercentRelic -= 25;
                    }

                    log.Info($"Guard percentages - Albion: {albGuardPercentRelic}%, Midgard: {midGuardPercentRelic}%, Hibernia: {hibGuardPercentRelic}%");

                    albMaxGuards = albMaxGuards * albGuardPercentRelic / 100;
                    midMaxGuards = midMaxGuards * midGuardPercentRelic / 100;
                    hibMaxGuards = hibMaxGuards * hibGuardPercentRelic / 100;

                    log.Info($"Max guards allowed - Albion: {albMaxGuards}, Midgard: {midMaxGuards}, Hibernia: {hibMaxGuards}");
                }
                catch (Exception e)
                {
                    if (log.IsErrorEnabled)
                        log.Error(e);
                }
            }

            foreach (GuardPair guardPair in _guards[eRealm.Albion])
                HandleGuardPair(guardPair, ref _albAddedGuardsCount, albMaxGuards);

            foreach (GuardPair guardPair in _guards[eRealm.Midgard])
                HandleGuardPair(guardPair, ref _midAddedGuardsCount, midMaxGuards);

            foreach (GuardPair guardPair in _guards[eRealm.Hibernia])
                HandleGuardPair(guardPair, ref _hibAddedGuardsCount, hibMaxGuards);

            log.Info($"Relic Guard spawn complete - Albion: {_albAddedGuardsCount}/{albMaxGuards}, Midgard: {_midAddedGuardsCount}/{midMaxGuards}, Hibernia: {_hibAddedGuardsCount}/{hibMaxGuards}");

            _firstRun = false;

            static void HandleGuardPair(GuardPair guardPair, ref int addedGuardsCount, int maxGuards)
            {
                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(guardPair.KeepId);

                if (keep == null)
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"Keep ID {guardPair.KeepId} not found for {guardPair.Name}");
                    return;
                }

                GuardFighterRK guard1 = guardPair.Guard1;
                GuardFighterRK guard2 = guardPair.Guard2;
                string guardName = guardPair.Name;

                if (log.IsDebugEnabled)
                    log.Debug($"Processing {guardName} for Keep: {keep.Name} (ID: {keep.KeepID}) | Keep Realm: {keep.Realm}, Original Realm: {keep.OriginalRealm}");

                if (keep.Realm == keep.OriginalRealm)
                {
                    if (IsGuardNotInWorld(guard1) && IsGuardNotInWorld(guard2))
                    {
                        AddGuardToWorld(guard1, guardPair.Squad1, ref addedGuardsCount, maxGuards, $"{guardName}(1)", keep);
                        AddGuardToWorld(guard2, guardPair.Squad2, ref addedGuardsCount, maxGuards, $"{guardName}(2)", keep);
                    }
                    else
                    {
                        ManageGuardInWorld(guard1, guardPair.Squad1, ref addedGuardsCount, maxGuards, $"{guardName}(1)", keep);
                        ManageGuardInWorld(guard2, guardPair.Squad2, ref addedGuardsCount, maxGuards, $"{guardName}(2)", keep);
                    }
                }
                else
                {
                    if (log.IsDebugEnabled)
                        log.Debug($"{guardName}: Keep {keep.Name} is captured (Realm: {keep.Realm}, Original: {keep.OriginalRealm}) - guards will not spawn");

                    if (!_firstRun)
                    {
                        RemoveGuardFromWorld(guard1, guardPair.Squad1, ref addedGuardsCount, $"{guardName}(1)");
                        RemoveGuardFromWorld(guard2, guardPair.Squad2, ref addedGuardsCount, $"{guardName}(2)");
                    }
                }

                bool IsGuardNotInWorld(GuardFighterRK guard) => guard != null && guard.ObjectState is not GameObject.eObjectState.Active;

                void AddGuardToWorld(GuardFighterRK guard, List<GameKeepGuard> squad, ref int count, int max, string name, AbstractGameKeep keep)
                {
                    if (guard != null && count < max)
                    {
                        // Add relic guard to world FIRST so it has valid X/Y/Z coordinates
                        guard.AddToWorld();
                        count++;

                        // Create and assign patrol path for the relic knight
                        PathPoint patrolPath = CreateSquarePatrolPath(keep, 2500, (short)guard.MaxSpeed);
                        if (patrolPath != null)
                        {
                            guard.CurrentWaypoint = patrolPath;
                            guard.MoveOnPath((short)guard.MaxSpeed);

                            if (log.IsInfoEnabled)
                                log.Info($"{name} assigned patrol path around {keep.Name}");
                        }

                        // Create squad guards if they don't exist (now that relic guard has valid position)
                        if (squad.Count == 0)
                            CreateSquadGuards(guard, keep, squad);

                        // Add squad guards to world
                        foreach (GameKeepGuard squadGuard in squad)
                        {
                            if (squadGuard.ObjectState is not GameObject.eObjectState.Active)
                                squadGuard.AddToWorld();
                        }

                        if (log.IsInfoEnabled)
                            log.Info($"{name} added with {squad.Count} squad guards");
                    }
                }

                void ManageGuardInWorld(GuardFighterRK guard, List<GameKeepGuard> squad, ref int count, int max, string name, AbstractGameKeep keep)
                {
                    if (guard == null)
                        return;

                    if (count > max)
                    {
                        if ((guard.IsAlive && guard.ObjectState is GameObject.eObjectState.Active) || guard.IsRespawning)
                        {
                            if (guard.IsRespawning)
                                guard.StopRespawn();
                            else
                                guard.Delete();

                            // Remove squad guards
                            foreach (GameKeepGuard squadGuard in squad)
                            {
                                if (squadGuard.IsRespawning)
                                    squadGuard.StopRespawn();
                                else if (squadGuard.ObjectState is GameObject.eObjectState.Active)
                                    squadGuard.Delete();
                            }

                            count--;

                            if (log.IsInfoEnabled)
                                log.Info($"{name} removed with squad");
                        }
                    }
                    else if (count < max)
                    {
                        if (!guard.IsRespawning && guard.ObjectState is not GameObject.eObjectState.Active)
                        {
                            // Save custom name before refreshing
                            string customName = guard.Name;
                            string customTranslationId = guard.TranslationId;

                            // Refresh template to update realm/model/stats based on current keep owner
                            GuardTemplateMgr.RefreshTemplate(guard);

                            // Restore custom name after template refresh
                            guard.Name = customName;
                            guard.TranslationId = customTranslationId;

                            // Add relic guard to world FIRST so it has valid X/Y/Z coordinates
                            guard.AddToWorld();
                            count++;

                            // Create and assign patrol path for the relic knight
                            PathPoint patrolPath = CreateSquarePatrolPath(keep, 2500, (short)guard.MaxSpeed);
                            if (patrolPath != null)
                            {
                                guard.CurrentWaypoint = patrolPath;
                                guard.MoveOnPath((short)guard.MaxSpeed);

                                if (log.IsInfoEnabled)
                                    log.Info($"{name} assigned patrol path around {keep.Name}");
                            }

                            // Create squad guards if they don't exist (now that relic guard has valid position)
                            if (squad.Count == 0)
                                CreateSquadGuards(guard, keep, squad);

                            // Add squad guards to world
                            foreach (GameKeepGuard squadGuard in squad)
                            {
                                if (squadGuard.ObjectState is not GameObject.eObjectState.Active)
                                    squadGuard.AddToWorld();
                            }

                            if (log.IsInfoEnabled)
                                log.Info($"{name} added with {squad.Count} squad guards");
                        }
                    }
                }

                void RemoveGuardFromWorld(GuardFighterRK guard, List<GameKeepGuard> squad, ref int count, string name)
                {
                    if (guard != null && ((guard.IsAlive && guard.ObjectState is GameObject.eObjectState.Active) || guard.IsRespawning))
                    {
                        if (guard.IsRespawning)
                            guard.StopRespawn();
                        else
                            guard.Delete();

                        // Remove squad guards
                        foreach (GameKeepGuard squadGuard in squad)
                        {
                            if (squadGuard.IsRespawning)
                                squadGuard.StopRespawn();
                            else if (squadGuard.ObjectState is GameObject.eObjectState.Active)
                                squadGuard.Delete();
                        }

                        count--;
                        if (log.IsInfoEnabled)
                            log.Info($"{name} removed with squad");
                    }
                }
            }
        }

        public static void NotifyRelic(DOLEvent e, object sender, EventArgs args)
        {
            if (e != RelicPadEvent.RelicStolen && e != RelicPadEvent.RelicMounted)
                return;

            Init();
        }

        public static void Notify(DOLEvent e, object sender, EventArgs args)
        {
            if (e != KeepEvent.KeepTaken)
                return;

            KeepEventArgs keepEvent = args as KeepEventArgs;

            if (keepEvent.Keep.CurrentZone.IsOF == false)
                return;

            Init();
        }

        /// <summary>
        /// Creates a square patrol path around a keep
        /// </summary>
        /// <param name="keep">The keep to patrol around</param>
        /// <param name="patrolDistance">Distance from keep center to patrol path midpoints (default 2500)</param>
        /// <param name="speed">Movement speed for the patrol</param>
        /// <returns>PathPoint representing the start of the patrol path</returns>
        private static PathPoint CreateSquarePatrolPath(AbstractGameKeep keep, int patrolDistance = 2500, short speed = 375)
        {
            if (keep == null)
                return null;

            int keepX = keep.X;
            int keepY = keep.Y;
            int keepZ = keep.Z;

            // Create 4 corner points for a square patrol around the keep
            // Starting from NE and going clockwise: NE -> SE -> SW -> NW -> back to NE
            PathPoint northEast = new PathPoint(keepX + patrolDistance, keepY + patrolDistance, keepZ, speed, EPathType.Loop);
            PathPoint southEast = new PathPoint(keepX + patrolDistance, keepY - patrolDistance, keepZ, speed, EPathType.Loop);
            PathPoint southWest = new PathPoint(keepX - patrolDistance, keepY - patrolDistance, keepZ, speed, EPathType.Loop);
            PathPoint northWest = new PathPoint(keepX - patrolDistance, keepY + patrolDistance, keepZ, speed, EPathType.Loop);

            // Link them in a loop: NE -> SE -> SW -> NW -> NE
            northEast.Next = southEast;
            southEast.Prev = northEast;

            southEast.Next = southWest;
            southWest.Prev = southEast;

            southWest.Next = northWest;
            northWest.Prev = southWest;

            northWest.Next = northEast;
            northEast.Prev = northWest;

            if (log.IsDebugEnabled)
                log.Debug($"Created square patrol path for keep {keep.Name} at ({keepX}, {keepY}) with {patrolDistance} unit distance");

            return northEast; // Return starting point
        }

        private class GuardPair
        {
            public int KeepId { get; }
            public GuardFighterRK Guard1 { get; }
            public GuardFighterRK Guard2 { get; }
            public List<GameKeepGuard> Squad1 { get; }
            public List<GameKeepGuard> Squad2 { get; }
            public string Name { get; }

            public GuardPair(int keepId, GuardFighterRK guard1, GuardFighterRK guard2, string name)
            {
                KeepId = keepId;
                Guard1 = guard1;
                Guard2 = guard2;
                Squad1 = new List<GameKeepGuard>();
                Squad2 = new List<GameKeepGuard>();
                Name = name;
            }
        }
    }
}