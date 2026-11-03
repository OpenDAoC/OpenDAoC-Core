using DOL.GS;

namespace DOL.AI.Brain;

public class TurretMainPetState_WAKING_UP : StandardMobState_WAKING_UP
{
    public TurretMainPetState_WAKING_UP(ControlledMobBrain brain) : base(brain)
    {
        brain.WalkState = eWalkState.Stay;
    }
}
