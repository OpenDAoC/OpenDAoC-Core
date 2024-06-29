
using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using DOL.GS.API;
using log4net;
using DOL.Network;
using System.Threading.Tasks;

namespace DOL.GS.Commands
{
    [Cmd(
        "&fake",
        ePrivLevel.Admin,
        "fake.",
        "fake"
        )]
    public class FakePlayerCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer clientPlayer = client.Player;

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>("geshi");
            Console.WriteLine(account.Name);
            DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>("bc551aef-5c8b-4cd1-8400-5d2a79724271");
            character.Xpos = clientPlayer.DBCharacter.Xpos;
            character.Ypos = clientPlayer.DBCharacter.Ypos;
            character.Zpos = clientPlayer.DBCharacter.Zpos;
            character.Region = clientPlayer.DBCharacter.Region;

            Console.WriteLine(character.Name);
            FakeClient fakeClient = new FakeClient(null);
            fakeClient.ClientType = GameClient.eClientType.LabyrinthOfTheMinotaur;
            fakeClient.Account = account;
            fakeClient.Out = new DummyPacketLib();

            FakePlayer player = new FakePlayer(fakeClient, character);
            fakeClient.Player = player;
            ClientService.OnClientConnect(fakeClient);


          //  ClientService.FakeClientsToAddToWorld.Add(fakeClient);

        }
    }
    public class FakeClient : GameClient
    {
        public FakeClient(BaseServer srvr) : base(srvr)
        {
        }
        public override eClientState ClientState { get => eClientState.Playing; }
    }

    public class FakePlayer : BTPlayer
    {
        public FakePlayer(GameClient client, DbCoreCharacter dbChar) : base(client, dbChar)
        {
        }

        public override void Die(GameObject killer)
        {
            base.Die(killer);
        }
    }

    public class FakePlayerGuardian : GameNPC
    {
        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                return true;
            }
            return false;
        }

        FakePlayer LinkedPlayer = null;
        public override bool Interact(GamePlayer player)
        {
            if (LinkedPlayer == null)
            {
                foreach (GamePlayer near in this.GetPlayersInRadius(300))
                {
                    if (near is FakePlayer)
                    {
                        LinkedPlayer = near as FakePlayer;
                        this.Say($"I have successfully linked my soul to {LinkedPlayer.Name}'s!");
                        foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
                        {
                            int value = 0;
                            if (property >= eProperty.Stat_First && property <= eProperty.Stat_Last)
                            {
                                value = 500;
                            }
                            if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last)
                            {
                                value = 50;
                            }
                            if (property >= eProperty.Skill_First && property <= eProperty.Skill_Last)
                            {
                                value = 50;
                            }
                            LinkedPlayer.ItemBonus[(int)property] = value;
                        }
                        break;
                    }
                }
               
            }
            if (LinkedPlayer != null)
            {
                SayTo(player, $"Do you want to make {LinkedPlayer.Name}'s [level 50]? or how about [level 10]?");
            }
            if (LinkedPlayer != null && LinkedPlayer.Health == 0)
            {
                LinkedPlayer.Health = player.MaxHealth;
                LinkedPlayer.Mana = player.MaxMana;
                LinkedPlayer.Endurance = player.MaxEndurance;
                LinkedPlayer.StopReleaseTimer();
                LinkedPlayer.Out.SendPlayerRevive(player);
                LinkedPlayer.Out.SendStatusUpdate();
                LinkedPlayer.Notify(GamePlayerEvent.Revive, player);
                Say($"Oh no, {LinkedPlayer.Name} is dead again... let's fix that");
            }
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (LinkedPlayer == null)
            {
                this.Say($"Unfortunately I'm not linked to anyone yet!");
                return false;
            }
            GamePlayer player = source as GamePlayer;
            if (text.StartsWith("level "))
            {
                byte lvl = byte.Parse(text.Split(' ')[1]);
                LinkedPlayer.Level = lvl;
                LinkedPlayer.Health = LinkedPlayer.MaxHealth;
                player.ClearUpdateCaches();
                this.Say($"I have successfully updated {LinkedPlayer.Name}'s level to {lvl}!");
            }
            return true;
        }
    }
}