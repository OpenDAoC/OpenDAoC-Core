using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Brain for DisplayModel (reflection) that despawns when the skeleton despawns
    /// </summary>
    public class DisplayModelBrain : BlankBrain
    {
        private GameNPC _skeletonReference;
        
        public DisplayModelBrain(GameNPC skeleton)
        {
            _skeletonReference = skeleton;
            ThinkInterval = 1000; // Check every 1 second for faster response
        }
        
        public override void Think()
        {
            base.Think();
            
            // If skeleton is gone or deleted, despawn this reflection immediately
            if (_skeletonReference == null || 
                _skeletonReference.ObjectState == GameObject.eObjectState.Deleted ||
                _skeletonReference.ObjectState == GameObject.eObjectState.Inactive)
            {
                Body?.Delete();
            }
        }
    }
}

