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
    }
}
