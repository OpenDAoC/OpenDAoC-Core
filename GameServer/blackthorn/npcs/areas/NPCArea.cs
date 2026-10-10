using DOL.AI;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.Language;
using DOL.Logging;
using Blackthorn.GS.QuestDirector;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class NPCArea : GameNPC
    {
        public NPCArea() : base() { }

        public NPCArea(ABrain brain) : base(brain) { }

        public override bool AddToWorld()
        {
            /*
            if (Brain is not NPCAreaBrain aggroBrain4)
            {
                NPCAreaBrain sbrain = new NPCAreaBrain();
                SetOwnBrain(sbrain);
            }*/

            return base.AddToWorld();
        }

        public virtual string DisplayMessage
        {
            get
            {
                return !string.IsNullOrEmpty(PackageID) ? PackageID : Name ;
            }
        }

        protected virtual bool ShouldDisplayAreaMessage(BTPlayer player)
        {
            return true;
        }
        public override void OnAfterAddToWorld()
        {
            base.OnAfterAddToWorld();

        }
        public virtual bool CanEnterArea(BTPlayer player)
        {
            return true;
        }
        public virtual void OnEnterArea(BTPlayer player)
        {
            if (!string.IsNullOrEmpty(DisplayMessage) && ShouldDisplayAreaMessage(player))
            {
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractArea.Entered", DisplayMessage),
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);

                //Changed by Apo 9. August 2010: Areas never send an screen description, but we will support it with an server property
                if (DOL.GS.ServerProperties.Properties.DISPLAY_AREA_ENTER_SCREEN_DESC)
                    player.Out.SendMessage(DisplayMessage, eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
            }
            
            // Trigger the EnterNPCArea action
            player.OnDoAction(EPlayerAction.EnterNPCArea, new EnterNPCAreaEventArgs(this));

            // Exploration-area controllers are backed by DbMob rows, so their stable
            // quest reference is the NPC InternalID rather than a DbArea ID. Keep the
            // description signal as well for special areas authored against their name.
            if (!string.IsNullOrWhiteSpace(InternalID))
                QuestDirectorNpcBehaviorService.Progress(
                    player,
                    new QuestDirectorObjectiveSignal("enter-area", AreaId: InternalID));

            if (!string.IsNullOrWhiteSpace(DisplayMessage))
                QuestDirectorNpcBehaviorService.Progress(
                    player,
                    new QuestDirectorObjectiveSignal("enter-area", AreaId: $"description:{DisplayMessage}"));
        }
        public virtual void OnLeaveArea(BTPlayer player)
        {
            if (!string.IsNullOrEmpty(DisplayMessage) && ShouldDisplayAreaMessage(player))
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractArea.Left", DisplayMessage),
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            // Trigger the LeaveNPCArea action
            player.OnDoAction(EPlayerAction.LeaveNPCArea, new LeaveNPCAreaEventArgs(this));
        }
        public override void LoadFromDatabase(DataObject obj)
        {
            base.LoadFromDatabase(obj);
        }
    }

    public class NPCArea_StaticLevel : NPCArea
    {
        public override bool AddToWorld()
        {
            bool added = base.AddToWorld();

            if (added && Brain is not NPCAreaBrain)
            {
                NPCAreaBrain brain = new();
                SetOwnBrain(brain);
            }

            return added;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            if (player == null)
                return;

            player.ApplyStaticEncounterLevel(this, LevelToUse);
            player.PlayerObjectCache.Clear();
            base.OnEnterArea(player);
        }

        public override void OnLeaveArea(BTPlayer player)
        {
            if (player == null)
                return;

            player.RemoveStaticEncounterLevel(this);
            player.PlayerObjectCache.Clear();
            base.OnLeaveArea(player);
        }
    }

    public class NPCAreaBrain :StandardMobBrain
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public override int ThinkInterval => 500;

        public override int AggroRange 
        { 
            get => base.AggroRange; 
            set => base.AggroRange = value;
        }

        HashSet<BTPlayer> entitiesInArea = new HashSet<BTPlayer>();
        public override void Think()
        {
            if (!Body.AfterAddToWorldHook)
            {
                Body.OnAfterAddToWorld();
            }
            NPCArea npcAreaBody = this.Body as NPCArea;
            if (npcAreaBody == null)
            {
                return;
            }
            foreach (GamePlayer nearbyPlayer in this.Body.GetPlayersInRadius((ushort)this.AggroRange))
            {
                try
                {
                    if (nearbyPlayer is not BTPlayer player ||
                        player.ObjectState != GameObject.eObjectState.Active ||
                        player.Client == null ||
                        !player.Client.IsPlaying ||
                        player.CurrentRegion != npcAreaBody.CurrentRegion ||
                        !npcAreaBody.CanEnterArea(player))
                    {
                        continue;
                    }

                    if (entitiesInArea.Add(player))
                    {
                        npcAreaBody.OnEnterArea(player);
                    }

                    if (this.Body is NPCArea area)
                    {
                        foreach (PlayerRewardQuestProgress progress in player.CurrentRewardQuestProgress)
                        {
                            foreach (var step in progress.Goals)
                            {
                                if (step is BlackthornQuestStep bts)
                                {
                                    bts.OnStayInsideArea(area);
                                }
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    log.Error($"NPCAreaBrain.Think() error in area '{npcAreaBody.Name}' processing player '{nearbyPlayer.Name}'", e);
                }
            }

            entitiesInArea.RemoveWhere((player) =>
            {
                bool isDisconnected =
                    player == null ||
                    player.ObjectState != GameObject.eObjectState.Active ||
                    player.Client == null ||
                    !player.Client.IsPlaying;

                bool isInDifferentRegion =
                    !isDisconnected &&
                    player.CurrentRegion != npcAreaBody.CurrentRegion;

                if (isDisconnected || isInDifferentRegion)
                {
                    // Do not send area-leave messages through a dead client or after
                    // the player has already moved to another region.
                    return true;
                }

                if (!npcAreaBody.IsWithinRadius(player, AggroRange))
                {
                    try
                    {
                        npcAreaBody.OnLeaveArea(player);
                    }
                    catch (Exception e)
                    {
                        log.Error($"NPCAreaBrain.Think() error in area '{npcAreaBody.Name}' processing player leaving '{player.Name}'", e);
                    }

                    return true;
                }

                return false;
            });
        }
    }
}
