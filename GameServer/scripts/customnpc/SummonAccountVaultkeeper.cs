using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    public class SummonAccountVaultkeeper : AccountVaultKeeper
    {
        
        public override bool AddToWorld()
        {
            switch (Realm)
            {
                case eRealm.Albion: Model = 10; break;
                case eRealm.Hibernia: Model = 307; break;
                case eRealm.Midgard: Model = 158; break;
                case eRealm.None: Model = 10; break;
            }

            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            template.AddNPCEquipment(eInventorySlot.TorsoArmor, 41);
            template.AddNPCEquipment(eInventorySlot.LegsArmor, 135);
            template.AddNPCEquipment(eInventorySlot.HandsArmor, 137);
            template.AddNPCEquipment(eInventorySlot.ArmsArmor, 136);
            template.AddNPCEquipment(eInventorySlot.RightHandWeapon, 13);
            template.CloseTemplate();
            
            GuildName = "Temp Worker";
            Realm = eRealm.None;
            return base.AddToWorld();
        }
        
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player)) return false;
            if (player.InCombat)
            {
                player.Out.SendMessage("Account Vaultkeeper says \"stop your combat if you want me speak with me!\"", eChatType.CT_Say,
                    eChatLoc.CL_ChatWindow);
                return false;
            }

            if (GetDistanceTo(player) > WorldMgr.INTERACT_DISTANCE)
            {
                player.Out.SendMessage("You are too far away " + GetName(0, false) + ".", eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return false;
            }

            TurnTo(player, 3000);

            return true;
        }
        
    }
}
