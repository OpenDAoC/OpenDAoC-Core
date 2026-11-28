using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.Keeps;
using DOL.GS.PlayerTitles;
using DOL.GS.Quests;
using DOL.GS.RealmAbilities;
using DOL.GS.ServerProperties;
using DOL.GS.Styles;
using DOL.Language;
using DOL.Logging;
using DOL.Network;

namespace DOL.GS.PacketHandler
{
	[PacketLib(168, GameClient.eClientVersion.Version168)]
	public class PacketLib168 : AbstractPacketLib, IPacketLib
	{
		protected const int MAX_PACKET_LENGTH = 2048;
		protected const int JOURNAL_MAX_QUEST_COUNT = 25;

		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		/// <summary>
		/// Constructs a new PacketLib for Version 1.68 clients
		/// </summary>
		/// <param name="client">the gameclient this lib is associated with</param>
		public PacketLib168(GameClient client)
			: base(client)
		{
		}

		//Packets

		#region IPacketLib Members

		public virtual void SendVersionAndCryptKey()
		{
			//Construct the new packet
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.CryptKey)))
			{
				//Enable encryption
				pak.WriteByte((byte)(Properties.CLIENT_ENABLE_ENCRYPTION_RC4 ? 0x01 : 0x00));

				//if(is_si)
				pak.WriteByte(0x32);
				//else
				//	pak.WriteByte(0x31);
				pak.WriteByte(ParseVersion((int) m_gameClient.Version, true));
				pak.WriteByte(ParseVersion((int) m_gameClient.Version, false));
				//pak.WriteByte(build);
				pak.WriteByte(0x00);

				#if RSA_ENCRYPTION
				// This part can't work as is, for newer client the RSA public key is embedded
				byte[] publicKey = new byte[500];
				UInt32 keyLen = CryptLib168.ExportRSAKey(publicKey, (UInt32) 500, false);
				pak.WriteShort((ushort) keyLen);
				pak.Write(publicKey, 0, (int) keyLen);
				//From now on we expect RSA!
				((PacketEncoding168) m_gameClient.PacketProcessor.Encoding).EncryptionState = PacketEncoding168.eEncryptionState.RSAEncrypted;
				#endif

				SendTCP(pak);
				m_gameClient.PacketProcessor.SendPendingPackets();
			}
		}

		public virtual void SendWarlockChamberEffect(GamePlayer player)
		{
		}

		public virtual void SendLoginDenied(eLoginError et)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.LoginDenied)))
			{
				pak.WriteByte((byte)et); // Error Code
				/*
				if(is_si)
					pak.WriteByte(0x32);
				else
					pak.WriteByte(0x31);
				*/
				pak.WriteByte(0x01);
				pak.WriteByte(ParseVersion((int)m_gameClient.Version, true));
				pak.WriteByte(ParseVersion((int)m_gameClient.Version, false));
				//pak.WriteByte(build);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendLoginGranted()
		{
			SendLoginGranted(GameServer.ServerRules.GetColorHandling(m_gameClient));
		}

		public virtual void SendLoginGranted(byte color)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.LoginGranted)))
			{
				/*
				if(is_si)
					pak.WriteByte(0x32);
				else
					pak.WriteByte(0x31);
				 */
				pak.WriteByte(0x01);
				pak.WriteByte(ParseVersion((int) m_gameClient.Version, true));
				pak.WriteByte(ParseVersion((int) m_gameClient.Version, false));
				//pak.WriteByte(build);
				pak.WriteByte(0x00);
				pak.WritePascalString(m_gameClient.Account.Name);
				pak.WritePascalString(GameServer.Instance.Configuration.ServerNameShort); //server name
				pak.WriteByte(0x0C); //Server ID
				pak.WriteByte(color);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendSessionID()
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.SessionID)))
			{
				pak.WriteShortLowEndian(m_gameClient.SessionID);
				SendTCP(pak);
			}
		}

		public virtual void SendPingReply(ulong timestamp, ushort sequence)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.PingReply)))
			{
				pak.WriteInt((uint) timestamp);
				pak.Fill(0x00, 4);
				pak.WriteShort((ushort) (sequence + 1));
				pak.Fill(0x00, 6);
				SendTCP(pak);
			}
		}

		public virtual void SendRealm(eRealm realm)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Realm)))
			{
				pak.WriteByte((byte) realm);
				SendTCP(pak);
			}
		}

		public virtual void SendCharacterOverview(eRealm realm)
		{
			int firstAccountSlot;
			switch (realm)
			{
				case eRealm.Albion:
					firstAccountSlot = 100;
					break;
				case eRealm.Midgard:
					firstAccountSlot = 200;
					break;
				case eRealm.Hibernia:
					firstAccountSlot = 300;
					break;
				default:
					throw new Exception("CharacterOverview requested for unknown realm " + realm);
			}

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.CharacterOverview)))
			{
				pak.FillString(m_gameClient.Account.Name, 24);
				DbCoreCharacter[] characters = m_gameClient.Account.Characters;
				if (characters == null)
				{
					pak.Fill(0x0, 1848);
				}
				else
				{
					for (int i = firstAccountSlot; i < firstAccountSlot + 8; i++)
					{
						bool written = false;
						for (int j = 0; j < characters.Length && written == false; j++)
							if (characters[j].AccountSlot == i)
						{
							pak.FillString(characters[j].Name, 24);
							pak.Fill(0x0, 24); //0 String


							Region reg = WorldMgr.GetRegion((ushort) characters[j].Region);
							if (reg != null)
							{
								var description = m_gameClient.GetTranslatedSpotDescription(reg, characters[j].Xpos, characters[j].Ypos, characters[j].Zpos);
								pak.FillString(description, 24);
							}
							else
								pak.Fill(0x0, 24); //No known location

							pak.FillString("", 24); //Class name

							//pak.FillString(GamePlayer.RACENAMES[characters[j].Race], 24);
							pak.FillString(m_gameClient.RaceToTranslatedName(characters[j].Race, characters[j].Gender), 24);
							pak.WriteByte((byte) characters[j].Level);
							pak.WriteByte((byte) characters[j].Class);
							pak.WriteByte((byte) characters[j].Realm);
							pak.WriteByte(
								(byte) ((((characters[j].Race & 0x10) << 2) + (characters[j].Race & 0x0F)) | (characters[j].Gender << 4)));
							// race max value can be 0x1F
							pak.WriteShortLowEndian(characters[j].GetCharacterSelectionModel());
							pak.WriteByte((byte) characters[j].Region);
							if (reg == null || (int) m_gameClient.ClientType > reg.Expansion)
								pak.WriteByte(0x00);
							else
								pak.WriteByte((byte) (reg.Expansion + 1)); //0x04-Cata zone, 0x05 - DR zone
							pak.WriteInt(0x0); // Internal database ID
							pak.WriteByte((byte) characters[j].Strength);
							pak.WriteByte((byte) characters[j].Dexterity);
							pak.WriteByte((byte) characters[j].Constitution);
							pak.WriteByte((byte) characters[j].Quickness);
							pak.WriteByte((byte) characters[j].Intelligence);
							pak.WriteByte((byte) characters[j].Piety);
							pak.WriteByte((byte) characters[j].Empathy);
							pak.WriteByte((byte) characters[j].Charisma);

							var items = DOLDB<DbInventoryItem>.SelectObjects(DB.Column("OwnerID").IsEqualTo(characters[j].ObjectId)
								.And(DB.Column("SlotPosition").IsGreaterOrEqualTo(10).And(DB.Column("SlotPosition").IsLessOrEqualTo(29))));
							int found = 0;
							//16 bytes: armor model
							for (int k = 0x15; k < 0x1D; k++)
							{
								found = 0;
								foreach (DbInventoryItem item in items)
								{
									if (item.SlotPosition == k && found == 0)
									{
										pak.WriteShortLowEndian((ushort) item.Model);
										found = 1;
									}
								}
								if (found == 0)
									pak.WriteShort(0x00);
							}
							//16 bytes: armor color
							for (int k = 0x15; k < 0x1D; k++)
							{
								int l;
								if (k == 0x15 + 3)
									//shield emblem
									l = (int) eInventorySlot.LeftHandWeapon;
								else
									l = k;

								found = 0;
								foreach (DbInventoryItem item in items)
								{
									if (item.SlotPosition == l && found == 0)
									{
										if (item.Emblem != 0)
											pak.WriteShortLowEndian((ushort) item.Emblem);
										else
											pak.WriteShortLowEndian((ushort) item.Color);
										found = 1;
									}
								}
								if (found == 0)
									pak.WriteShort(0x00);
							}
							//8 bytes: weapon model
							for (int k = 0x0A; k < 0x0E; k++)
							{
								found = 0;
								foreach (DbInventoryItem item in items)
								{
									if (item.SlotPosition == k && found == 0)
									{
										pak.WriteShortLowEndian((ushort) item.Model);
										found = 1;
									}
								}
								if (found == 0)
									pak.WriteShort(0x00);
							}
							if (characters[j].ActiveWeaponSlot == (byte) eActiveWeaponSlot.TwoHanded)
							{
								pak.WriteByte(0x02);
								pak.WriteByte(0x02);
							}
							else if (characters[j].ActiveWeaponSlot == (byte) eActiveWeaponSlot.Distance)
							{
								pak.WriteByte(0x03);
								pak.WriteByte(0x03);
							}
							else
							{
								byte righthand = 0xFF;
								byte lefthand = 0xFF;
								foreach (DbInventoryItem item in items)
								{
									if (item.SlotPosition == (int) eInventorySlot.RightHandWeapon)
										righthand = 0x00;
									if (item.SlotPosition == (int) eInventorySlot.LeftHandWeapon)
										lefthand = 0x01;
								}
								if (righthand == lefthand)
								{
									if (characters[j].ActiveWeaponSlot == (byte) eActiveWeaponSlot.TwoHanded)
										righthand = lefthand = 0x02;
									else if (characters[j].ActiveWeaponSlot == (byte) eActiveWeaponSlot.Distance)
										righthand = lefthand = 0x03;
								}
								pak.WriteByte(righthand);
								pak.WriteByte(lefthand);
							}
							if (reg == null || reg.Expansion != 1)
								pak.WriteByte(0x00);
							else
								pak.WriteByte(0x01); //0x01=char in ShroudedIsles zone, classic client can't "play"
							//pak.WriteByte(0x00);
							pak.WriteByte((byte) characters[j].Constitution);
							//pak.Fill(0x00,2);
							written = true;
						}
						if (written == false)
							pak.Fill(0x0, 184);
					}
				}
				pak.Fill(0x0, 0x68); //Don't know why so many trailing 0's | Corillian: Cuz they're stupid like that ;)

				SendTCP(pak);
			}
		}

		public virtual void SendDupNameCheckReply(string name, byte nameExists)
		{
			if (m_gameClient == null || m_gameClient.Account == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.DupNameCheckReply)))
			{
				pak.FillString(name, 30);
				pak.FillString(m_gameClient.Account.Name, 20);
				pak.WriteByte(nameExists);
				pak.Fill(0x0, 3);
				SendTCP(pak);
			}
		}

		public virtual void SendBadNameCheckReply(string name, bool bad)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.BadNameCheckReply)))
			{
				pak.FillString(name, 30);
				pak.FillString(m_gameClient.Account.Name, 20);
				pak.WriteByte((byte) (bad ? 0x0 : 0x1));
				pak.Fill(0x0, 3);
				SendTCP(pak);
			}
		}

		public virtual void SendAttackMode(bool attackState)
		{
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.AttackMode)))
			{
				pak.WriteByte((byte) (attackState ? 0x01 : 0x00));
				pak.Fill(0x00, 3);

				SendTCP(pak);
			}
		}

		public virtual void SendCharCreateReply(string name)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.CharacterCreateReply)))
			{
				pak.FillString(name, 24);
				SendTCP(pak);
			}
		}

		public virtual void SendCharStatsUpdate()
		{
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.StatsUpdate)))
			{
				pak.WriteShort((ushort) m_gameClient.Player.GetBaseStat(eStat.STR));
				pak.WriteShort((ushort) m_gameClient.Player.GetBaseStat(eStat.DEX));
				pak.WriteShort((ushort) m_gameClient.Player.GetBaseStat(eStat.CON));
				pak.WriteShort((ushort) m_gameClient.Player.GetBaseStat(eStat.QUI));
				pak.WriteShort((ushort) m_gameClient.Player.GetBaseStat(eStat.INT));
				pak.WriteShort((ushort) m_gameClient.Player.GetBaseStat(eStat.PIE));
				pak.WriteShort((ushort) m_gameClient.Player.GetBaseStat(eStat.EMP));
				pak.WriteShort((ushort) m_gameClient.Player.GetBaseStat(eStat.CHR));
				pak.WriteShort(
					(ushort) (m_gameClient.Player.GetModified(eProperty.Strength) - m_gameClient.Player.GetBaseStat(eStat.STR)));
				pak.WriteShort(
					(ushort) (m_gameClient.Player.GetModified(eProperty.Dexterity) - m_gameClient.Player.GetBaseStat(eStat.DEX)));
				pak.WriteShort(
					(ushort) (m_gameClient.Player.GetModified(eProperty.Constitution) - m_gameClient.Player.GetBaseStat(eStat.CON)));
				pak.WriteShort(
					(ushort) (m_gameClient.Player.GetModified(eProperty.Quickness) - m_gameClient.Player.GetBaseStat(eStat.QUI)));
				pak.WriteShort(
					(ushort) (m_gameClient.Player.GetModified(eProperty.Intelligence) - m_gameClient.Player.GetBaseStat(eStat.INT)));
				pak.WriteShort(
					(ushort) (m_gameClient.Player.GetModified(eProperty.Piety) - m_gameClient.Player.GetBaseStat(eStat.PIE)));
				pak.WriteShort(
					(ushort) (m_gameClient.Player.GetModified(eProperty.Empathy) - m_gameClient.Player.GetBaseStat(eStat.EMP)));
				pak.WriteShort(
					(ushort) (m_gameClient.Player.GetModified(eProperty.Charisma) - m_gameClient.Player.GetBaseStat(eStat.CHR)));
				pak.WriteShort((ushort) m_gameClient.Player.MaxHealth);
				pak.WriteByte(0x24); //TODO Unknown
				pak.WriteByte(0x25); //TODO Unknown

				SendTCP(pak);
			}
		}

		public virtual void SendCharResistsUpdate()
		{
			return;
		}

		public virtual void SendRegions(ushort region)
		{
			RegionEntry[] entries = WorldMgr.GetRegionList();

			if (entries == null)
				return;

			int index = 0;
			int num = 0;
			int count = entries.Length;
			while (count > index)
			{
				using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ClientRegions)))
				{
					for (int i = 0; i < 4; i++)
					{
						while (index < count &&
						       (entries[index].id > byte.MaxValue || (int) m_gameClient.ClientType <= entries[index].expansion))
						{
							//skip high ID regions added with catacombs
							index++;
						}

						if (index >= count)
						{
							//If we have no more entries
							pak.Fill(0x0, 52);
						}
						else
						{
							pak.WriteByte((byte) (++num));
							pak.WriteByte((byte) entries[index].id);
							pak.FillString(entries[index].name, 20);
							pak.FillString(entries[index].fromPort, 5);
							pak.FillString(entries[index].toPort, 5);

							//Try to fix the region ip so UDP is enabled!
							string ip = entries[index].ip;
							if (ip == "any" || ip == "0.0.0.0" || ip == "127.0.0.1" || ip.StartsWith("10.13.") || ip.StartsWith("192.168."))
								ip = ((IPEndPoint) m_gameClient.Socket.LocalEndPoint).Address.ToString();
							pak.FillString(ip, 20);
							index++;
						}
					}
					SendTCP(pak);
				}
			}
		}

		public virtual void SendGameOpenReply()
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.GameOpenReply)))
			{
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendPlayerPositionAndObjectID()
		{
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.PositionAndObjectID)))
			{
				pak.WriteShort(m_gameClient.Player.ObjectID); //This is the player's objectid not Sessionid!!!
				pak.WriteShort((ushort) m_gameClient.Player.Z);
				pak.WriteInt((uint) m_gameClient.Player.X);
				pak.WriteInt((uint) m_gameClient.Player.Y);
				pak.WriteShort(m_gameClient.Player.Heading);

				int flags = 0;
				if (m_gameClient.Player.CurrentZone.IsDivingEnabled)
					flags = 0x80 | (m_gameClient.Player.IsUnderwater ? 0x01 : 0x00);
				pak.WriteByte((byte) (flags));

				pak.WriteByte(0x00); //TODO Unknown
				SendTCP(pak);
			}
		}

		public virtual void SendPlayerJump(bool headingOnly)
		{
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.CharacterJump)))
			{
				pak.WriteInt((uint) (headingOnly ? 0 : m_gameClient.Player.X));
				pak.WriteInt((uint) (headingOnly ? 0 : m_gameClient.Player.Y));
				pak.WriteShort(m_gameClient.Player.ObjectID);
				pak.WriteShort((ushort) (headingOnly ? 0 : m_gameClient.Player.Z));
				pak.WriteShort(m_gameClient.Player.Heading);
				if (m_gameClient.Player.InHouse == false || m_gameClient.Player.CurrentHouse == null)
				{
					pak.WriteShort(0);
				}
				else
				{
					pak.WriteShort((ushort) m_gameClient.Player.CurrentHouse.HouseNumber);
				}
				SendTCP(pak);
			}
		}

		public virtual void SendPlayerInitFinished(byte mobs)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.CharacterInitFinished)))
			{
				pak.WriteByte(mobs);
				SendTCP(pak);
			}
		}

		public virtual void SendUDPInitReply()
		{
			using (var pak = GameLoop.GetObjectForTick<GSUDPPacketOut>().Init(GetPacketCode(eServerPackets.UDPInitReply)))
			{
				Region playerRegion = null;
				if (!m_gameClient.Socket.Connected)
					return;
				if (m_gameClient.Player != null && m_gameClient.Player.CurrentRegion != null)
					playerRegion = m_gameClient.Player.CurrentRegion;
				if (playerRegion == null)
					pak.Fill(0x0, 0x18);
				else
				{
					//Try to fix the region ip so UDP is enabled!
					string ip = playerRegion.ServerIP;
					if (ip == "any" || ip == "0.0.0.0" || ip == "127.0.0.1" || ip.StartsWith("10.13.") || ip.StartsWith("192.168."))
						ip = ((IPEndPoint) m_gameClient.Socket.LocalEndPoint).Address.ToString();
					pak.FillString(ip, 22);
					pak.WriteShort(playerRegion.ServerPort);
				}
				SendUDP(pak, true);
			}
		}

		public virtual void SendTime()
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Time)))
			{
				if (m_gameClient != null && m_gameClient.Player != null)
				{
					pak.WriteInt(WorldMgr.GetCurrentGameTime(m_gameClient.Player));
					pak.WriteInt(WorldMgr.GetDayIncrement(m_gameClient.Player));
				}
				else
				{
					pak.WriteInt(WorldMgr.GetCurrentGameTime());
					pak.WriteInt(WorldMgr.GetDayIncrement());
				}
				SendTCP(pak);
			}
		}

		public virtual void SendMessage(string msg, eChatType type, eChatLoc loc)
		{
			if (m_gameClient.ClientState == GameClient.eClientState.CharScreen)
				return;


			// types not supported by 1.68+ clients
			switch (type)
			{
				case eChatType.CT_ScreenCenterSmaller:
				case eChatType.CT_ScreenCenter:
					return;
			}

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Message)))
			{
				pak.WriteShort(m_gameClient.SessionID);
				pak.WriteShort(0x00);
				pak.WriteByte((byte) type);
				pak.Fill(0x0, 3);

				String str;
				if (loc == eChatLoc.CL_ChatWindow)
					str = "@@";
				else if (loc == eChatLoc.CL_PopupWindow)
					str = "##";
				else
					str = string.Empty;

				str = String.Concat(str, msg);
				pak.WriteString(str);
				SendTCP(pak);
			}
		}

		public virtual void SendRawMessage(string msg, eChatType type, eChatLoc loc)
		{
			// Unsupported.
			SendMessage(msg, type, loc);
		}

		public virtual void SendPlayerCreate(GamePlayer playerToCreate)
		{
			if (playerToCreate == null)
				return;

			Region playerRegion = playerToCreate.CurrentRegion;
			if (playerRegion == null)
			{
				if (log.IsWarnEnabled)
					log.Warn("SendPlayerCreate: playerRegion == null");
				return;
			}

			Zone playerZone = playerToCreate.CurrentZone;
			if (playerZone == null)
			{
				if (log.IsWarnEnabled)
					log.Warn("SendPlayerCreate: playerZone == null");
				return;
			}

			if (playerToCreate.IsVisibleTo(m_gameClient.Player) == false)
				return;


			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.PlayerCreate)))
			{
				pak.WriteShort(playerToCreate.Client.SessionID);
				pak.WriteShort(playerToCreate.ObjectID);
				//pak.WriteInt(playerToCreate.X);
				//pak.WriteInt(playerToCreate.Y);
				pak.WriteShort((ushort) playerRegion.GetXOffInZone(playerToCreate.X, playerToCreate.Y));
				pak.WriteShort((ushort) playerRegion.GetYOffInZone(playerToCreate.X, playerToCreate.Y));

				//Dinberg:Instances - changing to ZoneSkinID for instance zones.
				pak.WriteByte((byte) playerZone.ZoneSkinID);
				pak.WriteByte(0);
				pak.WriteShort((ushort) playerToCreate.Z);
				pak.WriteShort(playerToCreate.Heading);
				pak.WriteShort(playerToCreate.Model);
				pak.WriteByte((byte) (playerToCreate.IsAlive ? 0x1 : 0x0));
				pak.WriteByte(0x00);
				pak.WriteByte(GameServer.ServerRules.GetLivingRealm(m_gameClient.Player, playerToCreate));
				pak.WriteByte(playerToCreate.GetDisplayLevel(m_gameClient.Player));
				pak.WriteByte((byte) (playerToCreate.IsStealthed ? 0x01 : 0x00));
				pak.WriteByte(0x00); //Unused (??)
				pak.WritePascalString(GameServer.ServerRules.GetPlayerName(m_gameClient.Player, playerToCreate));
				pak.WritePascalString(GameServer.ServerRules.GetPlayerGuildName(m_gameClient.Player, playerToCreate));
				pak.WritePascalString(GameServer.ServerRules.GetPlayerLastName(m_gameClient.Player, playerToCreate));
				pak.WriteByte(0x00); //Trialing 0 ... needed!
				SendTCP(pak);
			}

			if (playerToCreate.CharacterClass.ID == (int) eCharacterClass.Warlock)
			{
				/*
				ChamberEffect ce = (ChamberEffect)playerToCreate.EffectList.GetOfType(typeof(ChamberEffect));
				if (ce != null)
				{
					ce.SendChamber(m_gameClient.Player);
				}
				 */
			}

			//if (GameServer.ServerRules.GetColorHandling(m_gameClient) == 1) // PvP
			SendObjectGuildID(playerToCreate, playerToCreate.Guild);
			//used for nearest friendly/enemy object buttons and name colors on PvP server
		}

		public virtual void SendObjectGuildID(GameObject obj, Guild guild)
		{
			if (m_gameClient.Player.IsSimulatedPlayer) return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ObjectGuildID)))
			{
				pak.WriteShort(obj.ObjectID);
				if (guild == null)
					pak.WriteInt(0x00);
				else
				{
					// Since we load every guild, the runtime ID might be too big for the client.
					// No idea what happens if there's a collision.
					// It's also possible that the two shorts should be an int instead.
					ushort id = (ushort) (guild.ID % ushort.MaxValue);
					pak.WriteShort(id);
					pak.WriteShort(id);
				}
				pak.WriteShort(0x00); //seems random, not used by the client
				SendTCP(pak);
			}
		}

		public virtual void SendObjectUpdate(GameObject obj, bool udp = true)
		{
			if (m_gameClient.Player == null || !m_gameClient.Player.IsVisibleTo(obj))
				return;

			Zone zone = obj.CurrentZone;

			if (zone == null)
				return;

			ushort xOffsetInZone;
			ushort yOffsetInZone;
			ushort z;
			ushort xOffsetInTargetZone = 0;
			ushort yOffsetInTargetZone = 0;
			ushort zOffsetInTargetZone = 0;

			ushort speed = 0;
			ushort heading;
			ushort targetZoneSkinId = 0;
			byte flags = 0;
			int targetId = 0;

			if (obj is not GameNPC npc)
			{
				xOffsetInZone = (ushort) (obj.X - zone.XOffset);
				yOffsetInZone = (ushort) (obj.Y - zone.YOffset);
				z = (ushort) obj.Z;
				heading = obj.Heading;
			}
			else
			{
				xOffsetInZone = (ushort) (npc.movementComponent.PositionForClient.X - zone.XOffset);
				yOffsetInZone = (ushort) (npc.movementComponent.PositionForClient.Y - zone.YOffset);
				z = (ushort) npc.movementComponent.PositionForClient.Z;
				flags = (byte) (GameServer.ServerRules.GetLivingRealm(m_gameClient.Player, npc) << 6);

				if (m_gameClient.Account.PrivLevel < 2)
				{
					if ((npc.Flags & GameNPC.eFlags.CANTTARGET) != 0)
						flags |= 0x01;

					if ((npc.Flags & GameNPC.eFlags.DONTSHOWNAME) != 0)
						flags |= 0x02;
				}

				if ((npc.Flags & GameNPC.eFlags.STATUE) != 0)
					flags |= 0x01;

				if (npc.IsUnderwater)
					flags |= 0x10;

				if ((npc.Flags & GameNPC.eFlags.FLYING) != 0 || npc.movementComponent.ShouldForceFlyingFlag)
					flags |= 0x20;

				if (!npc.IsMoving || npc.IsAtDestination)
					heading = npc.Heading;
				else
				{
					speed = (ushort) npc.movementComponent.HorizontalVelocityForClient;
					int zSpeed = (int) (npc.movementComponent.Velocity.Z / 4);

					if (zSpeed < 0)
					{
						zSpeed = -zSpeed;
						speed |= 0x8000;
					}

					speed |= (ushort) ((zSpeed & 0x70) << 8);
					heading = (ushort) (((zSpeed & 0xF) << 12) | npc.Heading);

					if (npc.IsDestinationValid)
					{
						Zone targetZone = npc.CurrentRegion.GetZone((int) npc.movementComponent.DestinationForClient.X, (int) npc.movementComponent.DestinationForClient.Y);

						if (targetZone != null)
						{
							xOffsetInTargetZone = (ushort) (npc.movementComponent.DestinationForClient.X - targetZone.XOffset);
							yOffsetInTargetZone = (ushort) (npc.movementComponent.DestinationForClient.Y - targetZone.YOffset);
							zOffsetInTargetZone = (ushort) npc.movementComponent.DestinationForClient.Z;
							//Dinberg:Instances - zoneSkinID for object positioning clientside.
							targetZoneSkinId = targetZone.ZoneSkinID;
						}
					}
				}

				// `targetId` does three things:
				// * Enables the NPC's attack state if > 0.
				// * Client side, forces the NPC to face the object having this ID at all time, and walk towards if it has any speed (incompatible with pathfinding).
				// * Prevents the NPC from overshooting the target, which for some reason seems to prevent smooth movement when the target is close (very janky).
				// So if we simply pass the target's ID, things won't look good.
				// We want to enable the attack state even if pathfinding is enabled and the npc is far away, and we want to have smooth movements at close range.
				// We obviously also want the NPC to face it's target at all time, if possible.
				// To achieve this, we pass the real object ID if the NPC isn't moving and is close enough to attack, otherwise we pass an unused object ID.
				// 65535 should be safe, since regions can't hold that many objects by default.
				// Note that this can make very fast moving NPCs overshoot their target.
				if (npc.IsAttacking && !npc.IsTurningDisabled)
				{
					GameObject target = npc.TargetObject;

					if (target?.ObjectState is GameObject.eObjectState.Active && npc.CurrentSpeed == 0 && npc.IsWithinRadius(target, npc.attackComponent.AttackRange))
						targetId = target.ObjectID;
					else
						targetId = 65535;
				}
			}

			using PacketOut pak = udp ?
				GameLoop.GetObjectForTick<GSUDPPacketOut>().Init(GetPacketCode(eServerPackets.ObjectUpdate)) :
				GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ObjectUpdate));

			pak.WriteShort(speed);
			pak.WriteShort(heading);
			pak.WriteShort(xOffsetInZone);
			pak.WriteShort(xOffsetInTargetZone);
			pak.WriteShort(yOffsetInZone);
			pak.WriteShort(yOffsetInTargetZone);
			pak.WriteShort(z);
			pak.WriteShort(zOffsetInTargetZone);
			pak.WriteShort(obj.ObjectID);
			pak.WriteShort((ushort) targetId);

			if (obj is GameLiving living)
				pak.WriteByte(living.HealthPercent);
			else
				pak.WriteByte(0);

			//Dinberg:Instances - zoneskinID for positioning of objects clientside.
			flags |= (byte) (((zone.ZoneSkinID & 0x100) >> 6) | ((targetZoneSkinId & 0x100) >> 5));
			pak.WriteByte(flags);
			pak.WriteByte((byte) zone.ZoneSkinID);
			//Dinberg:Instances - targetZone already accomodates for this feat.
			pak.WriteByte((byte) targetZoneSkinId);

			if (udp)
				SendUDP((GSUDPPacketOut) pak);
			else
				SendTCP((GSTCPPacketOut) pak);
		}

		public virtual void SendPlayerQuit(bool totalOut)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Quit)))
			{
				pak.WriteByte((byte)(totalOut ? 0x01 : 0x00));
				if (m_gameClient.Player == null)
					pak.WriteByte(0);
				else
					pak.WriteByte(m_gameClient.Player.Level);
				SendTCP(pak);
			}
		}

		public virtual void SendObjectRemove(GameObject obj)
		{
			int oType = 0;

			if (obj is GamePlayer)
				oType = 2;
			else if (obj is MonsterCorpse)
				oType = 0; // [BT] always dead (its first create goes out before its health is set)
			else if (obj is GameNPC npc)
				oType = npc.Health > 0 ? 1 : 0;

			if (m_gameClient.Player != null && m_gameClient.Player.IsSimulatedPlayer) return;
			
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.RemoveObject)))
			{
				pak.WriteShort(obj.ObjectID);
				pak.WriteShort((ushort) oType);

				// [BT] Monster bodies (btmod monster corpses; stock clients read only the
				// first 4 bytes). "BTNC" + seconds: lay this body down and keep it (0 = its
				// time is up, or this player dug through it). "BTNR": this monster's body was
				// just laid down in its place.
				if (obj is MonsterCorpse corpse)
				{
					// Gone for this player once they dug it or have the species in their bestiary.
					bool staying = corpse.ObjectState == GameObject.eObjectState.Active &&
						(m_gameClient.Player == null || corpse.IsVisibleTo(m_gameClient.Player));
					pak.WriteByte((byte) 'B');
					pak.WriteByte((byte) 'T');
					pak.WriteByte((byte) 'N');
					pak.WriteByte((byte) 'C');
					pak.WriteShort(staying ? corpse.SecondsLeft : (ushort) 0);
					// The dying monster's id (0 once it has left the world): a client that saw it die
					// keeps that monster's own corpse as the body instead of laying this one down.
					pak.WriteShort(staying ? corpse.DyingSourceId : (ushort) 0);
				}
				else if (obj is GameNPC replaced && replaced.IsReplacedByMonsterCorpseFor(m_gameClient.Player))
				{
					pak.WriteByte((byte) 'B');
					pak.WriteByte((byte) 'T');
					pak.WriteByte((byte) 'N');
					pak.WriteByte((byte) 'R');
					pak.WriteShort(0);
				}

				SendTCP(pak);
			}
		}

		public virtual void SendObjectCreate(GameObject obj)
		{
			if (obj == null)
				return;

			if (obj.IsVisibleTo(m_gameClient.Player) == false)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ObjectCreate)))
			{
				pak.WriteShort(obj.ObjectID);
				if (obj is GameStaticItem)
					pak.WriteShort((ushort) (obj as GameStaticItem).Emblem);
				else pak.WriteShort(0);
				pak.WriteShort(obj.Heading);
				pak.WriteShort((ushort) obj.Z);
				pak.WriteInt((uint) obj.X);
				pak.WriteInt((uint) obj.Y);
				int flag = ((byte) obj.Realm & 3) << 4;
				ushort model = obj.Model;
				if (obj.IsUnderwater)
				{
					if (obj is GameNPC)
						model |= 0x8000;
					else
						flag |= 0x01; // Underwater
				}
				pak.WriteShort(model);
				if (obj is GameKeepBanner)
					flag |= 0x08;
				if (obj is GameStaticItemTimed && m_gameClient.Player != null &&
				    (obj as GameStaticItemTimed).IsOwner(m_gameClient.Player))
					flag |= 0x04;
				pak.WriteShort((ushort) flag);

                string name = obj.Name;
                LanguageDataObject translation = null;
                if (obj is GameStaticItem)
                {
                    translation = LanguageMgr.GetTranslation(m_gameClient, (GameStaticItem)obj);
                    if (translation != null)
                    {
                        if (obj is WorldInventoryItem)
                        {
                            //if (!string.IsNullOrEmpty(((DBLanguageItem)translation).Name))
                            //    name = ((DBLanguageItem)translation).Name;
                        }
                        else
                        {
                            if (!string.IsNullOrEmpty(((DbLanguageGameObject)translation).Name))
                                name = ((DbLanguageGameObject)translation).Name;
                        }
                    }
                }
                pak.WritePascalString(name);

				if (obj is GameDoorBase door)
				{
					pak.WriteByte(4);
					pak.WriteInt((uint) door.DoorId);
				}
				else pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendDebugMode(bool on)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.DebugMode)))
			{
				if (m_gameClient.Account.PrivLevel == 1)
				{
					pak.WriteByte((0x00));
				}
				else
				{
					pak.WriteByte((byte) (on ? 0x01 : 0x00));
				}
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public void SendModelChange(GameObject obj, ushort newModel)
		{
			if (obj is GameNPC)
				SendModelAndSizeChange(obj, newModel, (obj as GameNPC).Size);
			else
				SendModelAndSizeChange(obj, newModel, 0);
		}

		public void SendModelAndSizeChange(GameObject obj, ushort newModel, byte newSize)
		{
			SendModelAndSizeChange(obj.ObjectID, newModel, newSize);
		}

		public virtual void SendModelAndSizeChange(ushort objectId, ushort newModel, byte newSize)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ModelChange)))
			{
				pak.WriteShort(objectId);
				pak.WriteShort(newModel);
				pak.WriteIntLowEndian(newSize);
				SendTCP(pak);
			}
		}

		public virtual void SendEmoteAnimation(GameObject obj, eEmote emote)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.EmoteAnimation)))
			{
				pak.WriteShort(obj.ObjectID);
				pak.WriteByte((byte) emote);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendNPCCreate(GameNPC npc)
		{
			if (m_gameClient.Player == null || npc.IsVisibleTo(m_gameClient.Player) == false)
				return;

			if (npc is GameMovingObject)
			{
				SendMovingObjectCreate(npc as GameMovingObject);
				return;
			}

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.NPCCreate)))
			{
				short speed = 0;
				ushort speedZ = 0;

				if (npc.IsMoving && !npc.IsAtDestination)
				{
					speed = npc.movementComponent.SpeedForClient;
					speedZ = (ushort) npc.movementComponent.Velocity.Z;
				}

				pak.WriteShort(npc.ObjectID);
				pak.WriteShort((ushort) speed);
				pak.WriteShort(npc.Heading);
				pak.WriteShort((ushort) npc.Z);
				pak.WriteInt((uint) npc.X);
				pak.WriteInt((uint) npc.Y);
				pak.WriteShort(speedZ);
				pak.WriteShort(npc.Model);
				pak.WriteByte(npc.Size);
				pak.WriteByte(npc.GetDisplayLevel(m_gameClient.Player));

				var flags = (byte) (GameServer.ServerRules.GetLivingRealm(m_gameClient.Player, npc) << 6);
				if ((npc.Flags & GameNPC.eFlags.GHOST) != 0) flags |= 0x01;
				if (npc.Inventory != null)
					flags |= 0x02; //If mob has equipment, then only show it after the client gets the 0xBD packet
				if ((npc.Flags & GameNPC.eFlags.PEACE) != 0) flags |= 0x10;
				if ((npc.Flags & GameNPC.eFlags.FLYING) != 0) flags |= 0x20;

				pak.WriteByte(flags);
				pak.WriteByte(0x20); //TODO this is the default maxstick distance

				string add = string.Empty;
				if (m_gameClient.Account.PrivLevel > 1)
				{
					if ((npc.Flags & GameNPC.eFlags.CANTTARGET) != 0)
						add += "-DOR"; // indicates DOR flag for GMs
					if ((npc.Flags & GameNPC.eFlags.DONTSHOWNAME) != 0)
						add += "-NON"; // indicates NON flag for GMs
				}

				string name = npc.Name;
				string guildName = npc.GuildName;

				LanguageDataObject translation = LanguageMgr.GetTranslation(m_gameClient, npc);
				if (translation != null)
				{
					if (!string.IsNullOrEmpty(((DbLanguageGameNpc)translation).Name))
						name = ((DbLanguageGameNpc)translation).Name;

					if (!string.IsNullOrEmpty(((DbLanguageGameNpc)translation).GuildName))
						guildName = ((DbLanguageGameNpc)translation).GuildName;
				}

				ReadOnlySpan<char> nameSpan = name;
				int maxNameLength = 47 - add.Length - 2;

				if (nameSpan.Length > maxNameLength)
					nameSpan = nameSpan[..maxNameLength];

				if (add.Length > 0)
				{
					Span<char> buffer = stackalloc char[1 + nameSpan.Length + 1 + add.Length];
					int pos = 0;
					buffer[pos++] = '[';
					nameSpan.CopyTo(buffer[pos..]);
					pos += nameSpan.Length;
					buffer[pos++] = ']';
					add.AsSpan().CopyTo(buffer[pos..]);
					pos += add.Length;
					pak.WritePascalString(buffer[..pos]);
				}
				else
					pak.WritePascalString(nameSpan);

				ReadOnlySpan<char> guildSpan = guildName;

				if (guildSpan.Length > 47)
					guildSpan = guildSpan[..47];

				pak.WritePascalString(guildSpan);

				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendLivingEquipmentUpdate(GameLiving living)
		{
			if (m_gameClient.Player == null || living.IsVisibleTo(m_gameClient.Player) == false)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.EquipmentUpdate)))
			{
				pak.WriteShort(living.ObjectID);
				pak.WriteByte((byte) ((living.IsCloakHoodUp ? 0x01 : 0x00) | (int) living.rangeAttackComponent.ActiveQuiverSlot));
				//bit0 is hood up bit4 to 7 is active quiver
				pak.WriteByte(living.VisibleActiveWeaponSlots);

				if (living.Inventory != null)
				{
					var items = living.Inventory.VisibleItems;
					pak.WriteByte((byte) items.Count);
					foreach (DbInventoryItem item in items)
					{
						pak.WriteByte((byte) item.SlotPosition);
						var model = (ushort) (item.Model & 0x1FFF);
						int texture = (item.Emblem != 0) ? item.Emblem : item.Color;

						if ((texture & ~0xFF) != 0)
							model |= 0x8000;
						else if ((texture & 0xFF) != 0)
							model |= 0x4000;
						if (item.Effect != 0)
							model |= 0x2000;

						pak.WriteShort(model);

						if ((texture & ~0xFF) != 0)
							pak.WriteShort((ushort) texture);
						else if ((texture & 0xFF) != 0)
							pak.WriteByte((byte) texture);
						if (item.Effect != 0)
							pak.WriteShort((ushort) item.Effect);
					}
				}
				else
				{
					pak.WriteByte(0x00);
				}
				SendTCP(pak);
			}
		}

		public virtual void SendRegionChanged()
		{
			if (m_gameClient.Player == null)
				return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.RegionChanged)))
			{
				//Dinberg - Changing to allow instances...
				pak.WriteShort(m_gameClient.Player.CurrentRegion.Skin);
				pak.WriteShort(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendUpdatePoints()
		{
			if (m_gameClient.Player == null)
				return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.CharacterPointsUpdate)))
			{
				pak.WriteInt((uint) m_gameClient.Player.RealmPoints);
				pak.WriteShort(m_gameClient.Player.LevelPermill);
				pak.WriteShort((ushort) m_gameClient.Player.SkillSpecialtyPoints);
				pak.WriteInt((uint) m_gameClient.Player.BountyPoints);
				pak.WriteShort((ushort) m_gameClient.Player.RealmSpecialtyPoints);
				pak.WriteShort(0); // unknown
				SendTCP(pak);
			}
		}

		public virtual void SendUpdateMoney()
		{
			if (m_gameClient.Player == null)
				return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.MoneyUpdate)))
			{
				pak.WriteByte((byte) m_gameClient.Player.Copper);
				pak.WriteByte((byte) m_gameClient.Player.Silver);
				pak.WriteShort((ushort) m_gameClient.Player.Gold);
				pak.WriteShort((ushort) m_gameClient.Player.Mithril);
				pak.WriteShort((ushort) m_gameClient.Player.Platinum);
				SendTCP(pak);
			}
		}

		public virtual void SendUpdateMaxSpeed()
		{
			//Speed is in % not a fixed value!
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.MaxSpeed)))
			{
				ushort maxSpeedPercent = (ushort) m_gameClient.Player.movementComponent.MaxSpeedPercent;
				pak.WriteShort(maxSpeedPercent);
				pak.WriteByte((byte) (m_gameClient.Player.IsTurningDisabled ? 0x01 : 0x00));
				pak.WriteByte((byte) m_gameClient.Player.GetModified(eProperty.WaterSpeed));
				SendTCP(pak);
			}
		}

		public virtual void SendCombatAnimation(GameObject attacker, GameObject defender, ushort weaponID, ushort shieldID, int style, byte stance, byte result, byte targetHealthPercent)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.CombatAnimation)))
			{
				if (attacker != null)
					pak.WriteShort(attacker.ObjectID);
				else
					pak.WriteShort(0x00);

				if (defender != null)
					pak.WriteShort(defender.ObjectID);
				else
					pak.WriteShort(0x00);

				pak.WriteShort(weaponID);
				pak.WriteShort(shieldID);
				pak.WriteByte((byte) style);
				pak.WriteByte(stance);

				if (style > 0xFF)
					pak.WriteByte((byte) (result | 0x80));
				else
					pak.WriteByte(result);

				// If Health Percent is invalid get the living Health.
				if (defender is GameLiving && targetHealthPercent > 100)
				{
					targetHealthPercent = (defender as GameLiving).HealthPercent;
				}

				pak.WriteByte(targetHealthPercent);
				SendTCP(pak);
			}
		}

		public virtual void SendStatusUpdate()
		{
			if (m_gameClient.Player == null)
				return;
			SendStatusUpdate((byte) (m_gameClient.Player.IsSitting ? 0x02 : 0x00));
		}

		public virtual void SendStatusUpdate(byte sittingFlag)
		{
			if (m_gameClient.Player == null)
				return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.CharacterStatusUpdate)))
			{
				pak.WriteByte(m_gameClient.Player.HealthPercent);
				pak.WriteByte(m_gameClient.Player.ManaPercent);
				pak.WriteShort((byte) (m_gameClient.Player.IsAlive ? 0x00 : 0x0f)); // 0x0F if dead
				pak.WriteByte(sittingFlag);
				pak.WriteByte(m_gameClient.Player.EndurancePercent);
				pak.WriteByte(m_gameClient.Player.ConcentrationPercent);
				pak.WriteByte(0);
				SendTCP(pak);
			}
		}

		public virtual void SendSpellCastAnimation(GameLiving spellCaster, ushort spellID, ushort castingTime)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.SpellCastAnimation)))
			{
				pak.WriteShort(spellCaster.ObjectID);
				pak.WriteShort(spellID);
				pak.WriteShort(castingTime);
				pak.WriteShort(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendSpellEffectAnimation(GameObject spellCaster, GameObject spellTarget, ushort spellid,
		                                             ushort boltTime, bool noSound, byte success)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.SpellEffectAnimation)))
			{
				pak.WriteShort(spellCaster.ObjectID);
				pak.WriteShort(spellid);
				pak.WriteShort(spellTarget == null ? (ushort) 0 : spellTarget.ObjectID);
				pak.WriteShort(boltTime);
				pak.WriteByte((byte) (noSound ? 1 : 0));
				pak.WriteByte(success);
				pak.WriteShort(0xFFBF);
				SendTCP(pak);
			}
		}

		public virtual void SendRiding(GameObject rider, GameObject steed, bool dismount)
		{
			int slot = 0;
			if (steed is GameNPC && rider is GamePlayer && dismount == false)
			{
				slot = (steed as GameNPC).RiderSlot(rider as GamePlayer);
			}
			if (slot == -1)
				log.Error("SendRiding error, slot is -1 with rider " + rider.Name + " steed " + steed.Name);
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Riding)))
			{
				pak.WriteShort(rider.ObjectID);
				pak.WriteShort(steed.ObjectID);
				pak.WriteByte((byte) (dismount ? 0x00 : 0x01));
				pak.WriteByte((byte) slot);
				pak.WriteShort(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendFindGroupWindowUpdate(GamePlayer[] list)
		{
			if (m_gameClient.Player == null)
				return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.FindGroupUpdate)))
			{
				if (list != null)
				{
					pak.WriteByte((byte) list.Length);
					byte nbleader = 0;
					byte nbsolo = 0x1E;
					foreach (GamePlayer player in list)
					{
						if (player.Group != null)
						{
							pak.WriteByte(nbleader++);
						}
						else
						{
							pak.WriteByte(nbsolo++);
						}
						pak.WriteByte(player.Level);
						pak.WritePascalString(player.Name);
						pak.WriteString(player.CharacterClass.Name, 4);
						//Dinberg:Instances - have to write zoneskinID, it uses this to display the text 'x is in y'.
						if (player.CurrentZone != null)
							pak.WriteByte((byte) player.CurrentZone.ZoneSkinID);
						else
							pak.WriteByte(255);
					}
				}
				else
				{
					pak.WriteShort(0x0000);
				}
				SendTCP(pak);
			}
		}

		public virtual void SendGroupInviteCommand(GamePlayer invitingPlayer, string inviteMessage)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Dialog)))
			{
				pak.WriteByte(0x00);
				pak.WriteByte(0x05);
				pak.WriteShort(invitingPlayer.Client.SessionID); //data1
				pak.Fill(0x00, 6); //data2&data3
				pak.WriteByte(0x01);
				pak.WriteByte(0x00);
				if (inviteMessage.Length > 0)
					pak.WriteString(inviteMessage, inviteMessage.Length);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}

			m_gameClient.Player.TempProperties.SetProperty(Client.v168.DialogResponseHandler.GROUP_INVITE_KEY, invitingPlayer.Name);
		}

		public virtual void SendGuildInviteCommand(GamePlayer invitingPlayer, string inviteMessage)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Dialog)))
			{
				pak.WriteByte(0x00);
				pak.WriteByte(0x03);
				pak.WriteShort(invitingPlayer.Client.SessionID); //data1
				pak.Fill(0x00, 6); //data2&data3
				pak.WriteByte(0x01);
				pak.WriteByte(0x00);
				if (inviteMessage.Length > 0)
					pak.WriteString(inviteMessage, inviteMessage.Length);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}

			m_gameClient.Player.TempProperties.SetProperty(Client.v168.DialogResponseHandler.GUILD_INVITE_KEY, invitingPlayer.Name);
		}
        private const ushort MAX_STORY_LENGTH = 1000;
        public virtual void SendGuildLeaveCommand(GamePlayer invitingPlayer, string inviteMessage)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Dialog)))
			{
				pak.WriteByte(0x00);
				pak.WriteByte(0x08);
				pak.WriteShort(invitingPlayer.ObjectID); //data1
				pak.Fill(0x00, 6); //data2&data3
				pak.WriteByte(0x01);
				pak.WriteByte(0x00);
				if (inviteMessage.Length > 0)
					pak.WriteString(inviteMessage, inviteMessage.Length);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
        }
        public virtual void SendQuestWindow(GameObject questGiver, GamePlayer player, RewardQuestBase quest, bool offer) // patch 0026
		{
		}
        public virtual void SendQuestRewardWindow(GameObject questGiver, GamePlayer player, PlayerRewardQuestProgress quest)
        {
        }

        public virtual void SendQuestOfferWindow(GameObject questGiver, GamePlayer player, RewardQuestTemplate quest)
        {
        }


        // i'm reusing the questsubscribe command for quest abort since its 99% the same, only different event dets fired
        // data 3 defines wether it's subscribe or abort
        public virtual void SendQuestSubscribeCommand(GameNPC invitingNPC, ushort questid, string inviteMessage)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Dialog)))
			{
				pak.WriteByte(0x00);
				pak.WriteByte(0x64);
				pak.WriteShort(questid); //questid, data1
				pak.WriteShort(invitingNPC.ObjectID); //data2
				pak.WriteShort(0x00); // 0x00 means subscribe data3
				pak.WriteShort(0x00);
				pak.WriteByte(0x01); // yes/no response
				pak.WriteByte(0x01); // autowrap message
				if (inviteMessage.Length > 0)
					pak.WriteString(inviteMessage, inviteMessage.Length);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		// i'm reusing the questsubscribe command for quest abort since its 99% the same, only different event dets fired
		// data 3 defines wether it's subscribe or abort
		public virtual void SendQuestAbortCommand(GameNPC abortingNPC, ushort questid, string abortMessage)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Dialog)))
			{
				pak.WriteByte(0x00);
				pak.WriteByte(0x64);
				pak.WriteShort(questid); //questid, data1
				pak.WriteShort(abortingNPC.ObjectID); //data2
				pak.WriteShort(0x01); // 0x01 means abort data3
				pak.WriteShort(0x00);
				pak.WriteByte(0x01); // yes/no response
				pak.WriteByte(0x01); // autowrap message
				if (abortMessage.Length > 0)
					pak.WriteString(abortMessage, abortMessage.Length);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendDialogBox(eDialogCode code, ushort data1, ushort data2, ushort data3, ushort data4,
		                                  eDialogType type, bool autoWrapText, string message)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Dialog)))
			{
				pak.WriteByte(0x00);
				pak.WriteByte((byte) code);
				pak.WriteShort(data1); //data1
				pak.WriteShort(data2); //data2
				pak.WriteShort(data3); //data3
				pak.WriteShort(data4); //data4
				pak.WriteByte((byte) type);
				pak.WriteByte((byte) (autoWrapText ? 0x01 : 0x00));
				if (message.Length > 0)
					pak.WriteString(message, message.Length);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendCustomDialog(string msg, CustomDialogResponse callback)
		{
			if (m_gameClient.Player == null)
				return;

			lock (m_gameClient.Player)
			{
				if (m_gameClient.Player.CustomDialogCallback != null)
					m_gameClient.Player.CustomDialogCallback(m_gameClient.Player, 0x00);
				m_gameClient.Player.CustomDialogCallback = callback;
			}

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Dialog)))
			{
				pak.WriteByte(0x00);
				pak.WriteByte((byte) eDialogCode.CustomDialog);
				pak.WriteShort(m_gameClient.SessionID); //data1
				pak.WriteShort(0x01); //custom dialog!	  //data2
				pak.WriteShort(0x00); //data3
				pak.WriteShort(0x00);
				pak.WriteByte((byte) (callback == null ? 0x00 : 0x01)); //ok or yes/no response
				pak.WriteByte((byte) (msg.Contains('\n') ? 0x00 : 0x01)); // autowrap text
				if (msg.Length > 0)
					pak.WriteString(msg, msg.Length);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual bool SendLosCheckRequest(GameObject source, GameObject target, ILosCheckListener listener)
		{
			return m_gameClient.Player?.LosCheckHandler.StartLosCheck(source, target, listener) ?? false;
		}

		public virtual void SendQuestListUpdate()
		{
			SendQuestListUpdate(0);
		}

		public virtual void SendQuestListUpdate(byte indexOffset)
		{
			m_gameClient.Player.SendQuestListUpdate(indexOffset, JOURNAL_MAX_QUEST_COUNT, SendQuestPacket);
		}

		public virtual void SendQuestUpdate(AbstractQuest quest)
		{
			SendQuestUpdate(quest, 0);
		}

		public virtual void SendQuestUpdate(AbstractQuest quest, byte indexOffset)
		{
			if (!m_gameClient.Player.TryGetQuestIndex(quest, out byte index))
				return;

			if (index + indexOffset >= JOURNAL_MAX_QUEST_COUNT + indexOffset)
				return;

			SendQuestPacket(quest, (byte) (index + indexOffset));
		}

		public virtual void SendQuestRemove(byte index)
		{
			if (m_gameClient.Player.NeedsQuestListRefreshAfterRemove(JOURNAL_MAX_QUEST_COUNT))
				SendQuestListUpdate();
			else
				SendQuestPacket(null, index);
		}

		public virtual void SendGroupWindowUpdate()
		{
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.VariousUpdate)))
			{
				pak.WriteByte(0x06);

				Group group = m_gameClient.Player.Group;
				if (group == null)
				{
					pak.WriteByte(0x00);
				}
				else
				{
					pak.WriteByte((byte) group.MemberCount);
				}

				pak.WriteByte(0x01);
				pak.WriteByte(0x00);

				if (group != null)
				{
					foreach (GameLiving updateLiving in group.GetMembersInTheGroup())
					{
						bool sameRegion = updateLiving.CurrentRegion == m_gameClient.Player.CurrentRegion;

						pak.WriteByte(updateLiving.Level);
						if (sameRegion)
						{
							pak.WriteByte(updateLiving.HealthPercent);
							pak.WriteByte(updateLiving.ManaPercent);

							byte playerStatus = 0;
							if (!updateLiving.IsAlive)
								playerStatus |= 0x01;
							if (updateLiving.IsMezzed)
								playerStatus |= 0x02;
							if (updateLiving.IsDiseased)
								playerStatus |= 0x04;
							if (updateLiving.IsPoisoned)
								playerStatus |= 0x08;
							if (updateLiving is GamePlayer &&
							    (updateLiving as GamePlayer).Client.ClientState == GameClient.eClientState.Linkdead)
								playerStatus |= 0x10;
							if (updateLiving.CurrentRegion != m_gameClient.Player.CurrentRegion)
								playerStatus |= 0x20;

							pak.WriteByte(playerStatus);
							// 0x00 = Normal , 0x01 = Dead , 0x02 = Mezzed , 0x04 = Diseased ,
							// 0x08 = Poisoned , 0x10 = Link Dead , 0x20 = In Another Region

							pak.WriteShort(updateLiving.ObjectID); //or session id?
						}
						else
						{
							pak.WriteInt(0x2000);
							pak.WriteByte(0);
						}
						pak.WritePascalString(updateLiving.Name);
						pak.WritePascalString(updateLiving is GamePlayer ? ((GamePlayer) updateLiving).CharacterClass.Name : "NPC");
						//classname
					}
				}
				SendTCP(pak);
			}
		}

		public virtual void SendGroupMembersUpdate(ReadOnlySpan<GameLiving> livings)
		{
			if (m_gameClient.Player?.Group == null)
				return;

			bool hasData = false;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.GroupMemberUpdate)))
			{
				foreach (GameLiving living in livings)
				{
					WriteGroupMemberUpdate(pak, living);
					hasData = true;
				}

				if (!hasData)
				{
					pak.ReleasePooledObject();
					return;
				}

				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendGroupMembersIconsUpdate(ReadOnlySpan<GameLiving> livings)
		{
			if (m_gameClient.Player?.Group == null)
				return;

			bool hasData = false;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.GroupMemberUpdate)))
			{
				foreach (GameLiving living in livings)
				{
					WriteGroupMemberIconsUpdate(pak, living);
					hasData = true;
				}

				if (!hasData)
				{
					pak.ReleasePooledObject();
					return;
				}

				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendInventorySlotsUpdate(List<eInventorySlot> slots)
		{
			// slots contain ints

			if (m_gameClient.Player == null)
				return;

			// clients crash if too long packet is sent
			// so we send big updates in parts
			if (slots == null || slots.Count <= ServerProperties.Properties.MAX_ITEMS_PER_PACKET)
			{
				SendInventorySlotsUpdateRange(slots, 0);
			}
			else
			{
				var updateSlots = new List<eInventorySlot>(ServerProperties.Properties.MAX_ITEMS_PER_PACKET);

				foreach (eInventorySlot slot in slots)
				{
					updateSlots.Add(slot);
					if (updateSlots.Count >= ServerProperties.Properties.MAX_ITEMS_PER_PACKET)
					{
						SendInventorySlotsUpdateRange(updateSlots, 0);
						updateSlots.Clear();
					}
				}
				if (updateSlots.Count > 0)
					SendInventorySlotsUpdateRange(updateSlots, 0);
			}
		}

		public virtual void SendInventoryItemsUpdate(IDictionary<int, DbInventoryItem> updateItems, eInventoryWindowType windowType)
		{
		}

		protected virtual void SendInventoryItemsPartialUpdate(IDictionary<int, DbInventoryItem> items, eInventoryWindowType windowType)
		{
		}

		public virtual void SendInventoryItemsUpdate(List<DbInventoryItem> itemsToUpdate)
		{
			SendInventoryItemsUpdate(eInventoryWindowType.Update, itemsToUpdate);
		}

		public virtual void SendInventoryItemsUpdate(eInventoryWindowType windowType, List<DbInventoryItem> itemsToUpdate)
		{
			if (m_gameClient.Player == null)
				return;
			if (itemsToUpdate == null)
			{
				SendInventorySlotsUpdateRange(null, windowType);
				return;
			}

			// clients crash if too long packet is sent
			// so we send big updates in parts
			var slotsToUpdate = new List<eInventorySlot>(Math.Min(ServerProperties.Properties.MAX_ITEMS_PER_PACKET, itemsToUpdate.Count));
			foreach (DbInventoryItem item in itemsToUpdate)
			{
				if (item == null)
					continue;

				slotsToUpdate.Add((eInventorySlot) item.SlotPosition);
				if (slotsToUpdate.Count >= ServerProperties.Properties.MAX_ITEMS_PER_PACKET)
				{
					SendInventorySlotsUpdateRange(slotsToUpdate, windowType);
					slotsToUpdate.Clear();
					windowType = eInventoryWindowType.Update;
				}
			}
			if (slotsToUpdate.Count > 0)
			{
				SendInventorySlotsUpdateRange(slotsToUpdate, windowType);
			}
		}

		public virtual void SendDoorState(Region region, GameDoorBase door)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.DoorState)))
			{
				ushort zone = (ushort)(door.DoorId / 1000000);
				int doorType = door.DoorId / 100000000;
				uint flag = door.Flag;

				// by default give all unflagged above ground non keep doors a default sound (excluding TrialsOfAtlantis zones)
				if (flag == 0 && doorType != 7 && region != null && region.IsDungeon == false && region.Expansion != (int)eClientExpansion.TrialsOfAtlantis)
				{
					flag = 1;
				}

				pak.WriteInt((uint)door.DoorId);
				pak.WriteByte((byte)(door.State == eDoorState.Open ? 0x01 : 0x00));
				pak.WriteByte((byte)flag);
				pak.WriteByte(0xFF);
				pak.WriteByte(0x0);
				SendTCP(pak);
			}
		}

		public virtual void SendMerchantWindow(MerchantTradeItems tradeItemsList, eMerchantWindowType windowType)
		{
			if (tradeItemsList != null)
			{
				for (byte page = 0; page < MerchantTradeItems.MAX_PAGES_IN_TRADEWINDOWS; page++)
				{
					IDictionary itemsInPage = tradeItemsList.GetItemsInPage((int)page);
					if (itemsInPage == null || itemsInPage.Count == 0)
						continue;

					using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.MerchantWindow)))
					{
						pak.WriteByte((byte) itemsInPage.Count); //Item count on this page
						pak.WriteByte((byte) windowType);
						pak.WriteByte((byte) page); //Page number
						pak.WriteByte(0x00); //Unused

						for (ushort i = 0; i < MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS; i++)
						{
							if (!itemsInPage.Contains((int)i))
								continue;

							var item = (DbItemTemplate) itemsInPage[(int)i];
							if (item != null)
							{
								pak.WriteByte((byte) i); //Item index on page
								pak.WriteByte((byte) item.Level);
								// some objects use this for count
								int value1;
								int value2;
								switch (item.Object_Type)
								{
									case (int) eObjectType.Arrow:
									case (int) eObjectType.Bolt:
									case (int) eObjectType.Poison:
									case (int) eObjectType.GenericItem:
										{
											value1 = item.PackSize;
											value2 = value1*item.Weight;
											break;
										}
									case (int) eObjectType.Thrown:
										{
											value1 = item.DPS_AF;
											value2 = item.PackSize;
											break;
										}
									case (int) eObjectType.Shield:
										{
											value1 = item.Type_Damage;
											value2 = item.Weight;
											break;
										}
									case (int) eObjectType.GardenObject:
										{
											value1 = 0;
											value2 = item.Weight;
											break;
										}
									default:
										{
											value1 = item.DPS_AF;
											value2 = item.Weight;
											break;
										}
								}
								pak.WriteByte((byte) value1);
								pak.WriteByte((byte) item.SPD_ABS);
								if (item.Object_Type == (int) eObjectType.GardenObject)
									pak.WriteByte((byte) (item.DPS_AF));
								else
									pak.WriteByte((byte) (item.Hand << 6));
								pak.WriteByte((byte) ((item.Type_Damage << 6) | item.Object_Type));
								//1 if item cannot be used by your class (greyed out)
								if (m_gameClient.Player != null && m_gameClient.Player.HasAbilityToUseItem(item))
									pak.WriteByte(0x00);
								else
									pak.WriteByte(0x01);
								pak.WriteShort((ushort) value2);
								//Item Price
								pak.WriteInt((uint) item.Price);
								pak.WriteShort((ushort) item.Model);
								pak.WritePascalString(item.Name);
							}
							else
							{
								if (log.IsErrorEnabled)
									log.Error("Merchant item template '" +
									          ((DbMerchantItem) itemsInPage[page*MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS + i]).ItemTemplateID +
									          "' not found, abort!!!");
								return;
							}
						}
						SendTCP(pak);
					}
				}
			}
			else
			{
				using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.MerchantWindow)))
				{
					pak.WriteByte(0); //Item count on this page
					pak.WriteByte((byte) windowType); //Unknown 0x00
					pak.WriteByte(0); //Page number
					pak.WriteByte(0x00); //Unused
					SendTCP(pak);
				}
			}
		}

		public virtual void SendTradeWindow()
		{
			if (m_gameClient.Player == null)
				return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.TradeWindow)))
			{
				lock (m_gameClient.Player.TradeWindow.Lock)
				{
					foreach (DbInventoryItem item in m_gameClient.Player.TradeWindow.TradeItems)
					{
						pak.WriteByte((byte) item.SlotPosition);
					}
					pak.Fill(0x00, 10 - m_gameClient.Player.TradeWindow.TradeItems.Count);

					pak.WriteShort(0x0000);
					pak.WriteShort((ushort) Money.GetMithril(m_gameClient.Player.TradeWindow.TradeMoney));
					pak.WriteShort((ushort) Money.GetPlatinum(m_gameClient.Player.TradeWindow.TradeMoney));
					pak.WriteShort((ushort) Money.GetGold(m_gameClient.Player.TradeWindow.TradeMoney));
					pak.WriteShort((ushort) Money.GetSilver(m_gameClient.Player.TradeWindow.TradeMoney));
					pak.WriteShort((ushort) Money.GetCopper(m_gameClient.Player.TradeWindow.TradeMoney));

					pak.WriteShort(0x0000);
					pak.WriteShort((ushort) Money.GetMithril(m_gameClient.Player.TradeWindow.PartnerTradeMoney));
					pak.WriteShort((ushort) Money.GetPlatinum(m_gameClient.Player.TradeWindow.PartnerTradeMoney));
					pak.WriteShort((ushort) Money.GetGold(m_gameClient.Player.TradeWindow.PartnerTradeMoney));
					pak.WriteShort((ushort) Money.GetSilver(m_gameClient.Player.TradeWindow.PartnerTradeMoney));
					pak.WriteShort((ushort) Money.GetCopper(m_gameClient.Player.TradeWindow.PartnerTradeMoney));

					pak.WriteShort(0x0000);
                    List<DbInventoryItem> items = m_gameClient.Player.TradeWindow.PartnerTradeItems;
					if (items != null)
					{
						pak.WriteByte((byte) items.Count);
						pak.WriteByte(0x01);
					}
					else
					{
						pak.WriteShort(0x0000);
					}
					pak.WriteByte((byte) (m_gameClient.Player.TradeWindow.Repairing ? 0x01 : 0x00));
					pak.WriteByte((byte) (m_gameClient.Player.TradeWindow.Combine ? 0x01 : 0x00));
					if (items != null)
					{
						foreach (DbInventoryItem item in items)
						{
							pak.WriteByte((byte) item.SlotPosition);
							pak.WriteByte((byte) item.Level);
							pak.WriteByte((byte) item.DPS_AF); // dps_af
							pak.WriteByte((byte) item.SPD_ABS); //spd_abs
							pak.WriteByte((byte) (item.Hand << 6));
							pak.WriteByte((byte) ((item.Type_Damage > 3 ? 0 : item.Type_Damage << 6) | item.Object_Type));
							pak.WriteShort((ushort) item.Weight); // weight
							pak.WriteByte(item.ConditionPercent); // con %
							pak.WriteByte(item.DurabilityPercent); // dur %
							pak.WriteByte((byte) item.Quality); // qua %
							pak.WriteByte((byte) item.Bonus); // bon %
							pak.WriteShort((ushort) item.Model); //model
							pak.WriteShort((ushort) item.Color); //color
							pak.WriteShort((ushort) item.Effect); //weaponproc
							if (item.Count > 1)
								pak.WritePascalString(item.Count + " " + item.Name);
							else
								pak.WritePascalString(item.Name); //size and name item
						}
					}
					if (m_gameClient.Player.TradeWindow is SelfCraftWindow)
						pak.WritePascalString("Combining for " + m_gameClient.Player.Name);
					else
						pak.WritePascalString("Trading with " + m_gameClient.Player.TradeWindow.Partner.Name); // transaction with ...
					SendTCP(pak);
				}
			}
		}

		public virtual void SendCloseTradeWindow()
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.TradeWindow)))
			{
				pak.Fill(0x00, 40);
				SendTCP(pak);
			}
		}

		public virtual void SendPlayerDied(GamePlayer killedPlayer, GameObject killer)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.PlayerDeath)))
			{
				pak.WriteShort(killedPlayer.ObjectID);
				if (killer != null)
					pak.WriteShort(killer.ObjectID);
				else
					pak.WriteShort(0x00);
				pak.Fill(0x0, 4);
				SendTCP(pak);
			}
		}

		public virtual void SendPlayerRevive(GamePlayer revivedPlayer)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.PlayerRevive)))
			{
				pak.WriteShort(revivedPlayer.ObjectID);
				pak.WriteShort(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendUpdatePlayer()
		{
			GamePlayer player = m_gameClient.Player;
			if (player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.VariousUpdate)))
			{
				pak.WriteByte(0x03); //subcode
				pak.WriteByte(0x0d); //number of entry
				pak.WriteByte(0x00); //subtype
				pak.WriteByte(0x00); //unk
				//entry :

				pak.WriteByte(player.GetDisplayLevel(m_gameClient.Player)); //level
				pak.WritePascalString(player.Name); // player name
				pak.WriteByte((byte) (player.MaxHealth >> 8)); // maxhealth high byte ?
				pak.WritePascalString(player.CharacterClass.Name); // class name
				pak.WriteByte((byte) (player.MaxHealth & 0xFF)); // maxhealth low byte ?
				pak.WritePascalString( /*"The "+*/player.CharacterClass.Profession); // Profession
				pak.WriteByte(0x00); //unk
                pak.WritePascalString(player.CharacterClass.GetTitle(player, player.Level)); // player level

				//todo make function to calcule realm rank
				//client.Player.RealmPoints
				//todo i think it s realmpoint percent not realrank
				pak.WriteByte((byte) player.RealmLevel); //urealm rank
				pak.WritePascalString(player.RealmRankTitle(player.Client.Account.Language)); // Realm title
				pak.WriteByte((byte) player.RealmSpecialtyPoints); // realm skill points
				pak.WritePascalString(player.CharacterClass.BaseName); // base class
				pak.WriteByte((byte) (HouseMgr.GetHouseNumberByPlayer(player) >> 8)); // personal house high byte
				pak.WritePascalString(player.GuildName); // Guild name
				pak.WriteByte((byte) (HouseMgr.GetHouseNumberByPlayer(player) & 0xFF)); // personal house low byte
				pak.WritePascalString(player.LastName); // Last name
				pak.WriteByte((byte) (player.MLLevel + 1)); // ML Level (+1)
				pak.WritePascalString(player.RaceName); // Race name
				pak.WriteByte(0x0);

				if (player.GuildRank != null)
					pak.WritePascalString(player.GuildRank.Title); // Guild title
				else
					pak.WritePascalString("");
				pak.WriteByte(0x0);

				AbstractCraftingSkill skill = CraftingMgr.getSkillbyEnum(player.CraftingPrimarySkill);
				if (skill != null)
					pak.WritePascalString(skill.Name); //crafter guilde: alchemist
				else
					pak.WritePascalString("None"); //no craft skill at start

				pak.WriteByte(0x0);
				pak.WritePascalString(player.CraftTitle.GetValue(player, player)); //crafter title: legendary alchemist
				pak.WriteByte(0x0);
				pak.WritePascalString(player.MLTitle.GetValue(player, player)); //ML title
				SendTCP(pak);
			}
		}

		public virtual void SendUpdatePlayerSkills(bool updateInternalCache)
		{
			if (m_gameClient.Player == null)
				return;

			// Get Skills as "Usable Skills" which are in network order ! (with forced update)
			var usableSkills = m_gameClient.Player.GetAllUsableSkills(updateInternalCache);

			bool sent = false; // set to true once we can't send packet anymore !
			int index = 0; // index of our position in the list !
			int total = usableSkills.Count; // cache List count.
			int packetCount = 0; // Number of packet sent for the entire list
			while (!sent)
			{
				int packetEntry = 0; // needed to tell client how much skill we send
				// using pak
				using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.VariousUpdate)))
				{
					// Write header
					pak.WriteByte(0x01); //subcode for skill
					pak.WriteByte((byte)0); //packet entries, can't know it for now...
					pak.WriteByte((byte)0x03); //subtype for following pages
					pak.WriteByte((byte)index); // packet first entry

					// getting pak filled
					while(index < total)
					{
						// this item will break the limit, send the packet before, keep index as is to continue !
						if ((index >= byte.MaxValue) || ((pak.Length + 8 + usableSkills[index].Item1.Name.Length) > 1000))
						{
							break;
						}

						// Enter Packet Values !! Format Level - Type - SpecialField - Bonus - Icon - Name
						Skill skill = usableSkills[index].Item1;
						Skill skillrelated = usableSkills[index].Item2;

						if (skill is Specialization)
						{
							Specialization spec = (Specialization)skill;
							pak.WriteByte((byte)spec.Level);
							pak.WriteByte((byte)spec.SkillType);
							pak.WriteShort(0);
							pak.WriteByte((byte)(m_gameClient.Player.GetModifiedSpecLevel(spec.KeyName) - spec.Level)); // bonus
							pak.WriteShort((ushort)spec.Icon);
							pak.WritePascalString(spec.Name);
						}
						else if (skill is Ability)
						{
							Ability ab = (Ability)skill;
							pak.WriteByte((byte)0);
							pak.WriteByte((byte)ab.SkillType);
							pak.WriteShort(0);
							pak.WriteByte((byte)0);
							pak.WriteShort((ushort)ab.Icon);
							pak.WritePascalString(ab.Name);

						}
						else if (skill is Spell)
						{
							Spell spell = (Spell)skill;
							pak.WriteByte((byte)spell.Level);
							pak.WriteByte((byte)spell.SkillType);

							// spec index for this Spell - Special for Song and Unknown Indexes...
							int spin = 0;
							if (spell.SkillType == eSkillPage.Songs)
							{
								spin = 0xFF;
							}
							else
							{
								// find this line Specialization index !
								if (skillrelated is SpellLine && !string.IsNullOrEmpty(((SpellLine)skillrelated).Spec))
								{
									spin = usableSkills.FindIndex(sk => (sk.Item1 is Specialization) && ((Specialization)sk.Item1).KeyName == ((SpellLine)skillrelated).Spec);

									if (spin == -1)
										spin = 0xFE;
								}
								else
								{
									spin = 0xFE;
								}
							}

							pak.WriteShort((ushort)spin); // special index for spellline
							pak.WriteByte(0); // bonus
							pak.WriteShort(spell.InternalIconID > 0 ? spell.InternalIconID : spell.Icon); // icon
							pak.WritePascalString(spell.Name);
						}
						else if (skill is Style)
						{
							Style style = (Style)skill;
							pak.WriteByte((byte)style.SpecLevelRequirement);
							pak.WriteByte((byte)style.SkillType);

							// Special pre-requisite (First byte is Pre-requisite Icon / second Byte is prerequisite code...)
							int pre = 0;

							switch (style.OpeningRequirementType)
							{
								case Style.eOpening.Offensive:
									pre = (int)style.AttackResultRequirement; // last result of our attack against enemy hit, miss, target blocked, target parried, ...
									if (style.AttackResultRequirement == Style.eAttackResultRequirement.Style)
									{
										// get style requirement value... find prerequisite style index from specs beginning...
										int styleindex = Math.Max(0, usableSkills.FindIndex(it => (it.Item1 is Style) && it.Item1.ID == style.OpeningRequirementValue));
										int speccount = Math.Max(0, usableSkills.FindIndex(it => (it.Item1 is Specialization) == false));
										pre |= ((byte)(100 + styleindex - speccount)) << 8;
									}
									break;
								case Style.eOpening.Defensive:
									pre = 100 + (int)style.AttackResultRequirement; // last result of enemies attack against us hit, miss, you block, you parry, ...
									break;
								case Style.eOpening.Positional:
									pre = 200 + style.OpeningRequirementValue;
									break;
							}

							// style required?
							if (pre == 0)
								pre = 0x100;

							pak.WriteShort((ushort)pre);
							pak.WriteByte(GlobalConstants.GetSpecToInternalIndex(style.Spec)); // index specialization in bonus...
							pak.WriteShort((ushort)style.Icon);
							pak.WritePascalString(style.Name);
						}

						packetEntry++;
						index++;
					}

					// test if we finished sending packets
					if (index >= total || index >= byte.MaxValue)
						sent = true;

					// rewrite header for count.
					pak.Position = 4;
					pak.WriteByte((byte)packetEntry);

					if (!sent)
						pak.WriteByte((byte)99);

					SendTCP(pak);

				}

				packetCount++;
			}

			// Send List Cast Spells...
			SendNonHybridSpellLines(updateInternalCache);
			// clear trainer cache
			m_gameClient.TrainerSkillCache = null;

		}

		/// <summary>
		/// Send non hybrid and advanced spell lines
		/// </summary>
		public virtual void SendNonHybridSpellLines(bool updateInternalCache)
		{
			GamePlayer player = m_gameClient.Player;
			if (player == null)
				return;

			var spellsXLines = player.GetAllUsableListSpells(updateInternalCache);

			int lineIndex = 0;
			foreach (var spXsl in spellsXLines)
			{
				// Prepare packet
				using(var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.VariousUpdate)))
				{
					// Add Line Header
					pak.WriteByte(0x02); //subcode
					pak.WriteByte((byte)(spXsl.Item2.Count + 1)); //number of entry
					pak.WriteByte(0x02); //subtype
					pak.WriteByte((byte)lineIndex); //number of line

					pak.WriteByte(0); // level, not used when spell line
					pak.WriteShort(0); // icon, not used when spell line
					pak.WritePascalString(spXsl.Item1.Name);

					// Add All Spells...
					foreach (Skill sp in spXsl.Item2)
					{
						int reqLevel = 1;
						if (sp is Style)
							reqLevel = ((Style)sp).SpecLevelRequirement;
						else if (sp is Ability)
							reqLevel = ((Ability)sp).SpecLevelRequirement;
						else
							reqLevel = sp.Level;

						pak.WriteByte((byte)reqLevel);
						pak.WriteShort(sp.Icon);
						pak.WritePascalString(sp.Name);
					}

					// Send
					SendTCP(pak);
				}

				lineIndex++;
			}
		}

		public virtual void SendUpdateCraftingSkills()
		{
			if (m_gameClient.Player == null)
				return;

            if (m_gameClient.Player is BTPlayer btp)
            {
                //this is so ugly, but saves so much time:)
                btp.WebSocket.SendPlayerInfo();
            }
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.VariousUpdate)))
			{
				pak.WriteByte(0x08); //subcode
				pak.WriteByte((byte) m_gameClient.Player.CraftingSkills.Count); //count
				pak.WriteByte(0x03); //subtype
				pak.WriteByte(0x00); //unk

				foreach (KeyValuePair<eCraftingSkill, int> de in m_gameClient.Player.CraftingSkills)
				{
					AbstractCraftingSkill curentCraftingSkill = CraftingMgr.getSkillbyEnum((eCraftingSkill) de.Key);
					pak.WriteShort(Convert.ToUInt16(Math.Max(0, de.Value))); //points
					pak.WriteByte(curentCraftingSkill.Icon); //icon
					pak.WriteInt(1);
					pak.WritePascalString(curentCraftingSkill.Name); //name
				}
				SendTCP(pak);
			}
		}

		public virtual void SendUpdateWeaponAndArmorStats()
		{
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.VariousUpdate)))
			{
				pak.WriteByte(0x05); //subcode
				pak.WriteByte(6); //number of entries
				pak.WriteByte(0x00); //subtype
				pak.WriteByte(0x00); //unk

				// weapondamage
				var wd = (int) (m_gameClient.Player.WeaponDamage(m_gameClient.Player.ActiveWeapon)*100.0);
				pak.WriteByte((byte) (wd / 256));
				pak.WritePascalString(" ");
				pak.WriteByte((byte) (wd % 256));
				pak.WritePascalString(" ");
				// weaponskill
				int ws = m_gameClient.Player.GetDisplayedWeaponSkill();
				pak.WriteByte((byte) (ws >> 8));
				pak.WritePascalString(" ");
				pak.WriteByte((byte) (ws & 0xff));
				pak.WritePascalString(" ");
				// overall EAF
				int eaf = m_gameClient.Player.EffectiveOverallAF;
				pak.WriteByte((byte) (eaf >> 8));
				pak.WritePascalString(" ");
				pak.WriteByte((byte) (eaf & 0xff));
				pak.WritePascalString(" ");

				SendTCP(pak);
			}
		}

		public virtual void SendEncumbrance()
		{
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Encumberance)))
			{
				pak.WriteShort((ushort) m_gameClient.Player.MaxCarryingCapacity);
				pak.WriteShort((ushort) m_gameClient.Player.Inventory.InventoryWeight);
				SendTCP(pak);
			}
		}

		public virtual void SendCustomTextWindow(string caption, IList<string> text)
		{
			if (text == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.DetailWindow)))
			{
				ReadOnlySpan<char> captionSpan = caption == null ? [] : caption;

				if (captionSpan.Length > byte.MaxValue)
					captionSpan = captionSpan[..byte.MaxValue];

				pak.WritePascalString(captionSpan);

				WriteCustomTextWindowData(pak, text);

				//Trailing Zero!
				pak.WriteByte(0);
				SendTCP(pak);
			}
		}

		public virtual void SendPlayerTitles()
		{
			IList<string> text = m_gameClient.Player.FormatStatistics();

			text.Add(" ");
			text.Add("Titles:");

			foreach (IPlayerTitle title in m_gameClient.Player.Titles)
				text.Add("- " + title.GetDescription(m_gameClient.Player));

			SendCustomTextWindow("Player Statistics", text);
		}

		public virtual void SendPlayerTitleUpdate(GamePlayer player)
		{
		}

		public virtual void SendAddFriends(string[] friendNames)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.AddFriend)))
			{
				foreach (string friend in friendNames)
					pak.WritePascalString(friend);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendRemoveFriends(string[] friendNames)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.RemoveFriend)))
			{
				foreach (string friend in friendNames)
					pak.WritePascalString(friend);
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendTimerWindow(string title, int seconds)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.TimerWindow)))
			{
				pak.WriteShort((ushort) seconds);
				pak.WriteByte((byte) title.Length);
				pak.WriteByte(1);

				ReadOnlySpan<char> titleSpan = title == null ? [] : title;

				if (titleSpan.Length > byte.MaxValue)
					titleSpan = titleSpan[..byte.MaxValue];

				pak.WriteString(titleSpan);

				SendTCP(pak);
			}
		}

		public virtual void SendCloseTimerWindow()
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.TimerWindow)))
			{
				pak.WriteShort(0);
				pak.WriteByte(0);
				pak.WriteByte(0);
				SendTCP(pak);
			}
		}

		public virtual void SendCustomTrainerWindow(int type, List<Tuple<Specialization, List<Tuple<Skill, byte>>>> tree)
		{
			if (m_gameClient.Player == null)
				return;

			GamePlayer player = m_gameClient.Player;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.TrainerWindow)))
			{
				if (tree != null && tree.Count > 0)
				{
					pak.WriteByte((byte) type); // index for Champion Line ID (returned for training request)
					pak.WriteByte((byte) 0); // Spec points available for this player.
					pak.WriteByte(2); // Champion Window Type
					pak.WriteByte(0);
					pak.WriteByte((byte)tree.Count); // Count of sublines

					for (int skillIndex = 0; skillIndex < tree.Count; skillIndex++)
					{
						pak.WriteByte((byte) (skillIndex + 1));
						pak.WriteByte((byte) tree[skillIndex].Item2.Where(t => t.Item1 != null).Count()); // Count of item for this line

						for (int itemIndex = 0; itemIndex < tree[skillIndex].Item2.Count; itemIndex++)
						{
							Skill sk = tree[skillIndex].Item2[itemIndex].Item1;

							if (sk != null)
							{
								pak.WriteByte((byte)(itemIndex + 1));

								if (sk is Style)
								{
									pak.WriteByte(2);
								}
								else if (sk is Spell)
								{
									pak.WriteByte(3);
								}
								else
								{
									pak.WriteByte(4);
								}

								pak.WriteShortLowEndian(sk.Icon); // Icon should be style icon + 3352 ???
								pak.WritePascalString(sk.Name);

								// Skill Status
								pak.WriteByte(1); // 0 = disable, 1 = trained, 2 = can train

								// Attached Skill
								if (tree[skillIndex].Item2[itemIndex].Item2 == 2)
								{
									pak.WriteByte(2); // count of attached skills
									pak.WriteByte((byte)(skillIndex << 8 + itemIndex));
									pak.WriteByte((byte)((skillIndex + 2) << 8 + itemIndex));
								}
								else if(tree[skillIndex].Item2[itemIndex].Item2 == 3)
								{
									pak.WriteByte(3); // count of attached skills
									pak.WriteByte((byte)(skillIndex << 8 + itemIndex));
									pak.WriteByte((byte)((skillIndex + 1) << 8 + itemIndex));
									pak.WriteByte((byte)((skillIndex + 2) << 8 + itemIndex));
								}
								else
								{
									// doesn't support other count
									pak.WriteByte(0);
								}
							}
						}
					}

					SendTCP(pak);
				}
			}
		}


		public virtual void SendChampionTrainerWindow(int type)
		{
			if (m_gameClient.Player == null)
				return;

			GamePlayer player = m_gameClient.Player;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.TrainerWindow)))
			{
				// Get Player CL Spec
				var clspec = player.GetSpecList().Where(sp => sp is LiveChampionsSpecialization).Cast<LiveChampionsSpecialization>().FirstOrDefault();

				// check if the tree can be used
				List<Tuple<MiniLineSpecialization, List<Tuple<Skill, byte>>>> tree = null;
				if (clspec != null)
				{
					tree = clspec.GetTrainerTreeDisplay(player, clspec.RetrieveTypeForIndex(type));
				}

				if (tree != null && tree.Count > 0)
				{
					pak.WriteByte((byte) type); // index for Champion Line ID (returned for training request)
					pak.WriteByte((byte) player.ChampionSpecialtyPoints); // Spec points available for this player.
					pak.WriteByte(2); // Champion Window Type
					pak.WriteByte(0);
					pak.WriteByte((byte)tree.Count); // Count of sublines

					for (int skillIndex = 0; skillIndex < tree.Count; skillIndex++)
					{
						pak.WriteByte((byte) (skillIndex + 1));
						pak.WriteByte((byte) tree[skillIndex].Item2.Where(t => t.Item1 != null).Count()); // Count of item for this line

						for (int itemIndex = 0; itemIndex < tree[skillIndex].Item2.Count; itemIndex++)
						{
							Skill sk = tree[skillIndex].Item2[itemIndex].Item1;

							if (sk != null)
							{
								pak.WriteByte((byte)(itemIndex + 1));

								if (sk is Style)
								{
									pak.WriteByte(2);
								}
								else if (sk is Spell)
								{
									pak.WriteByte(3);
								}
								else
								{
									pak.WriteByte(1);
								}

								pak.WriteShortLowEndian(sk.Icon); // Icon should be style icon + 3352 ???
								pak.WritePascalString(sk.Name);

								// Skill Status
								pak.WriteByte(clspec.GetSkillStatus(tree, skillIndex, itemIndex).Item1); // 0 = disable, 1 = trained, 2 = can train

								// Attached Skill
								if (tree[skillIndex].Item2[itemIndex].Item2 == 2)
								{
									pak.WriteByte(2); // count of attached skills
									pak.WriteByte((byte)(skillIndex << 8 + itemIndex));
									pak.WriteByte((byte)((skillIndex + 2) << 8 + itemIndex));
								}
								else if(tree[skillIndex].Item2[itemIndex].Item2 == 3)
								{
									pak.WriteByte(3); // count of attached skills
									pak.WriteByte((byte)(skillIndex << 8 + itemIndex));
									pak.WriteByte((byte)((skillIndex + 1) << 8 + itemIndex));
									pak.WriteByte((byte)((skillIndex + 2) << 8 + itemIndex));
								}
								else
								{
									// doesn't support other count
									pak.WriteByte(0);
								}
							}
						}
					}

					SendTCP(pak);
				}
			}
		}

		public virtual void SendTrainerWindow()
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.TrainerWindow)))
			{
				IList<Specialization> specs = m_gameClient.Player.GetSpecList().Where(it => it.Trainable).ToList();
				pak.WriteByte((byte) specs.Count);
				pak.WriteByte((byte) m_gameClient.Player.SkillSpecialtyPoints);
				pak.WriteByte(0);
				pak.WriteByte(0);

				int i = 0;
				foreach (Specialization spec in specs)
				{
					pak.WriteByte((byte) i++);
					pak.WriteByte((byte) spec.Level);
					pak.WriteByte((byte) (spec.Level + 1));
					pak.WritePascalString(spec.Name);
				}
				SendTCP(pak);
			}


			// send RA usable by this class
			var raList = RealmAbilityTraining.GetAvailableAbilities(m_gameClient.Player);
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.TrainerWindow)))
			{
				pak.WriteByte((byte) raList.Count);
				pak.WriteByte((byte) m_gameClient.Player.RealmSpecialtyPoints);
				pak.WriteByte(1);
				pak.WriteByte(0);

				int i = 0;
				foreach (RealmAbility ra in raList)
				{
					int level = m_gameClient.Player.GetAbilityLevel(ra.KeyName);
					pak.WriteByte((byte) i++);
					pak.WriteByte((byte) level);
					pak.WriteByte((byte) ra.CostForUpgrade(level));
					bool canBeUsed = ra.CheckRequirement(m_gameClient.Player);
					pak.WritePascalString(canBeUsed ? ra.Name : string.Format("[{0}]", ra.Name));
				}

				SendTCP(pak);
			}
		}

		public virtual void SendInterruptAnimation(GameLiving living)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.InterruptSpellCast)))
			{
				pak.WriteShort(living.ObjectID);
				pak.WriteShort(1);
				SendTCP(pak);
			}
		}

		public virtual void SendDisableSkill(List<(Skill, int)> skills)
		{
			if (m_gameClient.Player == null)
				return;

			var disabledSpells = new List<Tuple<byte, byte, ushort>>();
			var disabledSkills = new List<Tuple<ushort, ushort>>();

			var listspells = m_gameClient.Player.GetAllUsableListSpells();
			var listskills = m_gameClient.Player.GetAllUsableSkills();
			int specCount = listskills.Count(sk => sk.Item1 is Specialization);

			// Get through all disabled skills
			foreach ((Skill, int) disabled in skills)
			{
				// Check if spell
				byte lsIndex = 0;
				foreach (var ls in listspells)
				{
					int index = ls.Item2.FindIndex(sk => sk.SkillType == disabled.Item1.SkillType && sk.ID == disabled.Item1.ID);

					if (index > -1)
					{
						disabledSpells.Add(new(lsIndex, (byte) index, (ushort) (disabled.Item2 > 0 ? disabled.Item2 / 1000 : 0)));
						break;
					}

					lsIndex++;
				}

				int skIndex = listskills.FindIndex(skt => disabled.Item1.SkillType == skt.Item1.SkillType && disabled.Item1.ID == skt.Item1.ID) - specCount;

				if (skIndex > -1)
					disabledSkills.Add(new((ushort) skIndex, (ushort) (disabled.Item2 > 0 ? disabled.Item2 / 1000 : 0)));
			}

			if (disabledSkills.Count > 0)
			{
				// Send matching hybrid spell match
				using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.DisableSkills)))
				{
					byte countskill = (byte)Math.Min(disabledSkills.Count, 255);
					if (countskill > 0)
					{
						pak.WriteShort(0); // duration unused
						pak.WriteByte(countskill); // count...
						pak.WriteByte(1); // code for hybrid skill

						for (int i = 0 ; i < countskill ; i++)
						{
							pak.WriteShort(disabledSkills[i].Item1); // index
							pak.WriteShort(disabledSkills[i].Item2); // duration
						}

						SendTCP(pak);
					}
				}
			}

			if (disabledSpells.Count > 0)
			{
				var groupedDuration = disabledSpells.GroupBy(sp => sp.Item3);
				foreach (var groups in groupedDuration)
				{
					// Send matching list spell match
					using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.DisableSkills)))
					{
						byte total = (byte)Math.Min(groups.Count(), 255);
						if (total > 0)
						{
							pak.WriteShort(groups.Key); // duration
							pak.WriteByte(total); // count...
							pak.WriteByte(2); // code for list spells

							for (int i = 0 ; i < total ; i++)
							{
								pak.WriteByte(groups.ElementAt(i).Item1); // line index
								pak.WriteByte(groups.ElementAt(i).Item2); // spell index
							}

							SendTCP(pak);
						}
					}
				}
			}
		}

		// The player can suppress the game client's buff bar. Checked by every icon update so no call site can leak
		// an icon through; `SendClearAllIcons` is deliberately exempt so hiding can still wipe what is on screen.
		protected bool AreEffectIconsSuppressed => m_gameClient.Player is GamePlayer player && player.HideGameEffectIcons;

		public virtual void SendUpdateIcons(IList changedEffects, ref int lastUpdateEffectsCount)
		{
			byte fxcount = 0;
			if (m_gameClient.Player == null || AreEffectIconsSuppressed)
				return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.UpdateIcons)))
			{
				lock (m_gameClient.Player.EffectList)
				{
					foreach (IGameEffect effect in m_gameClient.Player.EffectList)
					{
						if (effect.Icon != 0)
							fxcount++;
					}

					pak.WriteByte(fxcount);
					pak.WriteByte(0); // unknown
					pak.WriteByte(0); // unknown
					pak.WriteByte(0); // unknown
					byte i = 0;
					foreach (IGameEffect effect in m_gameClient.Player.EffectList)
					{
						if (effect.Icon != 0)
						{
							pak.WriteByte((effect is GameSpellEffect || effect.Icon > 5000) ? i++ : (byte) 0xff);
							pak.WriteByte(0);
							pak.WriteShort(effect.Icon);
							//pak.WriteShort(effect.IsFading ? (ushort)1 : (ushort) (effect.RemainingTime/1000));
							pak.WriteShort((ushort) (effect.RemainingTime/1000));
							pak.WriteShort(effect.InternalID); // reference for shift+i or cancel spell
							pak.WritePascalString(effect.Name);
						}
					}
				}
				SendTCP(pak);
			}
		}

		public virtual void SendUpdateIcons(ref int lastUpdateEffectsCount, bool forced)
		{
			SendUpdateIcons(null, ref lastUpdateEffectsCount);
		}

		// Legacy clients receive the full effect list on every update, so an empty list clears the buff bar.
		public virtual void SendClearAllIcons(ref int lastUpdateEffectsCount)
		{
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.UpdateIcons)))
			{
				pak.WriteByte(0); // effects count
				pak.WriteByte(0); // unknown
				pak.WriteByte(0); // unknown
				pak.WriteByte(0); // unknown
				SendTCP(pak);
			}

			lastUpdateEffectsCount = 0;
		}

		public virtual void SendLevelUpSound()
		{
			// not sure what package this is, but it triggers the mob color update
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.RegionSound)))
			{
				pak.WriteShort(m_gameClient.Player.ObjectID);
				pak.WriteByte(1); //level up sounds
				pak.WriteByte((byte) m_gameClient.Player.Realm);
				SendTCP(pak);
			}
		}

		public virtual void SendRegionEnterSound(byte soundId)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.RegionSound)))
			{
				pak.WriteShort(m_gameClient.Player.ObjectID);
				pak.WriteByte(2); //region enter sounds
				pak.WriteByte(soundId);
				SendTCP(pak);
			}
		}

		public virtual void SendDebugMessage(string format, params object[] parameters)
		{
			if (m_gameClient.Account.PrivLevel > (int)ePrivLevel.Player || ServerProperties.Properties.ENABLE_DEBUG)
				SendMessage(String.Format("[DEBUG] " + format, parameters), eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		public virtual void SendDebugPopupMessage(string format, params object[] parameters)
		{
			if (m_gameClient.Account.PrivLevel > (int)ePrivLevel.Player || ServerProperties.Properties.ENABLE_DEBUG)
				SendMessage(String.Format("[DEBUG] " + format, parameters), eChatType.CT_System, eChatLoc.CL_PopupWindow);
		}

		public virtual void SendEmblemDialogue()
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.EmblemDialogue)))
			{
				pak.Fill(0x00, 4);
				SendTCP(pak);
			}
		}

		//FOR GM to test param and see min and max of each param
		public virtual void SendWeather(uint x, uint width, ushort speed, ushort fogdiffusion, ushort intensity, ushort effects = 0)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Weather)))
			{
				pak.WriteInt(x);
				pak.WriteInt(width);
				pak.WriteShort(fogdiffusion);
				pak.WriteShort(speed);
				pak.WriteShort(intensity);
				// Unused by the stock client (0x0508, 0xEB51, 0xFFBF seen live). Blackthorn's weather effects
				// read it: high byte fog bank level, low byte lightning seed.
				// weather_snow_enabled off: no snow bit, and the trailer below says so.
				bool snow = ServerProperties.Properties.WEATHER_SNOW_ENABLED;
				pak.WriteShort(snow ? effects : (ushort)(effects & 0xFF7F));
				// Blackthorn trailer, ignored by the game: 'B' 'T', flags (bit 0 = snow off
				// server-wide), flags ^ 0x5A. btmod reads it after the effects short.
				byte flags = (byte)(snow ? 0 : 1);
				pak.WriteByte(0x42);
				pak.WriteByte(0x54);
				pak.WriteByte(flags);
				pak.WriteByte((byte)(flags ^ 0x5A));
				SendTCP(pak);
			}
		}

		public virtual void SendPlayerModelTypeChange(GamePlayer player, byte modelType)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.PlayerModelTypeChange)))
			{
				pak.WriteShort(player.ObjectID);
				pak.WriteByte(modelType);
				pak.WriteByte((byte) (modelType == 3 ? 0x08 : 0x00)); //unused?
				SendTCP(pak);
			}
		}

		public virtual void SendObjectDelete(GameObject obj)
		{
			SendObjectDelete((ushort)obj.ObjectID);
		}

		public void SendObjectDelete(ushort oid)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ObjectDelete)))
			{
				pak.WriteShort(oid);
				pak.WriteShort(1); //TODO: unknown
				SendTCP(pak);
			}
		}

		public virtual void SendConcentrationList()
		{
			if (m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ConcentrationList)))
			{
				List<ECSGameSpellEffect> concentrationEffects = m_gameClient.Player.effectListComponent.GetConcentrationEffects();
				pak.WriteByte((byte) concentrationEffects.Count);
				pak.WriteByte(0); // unknown
				pak.WriteByte(0); // unknown
				pak.WriteByte(0); // unknown

				for (int i = 0; i < concentrationEffects.Count; i++)
				{
					IConcentrationEffect effect = concentrationEffects[i];
					pak.WriteByte((byte) i);
					pak.WriteByte(0); // unknown
					pak.WriteByte(effect.Concentration);
					pak.WriteShort(effect.Icon);
					WriteTruncatedName(pak, effect.Name);
					WriteTruncatedName(pak, effect.OwnerName);
				}

				SendTCP(pak);
			}

			static void WriteTruncatedName(GSTCPPacketOut pak, ReadOnlySpan<char> text)
			{
				const int MAX_LENGTH = 14;
				const int TRUNCATE_LENGTH = 12;

				if (text.Length > MAX_LENGTH)
				{
					Span<char> buffer = stackalloc char[MAX_LENGTH];
					text[..TRUNCATE_LENGTH].CopyTo(buffer);
					buffer[12] = '.';
					buffer[13] = '.';
					pak.WritePascalString(buffer);
				}
				else
					pak.WritePascalString(text);
			}
		}

		public void SendChangeTarget(GameObject newTarget)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ChangeTarget)))
			{
				pak.WriteShort(newTarget == null ? (ushort) 0 : newTarget.ObjectID);
				pak.WriteShort(0); // unknown
				SendTCP(pak);
			}
		}

		public void SendChangeGroundTarget(int x, int y, int z)
		{
			if (x < 0)
				throw new ArgumentOutOfRangeException(nameof(x), x, "Coordinate must be positive.");

			if (y < 0)
				throw new ArgumentOutOfRangeException(nameof(y), y, "Coordinate must be positive.");

			if (z < 0)
				throw new ArgumentOutOfRangeException(nameof(z), z, "Coordinate must be positive.");

			// 1.127.
			// If the position is too far away, the client will print "You attempt a GroundAssist, but the target is out of Range!".
			// If it's in range, it will print "Your ground target has been set with GroundAssist."
			// This means this shouldn't be used to force the ground target except when /groundassist is used.

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ChangeGroundTarget)))
			{
				pak.WriteInt((uint) x);
				pak.WriteInt((uint) y);
				pak.WriteInt((uint) z);
				SendTCP(pak);
			}
		}

		public virtual void SendPetWindow(GameLiving pet, ePetWindowAction windowAction, eAggressionState aggroState,
		                                  eWalkState walkState)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.PetWindow)))
			{
				pak.WriteShort(pet == null ? (ushort) 0 : pet.ObjectID);
				pak.WriteByte(0x00); //unused
				pak.WriteByte(0x00); //unused
				switch (windowAction)
					//0-released, 1-normal, 2-just charmed? | Roach: 0-close window, 1-update window, 2-create window
				{
					case ePetWindowAction.Open:
						pak.WriteByte(2);
						break;
					case ePetWindowAction.Update:
						pak.WriteByte(1);
						break;
					default:
						pak.WriteByte(0);
						break;
				}
				switch (aggroState) //1-aggressive, 2-defensive, 3-passive
				{
					case eAggressionState.Aggressive:
						pak.WriteByte(1);
						break;
					case eAggressionState.Defensive:
						pak.WriteByte(2);
						break;
					case eAggressionState.Passive:
						pak.WriteByte(3);
						break;
					default:
						pak.WriteByte(0);
						break;
				}
				switch (walkState) //1-follow, 2-stay, 3-goto, 4-here
				{
					case eWalkState.Follow:
						pak.WriteByte(1);
						break;
					case eWalkState.Stay:
						pak.WriteByte(2);
						break;
					case eWalkState.GoTarget:
						pak.WriteByte(3);
						break;
					case eWalkState.ComeHere:
						pak.WriteByte(4);
						break;
					default:
						pak.WriteByte(0);
						break;
				}
				pak.WriteByte(0x00); //unused

				if (pet != null)
				{
					lock (pet.EffectList)
					{
						int count = 0;
						foreach (IGameEffect effect in pet.EffectList)
						{
							pak.WriteShort(effect.Icon); // 0x08 - null terminated - (byte) list of shorts - spell icons on pet
							if (++count > 8) break;
						}
					}
				}

				pak.WriteByte(0x00); //null termination

				SendTCP(pak);
			}
		}

		public virtual void SendKeepInfo(IGameKeep keep)
		{
		}

		public virtual void SendKeepRealmUpdate(IGameKeep keep)
		{
		}

		public virtual void SendKeepRemove(IGameKeep keep)
		{
		}

		public virtual void SendKeepComponentInfo(IGameKeepComponent keepComponent)
		{
		}

		public virtual void SendKeepComponentDetailUpdate(IGameKeepComponent keepComponent)
		{
		}

		public virtual void SendKeepComponentRemove(IGameKeepComponent keepComponent)
		{
		}

		public virtual void SendWarmapUpdate(ICollection<IGameKeep> list)
		{
		}

		public virtual void SendWarmapBonuses()
		{
		}

		public virtual void SendWarmapDetailUpdate(List<List<byte>> fights, List<List<byte>> groups)
		{
		}

		//housing
		public virtual void SendHouse(House house)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HouseCreate)))
			{
				pak.WriteShort((ushort) house.HouseNumber);
				pak.WriteShort((ushort) house.Z);
				pak.WriteInt((uint) house.X);
				pak.WriteInt((uint) house.Y);
				pak.WriteShort((ushort) house.Heading);
				pak.WriteShort((ushort) house.PorchRoofColor);
				pak.WriteShort((ushort) house.GetPorchAndGuildEmblemFlags());
				pak.WriteShort((ushort) house.Emblem);
				pak.WriteByte((byte) house.Model);
				pak.WriteByte((byte) house.RoofMaterial);
				pak.WriteByte((byte) house.WallMaterial);
				pak.WriteByte((byte) house.DoorMaterial);
				pak.WriteByte((byte) house.TrussMaterial);
				pak.WriteByte((byte) house.PorchMaterial);
				pak.WriteByte((byte) house.WindowMaterial);
				pak.WriteByte(0x03);
				pak.WritePascalString(house.Name);

				SendTCP(pak);
			}
		}

		public virtual void SendRemoveHouse(House house)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HouseCreate)))
			{
				pak.WriteShort((ushort) house.HouseNumber);
				pak.WriteShort((ushort) house.Z);
				pak.WriteInt((uint) house.X);
				pak.WriteInt((uint) house.Y);
				pak.Fill(0x00, 15);
				pak.WriteByte(0x03);
				pak.WritePascalString("");

				SendTCP(pak);
			}
		}

		public virtual void SendHousePayRentDialog(string title)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.Dialog)))
			{
				pak.WriteByte(0x00);
				pak.WriteByte((byte) eDialogCode.HousePayRent);
				pak.Fill(0x00, 8); // empty
				pak.WriteByte(0x01); // type. Changed from 0x02 to `YesNo`. 0x02 seems invalid on 1.127.
				pak.WriteByte(0x01); // wrap
				if (title.Length > 0)
					pak.WriteString(title); // title ??
				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendGarden(House house)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HouseChangeGarden)))
			{
				pak.WriteShort((ushort) house.HouseNumber);
				pak.WriteByte((byte) house.OutdoorItems.Count);
				pak.WriteByte(0x80);

				foreach (var entry in house.OutdoorItems.OrderBy(entry => entry.Key))
				{
					var item = entry.Value;
					pak.WriteByte((byte) (entry.Key));
					pak.WriteShort((ushort) item.Model);
					pak.WriteByte((byte) item.Position);
					pak.WriteByte((byte) item.Rotation);
				}

				SendTCP(pak);
			}
		}

		public virtual void SendGarden(House house, int i)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HouseChangeGarden)))
			{
				pak.WriteShort((ushort) house.HouseNumber);
				pak.WriteByte(0x01);
				pak.WriteByte(0x00); // update
				var item = house.OutdoorItems[i];
				pak.WriteByte((byte) i);
				pak.WriteShort((ushort) item.Model);
				pak.WriteByte((byte) item.Position);
				pak.WriteByte((byte) item.Rotation);
				SendTCP(pak);
			}
		}

		public virtual void SendHouseOccupied(House house, bool flagHouseOccuped)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HouseChangeGarden)))
			{
				pak.WriteShort((ushort) house.HouseNumber);
				pak.WriteByte(0x00);
				pak.WriteByte((byte) (flagHouseOccuped ? 1 : 0));

				SendTCP(pak);
			}
		}

		public virtual void SendEnterHouse(House house)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HouseEnter)))
			{
				pak.WriteShort((ushort) house.HouseNumber);
				pak.WriteShort(25000); //constant!
				pak.WriteInt((uint) house.X);
				pak.WriteInt((uint) house.Y);
				pak.WriteShort((ushort) house.Heading); //useless/ignored by client.
				pak.WriteByte(0x00);
				pak.WriteByte((byte) house.GetGuildEmblemFlags()); //emblem style
				pak.WriteShort((ushort) house.Emblem); //emblem
				pak.WriteByte(0x00);
				pak.WriteByte(0x00);
				pak.WriteByte((byte) house.Model);
				pak.WriteByte((byte) house.DoorMaterial);
				pak.WriteByte(0x00);
				pak.WriteByte(0x00);
				pak.WriteByte((byte) house.Rug1Color);
				pak.WriteByte((byte) house.Rug2Color);
				pak.WriteByte((byte) house.Rug3Color);
				pak.WriteByte((byte) house.Rug4Color);
				pak.WriteByte(0x00);

				SendTCP(pak);
			}
		}

		public virtual void SendExitHouse(House house, ushort unknown = 0)
		{
			// do not send anything if client is leaving house due to linkdeath
			if (m_gameClient != null && m_gameClient.Player != null && m_gameClient.ClientState != GameClient.eClientState.Linkdead)
			{
				using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HouseExit)))
				{
					pak.WriteShort((ushort)house.HouseNumber);
					pak.WriteShort(unknown);
					SendTCP(pak);
				}
			}
		}

		public virtual void SendToggleHousePoints(House house)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HouseTogglePoints)))
			{
				pak.WriteShort((ushort) house.HouseNumber);
				pak.WriteByte(0x04);
				pak.WriteByte(0x00);

				SendTCP(pak);
			}
		}

		public virtual void SendHouseUsersPermissions(House house)
		{
			if(house == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HouseUserPermissions)))
			{
				pak.WriteByte((byte)house.HousePermissions.Count()); // number of permissions
				pak.WriteByte(0x00); // ?
				pak.WriteShort((ushort)house.HouseNumber); // house number

				foreach (var entry in house.HousePermissions)
				{
					// grab permission
					var perm = entry.Value;

					pak.WriteByte((byte)entry.Key); // Slot
					pak.WriteByte(0x00); // ?
					pak.WriteByte(0x00); // ?
					pak.WriteByte((byte)perm.PermissionType); // Type (Guild, Class, Race ...)
					pak.WriteByte((byte)perm.PermissionLevel); // Level (Friend, Visitor ...)
					pak.WritePascalString(perm.DisplayName);
				}

				SendTCP(pak);
			}
		}

		public virtual void SendFurniture(House house)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HousingItem)))
			{
				pak.WriteShort((ushort) house.HouseNumber);
				pak.WriteByte((byte) house.IndoorItems.Count);
				pak.WriteByte(0x80); //0x00 = update, 0x80 = complete package

				foreach (var entry in house.IndoorItems.OrderBy(entry => entry.Key))
				{
					var item = entry.Value;
					WriteHouseFurniture(pak, item, entry.Key);
				}

				SendTCP(pak);
			}
		}

		public virtual void SendFurniture(House house, int i)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HousingItem)))
			{
				pak.WriteShort((ushort) house.HouseNumber);
				pak.WriteByte(0x01); //cnt
				pak.WriteByte(0x00); //upd
				var item = house.IndoorItems[i];
				WriteHouseFurniture(pak, item, i);
				SendTCP(pak);
			}
		}

		public virtual void SendRentReminder(House house)
		{
			//0:00:58.047 S=>C 0xF7 show help window (topicIndex:106 houseLot?:4281)
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HelpWindow)))
			{
				pak.WriteShort(106); //short index
				pak.WriteShort((ushort) house.HouseNumber); //short lot
				SendTCP(pak);
			}
		}

		public virtual void SendStarterHelp()
		{
			//* 0:00:57.984 S=>C 0xF7 show help window (topicIndex:1 houseLot?:0)
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.HelpWindow)))
			{
				pak.WriteShort(1); //short index
				pak.WriteShort(0); //short lot
				SendTCP(pak);
			}
		}

		public virtual void SendPlaySound(eSoundType soundType, ushort soundID)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.PlaySound)))
			{
				pak.WriteShort((ushort) soundType);
				pak.WriteShort(soundID);
				pak.Fill(0x00, 8);
				SendTCP(pak);
			}
		}

		public virtual void SendKeepClaim(IGameKeep keep, byte flag)
		{
		}

		public virtual void SendKeepComponentUpdate(IGameKeep keep, bool LevelUp)
		{
		}

		public virtual void SendKeepComponentInteract(IGameKeepComponent component)
		{
		}

		public virtual void SendKeepComponentHookPoint(IGameKeepComponent component, int selectedHookPointIndex)
		{
		}

		public virtual void SendClearKeepComponentHookPoint(IGameKeepComponent component, int selectedHookPointIndex)
		{
		}

		public virtual void SendHookPointStore(GameKeepHookPoint hookPoint)
		{
		}

		public virtual void SendMovingObjectCreate(GameMovingObject obj)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.MovingObjectCreate)))
			{
				pak.WriteShort(obj.ObjectID);
				pak.WriteShort(0);
				pak.WriteShort(obj.Heading);
				pak.WriteShort((ushort) obj.Z);
				pak.WriteInt((uint) obj.X);
				pak.WriteInt((uint) obj.Y);
				pak.WriteShort(obj.Model);
				int flag = obj.Type() | ((byte)obj.Realm == 3 ? 0x40 : (byte)obj.Realm << 4) | obj.GetDisplayLevel(m_gameClient.Player) << 9;
				pak.WriteShort((ushort) flag); //(0x0002-for Ship,0x7D42-for catapult,0x9602,0x9612,0x9622-for ballista)
				pak.WriteShort(obj.Emblem); //emblem
				pak.WriteShort(0);
				pak.WriteInt(0);

				string name = obj.Name;

				LanguageDataObject translation = LanguageMgr.GetTranslation(m_gameClient, obj);
				if (translation != null)
				{
					if (!string.IsNullOrEmpty(((DbLanguageGameNpc)translation).Name))
						name = ((DbLanguageGameNpc)translation).Name;
				}

				pak.WritePascalString(name);/*pak.WritePascalString(obj.Name);*/
				pak.WriteByte(0); // trailing ?
				SendTCP(pak);
			}
		}

		public virtual void SendSiegeWeaponInterface(GameSiegeWeapon siegeWeapon, int time)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.SiegeWeaponInterface)))
			{
				var flag = (ushort) ((siegeWeapon.EnableToMove ? 1 : 0) | siegeWeapon.AmmoType << 8);
				pak.WriteShort(flag); //byte Ammo,  byte SiegeMoving(1/0)
				pak.WriteByte(0);
				pak.WriteByte(0); // Close interface(1/0)
				pak.WriteByte((byte) (time/10)); //time in 1000ms
				pak.WriteByte((byte) siegeWeapon.Ammo.Count); // external ammo count
				pak.WriteByte((byte) siegeWeapon.SiegeWeaponTimer.CurrentAction);
				pak.WriteByte((byte) siegeWeapon.AmmoSlot);
				pak.WriteShort(siegeWeapon.Effect);
				pak.WriteShort((ushort) time); // time (?)
				pak.WriteInt((uint) siegeWeapon.ObjectID);

                string name = siegeWeapon.Name;

                LanguageDataObject translation = LanguageMgr.GetTranslation(m_gameClient, siegeWeapon);
                if (translation != null)
                {
                    if (!string.IsNullOrEmpty(((DbLanguageGameNpc)translation).Name))
                        name = ((DbLanguageGameNpc)translation).Name;
                }

                pak.WritePascalString(name + " (" + siegeWeapon.CurrentState + ")");
				foreach (DbInventoryItem item in siegeWeapon.Ammo)
				{
					pak.WriteByte((byte) item.SlotPosition);
					pak.WriteByte((byte) item.Level);
					pak.WriteByte((byte) item.DPS_AF);
					pak.WriteByte((byte) item.SPD_ABS);
					pak.WriteByte((byte) (item.Hand*64));
					pak.WriteByte((byte) ((item.Type_Damage*64) + item.Object_Type));
					pak.WriteShort((ushort) item.Weight);
					pak.WriteByte(item.ConditionPercent); // % of con
					pak.WriteByte(item.DurabilityPercent); // % of dur
					pak.WriteByte((byte) item.Quality); // % of qua
					pak.WriteByte((byte) item.Bonus); // % bonus
					pak.WriteShort((ushort) item.Model);
					if (item.Emblem != 0)
						pak.WriteShort((ushort) item.Emblem);
					else
						pak.WriteShort((ushort) item.Color);
					pak.WriteShort((ushort) item.Effect);
					if (item.Count > 1)
						pak.WritePascalString(item.Count + " " + item.Name);
					else
						pak.WritePascalString(item.Name);
				}
				SendTCP(pak);
			}
		}

		public virtual void SendSiegeWeaponCloseInterface()
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.SiegeWeaponInterface)))
			{
				pak.WriteShort(0);
				pak.WriteShort(1);
				pak.Fill(0, 13);
				SendTCP(pak);
			}
		}

		public virtual void SendSiegeWeaponAnimation(GameSiegeWeapon siegeWeapon)
		{
			if (siegeWeapon == null)
				return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.SiegeWeaponAnimation)))
			{
				bool isGroundTargetValid = siegeWeapon.GroundTarget.IsValid;

				pak.WriteInt(siegeWeapon.ObjectID);
				pak.WriteInt(
					(uint)
					(siegeWeapon.TargetObject == null
						? (!isGroundTargetValid ? 0 : siegeWeapon.GroundTarget.X)
						: siegeWeapon.TargetObject.X));
				pak.WriteInt(
					(uint)
					(siegeWeapon.TargetObject == null
						? (!isGroundTargetValid ? 0 : siegeWeapon.GroundTarget.Y)
						: siegeWeapon.TargetObject.Y));
				pak.WriteInt(
					(uint)
					(siegeWeapon.TargetObject == null
						? (!isGroundTargetValid ? 0 : siegeWeapon.GroundTarget.Z)
						: siegeWeapon.TargetObject.Z));
				pak.WriteInt((uint) (siegeWeapon.TargetObject == null ? 0 : siegeWeapon.TargetObject.ObjectID));
				pak.WriteShort(siegeWeapon.Effect);
				pak.WriteShort((ushort) (siegeWeapon.SiegeWeaponTimer.TimeUntilElapsed/100));
				pak.WriteByte((byte) siegeWeapon.SiegeWeaponTimer.CurrentAction);
				pak.Fill(0, 3);
				SendTCP(pak);
			}
		}

		public virtual void SendSiegeWeaponFireAnimation(GameSiegeWeapon siegeWeapon, int timer)
		{
			if (siegeWeapon == null)
				return;
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.SiegeWeaponAnimation)))
			{
				pak.WriteInt((uint) siegeWeapon.ObjectID);
				pak.WriteInt((uint) (siegeWeapon.TargetObject == null ? 0 : siegeWeapon.TargetObject.X));
				pak.WriteInt((uint) (siegeWeapon.TargetObject == null ? 0 : siegeWeapon.TargetObject.Y));
				pak.WriteInt((uint) (siegeWeapon.TargetObject == null ? 0 : siegeWeapon.TargetObject.Z + 50));
				pak.WriteInt((uint) (siegeWeapon.TargetObject == null ? 0 : siegeWeapon.TargetObject.ObjectID));
				pak.WriteShort(siegeWeapon.Effect);
				pak.WriteShort((ushort) (timer/100));
				pak.WriteByte((byte) SiegeTimer.eAction.Fire);
				pak.WriteByte(0xAA);
				pak.WriteShort(0xFFBF);
				SendTCP(pak);
			}
		}

		public virtual void SendNPCsQuestEffect(GameNPC npc, eQuestIndicator indicator)
		{
		}

		public virtual void SendHexEffect(GamePlayer player, byte effect1, byte effect2, byte effect3, byte effect4,
		                                  byte effect5)
		{
		}

		public virtual void SendLivingDataUpdate(GameLiving living, bool updateStrings)
		{
			if (living == null)
				return;

			if (living is GamePlayer)
			{
				SendObjectRemove(living);
				SendPlayerCreate(living as GamePlayer);
				SendLivingEquipmentUpdate(living as GamePlayer);
			}
			else if (living is GameNPC)
			{
				SendNPCCreate(living as GameNPC);
				if ((living as GameNPC).Inventory != null)
					SendLivingEquipmentUpdate(living as GameNPC);
			}
		}

		public virtual void SendSoundEffect(ushort soundId, ushort zoneId, ushort x, ushort y, ushort z, ushort radius)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.SoundEffect)))
			{
				pak.WriteShort(soundId);
				pak.WriteShort(zoneId);
				pak.WriteShort(x);
				pak.WriteShort(y);
				pak.WriteShort(z);
				pak.WriteShort(radius);
				SendTCP(pak);
			}
		}

		public virtual void SendSetControlledHorse(GamePlayer player)
		{
		}

		public virtual void SendControlledHorse(GamePlayer player, bool flag)
		{
		}

		public virtual void SendCrash(string str)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(0x86))
			{
				pak.WriteByte(0xFF);
				pak.WritePascalString(str);
				SendTCP(pak);
			}
		}

		public virtual void SendRvRGuildBanner(GamePlayer player, bool show)
		{
		}

		public virtual void SendPlayerFreeLevelUpdate()
		{
		}

		public virtual void SendRegionColorScheme(byte color)
		{
		}

		public virtual void SendRegionColorScheme()
		{
			SendRegionColorScheme(GameServer.ServerRules.GetColorHandling(m_gameClient));
		}

		public virtual void SendVampireEffect(GameLiving living, bool show)
		{
		}

		public virtual void SendXFireInfo(byte flag)
		{
		}

		public virtual void SendMarketExplorerWindow()
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.MarketExplorerWindow)))
			{
				pak.WriteByte(255);
				pak.Fill(0, 3);
				SendTCP(pak);
			}
		}

		public virtual void SendMarketExplorerWindow(List<DbInventoryItem> items, byte page, byte maxpage)
		{
			if (m_gameClient == null || m_gameClient.Player == null)
				return;

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.MarketExplorerWindow)))
			{
				pak.WriteByte((byte)items.Count);
				pak.WriteByte(page);
				pak.WriteByte(maxpage);
				pak.WriteByte(0);
				foreach (DbInventoryItem item in items)
				{
					if (item.Realm != (int)m_gameClient.Player.Realm) continue;
					pak.WriteByte((byte)items.IndexOf(item));
					pak.WriteByte((byte)item.Level);
					int value1; // some object types use this field to display count
					int value2; // some object types use this field to display count
					switch (item.Object_Type)
					{
						case (int)eObjectType.Arrow:
						case (int)eObjectType.Bolt:
						case (int)eObjectType.Poison:
						case (int)eObjectType.GenericItem:
							value1 = item.PackSize;
							value2 = item.SPD_ABS; break;
						case (int)eObjectType.Thrown:
							value1 = item.DPS_AF;
							value2 = item.PackSize; break;
						case (int)eObjectType.Instrument:
							value1 = (item.DPS_AF == 2 ? 0 : item.DPS_AF); // 0x00 = Lute ; 0x01 = Drum ; 0x03 = Flute
							value2 = 0; break; // unused
						case (int)eObjectType.Shield:
							value1 = item.Type_Damage;
							value2 = item.DPS_AF; break;
						case (int)eObjectType.GardenObject:
						case (int)eObjectType.HouseWallObject:
						case (int)eObjectType.HouseFloorObject:
							value1 = 0;
							value2 = item.SPD_ABS; break;
						default:
							value1 = item.DPS_AF;
							value2 = item.SPD_ABS; break;
					}
					pak.WriteByte((byte)value1);
					pak.WriteByte((byte)value2);
					if (item.Object_Type == (int)eObjectType.GardenObject)
						pak.WriteByte((byte)(item.DPS_AF));
					else
						pak.WriteByte((byte)(item.Hand << 6));
					pak.WriteByte((byte)((item.Type_Damage > 3 ? 0 : item.Type_Damage << 6) | item.Object_Type));
					pak.WriteByte((byte)(m_gameClient.Player.HasAbilityToUseItem(item.Template) ? 0 : 1));
					pak.WriteShort((ushort)(item.PackSize > 1 ? item.Weight * item.PackSize : item.Weight));
					pak.WriteByte((byte)item.ConditionPercent);
					pak.WriteByte((byte)item.DurabilityPercent);
					pak.WriteByte((byte)item.Quality);
					pak.WriteByte((byte)item.Bonus);
					pak.WriteShort((ushort)item.Model);
					if (item.Emblem != 0)
						pak.WriteShort((ushort)item.Emblem);
					else
						pak.WriteShort((ushort)item.Color);
					pak.WriteShort((byte)item.Effect);
					pak.WriteShort(item.OwnerLot);//lot
					pak.WriteInt((uint)item.SellPrice);

					if (ServerProperties.Properties.CONSIGNMENT_USE_BP)
					{
						string bpPrice = string.Empty;
						if (item.SellPrice > 0)
							bpPrice = "[" + item.SellPrice.ToString() + " BP";

						if (item.Count > 1)
							pak.WritePascalString(item.Count + " " + item.Name);
						else if (item.PackSize > 1)
							pak.WritePascalString(item.PackSize + " " + item.Name + bpPrice);
						else
							pak.WritePascalString(item.Name + bpPrice);
					}
					else
					{
						if (item.Count > 1)
							pak.WritePascalString(item.Count + " " + item.Name);
						else if (item.PackSize > 1)
							pak.WritePascalString(item.PackSize + " " + item.Name);
						else
							pak.WritePascalString(item.Name);
					}
				}

				SendTCP(pak);
			}
		}

		public virtual void SendMasterLevelWindow(byte ml)
		{
			// If required ML=0 then send current player ML data
			byte mlRequired = (ml == 0
			                   ? ((byte) m_gameClient.Player.MLLevel == 0 ? (byte) 1 : (byte) m_gameClient.Player.MLLevel)
			                   : ml);

			double mlXPPercent = 0;

			if (m_gameClient.Player.MLLevel < 10)
			{
				mlXPPercent = 100.0*m_gameClient.Player.MLExperience/
					m_gameClient.Player.GetMLExperienceForLevel((m_gameClient.Player.MLLevel + 1));
			}
			else
			{
				mlXPPercent = 100.0; // ML10 has no MLXP, so always 100%
			}

			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.MasterLevelWindow)))
			{
				pak.WriteByte((byte) mlXPPercent); // MLXP (displayed in window)
				pak.WriteByte(0x64);
				pak.WriteByte((byte) (m_gameClient.Player.MLLevel + 1)); // ML level + 1
				pak.WriteByte(0x00);
				pak.WriteByte(ml); // Required ML

				if (mlRequired < 10)
				{
					// ML level completion is displayed client side for Step 11
					for (int i = 1; i < 11; i++)
					{
						string description = m_gameClient.Player.GetMLStepDescription(mlRequired, i);
						pak.WritePascalString(description);
					}
				}
				else
				{
					pak.WriteByte(0x00);
				}

				pak.WriteByte(0x00);
				SendTCP(pak);
			}
		}

		public virtual void SendConsignmentMerchantMoney(long money)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.ConsignmentMerchantMoney)))
			{
				pak.WriteByte((byte)Money.GetCopper(money));
				pak.WriteByte((byte)Money.GetSilver(money));
				pak.WriteShort((ushort)Money.GetGold(money));

				// Yes, these are sent in reverse order! - tolakram confirmed 1.98 - 1.109
				pak.WriteShort((ushort)Money.GetMithril(money));
				pak.WriteShort((ushort)Money.GetPlatinum(money));

				SendTCP(pak);
			}
		}

		public virtual void SendMinotaurRelicMapRemove(byte id)
		{
		}

		public virtual void SendMinotaurRelicMapUpdate(byte id, ushort region, int x, int y, int z)
		{
		}

		public virtual void SendMinotaurRelicWindow(GamePlayer player, int spell, bool flag)
		{
		}

		public virtual void SendMinotaurRelicBarUpdate(GamePlayer player, int xp)
		{
		}

		public virtual void SendBlinkPanel(byte flag)
		{
		}

		/// <summary>
		/// The bow prepare animation
		/// </summary>
		public virtual int BowPrepare
		{
			get { return 0x01F4; }
		}

		/// <summary>
		/// The bow shoot animation
		/// </summary>
		public virtual int BowShoot
		{
			get { return 0x1F7; }
		}

		/// <summary>
		/// one dual weapon hit animation
		/// </summary>
		public virtual int OneDualWeaponHit
		{
			get { return 0x1F5; }
		}

		/// <summary>
		/// both dual weapons hit animation
		/// </summary>
		public virtual int BothDualWeaponHit
		{
			get { return 0x1F6; }
		}

		#endregion

		private byte WarlockChamberEffectId(GameSpellEffect effect)
		{
			return 0; // ??
		}

		protected virtual void SendQuestPacket(AbstractQuest quest, byte index)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.QuestEntry)))
			{
				pak.WriteByte(index);

				if (quest.Step <= 0)
				{
					pak.WriteByte(0);
					pak.WriteByte(0);
					pak.WriteByte(0);
				}
				else
				{
					ReadOnlySpan<char> nameSpan = quest.Name;
					ReadOnlySpan<char> descSpan = "";// quest.Description;

					if (nameSpan.Length > byte.MaxValue)
						nameSpan = nameSpan[..byte.MaxValue];

					if (descSpan.Length > byte.MaxValue)
						descSpan = descSpan[..byte.MaxValue];

					pak.WriteByte((byte) nameSpan.Length);
					pak.WriteByte((byte) descSpan.Length);
					pak.WriteByte(0);
					pak.WriteNonNullTerminatedString(nameSpan); //Write Quest Name without trailing 0
					pak.WriteNonNullTerminatedString(descSpan); //Write Quest Description without trailing 0
				}

				SendTCP(pak);
			}
		}

		protected virtual void SendTaskInfo()
		{
		}

		protected string BuildTaskString()
		{
			if (m_gameClient.Player == null)
				return string.Empty;

			AbstractTask task = m_gameClient.Player.GameTask;
			AbstractMission pMission = m_gameClient.Player.Mission;

			AbstractMission gMission = null;
			if (m_gameClient.Player.Group != null)
				gMission = m_gameClient.Player.Group.Mission;

			AbstractMission rMission = null;

			//all the task info is sent in name field

			string taskStr = string.Empty;
			if (task == null)
				taskStr = "You have no current personal task.\n";
			else taskStr = "[" + task.Name + "] " + task.Description + ".\n";

			string personalMission = string.Empty;
			if (pMission != null)
				personalMission = "[" + pMission.Name + "] " + pMission.Description + ".\n";

			string groupMission = string.Empty;
			if (gMission != null)
				groupMission = "[" + gMission.Name + "] " + gMission.Description + ".\n";

			string realmMission = string.Empty;
			if (rMission != null)
				realmMission = "[" + rMission.Name + "]" + " " + rMission.Description + ".\n";

			string name = taskStr + personalMission + groupMission + realmMission;

			if (name.Length > ushort.MaxValue)
			{
				if (log.IsWarnEnabled)
					log.Warn("Task packet name is too long for 1.71 clients (" + name.Length + ") '" + name + "'");
				name = name.Substring(0, ushort.MaxValue);
			}
			if (name.Length > 2048 - 10)
			{
				name = name.Substring(0, 2048 - 10 - name.Length);
			}

			return name;
		}

		protected virtual void WriteGroupMemberUpdate(GSTCPPacketOut pak, GameLiving living)
		{
			pak.WriteByte((byte) (living.GroupIndex + 1)); // From 1 to 8
			bool sameRegion = living.CurrentRegion == m_gameClient.Player.CurrentRegion;
            GamePlayer player = null;

            if (sameRegion)
            {
                player = living as GamePlayer;

				pak.WriteByte(player != null ? player.HealthPercentGroupWindow : living.HealthPercent);

				pak.WriteByte(living.ManaPercent);

				byte playerStatus = 0;
				if (living.Health <=0)
					playerStatus |= 0x01;
				if (living.IsMezzed)
					playerStatus |= 0x02;
				if (living.IsDiseased)
					playerStatus |= 0x04;
				if (living.IsPoisoned)
					playerStatus |= 0x08;
				if (player?.Client.ClientState == GameClient.eClientState.Linkdead)
					playerStatus |= 0x10;

				pak.WriteByte(playerStatus);
				// 0x00 = Normal , 0x01 = Dead , 0x02 = Mezzed , 0x04 = Diseased ,
				// 0x08 = Poisoned , 0x10 = Link Dead , 0x20 = In Another Region
			}
			else
			{
				pak.WriteShort(0);
				pak.WriteByte(0x20);
			}
		}

		protected virtual void WriteGroupMemberIconsUpdate(GSTCPPacketOut pak, GameLiving living)
		{
			pak.WriteByte((byte) (0x80 | living.GroupIndex));

			if (living.CurrentRegion != m_gameClient.Player.CurrentRegion)
			{
				pak.WriteByte(0);
				return;
			}

			lock (living.EffectList)
			{
				byte i = 0;
				foreach (IGameEffect effect in living.EffectList)
					if (effect is GameSpellEffect)
						i++;
				pak.WriteByte(i);
				foreach (IGameEffect effect in living.EffectList)
					if (effect is GameSpellEffect)
						pak.WriteShort(effect.Icon);
			}
		}

		public virtual void SendGroupMembersMapUpdate(ReadOnlySpan<GameLiving> livings) { }

		protected virtual void SendInventorySlotsUpdateRange(List<eInventorySlot> slots, eInventoryWindowType windowType)
		{
			using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(GetPacketCode(eServerPackets.InventoryUpdate)))
			{
				pak.WriteByte((byte) (slots == null ? 0 : slots.Count));
				pak.WriteByte(
					(byte) ((m_gameClient.Player.IsCloakHoodUp ? 0x01 : 0x00) | (int) m_gameClient.Player.rangeAttackComponent.ActiveQuiverSlot));
				//bit0 is hood up bit4 to 7 is active quiver
				pak.WriteByte(m_gameClient.Player.VisibleActiveWeaponSlots);
				pak.WriteByte((byte)windowType); //preAction (0x00 - Do nothing)
				if (slots != null)
				{
					foreach (int updatedSlot in slots)
					{
						if (updatedSlot >= (int) eInventorySlot.Consignment_First && updatedSlot <= (int) eInventorySlot.Consignment_Last)
							pak.WriteByte(
								(byte) (updatedSlot - (int) eInventorySlot.Consignment_First + (int) eInventorySlot.HousingInventory_First));
						else
							pak.WriteByte((byte) (updatedSlot));
						DbInventoryItem item = m_gameClient.Player.Inventory.GetVisualItem((eInventorySlot) updatedSlot);

						if (item == null)
						{
							pak.Fill(0x00, 18);
							continue;
						}

						pak.WriteByte((byte) item.Level);

						int value1; // some object types use this field to display count
						int value2; // some object types use this field to display count
						switch (item.Object_Type)
						{
							case (int) eObjectType.Arrow:
							case (int) eObjectType.Bolt:
							case (int) eObjectType.Poison:
							case (int) eObjectType.GenericItem:
								value1 = item.Count;
								value2 = item.SPD_ABS;
								break;
							case (int) eObjectType.Thrown:
								value1 = item.DPS_AF;
								value2 = item.Count;
								break;
							case (int) eObjectType.Instrument:
								value1 = (item.DPS_AF == 2 ? 0 : item.DPS_AF); // 0x00 = Lute ; 0x01 = Drum ; 0x03 = Flute
								value2 = 0;
								break; // unused
							case (int) eObjectType.Shield:
								value1 = item.Type_Damage;
								value2 = item.DPS_AF;
								break;
							case (int) eObjectType.GardenObject:
								value1 = 0;
								value2 = item.SPD_ABS;
								break;
							default:
								value1 = item.DPS_AF;
								value2 = item.SPD_ABS;
								break;
						}
						pak.WriteByte((byte) value1);
						pak.WriteByte((byte) value2);

						if (item.Object_Type == (int) eObjectType.GardenObject)
							pak.WriteByte((byte) (item.DPS_AF));
						else
							pak.WriteByte((byte) (item.Hand << 6));
						pak.WriteByte((byte) ((item.Type_Damage > 3 ? 0 : item.Type_Damage << 6) | item.Object_Type));
						pak.WriteShort((ushort) item.Weight);
						pak.WriteByte(item.ConditionPercent); // % of con
						pak.WriteByte(item.DurabilityPercent); // % of dur
						pak.WriteByte((byte) item.Quality); // % of qua
						pak.WriteByte((byte) item.Bonus); // % bonus
						pak.WriteShort((ushort) item.Model);
						if (item.Emblem != 0)
							pak.WriteShort((ushort) item.Emblem);
						else
							pak.WriteShort((ushort) item.Color);
						pak.WriteShort((ushort) item.Effect);
						string name = item.Name;
						if (item.Count > 1)
							name = item.Count + " " + name;
						if (item.SellPrice > 0)
						{
							if (ServerProperties.Properties.CONSIGNMENT_USE_BP)
								name += "[" + item.SellPrice + " BP]";
							else
								name += "[" + Money.GetString(item.SellPrice) + "]";
						}
						pak.WritePascalString(name);
					}
				}
				SendTCP(pak);
			}
		}

		public virtual void SendInventoryItemsPartialUpdate(List<DbInventoryItem> items, eInventoryWindowType windowType)
		{
		}

		protected static void WriteCustomTextWindowData(GSTCPPacketOut pak, IList<string> text)
		{
			byte line = 0;
			bool needBreak = false;

			foreach (var listStr in text)
			{
				if (listStr != null)
				{
					if (pak.Position + 4 > MAX_PACKET_LENGTH) // line + pascalstringline(1) + trailingZero
						return;

					pak.WriteByte(++line);
					ReadOnlySpan<char> str = listStr.AsSpan();

					while (str.Length > byte.MaxValue)
					{
						ReadOnlySpan<char> s = str[..byte.MaxValue];

						if (pak.Position + s.Length + 2 > MAX_PACKET_LENGTH)
						{
							needBreak = true;
							break;
						}

						pak.WritePascalString(s);
						str = str[byte.MaxValue..];

						if (line >= 200 || pak.Position + Math.Min(byte.MaxValue, str.Length) + 2 >= MAX_PACKET_LENGTH)
							// line + pascalstringline(1) + trailingZero
							return;

						pak.WriteByte(++line);
					}

					if (pak.Position + str.Length + 2 > MAX_PACKET_LENGTH) // str.Length + trailing zero
					{
						str = str[..(int) Math.Max(Math.Min(1, str.Length), MAX_PACKET_LENGTH - pak.Position - 2)];
						needBreak = true;
					}

					pak.WritePascalString(str);

					if (needBreak || line >= 200) // Check max packet length or max stings in window (0 - 199)
						break;
				}
			}
		}

		protected virtual void WriteHouseFurniture(GSTCPPacketOut pak, IndoorItem item, int index)
		{
			pak.WriteByte((byte) index);
			pak.WriteShort((ushort) item.Model);
			pak.WriteShort((ushort) item.Color);
			pak.WriteByte(0x00);
			pak.WriteByte(0x00);
			pak.WriteShort((ushort) item.X);
			pak.WriteShort((ushort) item.Y);
			pak.WriteShort((ushort) item.Rotation);

			int size = item.Size;
			if (size == 0)
				size = 100;

			pak.WriteByte((byte) size);
			pak.WriteByte((byte) item.Position);
			pak.WriteByte((byte) (item.PlacementMode - 2));
		}

		public virtual void SendDelveInfo(string info, string from = "")
        {
		}
	}
}
