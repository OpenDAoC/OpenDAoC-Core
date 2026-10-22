using DOL.GS;

namespace Blackthorn.GS;

public class Lumberjack : GatheringWorker
{
    private const ushort AxeModel = 2985;
    private const ushort AlbionModel = 32, MidgardModel = 153, HiberniaModel = 302;

    protected override string WorkerName => "Lumberjack";
    protected override ushort ToolModel => AxeModel;
    protected override int AnimationStyle => 575;

    protected override ushort GetWorkerModel(eRealm realm)
    {
        return realm switch
        {
            eRealm.Midgard => MidgardModel,
            eRealm.Hibernia => HiberniaModel,
            _ => AlbionModel
        };
    }

    protected override GameNpcInventoryTemplate GetEquipment(eRealm realm)
    {
        return realm switch
        {
            eRealm.Midgard => EquipmentTemplates.Midgard,
            eRealm.Hibernia => EquipmentTemplates.Hibernia,
            _ => EquipmentTemplates.Albion
        };
    }

    private static GameNpcInventoryTemplate CreateEquipment(eRealm realm)
    {
        GameNpcInventoryTemplate equipment = new();

        switch (realm)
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
        return equipment.CloseTemplate();
    }

    private static class EquipmentTemplates
    {
        internal static readonly GameNpcInventoryTemplate Albion = CreateEquipment(eRealm.Albion);
        internal static readonly GameNpcInventoryTemplate Midgard = CreateEquipment(eRealm.Midgard);
        internal static readonly GameNpcInventoryTemplate Hibernia = CreateEquipment(eRealm.Hibernia);
    }
}
