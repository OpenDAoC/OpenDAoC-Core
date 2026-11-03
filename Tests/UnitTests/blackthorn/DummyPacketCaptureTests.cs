using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.UnitTests;

public class DummyPacketCaptureTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PacketCaptureCanBeDisabledWithoutLosingBoundedRecentMessages(bool capture)
    {
        var packets = new DummyPacketLib { Capture = capture };
        for (int i = 0; i < 1000; i++)
        {
            packets.SendMessage(i.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            packets.SendObjectDelete((ushort)1);
            packets.SendTimerWindow("timer", 1);
            packets.SendQuestListUpdate();
            packets.SendChangeTarget(null);
            packets.SendSpellEffectAnimation(null, null, 1, 0, false, 1);
        }

        int expected = capture ? 1000 : 0;
        Assert.Equal(expected, packets.Messages.Count);
        Assert.Equal(expected, packets.DeletedObjectIds.Count);
        Assert.Equal(expected, packets.TimerWindows.Count);
        Assert.Equal(1000, packets.QuestUpdateCount);
        Assert.Equal(expected, packets.TargetObjectIds.Count);
        Assert.Equal(expected, packets.Effects.Count);
        Assert.Equal(10, packets.RecentMessages().Length);
        Assert.Equal("990", packets.RecentMessages()[0]);
        Assert.Equal("999", packets.RecentMessages()[9]);
    }

    [Fact]
    public void ExistingHeadlessTestsStillCapturePacketsByDefault()
    {
        var packets = new DummyPacketLib();
        packets.SendObjectDelete((ushort)42);
        Assert.True(packets.Capture);
        Assert.Equal((ushort)42, Assert.Single(packets.DeletedObjectIds));
    }

    [Fact]
    public void AutomaticDialogResponsesUseTheConfiguredHeadlessPlayer()
    {
        GamePlayer player = GamePlayer.CreateTestableGamePlayer();
        GamePlayer respondingPlayer = null;
        var packets = new DummyPacketLib { AutoResponsePlayer = player };

        packets.SendCustomDialog("Confirm", (callbackPlayer, _) => respondingPlayer = callbackPlayer);

        Assert.Same(player, respondingPlayer);
    }
}
