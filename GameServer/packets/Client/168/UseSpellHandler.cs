using System.Collections.Generic;
using System.Reflection;
using DOL.GS.AntiCheat;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS.PacketHandler.Client.v168
{
    /// <summary>
    /// Handles spell cast requests from client
    /// </summary>
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.UseSpell, "Handles Player Use Spell Request.", eClientStatus.PlayerInGame)]
    public class UseSpellHandler : PacketHandler
    {
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            if (client.Player.ObjectState is not GameObject.eObjectState.Active || client.ClientState is not GameClient.eClientState.Playing)
                return;

            int flagSpeedData;
            int spellLevel;
            int spellLineIndex;

            using var measure = BTUtils.MeasurePerformance("UseSpell", 50);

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

                flagSpeedData = packet.ReadShort();
                spellLevel = packet.ReadByte();
                spellLineIndex = packet.ReadByte();
                // Two bytes at end, not sure what for.
            }
            else
            {
                flagSpeedData = packet.ReadShort();
                ushort heading = packet.ReadShort();

                if (client.Version > GameClient.eClientVersion.Version171)
                {
                    if (client.Player.IsPositionUpdateFromPacketAllowed())
                    {
                        int xOffsetInZone = packet.ReadShort();
                        int yOffsetInZone = packet.ReadShort();
                        int currentZoneID = packet.ReadShort();
                        int realZ = packet.ReadShort();

                        Zone newZone = WorldMgr.GetZone((ushort)currentZoneID);

                        if (newZone == null)
                            Log.Warn($"Unknown zone in UseSpellHandler: {currentZoneID} player: {client.Player.Name}");
                        else
                        {
                            float x = newZone.XOffset + xOffsetInZone;
                            float y = newZone.YOffset + yOffsetInZone;
                            float z = realZ;
                            client.Player.OnPositionUpdateFromPacket(new(x, y, z));
                        }
                    }
                }

                spellLevel = packet.ReadByte();
                spellLineIndex = packet.ReadByte();
                client.Player.Heading = heading;
            }

            GamePlayer player = client.Player;

            // Commenting out. 'flagSpeedData' doesn't vary with movement speed, and this stops the player for a fraction of a second.
            //if ((flagSpeedData & 0x200) != 0)
            //	player.CurrentSpeed = (short)(-(flagSpeedData & 0x1ff)); // backward movement
            //else
            //	player.CurrentSpeed = (short)(flagSpeedData & 0x1ff); // forward movement

            player.IsStrafing = (flagSpeedData & 0x4000) != 0;
            player.TargetInView = (flagSpeedData & 0xa000) != 0; // why 2 bits? that has to be figured out
            player.GroundTargetInView = (flagSpeedData & 0x1000) != 0;

            GetSkill(player, spellLineIndex, spellLevel, out Skill sk, out SpellLine sl, measure);
            bool actionAccepted = sk != null && (sk is not Spell || sl != null);
            ActionTimingMonitor.Record(
                client,
                packet,
                ActionTimingKind.Spell,
                (byte)spellLineIndex,
                (byte)spellLevel,
                name: sk?.Name,
                outcome: actionAccepted ? ActionTimingOutcome.Accepted : ActionTimingOutcome.Rejected,
                resolvedSkill: sk);

            if (sk is Spell spell && sl != null)
            {
                // [BT] castsequence
                if (player.castingComponent.AwaitingSequenceInput && Properties.ALLOW_SPELL_SEQUENCES)
                {
                    player.castingComponent.HandleBinding(spell, sl);
                    return;
                }

                measure.Start($"CastSpell");
                player.CastSpell(spell, sl);
                measure.End($"CastSpell");
            }
            else if (sk is Styles.Style style)
                player.styleComponent.ExecuteWeaponStyle(style);
            else if (sk is Ability ability)
                player.castingComponent.RequestUseAbility(ability);
            else
            {
                if (Log.IsWarnEnabled)
                    Log.Warn($"Client <{player.Client.Account.Name}> requested incorrect spell at level {spellLevel} in spell-line {(sl == null || sl.Name == null ? "unknown" : sl.Name)}");

                player.Out.SendMessage($"Error : Spell (Line {spellLineIndex}, Level {spellLevel}) can't be resolved...", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
            }
        }

        private static void GetSkill(GamePlayer player, int spellLineIndex, int spellLevel, out Skill sk, out SpellLine sl, PerformanceMeasurer measure)
        {
            sk = null;
            sl = null;

            measure.Start($"GetAllUsableListSpells");
            var snap = player.GetAllUsableListSpells();
            measure.End($"GetAllUsableListSpells");

            if (spellLineIndex >= snap.Count)
                return;

            int index = -1;
            List<Skill> skills = snap[spellLineIndex].Item2;

            for (int i = 0; i < skills.Count; i++)
            {
                Skill skill = skills[i];

                if (skill is Spell spell && spell.Level == spellLevel)
                {
                    index = i;
                    break;
                }

                if (skill is Styles.Style style && style.SpecLevelRequirement == spellLevel)
                {
                    index = i;
                    break;
                }

                if (skill is Ability ability && ability.SpecLevelRequirement == spellLevel)
                {
                    index = i;
                    break;
                }
            }

            if (index > -1)
                sk = snap[spellLineIndex].Item2[index];

            sl = snap[spellLineIndex].Item1;
        }
    }
}
