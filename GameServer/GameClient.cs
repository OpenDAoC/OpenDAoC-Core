using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;
using DOL.Network;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class GameClient : BaseClient, ICustomParamsValuable, IServiceObject<GameClient>, ITickPooledList<GameClient>
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private ConcurrentDictionary<int, ConcurrentDictionary<int, long>> _tooltipRequestTimes = new();
        private readonly Lock _disconnectLock = new();

        public ServiceObjectId ServiceObjectId { get; }

        public DbAccount Account
        {
            get;
            set
            {
                field = value;
                this.Init(value.CustomParams, param => param.KeyName, param => param.Value);
                // Load character page preference from the already-populated CustomParamsDictionary
                CharacterPage = 1;
                if (this.TryGetParamSingle<string>("CharacterPage", out string pgStr) == CustomParamsExtensions.RetrievalResult.Success
                    && int.TryParse(pgStr, out int pg) && (pg == 1 || pg == 2))
                {
                    CharacterPage = pg;
                }

                HasSeenPatchNotes = false; // reset when connecting with a new client
                GameEventMgr.Notify(GameClientEvent.AccountLoaded, this);
            }
        }

        public virtual eClientState ClientState
        {
            get;
            set
            {
                eClientState oldState = field;

                // Refresh ping timeouts immediately when we change into playing state or char screen.
                if ((oldState != eClientState.Playing && value is eClientState.Playing) ||
                    (oldState != eClientState.CharScreen && value is eClientState.CharScreen))
                {
                    PingTime = GameLoop.GameLoopTime;
                    Player?.LastPositionUpdatePacketReceivedTime = GameLoop.GameLoopTime;
                }

                /*
                 * temporarily disable this, we sholdnt be doing this stuff here and I Think it might be causing issues
                // [BT] stuff
                if (Player != null && value == eClientState.Playing)
                {
                    if (Player.CurrentRegionID == OldThidranki.RegionId)
                    {
                        IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                        if (handler != null)
                        {
                            handler.Execute(null, Player);
                        }
                        Player.PlayerObjectCache.Clear();
                    }
                    else if (Player is BTPlayer btPlayer && btPlayer.ShouldApplyOFBolster())
                    {
                        // Auto-apply OF bolster on login if enabled and in eligible zone
                        btPlayer.StartOFBolsterEffect();
                    }
                    else
                    {
                        // Remove bolster if not in any bolster zone
                        ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(Player, eEffect.BGBolster);
                        if (bolsterEffect != null)
                            bolsterEffect.End();
                    }
                }*/

                // [BT] stuff
                if (Player != null && Player is BTPlayer btp)
                {
                    btp.WebSocket.SendUpdateClientState(value);
                } else
                {
                    this.SendUpdateClientState(value);
                }

                field = value;
                GameEventMgr.Notify(GameClientEvent.StateChanged, this);
            }
        } = eClientState.NotConnected;

        public GamePlayer Player
        {
            get;
            set
            {
                if (field != null && field.ObjectState is not GameObject.eObjectState.Deleted)
                {
                    if (log.IsErrorEnabled)
                    {
                        string message = $"GameClient.Player is being replaced but hasn't been deleted yet (current: {field}) (new: {field}){Environment.NewLine}{Environment.StackTrace}";
                        log.Error(message);
                    }

                    field.Delete();
                }

                ActiveKeepHookPointComponent = null;
                field = value;
                GameEventMgr.Notify(GameClientEvent.PlayerLoaded, this); // Seems not right.
            }
        }

        public IPAddress TcpAddress { get; private set; }
        public IPEndPoint UdpEndPoint { get; set; }
        public Dictionary<string, object> CustomParamsDictionary { get; set; }
        public bool IsPlaying => ClientState is eClientState.Playing or eClientState.Linkdead;
        public ushort SessionID => SessionId.Value;
        public bool HasSeenPatchNotes { get; set; }
        public List<Tuple<Specialization, List<Tuple<int, int, Skill>>>> TrainerSkillCache { get; set; }
        public long LinkDeathTime { get; set; }
        public int ActiveCharIndex { get; set; } = -1;
        public int CharacterPage { get; set; } = 1;
        public int[] CharacterSelectSlotMap { get; } = new int[30];
        public virtual long PingTime { get; set; } = GameLoop.GameLoopTime;
        public string LocalIP { get; set; } = string.Empty;
        public virtual long UdpPingTime { get; set; } = GameLoop.GameLoopTime;
        public bool UdpConfirm { get; set; }
        public IPacketLib Out { get; set; }
        internal IGameKeepComponent ActiveKeepHookPointComponent { get; set; }
        public PacketProcessor PacketProcessor { get; set; }
        public eClientVersion Version { get; set; } = eClientVersion.VersionNotChecked;
        public IClientEncryption Encryption { get; set; } = NoClientEncryption.Instance; // Set once, at the version reply.
        // A plaintext RSA handshake is allowed only long enough to authenticate a privileged account.
        // Player accounts (PrivLevel == 1) are disconnected after authentication succeeds.
        internal bool RsaPlaintextHandshakePendingPrivilegeCheck { get; set; }
        public int BTClientVersion { get; set; }
        public eClientType ClientType { get; set; } = eClientType.Unknown;
        public eClientAddons ClientAddons { get; set; }
        public string MinorRev { get; set; } = string.Empty;
        public byte MajorBuild { get; set; } = 0;
        public byte MinorBuild { get; set; } = 0;
        public HashSet<eChatType> DisabledChatTypes { get; } = new();
        public eEffectFilter EffectFilter { get; set; }

        public GameClient(Socket socket) : base(socket)
        {
            ServiceObjectId = ServiceObjectFactory.CreateId(this);
        }

        public void ClearCharacterSelectSlotMap()
        {
            Array.Clear(CharacterSelectSlotMap, 0, CharacterSelectSlotMap.Length);
        }

        public void SetCharacterSelectSlot(int clientSlot, int accountSlot)
        {
            if ((uint) clientSlot < (uint) CharacterSelectSlotMap.Length)
                CharacterSelectSlotMap[clientSlot] = accountSlot;
        }

        public bool TryGetCharacterSelectSlot(int clientSlot, out int accountSlot)
        {
            if ((uint) clientSlot < (uint) CharacterSelectSlotMap.Length)
            {
                accountSlot = CharacterSelectSlotMap[clientSlot];
                return accountSlot != 0;
            }

            accountSlot = 0;
            return false;
        }

        public bool CanSendTooltip(int type, int id)
        {
            ConcurrentDictionary<int, long> innerDict = _tooltipRequestTimes.GetOrAdd(type, static _ => new());

            if (innerDict.TryGetValue(id, out long expiryTime) && expiryTime > GameLoop.GameLoopTime)
                return false;

            innerDict[id] = GameLoop.GameLoopTime + 3600000;
            return true;
        }

          public void SendUpdateClientState(eClientState state)
        {
            string token = BlackthornWebSocket.GetClientToken(this);
            if (token == null) return;
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.ClientState,
                Data = new
                {
                    state
                }
            };
            string str = JsonConvert.SerializeObject(msg);
            _ = BlackthornWebSocket.SendToLauncherAsync(token, str);
        }


        public async Task LoadPlayer(int accountIndex)
        {
            Stopwatch loadWatch = Stopwatch.StartNew();
            DbCoreCharacter dolChar = Account.Characters[accountIndex];
            ActiveCharIndex = 0;

            foreach (var ch in Account.Characters)
            {
                if (ch.ObjectId == dolChar.ObjectId)
                    break;
                ActiveCharIndex++;
            }

            // The character's relations are refreshed by `LoadFromDatabaseAsync`, in the same batch as the rest of
            // its reads, so the load waits for the database (and a game loop tick) once instead of twice.
            Assembly gameServerAssembly = Assembly.GetAssembly(typeof(GameServer));
            object playerObject = null;

            try
            {
                playerObject = gameServerAssembly.CreateInstance(Properties.PLAYER_CLASS, false, BindingFlags.CreateInstance, null, [this, dolChar], null, null);
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error(e);
            }

            if (playerObject == null)
            {
                foreach (Assembly assembly in ScriptMgr.Scripts)
                {
                    try
                    {
                        playerObject = assembly.CreateInstance(Properties.PLAYER_CLASS, false, BindingFlags.CreateInstance, null, [this, dolChar], null, null);
                    }
                    catch (Exception e)
                    {
                        if (log.IsErrorEnabled)
                            log.Error( e);
                    }

                    if (playerObject != null)
                        break;
                }
            }

            GamePlayer player = playerObject as GamePlayer;

            if (playerObject is null)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Could not instantiate player class '{Properties.PLAYER_CLASS}', using '{nameof(GamePlayer)}' instead!");

                player = new(this, dolChar);
            }

            await player.LoadFromDatabaseAsync(dolChar, refreshCharacterRelations: true);
            Player = player;

            long elapsedMs = loadWatch.ElapsedMilliseconds;
            if (elapsedMs > 100)
                log.WarnFormat("Slow player load: player={0} account={1} took {2}ms", dolChar.Name, Account?.Name, elapsedMs);
        }

        public void SavePlayer()
        {
            try
            {
                if (Player?.ObjectState is GameObject.eObjectState.Active)
                    Player.SaveIntoDatabase();
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error(e);
            }
        }

        public void OnLinkDeath(bool soft)
        {
            lock (_disconnectLock)
            {
                if (SessionID == 0 || Player == null)
                {
                    Quit();
                    return;
                }

                if (ClientState == eClientState.Disconnected || Player.IsLinkDeathTimerRunning)
                    return;

                if (log.IsDebugEnabled)
                    log.Debug($"OnLinkDeath called (Account: {Account.Name}) (State: {ClientState}) (Soft: {soft})");

                if (!soft)
                    ClientState = eClientState.Linkdead;

                LinkDeathTime = GameLoop.GameLoopTime;
                Player.OnLinkDeath();
            }
        }

        public void LinkDeathQuit()
        {
            lock (_disconnectLock)
            {
                // Special handling for soft link deaths
                // Contrary to normal link deaths, the connection is still alive.
                if (ClientState is eClientState.Playing)
                {
                    CloseSocket();
                    Quit();
                    return;
                }

                Quit();
            }
        }

        private void Quit()
        {
            try
            {
                if (SessionID != 0 && Player is { ObjectState: not GameObject.eObjectState.Deleted })
                {
                    if (ClientState is eClientState.Playing or eClientState.WorldEnter or eClientState.Linkdead)
                    {
                        try
                        {
                            Player.Quit(true); // Calls delete.
                        }
                        catch (Exception e)
                        {
                            if (log.IsErrorEnabled)
                                log.Error(e);
                        }
                    }
                }

                ClientState = eClientState.Disconnected;
                PacketProcessor?.Dispose();
                ClientService.Instance.OnClientDisconnect(this);
                base.OnDisconnect(); // Frees session ID. Must be done after calling `ClientService.OnClientDisconnect`.
                GameEventMgr.Notify(GameClientEvent.Disconnected, this);

                if (Account != null)
                {
                    if (log.IsInfoEnabled)
                    {
                        if (UdpEndPoint != null)
                            log.Info($"({UdpEndPoint.Address}) {Account.Name} just disconnected.");
                        else
                            log.Info($"({TcpEndpointAddress}) {Account.Name} just disconnected.");
                    }

                    Account.LastDisconnected = DateTime.Now;
                    GameServer.Database.SaveObject(Account);
                    AuditMgr.AddAuditEntry(this, AuditType.Account, AuditSubtype.AccountLogout, "", Account.Name);
                }
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error(e);
            }
        }

        protected override void OnReceive(int size)
        {
            if (Version is eClientVersion.VersionNotChecked && !CheckVersion(size))
                return;

            if (Version is not eClientVersion.VersionUnknown)
                ProcessInboundTcpBytes(size);
        }

        private bool CheckVersion(int size)
        {
            // This currently assumes the first packet is received in full, which may not be the case.
            // This should eventually be fixed since the connection may fail because of that.

            if (size < 17) // 17 is correct bytes count for 0xF4 packet.
            {
                if (log.IsWarnEnabled)
                {
                    log.Warn($"Disconnected {TcpEndpointAddress} in login phase because wrong packet size {size}");
                    log.Warn(Marshal.ToHexDump("packet buffer:", ReceiveBuffer, 0, size));
                }

                Disconnect();
                return false;
            }

            int version;

            // The first packet format changes after 1.115c. If bytes count is below 19, we have a pre-1.115c packet.
            if (size < 19)
            {
                // Currently, the version is sent with the first packet, no matter what packet code it is.
                version = ReceiveBuffer[12] * 100 + ReceiveBuffer[13] * 10 + ReceiveBuffer[14];

                // We force the versioning: 200 corresponds to 1.100.
                // Thus we could handle logically packets with version number based on the client version.
                if (version >= 200)
                    version += 900;
            }
            else
            {
                // Post 1.115c.
                // First byte is major (1), second byte is minor (1), third byte is version (15).
                // Revision (c) is also coded in ASCII after that, then a build number appears using two bytes (0x$$$$).
                version = ReceiveBuffer[11] * 1000 + ReceiveBuffer[12] * 100 + ReceiveBuffer[13];
            }

            IPacketLib packetLib = AbstractPacketLib.CreatePacketLibForVersion(version, this, out eClientVersion ver);

            if (packetLib == null)
            {
                Version = eClientVersion.VersionUnknown;

                if (log.IsWarnEnabled)
                    log.Warn($"{TcpEndpointAddress} client Version {version} not handled on this server.");

                Disconnect();
            }
            else
            {
                if (log.IsInfoEnabled)
                    log.Info($"Incoming connection from {TcpEndpointAddress} using client version {version}");

                Version = ver;
                Out = packetLib;
                PacketProcessor = new PacketProcessor(this);
            }

            return true;
        }

        private void ProcessInboundTcpBytes(int size)
        {
            byte[] buffer = ReceiveBuffer;
            int endPosition = ReceiveBufferOffset + size;

            if (endPosition < GSPacketIn.HDR_SIZE)
            {
                ReceiveBufferOffset = endPosition;
                return;
            }

            ReceiveBufferOffset = 0;
            int currentOffset = 0;

            do
            {
                int packetLength = (buffer[currentOffset] << 8) + buffer[currentOffset + 1] + GSPacketIn.HDR_SIZE;
                int dataLeft = endPosition - currentOffset;

                if (dataLeft < packetLength)
                {
                    Buffer.BlockCopy(buffer, currentOffset, buffer, 0, dataLeft);
                    ReceiveBufferOffset = dataLeft;
                    break;
                }

                if (!Encryption.DecryptInbound(this, buffer, currentOffset, packetLength))
                {
                    currentOffset += packetLength;
                    continue;
                }

                int packetEnd = currentOffset + packetLength;
                int calcCheck = PacketProcessor.CalculateChecksum(buffer, currentOffset, packetLength - 2);
                int pakCheck = (buffer[packetEnd - 2] << 8) | (buffer[packetEnd - 1]);

                if (pakCheck != calcCheck)
                {
                    if (log.IsWarnEnabled)
                    {
                        log.Warn($"Bad TCP packet checksum (packet:0x{pakCheck:X4} calculated:0x{calcCheck:X4}) -> disconnecting\nclient: {this}\ncurOffset={currentOffset}; packetLength={packetLength}");
                        Encryption.LogChecksumFailure(this);
                    }

                    if (log.IsDebugEnabled)
                        log.Debug(Marshal.ToHexDump("Last received bytes: ", buffer));

                    Disconnect();
                    return;
                }

                var packet = GameLoop.GetObjectForTick<GSPacketIn>().Init();
                packet.Load(buffer, currentOffset, packetLength);

                try
                {
                    PacketProcessor.ProcessInboundPacket(packet);
                }
                catch (Exception e)
                {
                    if (log.IsErrorEnabled)
                        log.Error(e);
                }
                finally
                {
                    packet.ReleasePooledObject();
                }

                currentOffset += packetLength;
            } while (endPosition - 1 > currentOffset);

            if (endPosition - 1 == currentOffset)
            {
                buffer[0] = buffer[currentOffset];
                ReceiveBufferOffset = 1;
            }
        }

        protected override void OnDisconnect()
        {
            if (ClientState is eClientState.Disconnected)
                return;

            // Posting the disconnect logic to the game loop isn't necessary in most cases.
            // However, this can sometimes be called outside the game loop, for example if a client fails to connect properly.
            ClientService.Instance.Post(static state =>
            {
                lock (state._disconnectLock)
                {
                    if (state.ClientState is eClientState.Disconnected)
                       return;

                    // A character can finish quitting before the transport closes. Timers owned by a deleted player never tick.
                    if (state.SessionID == 0 || state.Player == null || state.Player.ObjectState == GameObject.eObjectState.Deleted)
                    {
                        state.Quit();
                        return;
                    }

                    try
                    {
                        if (state.ClientState is eClientState.Playing)
                        {
                            if (!state.Player.IsLinkDeathTimerRunning)
                                state.OnLinkDeath(false);

                            return;
                        }
                        else if (state.ClientState is eClientState.WorldEnter)
                            state.Player.SaveIntoDatabase();
                    }
                    catch (Exception e)
                    {
                        if (log.IsErrorEnabled)
                            log.Error(e);
                    }
                    finally
                    {
                        // Make sure the client is disconnected even on errors, but only if there is no link death timer running.
                        if (!state.Player.IsLinkDeathTimerRunning)
                            state.Quit();
                    }
                }
            }, this);
        }

        public override void OnConnect(SessionId sessionId)
        {
            if (Socket?.RemoteEndPoint is IPEndPoint ipEndPoint)
                TcpAddress = ipEndPoint.Address;

            base.OnConnect(sessionId);

            // `OnConnect` is exclusively called from outside the game loop.
            ClientService.Instance.Post(static state =>
            {
                ClientService.Instance.OnClientConnect(state);
                GameEventMgr.Notify(GameClientEvent.Connected, state);
            }, this);
        }

        public override string ToString()
        {
            return new StringBuilder(128)
                .Append(Version.ToString())
                .Append(" pakLib:").Append(Out == null ? "(null)" : Out.GetType().FullName)
                .Append(" type:").Append(ClientType)
                .Append('(').Append(ClientType).Append(')')
                .Append(" addons:").Append(ClientAddons.ToString("G"))
                .Append(" state:").Append(ClientState.ToString())
                .Append(" IP:").Append(TcpEndpointAddress)
                .Append(" session:").Append(SessionID)
                .Append(" acc:").Append(Account == null ? "null" : Account.Name)
                .Append(" char:").Append(Player == null ? "null" : Player.Name)
                .Append(" class:").Append(Player == null ? "null" : Player.CharacterClass.ID.ToString())
                .ToString();
        }

        [Flags]
        public enum eClientAddons
        {
            bit4 = 0x10,
            NewNewFrontiers = 0x20,
            Foundations = 0x40,
            NewFrontiers = 0x80,
        }

        public enum eClientState
        {
            NotConnected = 0x00,
            Connecting = 0x01,
            CharScreen = 0x02,
            WorldEnter = 0x03,
            Playing = 0x04,
            Linkdead = 0x05,
            Disconnected = 0x06,
        } ;

        public enum eClientType
        {
            Unknown = -1,
            Classic = 1,
            ShroudedIsles = 2,
            TrialsOfAtlantis = 3,
            Catacombs = 4,
            DarknessRising = 5,
            LabyrinthOfTheMinotaur = 6,
        }

        public enum eClientVersion
        {
            VersionNotChecked = -1,
            VersionUnknown = 0,
            _FirstVersion = 168,
            Version168 = 168,
            Version169 = 169,
            Version170 = 170,
            Version171 = 171,
            Version172 = 172,
            Version173 = 173,
            Version174 = 174,
            Version175 = 175,
            Version176 = 176,
            Version177 = 177,
            Version178 = 178,
            Version179 = 179,
            Version180 = 180,
            Version181 = 181,
            Version182 = 182,
            Version183 = 183,
            Version184 = 184,
            Version185 = 185,
            Version186 = 186,
            Version187 = 187,
            Version188 = 188,
            Version189 = 189,
            Version190 = 190,
            Version191 = 191,
            Version192 = 192,
            Version193 = 193,
            Version194 = 194,
            Version195 = 195,
            Version196 = 196,
            Version197 = 197,
            Version198 = 198,
            Version199 = 199,
            Version1100 = 1100,
            Version1101 = 1101,
            Version1102 = 1102,
            Version1103 = 1103,
            Version1104 = 1104,
            Version1105 = 1105,
            Version1106 = 1106,
            Version1107 = 1107,
            Version1108 = 1108,
            Version1109 = 1109,
            Version1110 = 1110,
            Version1111 = 1111,
            Version1112 = 1112,
            Version1113 = 1113,
            Version1114 = 1114,
            Version1115 = 1115,
            Version1116 = 1116,
            Version1117 = 1117,
            Version1118 = 1118,
            Version1119 = 1119,
            Version1120 = 1120,
            Version1121 = 1121,
            Version1122 = 1122,
            Version1123 = 1123,
            Version1124 = 1124,
            Version1125 = 1125,
            Version1126 = 1126,
            Version1127 = 1127,
            Version1128 = 1128,
            Version1129 = 1129,
            Version1130 = 1130,
            _LastVersion = 1130
        }
    }
}
