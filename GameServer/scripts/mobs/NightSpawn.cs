using System;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS;

namespace DOL.GS
{
    public class NightSpawn : GameNPC
    {
        public override bool AddToWorld()
        {
            NightSpawnBrain sBrain = new NightSpawnBrain();
            if (NPCTemplate != null)
            {
                sBrain.AggroLevel = NPCTemplate.AggroLevel;
                sBrain.AggroRange = NPCTemplate.AggroRange;
            }
            SetOwnBrain(sBrain);
            base.AddToWorld();
            return true;
        }

        [ScriptLoadedEvent]
        public static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Night mobs initialising...");
        }
    }
}

namespace DOL.AI.Brain
{
    public class NightSpawnBrain : StandardMobBrain
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        ushort oldModel;
        GameNPC.eFlags oldFlags;
        bool changed;

        public override void Think()
        {
            if (!Body.InCombat) {
                if (!Body.CurrentRegion.IsNightTime)
                {
                    if (!changed)
                    {
                        oldFlags = Body.Flags;
                        Body.Flags |= GameNPC.eFlags.CANTTARGET;
                        Body.Flags |= GameNPC.eFlags.DONTSHOWNAME;
                        Body.Flags |= GameNPC.eFlags.PEACE;

                        if (oldModel == 0)
                        {
                            oldModel = Body.Model;
                        }

                        Body.Model = 1;

                        changed = true;
                    }
                }
                if (Body.CurrentRegion.IsNightTime)
                {
                    if (changed)
                    {
                        Body.Flags = oldFlags;
                        Body.Model = oldModel;
                        changed = false;
                    }
                    
                    if (Body.Name == "shadow")
                        Body.Flags |= GameNPC.eFlags.GHOST;
                }
            }

            base.Think();
        }
    }
}