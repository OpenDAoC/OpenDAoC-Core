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
    private ClientAnimationTarget _hammerTarget;
    private bool _movingWithHammerTarget;

    public override bool AddToWorld()
    {
        if (Brain is not HammerSmithBrain)
            SetOwnBrain(new HammerSmithBrain());

        Name = "Smith";
        Model = GetDefaultSmithModel(Realm);
        EnsureSmithEquipment();

        if (!base.AddToWorld())
            return false;

        if (!EnsureHammerTarget())
        {
            RemoveHammerTarget();
            base.RemoveFromWorld();
            return false;
        }

        return true;
    }

    public override bool RemoveFromWorld()
    {
        // GameObject.MoveTo() internally calls RemoveFromWorld(). Keep the
        // companion alive during that transient remove/re-add sequence; it is
        // repositioned immediately after the owner has been added again.
        if (!_movingWithHammerTarget)
            RemoveHammerTarget();

        return base.RemoveFromWorld();
    }

    public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
    {
        _movingWithHammerTarget = true;

        try
        {
            return base.MoveTo(regionID, x, y, z, heading);
        }
        finally
        {
            _movingWithHammerTarget = false;

            if (ObjectState != eObjectState.Active)
                RemoveHammerTarget();
        }
    }

    public override bool MoveInRegion(ushort regionID, int x, int y, int z, ushort heading)
    {
        if (!base.MoveInRegion(regionID, x, y, z, heading))
            return false;

        return EnsureHammerTarget();
    }

    private void PlayHammerAnimation()
    {
        if (!IsAlive)
            return;

        if (!EnsureHammerTarget())
            return;

        foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
        {
            player.Out.SendCombatAnimation(
                this,
                _hammerTarget,
                TutorialHammerModel,
                0,
                HammerAnimationStyle,
                HammerAnimationStance,
                HammerAnimationResult,
                HammerTargetHealthPercent);
        }
    }

    private bool EnsureHammerTarget()
    {
        if (ObjectState != eObjectState.Active)
            return false;

        if (_hammerTarget == null || _hammerTarget.ObjectState == eObjectState.Deleted)
        {
            _hammerTarget = new ClientAnimationTarget();
        }

        if (_hammerTarget.ObjectState != eObjectState.Active)
        {
            if (!_hammerTarget.Create(CurrentRegionID, X, Y, Z, Heading))
            {
                RemoveHammerTarget();
                return false;
            }
        }
        else if (_hammerTarget.CurrentRegionID != CurrentRegionID
                 || _hammerTarget.X != X
                 || _hammerTarget.Y != Y
                 || _hammerTarget.Z != Z
                 || _hammerTarget.Heading != Heading)
        {
            if (_hammerTarget.CurrentRegionID == CurrentRegionID)
            {
                if (!_hammerTarget.MoveInRegion(CurrentRegionID, X, Y, Z, Heading))
                {
                    RemoveHammerTarget();
                    return false;
                }
            }
            else if (!_hammerTarget.MoveTo(CurrentRegionID, X, Y, Z, Heading))
            {
                RemoveHammerTarget();
                return false;
            }
        }

        return true;
    }

    private void RemoveHammerTarget()
    {
        if (_hammerTarget == null)
            return;

        _hammerTarget.Delete();
        _hammerTarget = null;
    }

    private void EnsureSmithEquipment()
    {
        IGameInventory inventory = Inventory;

        if (inventory?.GetItem(eInventorySlot.RightHandWeapon)?.Model == TutorialHammerModel
            && inventory.GetItem(eInventorySlot.LeftHandWeapon)?.Model == HotMetalBarModel
            && inventory.GetItem(eInventorySlot.TwoHandWeapon) == null)
        {
            SwitchWeapon(eActiveWeaponSlot.Standard);
            return;
        }

        GameNpcInventoryTemplate template = new();

        if (inventory != null)
        {
            foreach (eInventorySlot slot in GameLivingInventory.VisibleSlots)
            {
                if (slot is eInventorySlot.RightHandWeapon
                    or eInventorySlot.LeftHandWeapon
                    or eInventorySlot.TwoHandWeapon)
                {
                    continue;
                }

                DbInventoryItem item = inventory.GetItem(slot);

                if (item != null)
                    template.AddNPCEquipment(slot, item.Model, item.Color, item.Effect, item.Extension, item.Emblem);
            }
        }

        template.AddNPCEquipment(eInventorySlot.RightHandWeapon, TutorialHammerModel);
        template.AddNPCEquipment(eInventorySlot.LeftHandWeapon, HotMetalBarModel);
        Inventory = template.CloseTemplate();
        SwitchWeapon(eActiveWeaponSlot.Standard);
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
        }
    }

}
