using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>A siege engine or build site that has supplies sunk into it.</summary>
    public interface ISupplyInvested
    {
        int SuppliesInvested { get; set; }
        string PlacedById { get; set; }
        string PlacedByName { get; set; }
        bool RecoveryPaid { get; set; }
    }

    /// <summary>
    /// Getting supplies back out of siege.
    ///
    /// - Salvaging a friendly engine (or unfinished build site) with /siegesalvage drops 75% of
    ///   what was put into it; destroying an enemy one drops 50%. Both round down and drop a pile of
    ///   plain supplies on the spot that anyone can pick up. Plain supplies earn no delivery credit,
    ///   so recycling siege cannot farm contribution.
    /// - An engine pays out once, whichever happens first.
    /// - If whoever placed it is still in the same zone (and is not the one salvaging), they are
    ///   asked first and have <see cref="ApprovalTimeout"/> to agree; no answer or a refusal means no
    ///   salvage. If they have left the zone (or logged off) nobody is asked.
    /// - Salvage takes <see cref="SalvageDuration"/> standing within <see cref="SalvageRange"/> of
    ///   the engine, and any member of its realm can do it.
    /// </summary>
    public static class SiegeRecoveryService
    {
        public const int SalvagePercent = 75;
        public const int DestroyPercent = 50;
        public const int SalvageRange = 512;
        public static readonly TimeSpan ApprovalTimeout = TimeSpan.FromSeconds(30);
        public static readonly TimeSpan SalvageDuration = TimeSpan.FromSeconds(5);

        private static readonly object _lock = new();
        private static readonly HashSet<GameObject> _busy = new();

        public static int GetSalvageReturn(int invested) => Math.Max(0, invested) * SalvagePercent / 100;

        public static int GetDestroyReturn(int invested) => Math.Max(0, invested) * DestroyPercent / 100;

        /// <summary>Called from Die. Drops 50% of the investment if an enemy of the siege's realm destroyed it.</summary>
        public static void OnDestroyed(GameObject siege, GameObject killer)
        {
            if (siege is not ISupplyInvested invested || invested.RecoveryPaid || invested.SuppliesInvested <= 0)
                return;

            GamePlayer killerPlayer = ResolvePlayer(killer);
            eRealm killerRealm = killerPlayer?.Realm ?? (killer as GameLiving)?.Realm ?? eRealm.None;

            if (killerRealm == eRealm.None || killerRealm == siege.Realm)
                return;

            invested.RecoveryPaid = true;
            int amount = GetDestroyReturn(invested.SuppliesInvested);

            if (amount <= 0)
                return;

            DropPile(siege, amount);

            foreach (GamePlayer player in siege.GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
                player.Out.SendMessage($"The wreck of the {siege.Name} spills {amount} supplies onto the ground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static void RequestSalvage(GamePlayer player, GameObject siege)
        {
            if (!CanSalvage(player, siege, out ISupplyInvested invested))
                return;

            lock (_lock)
            {
                if (!_busy.Add(siege))
                {
                    player.Out.SendMessage($"The {siege.Name} is already being salvaged.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
            }

            GamePlayer placer = FindPlacer(invested);

            if (placer == null || placer == player || placer.CurrentZone != siege.CurrentZone)
            {
                StartSalvage(player, siege);
                return;
            }

            bool answered = false;
            player.Out.SendMessage($"Asking {placer.Name}, who placed the {siege.Name}, for permission to salvage it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            ECSGameTimer timeout = new(siege, _ =>
            {
                if (answered)
                    return 0;

                answered = true;
                Release(siege);
                player.Out.SendMessage($"{placer.Name} did not answer. The {siege.Name} was not salvaged.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return 0;
            }, (int)ApprovalTimeout.TotalMilliseconds);

            placer.Out.SendCustomDialog($"{player.Name} wants to salvage the {siege.Name} you placed for {GetSalvageReturn(invested.SuppliesInvested)} supplies. Allow it?", (responder, response) =>
            {
                if (answered)
                    return;

                answered = true;
                timeout.Stop();

                if (response != 0x01)
                {
                    Release(siege);
                    player.Out.SendMessage($"{placer.Name} refused to let you salvage the {siege.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                player.Out.SendMessage($"{placer.Name} agreed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                StartSalvage(player, siege);
            });
        }

        private static void StartSalvage(GamePlayer player, GameObject siege)
        {
            player.Out.SendMessage($"You start taking the {siege.Name} apart. Stay close for {SalvageDuration.TotalSeconds:0} seconds.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            _ = new ECSGameTimer(player, _ =>
            {
                Release(siege);

                if (!CanSalvage(player, siege, out ISupplyInvested invested))
                    return 0;

                invested.RecoveryPaid = true;
                int amount = GetSalvageReturn(invested.SuppliesInvested);

                if (siege is GameSiegeWeapon weapon)
                    weapon.ReleaseControl();

                DropPile(siege, amount);
                siege.RemoveFromWorld();
                siege.Delete();

                foreach (GamePlayer nearby in player.GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
                {
                    if (nearby.Realm == player.Realm)
                        nearby.Out.SendMessage($"{player.Name} salvaged the {siege.Name} for {amount} supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                return 0;
            }, (int)SalvageDuration.TotalMilliseconds);
        }

        private static bool CanSalvage(GamePlayer player, GameObject siege, out ISupplyInvested invested)
        {
            invested = siege as ISupplyInvested;

            if (player == null)
                return false;

            string error = null;

            if (invested == null)
                error = "You can only salvage a siege engine or siege build site.";
            else if (siege.ObjectState != GameObject.eObjectState.Active || siege is GameLiving living && !living.IsAlive)
                error = "There is nothing left to salvage.";
            else if (siege.Realm != player.Realm)
                error = "You can only salvage your own realm's siege. Destroy enemy siege instead.";
            else if (!player.IsAlive)
                error = "You cannot salvage while dead.";
            else if (!player.IsWithinRadius(siege, SalvageRange))
                error = $"You are too far from the {siege.Name}.";
            else if (invested.RecoveryPaid || invested.SuppliesInvested <= 0)
                error = $"The {siege.Name} has no supplies left to recover.";

            if (error == null)
                return true;

            player.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        private static void DropPile(GameObject siege, int amount)
        {
            if (amount <= 0)
                return;

            GameSupplyPile pile = new()
            {
                Supplies = amount,
                Fresh = false,
                X = siege.X,
                Y = siege.Y,
                Z = siege.Z,
                Heading = siege.Heading,
                CurrentRegionID = siege.CurrentRegionID,
                ExpiresAt = DateTime.UtcNow + SiegeSupplyPileService.CleanupDelay,
            };

            pile.AddToWorld();
            SiegeSupplyPileService.Track(pile);
        }

        private static GamePlayer FindPlacer(ISupplyInvested invested)
        {
            if (string.IsNullOrEmpty(invested.PlacedById))
                return null;

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player.ObjectId == invested.PlacedById)
                    return player;
            }

            return null;
        }

        private static GamePlayer ResolvePlayer(GameObject source)
        {
            return source switch
            {
                GamePlayer player => player,
                GameNPC npc when npc.Brain is AI.Brain.IControlledBrain brain => brain.GetPlayerOwner(),
                GameSiegeWeapon weapon => weapon.Owner,
                _ => null,
            };
        }

        private static void Release(GameObject siege)
        {
            lock (_lock)
                _busy.Remove(siege);
        }
    }
}
