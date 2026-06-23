using DOL.Database;

namespace DOL.GS.PacketHandler.Client.v168
{
	[PacketHandler(PacketHandlerType.TCP, eClientPackets.RegionListRequest, "Handles sending the region overview", eClientStatus.None)]
	public class RegionListRequestHandler : PacketHandler
	{
		protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
		{
			int slot = packet.ReadByte();
			if (!client.TryGetCharacterSelectSlot(slot, out int accountSlot))
			{
				if (slot >= 0x14)
					accountSlot = slot + 300 - 0x14;
				else if (slot >= 0x0A)
					accountSlot = slot + 200 - 0x0A;
				else
					accountSlot = slot + 100;

				accountSlot += client.CharacterPage == 2 ? 10 : 0;
			}

			DbCoreCharacter character = null;
			DbCoreCharacter[] characters = client.Account.Characters;

			if (characters != null)
			{
				for (int i = 0; i < characters.Length; i++)
				{
					if (characters[i] != null && characters[i].AccountSlot == accountSlot)
					{
						character = characters[i];
						break;
					}
				}
			}

			if (character == null)
				return;

			client.Out.SendRegions((ushort)character.Region);
		}
	}
}
