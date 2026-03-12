namespace DOL.GS
{
    public class BdHealerSubPet : BdSubPet
    {
        public BdHealerSubPet(INpcTemplate npcTemplate) : base(npcTemplate) { }

        public override void InitializeActiveWeaponFromInventory()
        {
            MinionGetWeapon(CommanderPet.eWeaponType.Staff);
        }

        public override void StartInterruptTimer(int duration, AttackData.eAttackType attackType, GameLiving attacker)
        {
            // Healer pets should cast through being attacked
        }
    }
}
