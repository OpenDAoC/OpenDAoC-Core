using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.Logging;

namespace DOL.GS
{
    public class RelicMgr
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        public const int RelicPadKeepRadius = 4500;
        public const int RelicTempleLordLinkRadius = 3000;
        private const long RelicTempleLordLinkRadiusSquared = (long) RelicTempleLordLinkRadius * RelicTempleLordLinkRadius;

        // Relics are not expected to be modified after initialization.
        private static readonly Dictionary<int, GameRelic> _relicsMap = [];
        private static volatile GameRelic[] _relicsArray = [];

        // Relic pads are loaded concurrently via GameRelicPad.AddToWorld.
        private static readonly List<GameRelicPad> _relicPads = [];
        private static readonly List<RelicTempleLord> _relicTempleLords = [];
        private static readonly Lock _relicPadsLock = new();

        public static bool Init()
        {
            lock (_relicPadsLock)
            {
                foreach (GameRelic relic in _relicsMap.Values)
                {
                    relic.SaveIntoDatabase();
                    relic.RemoveFromWorld();
                }

                _relicsMap.Clear();
                _relicsArray = [];

                foreach (GameRelicPad pad in _relicPads)
                    pad.RemoveRelics();

                List<GameRelic> lostRelics = [];
                IList<DbRelic> dbRelics = GameServer.Database.SelectAllObjects<DbRelic>();

                foreach (DbRelic dbRelic in dbRelics)
                {
                    if (dbRelic.relicType < 0 || dbRelic.relicType > 1 || dbRelic.OriginalRealm < 1 || dbRelic.OriginalRealm > 3)
                    {
                        if (log.IsWarnEnabled)
                            log.Warn($"Could not load {dbRelic.RelicID}: Realm or Type mismatch.");

                        continue;
                    }

                    if (WorldMgr.GetRegion((ushort) dbRelic.Region) == null)
                    {
                        if (log.IsWarnEnabled)
                            log.Warn($"Could not load {dbRelic.RelicID}: Region mismatch.");

                        continue;
                    }

                    GameRelic relic = new(dbRelic);
                    _relicsMap[dbRelic.RelicID] = relic;
                    relic.AddToWorld();
                    GameRelicPad pad = null;

                    foreach (GameRelicPad relicPad in _relicPads)
                    {
                        if (relic.IsWithinRadius(relicPad, 200))
                            pad = relicPad;
                    }

                    if (pad != null)
                    {
                        if (PadAcceptsRelic(pad, relic))
                        {
                            relic.RelicPadTakesOver(pad, true);

                            if (log.IsDebugEnabled)
                                log.Debug($"{relic.Name} has been loaded and added to pad {pad.Name}.");
                        }
                    }
                    else
                        lostRelics.Add(relic);
                }

                foreach (GameRelic lostRelic in lostRelics)
                {
                    eRealm returnRealm = lostRelic.LastRealm;

                    if (returnRealm is eRealm.None)
                        returnRealm = lostRelic.OriginalRealm;

                    foreach (GameRelicPad pad in _relicPads)
                    {
                        if (pad.Realm == returnRealm && PadAcceptsRelic(pad, lostRelic) && lostRelic.RelicPadTakesOver(pad, true))
                        {
                            if (log.IsDebugEnabled)
                                log.Debug($"Lost relic '{lostRelic.Name}' has returned to last pad '{pad.Name}'");
                        }
                    }
                }

                foreach (GameRelic lostRelic in lostRelics)
                {
                    if (lostRelic.CurrentRelicPad == null)
                    {
                        foreach (GameRelicPad pad in _relicPads)
                        {
                            if (PadAcceptsRelic(pad, lostRelic) && lostRelic.RelicPadTakesOver(pad, true))
                            {
                                if (log.IsDebugEnabled)
                                    log.Debug($"Lost relic '{lostRelic.Name}' auto assigned to pad '{pad.Name}'");
                            }
                        }
                    }
                }

                _relicsArray = [.. _relicsMap.Values];

                if (log.IsDebugEnabled)
                {
                    log.Debug($"{_relicPads.Count} relic pad{(_relicPads.Count > 1 ? "s were" : " was")} loaded.");
                    log.Debug($"{_relicsMap.Count} relic{(_relicsMap.Count > 1 ? "s were" : " was")} loaded.");
                }
            }

            return true;
        }

        private static bool PadAcceptsRelic(GameRelicPad pad, GameRelic relic)
        {
            if (pad == null || relic == null)
                return false;

            return !pad.IsTemplePad || relic.RelicType == pad.PadType;
        }

        /// <summary>
        /// Where a realm stands on relics right now. There are only ever six relics, so this walks
        /// them every time rather than caching a count that every mount and pickup path would have
        /// to remember to refresh.
        /// </summary>
        public static RealmRelicState GetRealmState(eRealm realm)
        {
            if (realm is eRealm.None)
                return default;

            int enemyStrength = 0;
            int enemyMagic = 0;
            int homeLost = 0;
            GameRelic[] snapshot = _relicsArray;

            for (int i = 0; i < snapshot.Length; i++)
            {
                GameRelic relic = snapshot[i];

                if (!relic.IsMounted)
                    continue;

                if (relic.Realm == realm)
                {
                    if (relic.OriginalRealm == realm)
                        continue;

                    if (relic.RelicType is eRelicType.Strength)
                        enemyStrength++;
                    else
                        enemyMagic++;
                }
                else if (relic.OriginalRealm == realm && relic.Realm is not eRealm.None)
                    homeLost++;
            }

            return new RealmRelicState(enemyStrengthRelics: enemyStrength, enemyMagicRelics: enemyMagic, homeRelicsLost: homeLost);
        }

        /// <summary>What the realm's relics make every relic scaled standing bonus worth, where 1.0 is unchanged.</summary>
        public static double GetStandingFactor(eRealm realm)
        {
            return GetRealmState(realm).StandingFactor;
        }

        /// <summary>
        /// What relics multiply one hit by. A guard of a realm holding enemy relics hits harder at
        /// anything. Otherwise only a player or their pet gains: at a structure, from any enemy
        /// relic, and at any other creature that is not a player's pet, from the enemy relics of
        /// the type that matches the attack. Nothing changes against a player or a pet.
        /// </summary>
        public static double GetDamageMultiplier(GameLiving attacker, GameObject target, eRelicType type)
        {
            if (attacker == null || target == null)
                return 1.0;

            if (IsRealmGuard(attacker))
                return RelicBonusPolicy.GetGuardMultiplier(GetRealmState(attacker.Realm));

            if (!attacker.BenefitsFromRelics)
                return 1.0;

            if (IsStructure(target))
                return RelicBonusPolicy.GetStructureDamageMultiplier(GetRealmState(attacker.Realm));

            if (target is GameNPC npc && !IsPlayerPet(npc))
                return RelicBonusPolicy.GetMonsterDamageMultiplier(GetRealmState(attacker.Realm), type);

            return 1.0;
        }

        /// <summary>
        /// What relics multiply a siege weapon's shot by: the structure bonus of the realm firing it,
        /// against anything that is not a player or a player's pet.
        /// </summary>
        public static double GetSiegeDamageMultiplier(eRealm siegeRealm, GameLiving target)
        {
            if (target == null || target is GamePlayer || (target is GameNPC npc && !IsStructure(npc) && IsPlayerPet(npc)))
                return 1.0;

            return RelicBonusPolicy.GetStructureDamageMultiplier(GetRealmState(siegeRealm));
        }

        /// <summary>How much more health a realm guard has for the enemy relics its realm holds, or 1.0 for anything else.</summary>
        public static double GetGuardHealthMultiplier(GameLiving living)
        {
            return IsRealmGuard(living) ? RelicBonusPolicy.GetGuardMultiplier(GetRealmState(living.Realm)) : 1.0;
        }

        /// <summary>The keep and tower guards, keep lords included, and the guardians of the relic temples.</summary>
        public static bool IsRealmGuard(GameLiving living)
        {
            return living is GameKeepGuard or RelicTempleFighter or RelicTempleCaster or RelicTempleHealer or RelicTempleLord;
        }

        /// <summary>Keep walls and towers, doors and relic gates, and siege weapons.</summary>
        public static bool IsStructure(GameObject target)
        {
            return target is GameKeepComponent or GameDoorBase or GameSiegeWeapon;
        }

        private static bool IsPlayerPet(GameNPC npc)
        {
            return npc.Brain is AI.Brain.IControlledBrain brain && brain.GetPlayerOwner() != null;
        }

        public static bool IsInOriginalFrontier(GameRelic relic)
        {
            if (relic == null)
                return false;

            return relic.OriginalRealm switch
            {
                eRealm.Albion => relic.CurrentRegionID == (ushort)ERegion.AlbionMainland,
                eRealm.Midgard => relic.CurrentRegionID == (ushort)ERegion.MidgardMainland,
                eRealm.Hibernia => relic.CurrentRegionID == (ushort)ERegion.HiberniaMainland,
                _ => false,
            };
        }

        public static string GetRelicStatusText(GameRelic relic)
        {
            if (relic == null)
                return "Unknown relic";

            string owner = relic.Realm == eRealm.None ? "No realm" : GlobalConstants.RealmToName(relic.Realm);
            string location = relic.IsMounted ? "mounted" : "loose";

            return $"{relic.Name}: {owner}, {location}.";
        }

        public static void AddRelicPad(GameRelicPad pad)
        {
            lock (_relicPadsLock)
            {
                if (!_relicPads.Contains(pad))
                    _relicPads.Add(pad);

                if (pad.IsTemplePad)
                {
                    for (int i = 0; i < _relicTempleLords.Count; i++)
                        TryBindTempleLordToPad(_relicTempleLords[i], pad);
                }
            }
        }

        public static void RemoveRelicPad(GameRelicPad pad)
        {
            lock (_relicPadsLock)
            {
                _relicPads.Remove(pad);
                pad.UnbindTempleLord(pad.TempleLord);
            }
        }

        public static void RegisterTempleLord(RelicTempleLord lord)
        {
            if (lord == null)
                return;

            lock (_relicPadsLock)
            {
                if (!_relicTempleLords.Contains(lord))
                    _relicTempleLords.Add(lord);

                GameRelicPad nearestPad = null;
                long nearestDistanceSquared = long.MaxValue;

                for (int i = 0; i < _relicPads.Count; i++)
                {
                    GameRelicPad pad = _relicPads[i];

                    if (!pad.IsTemplePad || pad.CurrentRegionID != lord.CurrentRegionID)
                        continue;

                    long xdiff = pad.X - lord.X;
                    long ydiff = pad.Y - lord.Y;
                    long distanceSquared = xdiff * xdiff + ydiff * ydiff;

                    if (distanceSquared > RelicTempleLordLinkRadiusSquared || distanceSquared >= nearestDistanceSquared)
                        continue;

                    nearestPad = pad;
                    nearestDistanceSquared = distanceSquared;
                }

                if (nearestPad != null)
                    TryBindTempleLordToPad(lord, nearestPad);
                else if (log.IsWarnEnabled)
                    log.Warn($"Relic temple lord {lord.Name} could not find a temple pad within {RelicTempleLordLinkRadius} units.");
            }
        }

        public static void UnregisterTempleLord(RelicTempleLord lord)
        {
            if (lord == null)
                return;

            lock (_relicPadsLock)
            {
                _relicTempleLords.Remove(lord);
                lord.TemplePad?.UnbindTempleLord(lord);
            }
        }

        public static GameRelicPad GetNearestTemplePad(GameObject source, int maxRange)
        {
            if (source == null || maxRange <= 0)
                return null;

            long maxRangeSquared = (long) maxRange * maxRange;

            lock (_relicPadsLock)
            {
                GameRelicPad nearestPad = null;
                long nearestDistanceSquared = long.MaxValue;

                for (int i = 0; i < _relicPads.Count; i++)
                {
                    GameRelicPad pad = _relicPads[i];

                    if (!pad.IsTemplePad || pad.CurrentRegionID != source.CurrentRegionID)
                        continue;

                    long xdiff = pad.X - source.X;
                    long ydiff = pad.Y - source.Y;
                    long distanceSquared = xdiff * xdiff + ydiff * ydiff;

                    if (distanceSquared > maxRangeSquared || distanceSquared >= nearestDistanceSquared)
                        continue;

                    nearestPad = pad;
                    nearestDistanceSquared = distanceSquared;
                }

                return nearestPad;
            }
        }

        public static void BroadcastTempleGuardDeath(GameNPC npc, GameRelicPad templePad)
        {
            if (npc == null || templePad == null)
                return;

            int playerCount = templePad.GetEnemyPlayersNearTempleCount();
            string message = $"{npc.Name} has been slain at {templePad.Name}. {playerCount} enemy player{(playerCount == 1 ? " was" : "s were")} near the temple.";

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
                player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void TryBindTempleLordToPad(RelicTempleLord lord, GameRelicPad pad)
        {
            if (lord == null || pad == null)
                return;

            if (lord.CurrentRegionID != pad.CurrentRegionID)
                return;

            long xdiff = pad.X - lord.X;
            long ydiff = pad.Y - lord.Y;
            long distanceSquared = xdiff * xdiff + ydiff * ydiff;

            if (distanceSquared > RelicTempleLordLinkRadiusSquared)
                return;

            GameRelicPad currentPad = lord.TemplePad;

            if (currentPad != null)
            {
                long currentXdiff = currentPad.X - lord.X;
                long currentYdiff = currentPad.Y - lord.Y;

                if (currentXdiff * currentXdiff + currentYdiff * currentYdiff <= distanceSquared)
                    return;

                if (!pad.CanBindTempleLord(lord))
                    return;

                currentPad.UnbindTempleLord(lord);
            }

            pad.BindTempleLord(lord);
        }

        public static GameRelic GetRelic(int id)
        {
            return _relicsMap.TryGetValue(id, out GameRelic relic) ? relic : null;
        }

        public static int GetRelicCount(eRealm realm)
        {
            int count = 0;
            GameRelic[] snapshot = _relicsArray;

            for (int i = 0; i < snapshot.Length; i++)
            {
                GameRelic relic = snapshot[i];

                if (relic.Realm == realm && relic.IsMounted)
                    count++;
            }

            return count;
        }

        public static int GetRelicCount(eRealm realm, eRelicType type)
        {
            int count = 0;
            GameRelic[] snapshot = _relicsArray;

            for (int i = 0; i < snapshot.Length; i++)
            {
                GameRelic relic = snapshot[i];

                if (relic.Realm == realm && relic.RelicType == type && relic.IsMounted)
                    count++;
            }

            return count;
        }

        public static GameRelic[] GetRelics()
        {
            return _relicsArray;
        }

        public static bool CanPickupRelicFromShrine(GamePlayer player, GameRelic relic)
        {
            if (player == null || relic == null)
                return false;

            // A player can always pick up their own realm's original relic.
            if (player.Realm == relic.OriginalRealm)
                return true;

            eRealm playerRealm = player.Realm;
            eRelicType type = relic.RelicType;
            GameRelic[] snapshot = _relicsArray;

            // Ensure the player's realm possesses its original relic of the same type.
            for (int i = 0; i < snapshot.Length; i++)
            {
                GameRelic otherRelic = snapshot[i];

                if (otherRelic.Realm == playerRealm &&
                    otherRelic.OriginalRealm == playerRealm &&
                    otherRelic.RelicType == type &&
                    otherRelic.IsMounted)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Returns the temple pad for the given original realm and relic type.
        /// A temple pad has no controlling non-relic keep and its static realm and type match exactly.
        /// Returns null if no matching pad is registered.
        /// </summary>
        public static GameRelicPad GetTemplePad(eRealm originalRealm, eRelicType type)
        {
            lock (_relicPadsLock)
            {
                foreach (GameRelicPad pad in _relicPads)
                {
                    if (pad.IsTemplePad && pad.StaticRealm == originalRealm && pad.PadType == type)
                        return pad;
                }
            }

            return null;
        }

        /// <summary>
        /// Forcefully returns every relic to its home temple pad.
        /// Handles relics that are currently being carried, lying on the ground, or mounted in a keep.
        /// Returns true if all relics were successfully relocated; false if any temple pad was missing.
        /// </summary>
        public static bool ResetAllToTemples()
        {
            GameRelic[] relics;

            lock (_relicPadsLock)
                relics = _relicsArray;

            bool allSucceeded = true;

            foreach (GameRelic relic in relics)
            {
                GameRelicPad templePad = GetTemplePad(relic.OriginalRealm, relic.RelicType);

                if (templePad == null)
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"ResetAllToTemples: No temple pad found for {relic.Name} (OriginalRealm: {relic.OriginalRealm}, Type: {relic.RelicType})");

                    allSucceeded = false;
                    continue;
                }

                if (relic.IsMounted && relic.CurrentRelicPad == templePad)
                {
                    if (log.IsDebugEnabled)
                        log.Debug($"ResetAllToTemples: {relic.Name} is already on its temple pad — skipping.");

                    continue;
                }

                relic.ForceReturnToTemple(templePad);

                if (log.IsInfoEnabled)
                    log.Info($"ResetAllToTemples: {relic.Name} returned to temple pad {templePad.Name}.");
            }

            return allSucceeded;
        }

        [ScriptLoadedEvent]
        private static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Init();
        }
    }
}
