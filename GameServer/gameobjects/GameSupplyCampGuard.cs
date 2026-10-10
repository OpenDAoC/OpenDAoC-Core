using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class GameSupplyCampGuard : GameNPC
    {
        public const int AGGRO_RADIUS = 900;

        public GameSupplyCamp Camp { get; set; }

        // Index of the DbSupplyCampGuard template this guard spawned from
        public byte GuardIndex { get; set; }

        public GameSupplyCampGuard()
        {
            RespawnInterval = -1; // The camp owns the respawn timer
            SetOwnBrain(new CampDefenderBrain(AGGRO_RADIUS) { Body = this });
        }

        public override bool AddToWorld()
        {
            bool success = base.AddToWorld();

            if (success)
            {
                RespawnInterval = -1;
            }

            return success;
        }

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (Camp != null && source is GamePlayer player && player.Realm == Camp.Realm && FrontierResourceStore.IsResource(item))
            {
                eRealm resourceRealm = KeepReforgeService.GetFrontierResourceRealm(item);
                int carriedBefore = KeepReforgeService.GetCarriedFrontierResourceCount(player, KeepReforgeService.GetFrontierResourceKind(resourceRealm));
                int accepted = FrontierResourceStore.DepositToCamp(player, item, Camp);

                if (accepted <= 0)
                {
                    player.Out.SendMessage($"{Camp.CampName} cannot hold any more resources.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                player.Out.SendMessage($"You hand over {accepted} resources. The camp now holds {FrontierResourceStore.GetCampTotal(Camp)}/{FrontierResourceStore.GetCampCapacity()} resources.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                int unrewarded = KeepReforgeService.TakeUnrewardedCampTurnIn(player, resourceRealm, carriedBefore, accepted, null, Camp);
                KeepReforgeService.RecordStorageTurnIn(player, resourceRealm, accepted, unrewarded, null, Camp);
                return true;
            }

            return base.ReceiveItem(source, item);
        }

        public override void Die(GameObject killer)
        {
            base.Die(killer);

            RespawnInterval = -1;

            Camp?.OnGuardKilled(this, killer);

            if (killer is GamePlayer player)
            {
                player.Out.SendMessage("You have slain a supply camp guard!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
