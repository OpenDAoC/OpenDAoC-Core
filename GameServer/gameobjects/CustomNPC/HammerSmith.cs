using DOL.AI.Brain;
using DOL.Database;

namespace DOL.GS;

/// <summary>
/// A blacksmith that periodically plays the client's built-in tutorial smith
/// animation. The animation is selected by the smith NPC model in the client:
/// Catacombs smith models use animation family 307 and classic smith models
/// use family 313. Both families map their unstyled combat entry to the
/// hammer-on-anvil animation.
/// </summary>
public sealed class HammerSmith : Blacksmith
{
    // Client object/model IDs from objects.csv. The corresponding items.csv
    // asset records are 1630 (TUT_hammer) and 1632 (TUT_metalbar), but the
    // server sends/equips the objects.csv IDs 2982 and 2984.
    private const ushort TutorialHammerModel = 2982; // objects.csv: Hammer -> TUT_hammer
    private const ushort HotMetalBarModel = 2984; // objects.csv: Hot Metal Bar -> TUT_metalbar

    // style 0 is intentional: the smith model's canims row maps it to the
    // built-in TUT_H_Hammer animation instead of requiring a custom style.
    private const int HammerAnimationStyle = 0;
    private const byte HammerAnimationStance = 0;
    private const byte HammerAnimationResult = 0x0A;
    private const byte HammerTargetHealthPercent = 100;

    // TUT_H_Hammer.kfa is 27 frames at 15 FPS. Leave a short reset gap before
    // starting the next one-shot combat animation packet.
    private const int HammerAnimationIntervalMs = 1800;

    public HammerSmith() : base() { }

    public override bool AddToWorld()
    {
        if (Brain is not HammerSmithBrain)
            SetOwnBrain(new HammerSmithBrain());

        Name = "Smith";
        Model = GetDefaultSmithModel(Realm);

        if (!base.AddToWorld())
            return false;

        EnsureSmithEquipment();
        BroadcastLivingEquipmentUpdate();
        return true;
    }

    private void PlayHammerAnimation()
    {
        if (!IsAlive)
            return;

        foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
        {
            player.Out.SendCombatAnimation(
                this,
                null,
                TutorialHammerModel,
                0,
                HammerAnimationStyle,
                HammerAnimationStance,
                HammerAnimationResult,
                HammerTargetHealthPercent);
        }
    }

    private void EnsureSmithEquipment()
    {
        GameNpcInventoryTemplate template = Inventory is GameNpcInventoryTemplate existingTemplate
            ? existingTemplate.CloneTemplate()
            : new GameNpcInventoryTemplate();

        if (Inventory is not GameNpcInventoryTemplate && Inventory != null)
        {
            foreach (DbInventoryItem item in Inventory.AllItems)
            {
                eInventorySlot slot = (eInventorySlot)item.SlotPosition;
                if (slot is eInventorySlot.RightHandWeapon
                    or eInventorySlot.LeftHandWeapon
                    or eInventorySlot.TwoHandWeapon)
                {
                    continue;
                }

                template.AddNPCEquipment(slot, item.Model, item.Color, item.Effect, item.Extension, item.Emblem);
            }
        }

        template.RemoveNPCEquipment(eInventorySlot.RightHandWeapon);
        template.RemoveNPCEquipment(eInventorySlot.LeftHandWeapon);
        template.RemoveNPCEquipment(eInventorySlot.TwoHandWeapon);
        template.AddNPCEquipment(eInventorySlot.RightHandWeapon, TutorialHammerModel);
        template.AddNPCEquipment(eInventorySlot.LeftHandWeapon, HotMetalBarModel);
        Inventory = template.CloseTemplate();
        InitializeActiveWeaponFromInventory();
    }

    private static ushort GetDefaultSmithModel(eRealm realm)
    {
        return realm switch
        {
            eRealm.Albion => 2014,
            eRealm.Midgard => 2013,
            eRealm.Hibernia => 2015,
            _ => 2014,
        };
    }

    private sealed class HammerSmithBrain : BlankBrain
    {
        public HammerSmithBrain() => ThinkInterval = HammerAnimationIntervalMs;

        public override void Think()
        {
            if (Body is HammerSmith hammerSmith)
                hammerSmith.PlayHammerAnimation();

            ThinkInterval = HammerAnimationIntervalMs;
        }
    }
}
