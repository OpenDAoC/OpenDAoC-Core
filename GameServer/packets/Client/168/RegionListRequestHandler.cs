using DOL.Database;

namespace DOL.GS.PacketHandler.Client.v168
{
	[PacketHandler(PacketHandlerType.TCP, eClientPackets.RegionListRequest, "Handles sending the region overview", eClientStatus.None)]
	public class RegionListRequestHandler : PacketHandler
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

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

			// A character saved inside an instance (a time trial, say) points at a region
			// that no longer exists after a restart. SendRegions sends nothing for it and the
			// client waits at character select forever, so send it to its bind point first,
			// as loading into the world would.
			Region region = WorldMgr.GetRegion((ushort)character.Region);
			if (region == null || region.GetZone(character.Xpos, character.Ypos) == null)
			{
				if (log.IsWarnEnabled)
					log.Warn($"Character {character.Name} was saved in missing region {character.Region} ({character.Xpos}, {character.Ypos}); moving to bind point.");
				character.Region = character.BindRegion;
				character.Xpos = character.BindXpos;
				character.Ypos = character.BindYpos;
				character.Zpos = character.BindZpos;
				character.Direction = character.BindHeading;
				GameServer.Database.SaveObject(character);
			}

			client.Out.SendRegions((ushort)character.Region);
		}
	}
}
