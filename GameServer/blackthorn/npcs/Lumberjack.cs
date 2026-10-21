using DOL.AI.Brain;
using DOL.GS;

namespace Blackthorn.GS;

public class Lumberjack : GameNPC
{
    private const int AxeModel = 317, MinChopDelay = 1600, MaxChopDelay = 1900;
    private const int ChopStyle = 575;
    private const byte UnstyledHit = 0x0A;
    private const ushort AlbionModel = 32, MidgardModel = 153, HiberniaModel = 302;

    public Lumberjack() : base(new LumberjackBrain()) { }

    public override bool AddToWorld()
    {
        if (Brain is not LumberjackBrain)
            SetOwnBrain(new LumberjackBrain());

        if (attackComponent.AttackState)
            attackComponent.StopAttack();
        Configure();

        if (!base.AddToWorld())
            return false;

        SwitchWeapon(eActiveWeaponSlot.TwoHanded);
        UpdateNPCEquipmentAppearance();
        TargetObject = null;
        attackComponent.AttackState = true;
        return true;
    }

    public override bool RemoveFromWorld()
    {
        if (attackComponent.AttackState)
            attackComponent.StopAttack();
        return base.RemoveFromWorld();
    }

    // This NPC performs its work independently of player visibility.
    public override bool IsVisibleToPlayers => true;

    public override bool IsAggressive => false;

    public override void StartAttack(GameObject target)
    {
        TargetObject = null;
        if (ObjectState == eObjectState.Active)
            attackComponent.AttackState = true;
    }

    private void Configure()
    {
        Name = "Lumberjack";
        Model = Realm switch
        {
            eRealm.Midgard => MidgardModel,
            eRealm.Hibernia => HiberniaModel,
            _ => AlbionModel
        };

        Flags |= eFlags.PEACE;
        MaxSpeedBase = 0;
        RoamingRange = 0;
        StopMoving();

        GameNpcInventoryTemplate equipment = new();

        switch (Realm)
        {
            case eRealm.Midgard:
                equipment.AddNPCEquipment(eInventorySlot.HeadArmor, 335);
                equipment.AddNPCEquipment(eInventorySlot.TorsoArmor, 230);
                equipment.AddNPCEquipment(eInventorySlot.ArmsArmor, 232);
                equipment.AddNPCEquipment(eInventorySlot.FeetArmor, 234);
                break;
            case eRealm.Hibernia:
                equipment.AddNPCEquipment(eInventorySlot.HeadArmor, 438);
                equipment.AddNPCEquipment(eInventorySlot.TorsoArmor, 393);
                equipment.AddNPCEquipment(eInventorySlot.ArmsArmor, 395);
                equipment.AddNPCEquipment(eInventorySlot.HandsArmor, 396);
                equipment.AddNPCEquipment(eInventorySlot.LegsArmor, 394);
                equipment.AddNPCEquipment(eInventorySlot.FeetArmor, 397);
                break;
            default:
                equipment.AddNPCEquipment(eInventorySlot.HeadArmor, 62);
                equipment.AddNPCEquipment(eInventorySlot.TorsoArmor, 31);
                equipment.AddNPCEquipment(eInventorySlot.ArmsArmor, 373);
                equipment.AddNPCEquipment(eInventorySlot.HandsArmor, 396);
                equipment.AddNPCEquipment(eInventorySlot.LegsArmor, 373);
                equipment.AddNPCEquipment(eInventorySlot.FeetArmor, 40);
                break;
        }

        equipment.AddNPCEquipment(eInventorySlot.TwoHandWeapon, AxeModel);
        Inventory = equipment.CloseTemplate();
    }

    private void Chop()
    {
        if (ObjectState != eObjectState.Active || !IsAlive || IsMoving)
            return;

        TargetObject = null;
        attackComponent.AttackState = true;

        foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            player.Out.SendCombatAnimation(this, null, AxeModel, 0, ChopStyle, 0, UnstyledHit, 0);
    }

    private sealed class LumberjackBrain : BlankBrain
    {
        public LumberjackBrain() => ThinkInterval = NextDelay();

        public override void Think()
        {
            if (Body is Lumberjack lumberjack)
                lumberjack.Chop();
            ThinkInterval = NextDelay();
        }

        private static int NextDelay() => Util.Random(MinChopDelay, MaxChopDelay);
    }
}
