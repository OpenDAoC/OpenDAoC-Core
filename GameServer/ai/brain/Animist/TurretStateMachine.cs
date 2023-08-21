using DOL.GS;

namespace DOL.AI.Brain;

public class TurretMainPetState_WAKING_UP : StandardMobState_WAKING_UP
{
    public TurretMainPetState_WAKING_UP(ControlledNpcBrain brain) : base(brain)
    {
        StateType = eFSMStateType.WAKING_UP;
        brain.WalkState = eWalkState.Stay;
    }
}