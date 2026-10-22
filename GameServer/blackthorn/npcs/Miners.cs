using DOL.GS;

namespace Blackthorn.GS;

public class Miners : GatheringWorker
{
    private const ushort AxeModel = 2983;
    private const ushort AlbionModel = 32, MidgardModel = 153, HiberniaModel = 302;

    protected override string WorkerName => "Miner";
    protected override ushort ToolModel => AxeModel;
    protected override int AnimationStyle => 576;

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
                equipment.AddNPCEquipment(eInventorySlot.FeetArmor, 264);
                break;
            case eRealm.Hibernia:
                equipment.AddNPCEquipment(eInventorySlot.HeadArmor, 438);
                equipment.AddNPCEquipment(eInventorySlot.TorsoArmor, 353);
                equipment.AddNPCEquipment(eInventorySlot.FeetArmor, 357);
                break;
            default:
                equipment.AddNPCEquipment(eInventorySlot.HeadArmor, 62);
                equipment.AddNPCEquipment(eInventorySlot.TorsoArmor, 146);
                equipment.AddNPCEquipment(eInventorySlot.ArmsArmor, 148);
                equipment.AddNPCEquipment(eInventorySlot.FeetArmor, 150);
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
