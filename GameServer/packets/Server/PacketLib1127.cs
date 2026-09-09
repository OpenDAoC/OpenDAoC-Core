using System;
using System.Collections.Generic;
using Blackthorn.GS;
using DOL.GS.Commands;
using DOL.GS.Keeps;

namespace DOL.GS.PacketHandler
{
    [PacketLib(1127, GameClient.eClientVersion.Version1127)]
    public class PacketLib1127 : PacketLib1126
    {
        public PacketLib1127(GameClient client) : base(client) { }

        /// 1127 login granted packet unchanged, work around for server type
        public override void SendLoginGranted(byte color)
        {
            byte serverId = 0x05;
             
            /* empty: commented out 14th march 2026, due to being replaced by our new system
            if (m_gameClient.Player is BTPlayer player)
            {
                // serverId += (byte)(player.Specs.FirstOrDefault(s => s.Active)?.SpecId - 1 ?? 0); 
                if (player.Client.Account.ActiveSpecId > 0)
                {
                    serverId += (byte)(player.Client.Account.ActiveSpecId - 1);
                }
            }*/

            // work around for character screen bugs when server type sent as 00 but player doesnt have a realm
            // 0x07 allows for characters in all realms
            using (var pak = PooledObjectFactory.GetForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.LoginGranted)))
            {
                pak.WritePascalString(m_gameClient.Account.Name);
                pak.WritePascalString(GameServer.Instance.Configuration.ServerNameShort); //server name
                pak.WriteByte(serverId); //Server ID, seems irrelevant
                var type = color == 0 ? 7 : color;
                pak.WriteByte((byte)type); // 00 normal type?, 01 mordred type, 03 gaheris type, 07 ywain type
                pak.WriteByte(0x00); // Trial switch 0x00 - subbed, 0x01 - trial acc
                SendTCP(pak);
            }
        }

        public override void SendMessage(string msg, eChatType type, eChatLoc loc)
        {
            SnoopManager.CheckAndBroadcast(m_gameClient.Player, msg, type, loc);

            // Popup messages are interactive NPC/dialogue windows, not chat log output.
            // A disabled chat category must not make those windows disappear entirely.
            if (loc is not eChatLoc.CL_PopupWindow && m_gameClient.DisabledChatTypes.Contains(type))
                return;

            SendRawMessage(msg, type, loc);
            DOL.GS.API.Realtime.CommandCenterBridge.NotifyDelivered(m_gameClient, msg, type, loc);
            DOL.GS.API.Realtime.LauncherChatBridge.NotifyDelivered(m_gameClient, msg, type, loc);
        }

        public override void SendRawMessage(string msg, eChatType type, eChatLoc loc)
        {
            if (m_gameClient.ClientState is GameClient.eClientState.CharScreen)
                return;
            if (m_gameClient.Player is BTPlayer btp && btp.BTPlayerType == BTPlayerType.LoadTestWizard) return;

            var pak = PooledObjectFactory.GetForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Message));
            pak.WriteByte((byte) type);

            // The @@ prefix seems to be technically needed only for the send reply feature.
            // Otherwise the client is able to print to the correct window based on eChatType.
            // We're keeping it here in case something else still needs it (more research needed).
            if (type is eChatType.CT_Send)
                pak.WriteNonNullTerminatedString("@@");
            else if (loc is eChatLoc.CL_PopupWindow)
                pak.WriteNonNullTerminatedString("##");

            pak.WriteString(DOL.GS.API.Realtime.LauncherChatBridge.StripLauncherOnlyMarkup(msg));
            SendTCP(pak);
        }

        public override void SendHookPointStore(GameKeepHookPoint hookPoint)
        {
            using (var pak = PooledObjectFactory.GetForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.KeepComponentHookpointStore)))
            {
                HookPointInventory inventory;

                if (hookPoint.ID > 0x80)
                    inventory = HookPointInventory.YellowHPInventory; // oil
                else if (hookPoint.ID > 0x60)
                    inventory = HookPointInventory.GreenHPInventory; // big siege
                else if (hookPoint.ID > 0x40)
                    inventory = HookPointInventory.LightGreenHPInventory; // small siege
                else if (hookPoint.ID > 0x20)
                    inventory = HookPointInventory.BlueHPInventory; // npc
                else
                    inventory = HookPointInventory.RedHPInventory; // guard

                var items = inventory.GetAllItems();
                int count = Math.Min(items.Count, 30); // client caps at 0x1e

                // 1127 header: count, unknown/ref byte, argA, argB, argC, keepId, componentId, hookPointId
                pak.WriteByte((byte)count);
                pak.WriteByte(0);    // unknown/ref
                pak.WriteByte(1);    // argA
                pak.WriteByte(1);    // argB
                pak.WriteByte(1);    // argC
                pak.WriteShortLowEndian((ushort)hookPoint.Component.Keep.KeepID);
                pak.WriteShortLowEndian((ushort)hookPoint.Component.ID);
                pak.WriteShortLowEndian((ushort)hookPoint.ID);

                int i = 0;
                foreach (HookPointItem item in items)
                {
                    if (i >= count) break;

                    // Row format matches the 1125+ merchant item serialization.
                    // HookPointItem fields are mapped as follows:
                    //   level        = upper byte of Flag (encodes display/type class)
                    //   value1       = lower byte of Flag
                    //   SPD_ABS      = 0 (not applicable)
                    //   hand         = 0 (not applicable)
                    //   type_damage|objecttype = 0 (not applicable)
                    //   usable       = 0 (0 = usable/purchasable in 1127 client)
                    //   weight       = 0
                    //   price        = Gold
                    //   model        = Icon
                    //   name         = Name
                    pak.WriteByte((byte)i);
                    pak.WriteByte((byte)(item.Flag >> 8));       // level field — upper byte of Flag
                    pak.WriteByte((byte)(item.Flag & 0xFF));     // value1/DPS_AF field — lower byte of Flag
                    pak.WriteByte(0);                            // SPD_ABS
                    pak.WriteByte(0);                            // hand
                    pak.WriteByte(0);                            // type_damage | object_type
                    pak.WriteByte(0);                            // usable/display flag (0 = usable)
                    pak.WriteShortLowEndian(0);                  // weight
                    pak.WriteIntLowEndian((uint)item.Gold);      // price
                    pak.WriteShortLowEndian(item.Icon);          // model
                    pak.WritePascalStringIntLE(item.Name); // fixed 48-byte null-padded name

                    i++;
                }

                SendTCP(pak);
            }
        }

        public override void SendWarmapBonuses()
		{
			GamePlayer player = m_gameClient.Player;
			if (player == null)
				return;

			eRealm darknessFallsOwner = NPCArea_ZonePoint_DF.DarknessFallOwner;
			int realmKeeps = GameServer.KeepManager.GetKeepCountByRealm(player.Realm);
			using (var pak = PooledObjectFactory.GetForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.WarmapBonuses)))
			{
				pak.WriteByte((byte)realmKeeps);
				byte relics = (byte)((RelicMgr.GetRelicCount(player.Realm, eRelicType.Magic) << 4) | RelicMgr.GetRelicCount(player.Realm, eRelicType.Strength));
				pak.WriteByte(relics);
				pak.WriteByte((byte)darknessFallsOwner);
				pak.WriteByte((byte)0); // unused on BT (RealmTowers)
				pak.WriteByte((byte)0); // unused on BT (OwnerDFTowers)
				SendTCP(pak);
			}
		}

        public override void SendWarmapUpdate(ICollection<IGameKeep> list)
		{
			if (m_gameClient.Player == null) return;

			using (var pak = PooledObjectFactory.GetForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.WarMapClaimedKeeps)))
			{
				int KeepCount = 0;
				int TowerCount = 0;
				foreach (AbstractGameKeep keep in list)
				{
					// New Agramon tower are counted as keep
					if (keep is GameKeep || (keep.KeepID & 0xFF) > 150)
						KeepCount++;
					else
						TowerCount++;
				}

				// Flame on relic temples. Intermediate bits unknown / unnecessary.
				// Castle Excalibur  = 1 << 1
				// Castle Myrddin    = 1 << 3
				// Mjollner Faste    = 1 << 5
				// Grallarhorn Faste = 1 << 7
				// Dun Lamfhota      = 1 << 9
				// Dun Dagda         = 1 << 11
				pak.WriteShort(RelicGateMgr.GetTempleFlameMask());

				pak.WriteByte((byte)KeepCount);
				pak.WriteByte((byte)TowerCount);
				byte albStr = 0;
				byte hibStr = 0;
				byte midStr = 0;
				byte albMagic = 0;
				byte hibMagic = 0;
				byte midMagic = 0;

				static byte GetRelicWarmapByte(GameRelic relic)
                {
                    AbstractGameKeep controllingKeep = relic.CurrentRelicPad?.GetControllingKeep();

                    // Not inside a keep: show it on the current realm's temple.
                    if (controllingKeep == null || controllingKeep is not GameKeep)
                        return (byte)relic.Realm;

                    int keepId = controllingKeep.KeepID;
                    int id = keepId & 0xFF;
                    int tower = keepId >> 8;
                    int map = (id / 25) - 1;
                    int index = id - (map * 25 + 25);

                    if (tower != 0)
                        return (byte)relic.Realm;

                    if (index < 0 || index > 6)
                        return (byte)relic.Realm;

                    byte baseId = controllingKeep.OriginalRealm switch
                    {
                        eRealm.Albion => 62,
                        eRealm.Midgard => 82,
                        eRealm.Hibernia => 107,
                        _ => (byte)relic.Realm
                    };

                    return (byte)(baseId + index);
                }

				foreach (GameRelic relic in RelicMgr.GetRelics())
				{
					byte relicLocation = GetRelicWarmapByte(relic);
					switch (relic.OriginalRealm)
					{
						case eRealm.Albion:
							if (relic.RelicType == eRelicType.Strength)
							{
								albStr = relicLocation;
							}
							if (relic.RelicType == eRelicType.Magic)
							{
								albMagic = relicLocation;
							}
							break;
						case eRealm.Hibernia:
							if (relic.RelicType == eRelicType.Strength)
							{
								hibStr = relicLocation;
							}
							if (relic.RelicType == eRelicType.Magic)
							{
								hibMagic = relicLocation;
							}
							break;
						case eRealm.Midgard:
							if (relic.RelicType == eRelicType.Strength)
							{
								midStr = relicLocation;
							}
							if (relic.RelicType == eRelicType.Magic)
							{
								midMagic = relicLocation;
							}
							break;
					}
				}
				pak.WriteByte(albStr);
				pak.WriteByte(midStr);
				pak.WriteByte(hibStr);
				pak.WriteByte(albMagic);
				pak.WriteByte(midMagic);
				pak.WriteByte(hibMagic);
				foreach (AbstractGameKeep keep in list)
				{
					int keepId = keep.KeepID;

					/*if (ServerProperties.Properties.USE_NEW_KEEPS == 1 || ServerProperties.Properties.USE_NEW_KEEPS == 2)
					{
						keepId -= 12;
						if ((keep.KeepID > 74 && keep.KeepID < 114) || (keep.KeepID > 330 && keep.KeepID < 370) || (keep.KeepID > 586 && keep.KeepID < 626)
							|| (keep.KeepID > 842 && keep.KeepID < 882) || (keep.KeepID > 1098 && keep.KeepID < 1138))
							keepId += 5;
					}*/

					int id = keepId & 0xFF;
					int tower = keep.KeepID >> 8;
					int map = (id / 25) - 1;

					int index = id - (map * 25 + 25);

					// Special Agramon zone
					if ((keep.KeepID & 0xFF) > 150)
						index = keep.KeepID - 151;

					int flag = (byte)keep.Realm; // 3 bits
					Guild guild = keep.Guild;
					string name = string.Empty;
					// map is now 0 indexed
					pak.WriteByte((byte)(((map - 1) << 6) | (index << 3) | tower));
					if (guild != null)
					{
						flag |= (byte)eRealmWarmapKeepFlags.Claimed;
						name = guild.Name;
					}

					//Teleport
					if (m_gameClient.Account.PrivLevel > (int)ePrivLevel.Player)
					{
						flag |= (byte)eRealmWarmapKeepFlags.Teleportable;
					}
                    // [BT] Players cannot teleport to keeps
					/*else
					{
						if (GameServer.KeepManager.FrontierRegionsList.Contains(m_gameClient.Player.CurrentRegionID) && m_gameClient.Player.Realm == keep.Realm)
						{
							GameKeep theKeep = keep as GameKeep;
							if (theKeep != null)
							{
								if (theKeep.OwnsAllTowers && !theKeep.InCombat)
								{
									flag |= (byte)eRealmWarmapKeepFlags.    ;
								}
							}
						}
					}*/

					if (keep.InCombat)
					{
						flag |= (byte)eRealmWarmapKeepFlags.UnderSiege;
					}

					pak.WriteByte((byte)flag);
					pak.WritePascalString(name);
				}

				SendTCP(pak);
			}
		}
    }
}
