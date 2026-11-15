using DOL.GS.Keeps;

namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.PlayerTarget, "Handle Player Target Change.", eClientStatus.PlayerInGame)]
    public class PlayerTargetHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            ushort targetId = packet.ReadShort();
            ushort flags = packet.ReadShort();

            /*
             * 0x8000 = 'examine' bit
             * 0x4000 = LOS1 bit; is 0 if no LOS
             * 0x2000 = LOS2 bit; is 0 if no LOS
             * 0x0001 = players attack mode bit (not targets!)
             */

            ChangeTarget(client.Player, targetId, (flags & (0x4000 | 0x2000)) != 0, (flags & 0x8000) != 0);
        }

        private static void ChangeTarget(GamePlayer actionSource, ushort newTargetId, bool targetInView, bool examineTarget)
        {
            GameObject target = actionSource.CurrentRegion.GetObject(newTargetId);

            if (newTargetId > 0 && !actionSource.IsWithinRadius(target, WorldMgr.VISIBILITY_DISTANCE))
            {
                actionSource.Out.SendObjectDelete(newTargetId);
                target = null;
            }

            bool targetChanged = actionSource.TargetObject != target;

            // The inventory window closes itself when the player changes target.
            // This is a good opportunity to call RemoveObserver on the currently active inventory object.
            if (targetChanged)
            {
                actionSource.ActiveInventoryObject?.RemoveObserver(actionSource);
                actionSource.ActiveInventoryObject = null;

                // Stop BT UI live updates for the house vault / consignment merchant previously targeted.
                (actionSource.TargetObject as GameHouseVault)?.RemoveWebObserver(actionSource);
                (actionSource.TargetObject as GameConsignmentMerchant)?.RemoveWebObserver(actionSource);
            }

            // [BT]
            if (target != null && target.Name != actionSource.Name)
            {
               // actionSource.Out.SendChangeTarget(actionSource);
            }

            if (target is GameKeepComponent component &&
                component.Keep != null &&
                component.Skin is
                    (int)GameKeepComponent.eComponentSkin.WallInclined or
                    (int)GameKeepComponent.eComponentSkin.WallInclined2 or
                    (int)GameKeepComponent.eComponentSkin.WallAngle or
                    (int)GameKeepComponent.eComponentSkin.WallAngleInternal or
                    (int)GameKeepComponent.eComponentSkin.WallHalfAngle or
                    (int)GameKeepComponent.eComponentSkin.Wall or
                    (int)GameKeepComponent.eComponentSkin.WallWithDoorLow or
                    (int)GameKeepComponent.eComponentSkin.WallWithDoorHigh or
                    (int)GameKeepComponent.eComponentSkin.WallInclinedLow)
            {
                actionSource.Out.SendMessage("A hole can be made in this wall!", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }

            // [BT]
            if (target is GameKeepComponent keepComponent)
            {
                if (keepComponent.FakeTargetNPC != null)
                {
                    actionSource.TargetObject = keepComponent.FakeTargetNPC;
                    actionSource.TargetInView = true;

                    actionSource.Out.SendChangeTarget(keepComponent.FakeTargetNPC);
                    return;
                } else
                {
                   // actionSource.Say($"Not found :(");
                }
            }

            actionSource.TargetObject = target;
            actionSource.TargetInView = targetInView;

            // Let the BT UI know when a viewable house vault is newly selected so it can (re)fetch the
            // vault's contents if that window is open, and register the player for live updates to it.
            if (targetChanged && target is GameHouseVault houseVault && actionSource is BTPlayer btp && houseVault.CanView(actionSource))
            {
                houseVault.AddWebObserver(actionSource);
                btp.WebSocket.SendHouseVaultSelected(houseVault);
            }

            // Same for consignment merchants: registration and live updates require permission to manage items.
            if (targetChanged && target is GameConsignmentMerchant merchant && actionSource is BTPlayer cmBtp && merchant.HasPermissionToMove(actionSource))
            {
                merchant.AddWebObserver(actionSource);
                cmBtp.WebSocket.SendConsignmentMerchantSelected(merchant);
            }

            if (target != null)
            {
                // Send target message text only if 'examine' bit is set.
                if (examineTarget)
                {
                    foreach (string message in target.GetExamineMessages(actionSource))
                        actionSource.Out.SendMessage(message, eChatType.CT_Action, eChatLoc.CL_SystemWindow);

                    // GMs see what an NPC Director NPC is for (its group and the quests that use it).
                    if (target is GameNPC directorNpc && actionSource.Client.Account.PrivLevel > (uint)ePrivLevel.Player)
                    {
                        foreach (string message in global::Blackthorn.GS.NpcDirector.NpcDirectorCheck.GetExamineLines(directorNpc))
                            actionSource.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }

                    // The client examines player objects on right-click instead of sending
                    // ObjectInteractRequest. Player dummies still need their configuration menu.
                    if (target is TrainingDummyPlayer dummy)
                        dummy.Interact(actionSource);

                    // Race to 50 blocks most interaction with non-racers, so call it out in a color that stands out.
                    if (target is GamePlayer targetPlayer && CharacterModeRules.IsRaceTo50(targetPlayer))
                    {
                        actionSource.Out.SendMessage($"You target [{targetPlayer.GetName(0, false)}] who is doing a Race to 50.",
                            eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }
                }

                // No LOS message. Not sure which bit to use so use both.
                if (!targetInView)
                    actionSource.Out.SendMessage("Target is not in view.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (target is not GamePlayer)
                    ClientService.UpdateObjectForPlayer(actionSource, target);

                // Unstealth if anything is targeted while we're in combat mode. Exclude archers as they should be allowed to change target without losing stealth.
                if (actionSource.ActiveWeaponSlot is not eActiveWeaponSlot.Distance && actionSource.IsAttacking && actionSource.IsStealthed)
                    actionSource.Stealth(false);
            }

            if (actionSource.IsPraying)
            {
                if (target is not GameGravestone gravestone || !gravestone.InternalID.Equals(actionSource.InternalID))
                {
                    actionSource.Out.SendMessage("You are no longer targeting your grave. Your prayers fail.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    actionSource.PrayTimerStop();
                }
            }
        }
    }
}
