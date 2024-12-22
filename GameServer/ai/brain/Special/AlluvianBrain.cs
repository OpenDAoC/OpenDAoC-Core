using System.Threading;
using DOL.GS;

namespace DOL.AI.Brain
{
	/// <summary>
	/// The brains for alluvian mobs. No need to manually assign this.
	/// /mob create DOL.GS.Alluvian and this will be attached automatically.
	/// </summary>
	public class AlluvianBrain : StandardMobBrain
	{
        private static int _counter;
        
		/// <summary>
		/// Determine if we have more than 12 counted, then decrement, or mob spawn
		/// </summary>
		public override void Think()
		{
			Alluvian mob = Body as Alluvian;
            if (Interlocked.Increment(ref _counter) > 12)
            {
                // Decrement the counter back if the limit is exceeded
                Interlocked.Decrement(ref _counter);
            }
            else
            {
                // Spawn a new globule
                mob.SpawnGlobule();
            }
			base.Think();
		}
	}
}
