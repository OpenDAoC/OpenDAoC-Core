using System.IO;
using DOL.GS.PacketHandler;

namespace DOL.GS.AntiCheat
{
    /// <summary>
    /// Backwards-compatible trailer appended by the patched 1.127 client:
    /// ASCII "BT" followed by a little-endian uint32 monotonic millisecond tick.
    /// </summary>
    public static class ActionTimingPacketTelemetry
    {
        public const int TrailerSize = 6;
        /// <summary>"BH", previous hold (u16 LE), flags: sent just before the trailer by clients with key telemetry.</summary>
        public const int KeyBlockSize = 5;
        public const ushort HoldUnknown = 0xFFFF;
        private const byte FlagPreviousHoldValid = 0x01;
        private const byte FlagFromKey = 0x02;
        private const byte FlagFromMouse = 0x04;
        private const byte FlagInjectedKnown = 0x08;
        private const byte FlagInjected = 0x10;
        public const int SkillAndSpellBasePayloadSize = 22;

        public static bool TryReadClientTimestamp(
            GSPacketIn packet,
            out uint timestampMs,
            int minimumBasePayloadSize = SkillAndSpellBasePayloadSize)
        {
            timestampMs = 0;
            if (packet == null || packet.Length < minimumBasePayloadSize + TrailerSize)
                return false;

            long originalPosition = packet.Position;
            try
            {
                packet.Seek(-TrailerSize, SeekOrigin.End);
                if (packet.ReadByte() != 'B' || packet.ReadByte() != 'T')
                    return false;

                timestampMs = packet.ReadIntLowEndian();
                return true;
            }
            finally
            {
                packet.Position = originalPosition;
            }
        }

        /// <summary>
        /// Key telemetry a patched game1127.dll adds before the timestamp trailer
        /// (apps/launcher/native/btui-ingame/tools/game1127/key_telemetry). Absent on other clients.
        /// </summary>
        public static bool TryReadKeyTelemetry(
            GSPacketIn packet,
            out ActionTimingKeyTelemetry telemetry,
            int minimumBasePayloadSize = SkillAndSpellBasePayloadSize)
        {
            telemetry = default;
            if (packet == null || packet.Length < minimumBasePayloadSize + KeyBlockSize + TrailerSize)
                return false;

            long originalPosition = packet.Position;
            try
            {
                packet.Seek(-(KeyBlockSize + TrailerSize), SeekOrigin.End);
                if (packet.ReadByte() != 'B' || packet.ReadByte() != 'H')
                    return false;

                ushort hold = packet.ReadShortLowEndian();
                byte flags = (byte)packet.ReadByte();
                telemetry = new ActionTimingKeyTelemetry(
                    (flags & FlagPreviousHoldValid) != 0 && hold != HoldUnknown ? hold : -1,
                    (flags & FlagFromKey) != 0,
                    (flags & FlagFromMouse) != 0,
                    (flags & FlagInjectedKnown) != 0,
                    (flags & (FlagInjectedKnown | FlagInjected)) == (FlagInjectedKnown | FlagInjected));
                return true;
            }
            finally
            {
                packet.Position = originalPosition;
            }
        }
    }
}
