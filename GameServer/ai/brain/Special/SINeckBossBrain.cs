
namespace DOL.AI.Brain
{
    public class SINeckBossBrain : StandardMobBrain
    {
        public override void Think()
        {

            if (!Body.InCombatInLast(60 * 1000) && Body.InCombatInLast(65 * 1000)) // 60 seconds
            {
                Body.Say("Cowards..");
                Body.Delete();
            }
            base.Think();
        }
    }
}