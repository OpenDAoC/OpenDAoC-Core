using System;
using DOL.GS.AntiCheat;
using DOL.GS.ServerProperties;
using DOL.GS.Styles;

namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.UseSkill, "Handles Player Use Skill Request.", eClientStatus.PlayerInGame)]
    public class UseSkillHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            if (client.Player.ObjectState is not GameObject.eObjectState.Active || client.ClientState is not GameClient.eClientState.Playing)
                return;

            if (client.Version >= GameClient.eClientVersion.Version1124)
            {
                if (client.Player.IsPositionUpdateFromPacketAllowed())
                {
                    float x = packet.ReadFloatLowEndian();
                    float y = packet.ReadFloatLowEndian();
                    float z = packet.ReadFloatLowEndian();
                    client.Player.CurrentSpeed = (short) packet.ReadFloatLowEndian();
                    client.Player.Heading = packet.ReadShort();
                    client.Player.OnPositionUpdateFromPacket(new(x, y, z));
                }
            }

            int flagSpeedData = packet.ReadShort();
            int index = packet.ReadByte();
            int type = packet.ReadByte();
            GamePlayer player = client.Player;

            // Commenting out. 'flagSpeedData' doesn't vary with movement speed, and this stops the player for a fraction of a second.
            //if ((flagSpeedData & 0x200) != 0)
            //    player.CurrentSpeed = (short)(-(flagSpeedData & 0x1ff)); // backward movement
            //else
            //    player.CurrentSpeed = (short)(flagSpeedData & 0x1ff); // forward movement

            player.IsStrafing = (flagSpeedData & 0x4000) != 0;
            player.TargetInView = (flagSpeedData & 0xa000) != 0; // why 2 bits? that has to be figured out
            player.GroundTargetInView = ((flagSpeedData & 0x1000) != 0);

            var snap = player.GetAllUsableSkills();
            Skill sk = null;
            Skill sksib = null;

            // we're not using a spec !
            if (type > 0)
            {
                // find the first non-specialization index.
                int begin = Math.Max(0, snap.FindIndex(it => (it.Item1 is Specialization) == false));

                // are we in list ?
                if (index + begin < snap.Count)
                {
                    sk = snap[index + begin].Item1;
                    sksib = snap[index + begin].Item2;
                }
            }
            else
            {
                // mostly a spec !
                if (index < snap.Count)
                {
                    sk = snap[index].Item1;
                    sksib = snap[index].Item2;
                }
            }

            ActionTimingMonitor.Record(
                client,
                packet,
                ActionTimingKind.Skill,
                (byte)index,
                (byte)type,
                name: sk?.Name,
                outcome: sk == null ? ActionTimingOutcome.Rejected : ActionTimingOutcome.Accepted,
                resolvedSkill: sk);

            // we really got a skill !
            if (sk == null)
            {
                player.Out.SendMessage("Skill is not implemented.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            // [BT] Casting sequence.
            bool awaitingSequenceInput = player.castingComponent.AwaitingSequenceInput;

            if (awaitingSequenceInput && sk is not Style && Properties.ALLOW_SPELL_SEQUENCES)
            {
                player.castingComponent.HandleBinding(sk, sksib);
                return;
            }

            // See what we should do depending on skill type !
            if (sk is Specialization specialization)
            {
                ISpecActionHandler handler = SkillBase.GetSpecActionHandler(specialization.KeyName);
                handler?.Execute(specialization, player);
            }
            else if (sk is Ability ability)
                player.castingComponent.RequestUseAbility(ability);
            else if (sk is Spell spell && sksib is SpellLine spellLine)
            {
                if (player.castingComponent.AwaitingSequenceInput && Properties.ALLOW_SPELL_SEQUENCES)
                {
                    player.castingComponent.HandleBinding(spell, spellLine);
                    return;
                }

                player.CastSpell(spell, spellLine);
            }
            else if (sk is Style style)
            {
                // [BT] A style granted by bolster stays listed until the launcher swaps the bolster
                // quickbars out, but only works while the bolster is live.
                if (!BolsterSkills.CanUse(player, style))
                {
                    player.Out.SendMessage($"You need your bolster to use {style.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (player.styleComponent.AwaitingBackupInput && Properties.ALLOW_AUTO_BACKUP_STYLES)
                {
                    player.styleComponent.AwaitingBackupInput = false;

                    if (!Properties.ALLOW_NON_ANYTIME_BACKUP_STYLES && (style.AttackResultRequirement != Style.eAttackResultRequirement.Any || style.OpeningRequirementType == Style.eOpening.Positional))
                    {
                        player.Out.SendMessage($"You must use an anytime style as your backup.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    bool success = player.styleComponent.CreateAutomaticBackupStyleKey(style, out var key, out string outputReason);
                    if (!success)
                    {
                        player.Out.SendMessage($"Failed to set automatic backup style: {outputReason}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    player.Out.SendMessage(outputReason, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.styleComponent.AutomaticBackupStyleMap[key] = style;

                    if (player is BTPlayer btPlayer)
                        btPlayer.OnDoAction(EPlayerAction.ConfigureBackupStyle, EventArgs.Empty);

                    return;
                }

                player.styleComponent.ExecuteWeaponStyle(style);
            }
        }
    }
}
