using System;
using System.Collections.Generic;
using System.Threading;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.Movement;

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
        private static bool _initInProgress;
        private static Dictionary<eRealm, List<GuardPair>> _guards = new()
        {
            { eRealm.Albion, new() },
            { eRealm.Midgard, new() },
            { eRealm.Hibernia, new() }
        };
        private static readonly DOLEventHandler KeepTakenHandler = Notify;
        private static readonly DOLEventHandler RelicMountedHandler = NotifyRelic;
        private static readonly DOLEventHandler RelicStolenHandler = NotifyRelic;
        private static readonly Type[] SquadGuardTypes =
        {
            typeof(GuardFighter),
            typeof(GuardFighter),
            typeof(GuardArcher),
            typeof(GuardFighter),
            typeof(GuardArcher),
            typeof(GuardCaster),
        };

        [GameServerStartedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs arguments)
        {
            ClearGuards();
            CreateGuards();
            Init();
            GameEventMgr.AddHandlerUnique(KeepEvent.KeepTaken, KeepTakenHandler);
            GameEventMgr.AddHandlerUnique(RelicPadEvent.RelicMounted, RelicMountedHandler);
            GameEventMgr.AddHandlerUnique(RelicPadEvent.RelicStolen, RelicStolenHandler);
            log.Info("Relic Guards System initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnload(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.RemoveHandler(KeepEvent.KeepTaken, KeepTakenHandler);
            GameEventMgr.RemoveHandler(RelicPadEvent.RelicMounted, RelicMountedHandler);
            GameEventMgr.RemoveHandler(RelicPadEvent.RelicStolen, RelicStolenHandler);
            ClearGuards();
        }

        private static void ClearGuards()
        {
            lock (_lock)
            {
                foreach (List<GuardPair> realmGuards in _guards.Values)
                {
                    foreach (GuardPair guardPair in realmGuards)
                    {
                        DeleteGuard(guardPair.Guard1);
                        DeleteGuard(guardPair.Guard2);

                        foreach (GameKeepGuard squadGuard in guardPair.Squad1)
                            DeleteGuard(squadGuard);

                        foreach (GameKeepGuard squadGuard in guardPair.Squad2)
                            DeleteGuard(squadGuard);
                    }

                    realmGuards.Clear();
                }

                _albAddedGuardsCount = 0;
                _midAddedGuardsCount = 0;
                _hibAddedGuardsCount = 0;
                _firstRun = true;
                _initInProgress = false;
            }

            static void DeleteGuard(GameKeepGuard guard)
            {
                if (guard == null)
                    return;

                if (guard.IsRespawning)
                    guard.StopRespawn();

                if (guard.ObjectState is GameObject.eObjectState.Active)
                    guard.Delete();
            }
        }

        private static void CreateGuards()
        {
            log.Info("Creating Relic Guards...");
            // pathId1 = near first relic keep (Excal/Gralla/Lamf), pathId2 = near second relic keep (Myrd/Mjol/Dagda)
            AddGuard(eRealm.Albion, "Renaris Knight", "Chevalier.de.Caer.Renaris", 239, AbstractGameKeep.eKeepType.Ailinne_Fensalir_Renaris, (601210, 428824, 4536, 2012), null, "RKExcalRen", null);
            AddGuard(eRealm.Albion, "Hurbury Knight", "Chevalier.de.Caer.Hurbury", 239, AbstractGameKeep.eKeepType.Scathaig_Arvakr_Hurbury, null, (507165, 310067, 6832, 3531), null, "RKMyrdHurb");
            AddGuard(eRealm.Albion, "Berkstaed Knight", "Chevalier.de.Caer.Berkstead", 239, AbstractGameKeep.eKeepType.Crimthain_Nottmoor_Berkstead, (601768, 428823, 4536, 2012), (508254, 310833, 6832, 3505), "RKExcalBerk", "RKMyrdBerk");
            AddGuard(eRealm.Albion, "Sursbrooke Knight", "Chevalier.de.Caer.Sursbrooke", 239, AbstractGameKeep.eKeepType.DaBehnn_Blendrake_Sursbrooke, (601204, 428520, 4536, 2062), (508330, 310440, 6832, 3505), "RKExcalSurs", "RKMyrdSurs");
            AddGuard(eRealm.Albion, "Boldiam Knight", "Chevalier.de.Caer.Boldiam", 239, AbstractGameKeep.eKeepType.nGed_Glenlock_Boldiam, (601762, 428506, 4536, 2029), (508259, 311175, 6832, 3575), "RKExcalBold", "RKMyrdBold");
            AddGuard(eRealm.Albion, "Erasleigh Knight", "Chevalier.de.Caer.Erasleigh", 239, AbstractGameKeep.eKeepType.Bolg_Hlidskialf_Erasleigh, (601738, 428213, 4536, 2035), (508336, 311471, 6832, 3475), "RKExcalEras", "RKMyrdEras");
            AddGuard(eRealm.Albion, "Benowyc Knight", "Chevalier.de.Caer.Benowyc", 239, AbstractGameKeep.eKeepType.Crauchon_Bledmeer_Benowyc, (601204, 428235, 4536, 2029), (507418, 309765, 6832, 3551), "RKExcalBeno", "RKMyrdBeno");

            AddGuard(eRealm.Midgard, "Fensalir Jarl", "Jarl.de.Fensalir.Faste", 240, AbstractGameKeep.eKeepType.Ailinne_Fensalir_Renaris, null, (771619, 628425, 5904, 328), null, "RKMjolFens");
            AddGuard(eRealm.Midgard, "Arvakr Jarl", "Jarl.de.Arvakr.Faste", 240, AbstractGameKeep.eKeepType.Scathaig_Arvakr_Hurbury, (677911, 711652, 6496, 4093), null, "RKGrallaArv", null);
            AddGuard(eRealm.Midgard, "Glenlock Jarl", "Jarl.de.Glenlock.Faste", 240, AbstractGameKeep.eKeepType.nGed_Glenlock_Boldiam, (678434, 711971, 6521, 3977), (772152, 628425, 5904, 283), "RKGrallaGlen", "RKMjolGlen");
            AddGuard(eRealm.Midgard, "Blendrake Jarl", "Jarl.de.Blendrake.Faste", 240, AbstractGameKeep.eKeepType.DaBehnn_Blendrake_Sursbrooke, (678169, 711810, 6520, 12), (772135, 629025, 5904, 160), "RKGrallaBlend", "RKMjolBlend");
            AddGuard(eRealm.Midgard, "Hlidskialf Jarl", "Jarl.de.Hlidskialf.Faste", 240, AbstractGameKeep.eKeepType.Bolg_Hlidskialf_Erasleigh, (678197, 711201, 6496, 40), (771617, 628731, 5904, 248), "RKGrallaHlid", "RKMjolHlid");
            AddGuard(eRealm.Midgard, "Nottmoor Jarl", "Jarl.de.Nottmoor.Faste", 240, AbstractGameKeep.eKeepType.Crimthain_Nottmoor_Berkstead, (678699, 711544, 6521, 3946), (772135, 629024, 5904, 230), "RKGrallaNott", "RKMjolNott");
            AddGuard(eRealm.Midgard, "Bledmeer Jarl", "Jarl.de.Bledmeer.Faste", 240, AbstractGameKeep.eKeepType.Crauchon_Bledmeer_Benowyc, (678450, 711371, 6496, 49), (771622, 629683, 5904, 227), "RKGrallaBled", "RKMjolBled");

            AddGuard(eRealm.Hibernia, "Ailinne Sentinel", "Sentinelle.de.Dun.Ailinne", 241, AbstractGameKeep.eKeepType.Ailinne_Fensalir_Renaris, (348166, 374744, 3592, 1809), null, "RKLamfAilinne", null);
            AddGuard(eRealm.Hibernia, "Scathaig Sentinel", "Sentinelle.de.Dun.Scathaig", 241, AbstractGameKeep.eKeepType.Scathaig_Arvakr_Hurbury, null, (402354, 464882, 1752, 2170), null, "RKDagdaScath");
            AddGuard(eRealm.Hibernia, "nGed Sentinel", "Sentinelle.de.Dun.nGed", 241, AbstractGameKeep.eKeepType.nGed_Glenlock_Boldiam, (348168, 375341, 3592, 1817), (402081, 464410, 1752, 2238), "RKLamfNged", "RKDagdaNged");
            AddGuard(eRealm.Hibernia, "Bolg Sentinel", "Sentinelle.de.Dun.Bolg", 241, AbstractGameKeep.eKeepType.Bolg_Hlidskialf_Erasleigh, (348703, 374741, 3592, 1829), (402620, 464763, 1752, 2180), "RKLamfBolg", "RKDagdaBolg");
            AddGuard(eRealm.Hibernia, "Behnn Sentinel", "Sentinelle.de.Dun.Behnn", 241, AbstractGameKeep.eKeepType.DaBehnn_Blendrake_Sursbrooke, (348180, 375044, 3592, 1779), (402341, 464270, 1752, 2182), "RKLamfBehnn", "RKDagdaBehnn");
            AddGuard(eRealm.Hibernia, "Crimthain Sentinel", "Sentinelle.de.Dun.Crimthain", 241, AbstractGameKeep.eKeepType.Crimthain_Nottmoor_Berkstead, (348166, 375341, 3593, 2278), (401538, 462818, 1739, 2278), "RKLamfCrim", "RKDagdaCrim");
            AddGuard(eRealm.Hibernia, "Crauchon Sentinel", "Sentinelle.de.Dun.Crauchon", 241, AbstractGameKeep.eKeepType.Crauchon_Bledmeer_Benowyc, (348755, 375298, 3592, 1820), (402612, 464132, 1752, 2237), "RKLamfCrauch", "RKDagdaCrauch");

            log.Info($"Created {_guards[eRealm.Albion].Count} Albion guards, {_guards[eRealm.Midgard].Count} Midgard guards, {_guards[eRealm.Hibernia].Count} Hibernia guards");
        }

        private static void AddGuard(eRealm realm, string name, string translationId, ushort regionId, AbstractGameKeep.eKeepType keepType, (int x, int y, int z, ushort heading)? position1, (int x, int y, int z, ushort heading)? position2, string? pathId1, string? pathId2)
        {
            AbstractGameKeep keep = RelicGateMgr.ResolveKeep(realm, keepType);

            if (keep == null && log.IsWarnEnabled)
                log.Warn($"No keep found for {name} using realm {realm} and keep type {keepType}");

            GuardFighterRK guard1 = position1.HasValue ? CreateGuard(position1.Value, keep, pathId1) : null;
            GuardFighterRK guard2 = position2.HasValue ? CreateGuard(position2.Value, keep, pathId2) : null;
            _guards[realm].Add(new(realm, keepType, guard1, guard2, name));

            GuardFighterRK CreateGuard(in (int x, int y, int z, ushort heading) position, AbstractGameKeep keep, string? pathId)
            {
                GuardFighterRK guard = new()
                {
                    X = position.x,
                    Y = position.y,
                    Z = position.z,
                    Heading = position.heading,
                    CurrentRegionID = regionId,
                    IsRoamingRelicGuard = true,
                };

                // Assign the guard to this keep directly
                if (keep != null)
                {
                    guard.Component = new()
                    {
                        Keep = keep
                    };
                }
                // Refresh template sets up stats, model, level, etc. but will overwrite name
                GuardTemplateMgr.RefreshTemplate(guard);
                if (guard.Spells == null)
                {
                    guard.Spells = new List<Spell>();
                }
                guard.Spells.Add(SkillBase.GetSpellByID(9031));
                guard.SortSpells();
                // Keep ownership is mutable; the guard pair's realm is not.
                if (keep != null)
                {
                    guard.Realm = realm;
                    guard.ModelRealm = realm;
                }

                // Set custom name, translation, and path after template refresh to preserve them
                guard.Name = name;
                guard.TranslationId = translationId;
                if (pathId != null)
                    guard.PathID = pathId;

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
                GameKeepGuard squadGuard = (GameKeepGuard)Activator.CreateInstance(SquadGuardTypes[i]);
                squadGuard.X = guardX;
                squadGuard.Y = guardY;
                squadGuard.Z = guardZ;
                squadGuard.Heading = guardHeading;
                squadGuard.CurrentRegionID = relicGuard.CurrentRegionID;
                squadGuard.IsRoamingRelicGuard = true;
                squadGuard.Component = relicGuard.Component;

                // Force position update to get areas
                squadGuard.movementComponent.ForceUpdatePosition();

                // Refresh template to set stats, model, etc.
                GuardTemplateMgr.RefreshTemplate(squadGuard);

                // Keep ownership is mutable; inherit the leader's native realm.
                if (keep != null)
                {
                    squadGuard.Realm = relicGuard.Realm;
                    squadGuard.ModelRealm = relicGuard.ModelRealm;
                }

                // Inherit movement speed from the relic knight leader
                squadGuard.MaxSpeedBase = relicGuard.MaxSpeedBase;

                // Add to squad list - brain will be set after AddToWorld
                squad.Add(squadGuard);

                if (log.IsDebugEnabled)
                    log.Debug($"Created squad guard {i + 1}/{squadSize} for {relicGuard.Name}: {squadGuard.GetType().Name} (Realm: {squadGuard.Realm}, Speed: {squadGuard.MaxSpeedBase}) at offset ({offsetX}, {offsetY})");
            }
        }

        public static void Init()
        {
            lock (_lock)
            {
                if (_initInProgress)
                    return;

                _initInProgress = true;

                try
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

                    foreach (GameRelic relic in RelicMgr.GetRelics())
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
                    ICollection<AbstractGameKeep> frontierKeeps = GameServer.KeepManager.GetFrontierKeeps();

                    foreach (GuardPair guardPair in _guards[eRealm.Albion])
                        HandleGuardPair(guardPair, ref _albAddedGuardsCount, albMaxGuards, frontierKeeps);

                    foreach (GuardPair guardPair in _guards[eRealm.Midgard])
                        HandleGuardPair(guardPair, ref _midAddedGuardsCount, midMaxGuards, frontierKeeps);

                    foreach (GuardPair guardPair in _guards[eRealm.Hibernia])
                        HandleGuardPair(guardPair, ref _hibAddedGuardsCount, hibMaxGuards, frontierKeeps);

                    log.Info($"Relic Guard spawn complete - Albion: {_albAddedGuardsCount}/{albMaxGuards}, Midgard: {_midAddedGuardsCount}/{midMaxGuards}, Hibernia: {_hibAddedGuardsCount}/{hibMaxGuards}");

                    _firstRun = false;
                }
                catch (Exception e)
                {
                    if (log.IsErrorEnabled)
                        log.Error(e);
                }
                finally
                {
                    _initInProgress = false;
                }
            }

            static void HandleGuardPair(GuardPair guardPair, ref int addedGuardsCount, int maxGuards, ICollection<AbstractGameKeep> frontierKeeps)
            {
                AbstractGameKeep keep = RelicGateMgr.ResolveKeep(frontierKeeps, guardPair.Realm, guardPair.KeepType);

                if (keep == null)
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"No keep found for {guardPair.Name} using realm {guardPair.Realm} and keep type {guardPair.KeepType}");
                    return;
                }

                GuardFighterRK guard1 = guardPair.Guard1;
                GuardFighterRK guard2 = guardPair.Guard2;
                string guardName = guardPair.Name;

                if (log.IsDebugEnabled)
                    log.Debug($"Processing {guardName} for Keep: {keep.Name} (ID: {keep.KeepID}) | Keep Realm: {keep.Realm}, Original Realm: {keep.OriginalRealm}");

                void RefreshLeaderTemplate(GuardFighterRK guard)
                {
                    if (guard == null)
                        return;

                    string customName = guard.Name;
                    string customTranslationId = guard.TranslationId;

                    GuardTemplateMgr.RefreshTemplate(guard);

                    guard.Name = customName;
                    guard.TranslationId = customTranslationId;
                    guard.Realm = guardPair.Realm;
                    guard.ModelRealm = guardPair.Realm;

                    if (guard.Spells == null)
                        guard.Spells = new List<Spell>();

                    guard.Spells.Add(SkillBase.GetSpellByID(9031));
                    guard.SortSpells();
                }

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
                        // Refresh before every new spawn so a guard that was last
                        // templated while its keep was enemy-held cannot return
                        // with stale realm/model/spell data.
                        RefreshLeaderTemplate(guard);

                        // Add relic guard to world FIRST so it has valid X/Y/Z coordinates
                        if (!guard.AddToWorld())
                            return;

                        count++;

                        // Start patrol path if one exists in the database for this guard
                        PathPoint path = MovementMgr.LoadPath(guard.PathID);
                        if (path != null)
                        {
                            guard.CurrentPathPoint = path;
                            guard.MoveOnPath(250);
                            if (log.IsInfoEnabled)
                                log.Info($"{name} started patrol path '{guard.PathID}'");
                        }
                        else if (log.IsInfoEnabled)
                            log.Info($"{name} spawned at keep {keep.Name} - no patrol path '{guard.PathID}' found in database");

                        // Create squad guards if they don't exist (now that relic guard has valid position)
                        if (squad.Count == 0)
                            CreateSquadGuards(guard, keep, squad);

                        // Add squad guards to world and set their custom brains
                        for (int i = 0; i < squad.Count; i++)
                        {
                            GameKeepGuard squadGuard = squad[i];
                            if (squadGuard.ObjectState is not GameObject.eObjectState.Active)
                            {
                                if (!squadGuard.AddToWorld())
                                    continue;

                                // Remove the default brain from list, then set our custom brain
                                // Calculate formation offset for this squad guard
                                double angle = i * ((2 * Math.PI) / squad.Count);
                                int offsetX = (int)(100 * Math.Cos(angle));
                                int offsetY = (int)(100 * Math.Sin(angle));

                                // Remove the KeepGuardBrain added by RefreshTemplate
                                squadGuard.RemoveBrain(squadGuard.Brain);

                                // Now set the RelicSquadGuardBrain
                                DOL.AI.Brain.RelicSquadGuardBrain squadBrain = new DOL.AI.Brain.RelicSquadGuardBrain(guard, offsetX, offsetY);
                                squadGuard.SetOwnBrain(squadBrain);
                                squadBrain.Body = squadGuard;
                                squadBrain.SetAggression(99, 2000);

                                if (log.IsDebugEnabled)
                                    log.Debug($"Set RelicSquadGuardBrain for squad guard {i} of {name}");
                            }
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
                        bool removeLeader = guard.ObjectState is GameObject.eObjectState.Active || guard.IsRespawning;
                        bool removedSquad = RemoveSquadGuards(squad);
                        if (removeLeader)
                        {
                            if (guard.IsRespawning)
                                guard.StopRespawn();
                            else
                                guard.Delete();

                            count = Math.Max(0, count - 1);

                            if (log.IsInfoEnabled)
                                log.Info($"{name} removed with squad");
                        }
                        else if (removedSquad && log.IsInfoEnabled)
                            log.Info($"{name} squad removed");
                    }
                    else if (count < max)
                    {
                        if (!guard.IsRespawning && guard.ObjectState is not GameObject.eObjectState.Active)
                        {
                            // Refresh template and restore the guard's native realm
                            // before adding it back to the world.
                            RefreshLeaderTemplate(guard);

                            // Add relic guard to world FIRST so it has valid X/Y/Z coordinates
                            if (!guard.AddToWorld())
                                return;

                            count++;

                            // Start patrol path if one exists in the database for this guard
                            PathPoint path = MovementMgr.LoadPath(guard.PathID);
                            if (path != null)
                            {
                                guard.CurrentPathPoint = path;
                                guard.MoveOnPath(250);
                                if (log.IsInfoEnabled)
                                    log.Info($"{name} started patrol path '{guard.PathID}'");
                            }
                            else if (log.IsInfoEnabled)
                                log.Info($"{name} spawned at keep {keep.Name} - no patrol path '{guard.PathID}' found in database");

                            // Create squad guards if they don't exist (now that relic guard has valid position)
                            if (squad.Count == 0)
                                CreateSquadGuards(guard, keep, squad);

                            // Add squad guards to world and set their custom brains
                            for (int i = 0; i < squad.Count; i++)
                            {
                                GameKeepGuard squadGuard = squad[i];
                                if (squadGuard.ObjectState is not GameObject.eObjectState.Active)
                                {
                                    if (!squadGuard.AddToWorld())
                                        continue;

                                    // Remove the default brain from list, then set our custom brain
                                    double angle = i * ((2 * Math.PI) / squad.Count);
                                    int offsetX = (int)(100 * Math.Cos(angle));
                                    int offsetY = (int)(100 * Math.Sin(angle));

                                    // Remove the KeepGuardBrain added by RefreshTemplate
                                    squadGuard.RemoveBrain(squadGuard.Brain);

                                    // Now set the RelicSquadGuardBrain
                                    DOL.AI.Brain.RelicSquadGuardBrain squadBrain = new DOL.AI.Brain.RelicSquadGuardBrain(guard, offsetX, offsetY);
                                    squadGuard.SetOwnBrain(squadBrain);
                                    squadBrain.Body = squadGuard;
                                    squadBrain.SetAggression(99, 2000);

                                    if (log.IsDebugEnabled)
                                        log.Debug($"Set RelicSquadGuardBrain for squad guard {i} of {name}");
                                }
                            }

                            if (log.IsInfoEnabled)
                                log.Info($"{name} added with {squad.Count} squad guards");
                        }
                    }
                }

                void RemoveGuardFromWorld(GuardFighterRK guard, List<GameKeepGuard> squad, ref int count, string name)
                {
                    bool removeLeader = guard != null && (guard.ObjectState is GameObject.eObjectState.Active || guard.IsRespawning);
                    bool removedSquad = RemoveSquadGuards(squad);

                    if (removeLeader)
                    {
                        if (guard.IsRespawning)
                            guard.StopRespawn();
                        else
                            guard.Delete();

                        count = Math.Max(0, count - 1);
                        if (log.IsInfoEnabled)
                            log.Info($"{name} removed with squad");
                    }
                    else if (removedSquad && log.IsInfoEnabled)
                        log.Info($"{name} squad removed");
                }

                bool RemoveSquadGuards(List<GameKeepGuard> squad)
                {
                    bool removed = false;

                    foreach (GameKeepGuard squadGuard in squad)
                    {
                        if (squadGuard == null)
                            continue;

                        if (squadGuard.IsRespawning)
                        {
                            squadGuard.StopRespawn();
                            removed = true;
                        }

                        if (squadGuard.ObjectState is GameObject.eObjectState.Active)
                        {
                            squadGuard.Delete();
                            removed = true;
                        }
                    }

                    if (removed)
                        squad.Clear();

                    return removed;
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

            // Init() already resolves and evaluates only the configured relic keeps.
            // Do not gate this on Zone.IsOF: the keep event is the authoritative
            // ownership change and custom/frontier zone mappings are not uniform.
            Init();
        }

        // Patrol paths removed - set up manually in-game using /path command

        private class GuardPair
        {
            public eRealm Realm { get; }
            public AbstractGameKeep.eKeepType KeepType { get; }
            public GuardFighterRK Guard1 { get; }
            public GuardFighterRK Guard2 { get; }
            public List<GameKeepGuard> Squad1 { get; }
            public List<GameKeepGuard> Squad2 { get; }
            public string Name { get; }

            public GuardPair(eRealm realm, AbstractGameKeep.eKeepType keepType, GuardFighterRK guard1, GuardFighterRK guard2, string name)
            {
                Realm = realm;
                KeepType = keepType;
                Guard1 = guard1;
                Guard2 = guard2;
                Squad1 = new List<GameKeepGuard>();
                Squad2 = new List<GameKeepGuard>();
                Name = name;
            }
        }
    }
}
