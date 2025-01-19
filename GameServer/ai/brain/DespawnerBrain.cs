using DOL.GS;

namespace DOL.AI.Brain
{
    public class DespawnerBrain : BlankBrain
    {
        public override void Think()
        {
            base.Think();
            if(Body.SpawnTick + 300000 < GameLoop.GameLoopTime)
                Body.Delete();
        }
    }
}