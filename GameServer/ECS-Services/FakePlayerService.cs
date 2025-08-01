using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using ECS.Debug;
using log4net;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using static DOL.GS.PacketHandler.Client.v168.PlayerPositionUpdateHandler;

namespace DOL.GS
{
    public class FakePlayerService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = nameof(FakePlayerService);

        public static List<FakePlayer> FakePlayers = new();

        private static long lastTick = 0;
        private const long TICK_INTERVAL = 1000; // 1s
        public static void Tick()
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);

            if (lastTick + TICK_INTERVAL <= GameLoop.GameLoopTime)
            {
                 
                Parallel.ForEach(FakePlayers, fakePlayer =>
                {
                    
                    GameLoopService.PostBeforeTick(static fakePlayer =>
                    {
                        if (!fakePlayer.IsAlive)
                        {
                            long deathTime = fakePlayer.TempProperties.GetProperty<long>("DEAD_TIME");
                            if (GameLoop.GameLoopTime - deathTime > 10000)
                            {

                                fakePlayer.Health = fakePlayer.MaxHealth;
                                fakePlayer.Mana = fakePlayer.MaxMana;
                                fakePlayer.Endurance = fakePlayer.MaxEndurance;
                                fakePlayer.UpdateFake();
                                fakePlayer.OnRez();
                                fakePlayer.StopReleaseTimer();
                                fakePlayer.Notify(GamePlayerEvent.Revive, fakePlayer);
                            }
                        }

                        fakePlayer.UpdateFake();
                      //  fakePlayer.OnHeadingPacketReceived();
                        return;
                       // GamePlayer fakePlayer = state;
                        fakePlayer.LastPositionUpdatePacketReceivedTime = GameLoop.GameLoopTime;
                        fakePlayer.LastPositionUpdateZone = fakePlayer.CurrentZone; 

                        if (fakePlayer.ObjectState == GameObject.eObjectState.Inactive)
                        {
                            Console.WriteLine($"FakePlayer is inactive");
                            return;
                        }
                        if (!fakePlayer.IsAlive)
                        {
                            long deathTime = fakePlayer.TempProperties.GetProperty<long>("DEAD_TIME");
                            if (GameLoop.GameLoopTime - deathTime > 10000)
                            {

                                fakePlayer.Health = fakePlayer.MaxHealth;
                                fakePlayer.Mana = fakePlayer.MaxMana;
                                fakePlayer.Endurance = fakePlayer.MaxEndurance;
                                fakePlayer.StopReleaseTimer();
                                fakePlayer.Out.SendPlayerRevive(fakePlayer);
                                fakePlayer.Out.SendStatusUpdate();
                                fakePlayer.Notify(GamePlayerEvent.Revive, fakePlayer);
                            }
                        }
                        try
                        {
                            // PlayerPositionUpdateHandler handler = new PlayerPositionUpdateHandler();
                            // handler.HandlePacket(fakePlayer.Client, )
                            float x = fakePlayer.X;
                            float y = fakePlayer.Y;
                            float z = fakePlayer.Z;
                            float speed = fakePlayer.CurrentSpeed;
                            float zSpeed = 0;
                            ushort sessionId = (ushort)fakePlayer.Client.SessionID;
                            ushort zoneId = fakePlayer.CurrentZone.ID;
                            ushort state = 3072;//i have no idea
                            state = 0;
                            if (fakePlayer.Health == 0)
                            {
                                state = 5120;
                            }
                            ushort heading = fakePlayer.Heading;
                            ActionFlags actionFlags = fakePlayer.ActionFlags;

                            if (fakePlayer.IsStealthed)
                                actionFlags |= ActionFlags.DIVING_IN__STEALTHED_OUT;
                            else
                                actionFlags &= ~ActionFlags.DIVING_IN__STEALTHED_OUT;

                            if (fakePlayer.IsDiving)
                                actionFlags |= ActionFlags.PET_IN_VIEW_IN__DIVING_OUT;
                            else
                                actionFlags &= ~ActionFlags.PET_IN_VIEW_IN__DIVING_OUT;


                            byte healthByte = (byte)(fakePlayer.HealthPercent + (fakePlayer.attackComponent.AttackState ? 0x80 : 0));

                            GamePlayer player = fakePlayer;
                            foreach (GamePlayer otherPlayer in fakePlayer.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                            {
                                if (otherPlayer.Client is FakeClient) continue;

                                var steedSeatPosition = (ushort)(player.Steed is null ? 0 : player.Steed.RiderSlot(player));
                                GSUDPPacketOut outPak = GSUDPPacketOut.GetForTick(p => p.Init(AbstractPacketLib.GetPacketCode(eServerPackets.PlayerPosition)));
                                outPak.WriteFloatLowEndian(player.X);
                                outPak.WriteFloatLowEndian(player.Y);
                                outPak.WriteFloatLowEndian(player.Z);
                                outPak.WriteFloatLowEndian(player.CurrentSpeed);
                                outPak.WriteFloatLowEndian(player.FallSpeed);
                                outPak.WriteShort(fakePlayer.Client.SessionID);
                                outPak.WriteShort((ushort)player.ObjectID);
                                outPak.WriteShort(player.CurrentZone.ID);
                                outPak.WriteByte((byte)fakePlayer.StateFlags);
                                outPak.WriteByte(0);
                                outPak.WriteShort(steedSeatPosition); // Fall damage flag coming in, steed seat position going out.
                                outPak.WriteShort(heading);
                                outPak.WriteByte((byte)actionFlags);
                                outPak.WriteByte((byte)(player.RPFlag ? 1 : 0));
                                outPak.WriteByte(0);
                                outPak.WriteByte(healthByte);
                                outPak.WriteByte(player.ManaPercent);
                                outPak.WriteByte(player.EndurancePercent);
                                outPak.WriteShort(0);
                                otherPlayer.Out.SendUDP(outPak);

                                /*
                                GSUDPPacketOut outpak1124 = GSUDPPacketOut.GetForTick(p => p.Init(AbstractPacketLib.GetPacketCode(eServerPackets.PlayerPosition)));
                                //patch 0069 test to fix player swim out byte flag
                                byte playerOutAction = 0x00;
                                if (fakePlayer.IsDiving)
                                    playerOutAction |= 0x04;
                                if (fakePlayer.TargetInView)
                                    playerOutAction |= 0x30;
                                if (fakePlayer.GroundTargetInView)
                                    playerOutAction |= 0x08;
                                if (fakePlayer.IsTorchLighted)
                                    playerOutAction |= 0x80;
                                if (fakePlayer.IsStealthed)
                                    playerOutAction |= 0x02;

                                outpak1124.WriteFloatLowEndian(x);
                                outpak1124.WriteFloatLowEndian(y);
                                outpak1124.WriteFloatLowEndian(z);
                                outpak1124.WriteFloatLowEndian(speed);
                                outpak1124.WriteFloatLowEndian(zSpeed);
                                outpak1124.WriteShort(sessionId);
                                outpak1124.WriteShort(zoneId);
                                outpak1124.WriteShort(state);
                                outpak1124.WriteShort(0); // fall damage flag coming in, steed seat position going out
                                outpak1124.WriteShort(heading);
                                outpak1124.WriteByte(playerOutAction);
                                outpak1124.WriteByte((byte)0);
                                outpak1124.WriteByte(0);
                                outpak1124.WriteByte((byte)(fakePlayer.HealthPercent + (fakePlayer.attackComponent.AttackState ? 0x80 : 0)));
                                outpak1124.WriteByte(fakePlayer.ManaPercent);
                                outpak1124.WriteByte(fakePlayer.EndurancePercent);

                                GSUDPPacketOut outpak1127 = GSUDPPacketOut.GetForTick(p => p.Init(AbstractPacketLib.GetPacketCode(eServerPackets.PlayerPosition)));
                                outpak1127.Write(outpak1124.GetBuffer(), 5, 22); // from position X to sessionID
                                outpak1127.WriteShort((ushort)fakePlayer.ObjectID);
                                outpak1127.WriteShort(zoneId);
                                outpak1127.WriteShort(state);
                                outpak1127.WriteShort(0); // fall damage flag coming in, steed seat position going out
                                outpak1127.WriteShort(heading);
                                outpak1127.WriteByte(playerOutAction);
                                outpak1127.WriteByte((byte)(fakePlayer.RPFlag ? 1 : 0));
                                outpak1127.WriteByte(0);
                                outpak1127.WriteByte((byte)(fakePlayer.HealthPercent + (fakePlayer.attackComponent.AttackState ? 0x80 : 0)));
                                outpak1127.WriteByte(fakePlayer.ManaPercent);
                                outpak1127.WriteByte(fakePlayer.EndurancePercent);
                                outpak1127.WriteShort(0);
                                if (!fakePlayer.IsStealthed || player.CanDetect(fakePlayer))
                                {
                                    if (player.Client.Version >= GameClient.eClientVersion.Version1127)
                                    {
                                        Console.WriteLine($"1127 {fakePlayer.ObjectID}");
                                        player.Out.SendUDP(outpak1127);
                                    }
                                    else if (player.Client.Version >= GameClient.eClientVersion.Version1124)
                                        player.Out.SendUDP(outpak1124);
                                }
                                else
                                {
                                    player.Out.SendObjectDelete(fakePlayer); //remove the stealthed player from view
                                } */

                            }
                        }
                        catch (Exception e)
                        {
                            log.Error($"{SERVICE_NAME} something went wrong {e.Message}");
                        }
                    }, fakePlayer);
                });
                
                lastTick = GameLoop.GameLoopTime;
            }

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }
    }
}
