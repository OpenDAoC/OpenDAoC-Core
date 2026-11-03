using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using System.Reflection;

namespace Blackthorn.GS
{
    /// <summary>
    /// Brain for the BattleGuardianNPC that handles finding enemy monsters and combat behavior
    /// </summary>
    public class BattleGuardianBrain : StandardMobBrain
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
  
        
        /// <summary>
        /// Creates a new BattleGuardianBrain
        /// </summary>
        public BattleGuardianBrain() : base()
        {
            ThinkInterval = 1500; // Think more frequently than standard mobs
            AggroLevel = 100;
            AggroRange = 1000;
        }

        /// <summary>
        /// Called when the brain starts
        /// </summary>
        public override bool Start()
        {
            if (!base.Start())
                return false;
            return true;
        }

        /// <summary>
        /// Called when the brain stops
        /// </summary>
        public override bool Stop()
        {
            if (!base.Stop())
                return false;
            
            
            return true;
        }

        /// <summary>
        /// The main think method for this brain
        /// </summary>
        public override void Think()
        {
            // If the NPC is dead, don't think
            if (!Body.IsAlive || Body.ObjectState != GameObject.eObjectState.Active)
                return;
            
            BattleGuardianNPC guardian = Body as BattleGuardianNPC;
            if (guardian == null)
                return;

            this.Body.Say($"I think {FSM.GetCurrentState()}");
            base.Think();
        }

     
    }
}
