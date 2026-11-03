using DOL.GS;

namespace DOL.AI.Brain
{
    public class DespawnerBrain : BlankBrain
    {
        private const long DESPAWN_TIME_MS = 120000; // 2 minutes in milliseconds
        
        public override void Think()
        {
            base.Think();
            // Despawn after exactly 2 minutes (120000ms) from when the NPC was added to the world
            if (Body != null && Body.SpawnTick > 0 && GameLoop.GameLoopTime >= Body.SpawnTick + DESPAWN_TIME_MS)
            {
                Body.Delete();
            }
        }
    }
}