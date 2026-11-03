using DOL.AI.Brain;

namespace DOL.GS
{
    public class GameGroupBoss : GameEpicBoss
    {
        public override bool AddToWorld()
        {
            if (Brain is StandardMobBrain brain && brain.RaidEncounter == null)
                brain.RaidEncounter = new(brain);

            return base.AddToWorld();
        }
    }
}
