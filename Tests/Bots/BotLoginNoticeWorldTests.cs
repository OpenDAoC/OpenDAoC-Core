using System;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void WelcomeNoticeUsesBtPlayerWorldEntryOnceEvenWhenEnteredGameIsAlreadyTrue()
    {
        Region region = EnsureWorld();
        var packets = new DummyPacketLib();
        var client = new FakeClient { Out = packets, HasSeenPatchNotes = true,
            Account = new DbAccount { Name = "notice-test-" + Guid.NewGuid().ToString("N"), PrivLevel = (uint)ePrivLevel.GM,
                Realm = 1, HideTips = true, HideBtuiMenu = true } };
        var character = new DbCoreCharacter { Name = "NoticeTest" + Guid.NewGuid().ToString("N")[..6], AccountName = client.Account.Name,
            Class = 1, Realm = 1, Level = 1, Region = region.ID, Xpos = 30_000, Ypos = 30_000 };
        GameServer.Database.AddObject(character);
        client.OnConnect(GameServer.Instance.GetNewSessionId());
        var player = new BTPlayer(client, character) { InternalID = character.ObjectId, CurrentRegion = region,
            X = 30_000, Y = 30_000, EnteredGame = true, MobTypeTaskProgressItems = new() };
        player.SetCharacterClass(1);
        client.Player = player;
        player.Health = player.MaxHealth;
        try
        {
            Assert.True(player.AddToWorld());
            string[] expected = { "Welcome to Blackthorn" };
            foreach (string text in expected)
            {
                DummyPacketMessage message = Assert.Single(packets.Messages, message => message.Text == text);
                Assert.Equal(eChatType.CT_Important, message.Type);
                Assert.Equal(eChatLoc.CL_ChatWindow, message.Location);
            }
            Assert.True(player.RemoveFromWorld());
            Assert.True(player.AddToWorld());
            foreach (string text in expected) Assert.Single(packets.Messages, message => message.Text == text);
        }
        finally
        {
            ClientService.Instance.OnClientDisconnect(client);
            client.SessionId.Dispose();
            TestWorld.RemovePlayer(player);
        }
    }
}
