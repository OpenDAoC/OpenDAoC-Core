using System;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&dualspec", 
        ePrivLevel.Player, 
        "Dualspec command", 
        "/dualspec current",
        "/dualspec activate [1|2]",
        "/dualspec show [1|2]"
    )]
    public class dualspec : ICommandHandler
    {
        private GameClient _client;
        private BTPlayer _btPlayer;
        private int _newSpecId;

        public void OnCommand(GameClient client, string[] args)
        {
            _client = client;
            _btPlayer = client.Player as BTPlayer;

            if (args.Length < 2)
            {
                SendMessage("Usage: \n/dualspec current\n/dualspec activate [1|2]\n/dualspec show [1|2]");
                return;
            }
            
            switch (args[1].ToLower())
            {
                case "current":
                    ShowCurrentSpec();
                    break;
                case "show":
                    ShowSpecs(args);
                    break;
                case "activate":
                    ActivateSpec(args);
                    break;
                default:
                    SendMessage("Usage: /dualspec current");
                    break;
            }
        }

        private void ShowCurrentSpec()
        {
            DBBTDualSpec dualSpec = _btPlayer.DualSpec;

            if (dualSpec == null)
            {
                SendMessage("You don't have any dual spec saved.");
                return;
            }

            string activeSpec = dualSpec.ActiveSpec == 1 ? dualSpec.Spec1 : dualSpec.Spec2;

            SendMessage($"Your active spec is #{dualSpec.ActiveSpec}: {activeSpec}");
        }

        private void ShowSpecs(string[] args)
        {
            if (args.Length < 3 || (args[2] != "1" && args[2] != "2"))
            {
                SendMessage("Usage: /dualspec show [1|2]");
                return;
            }

            DBBTDualSpec dualSpec = _btPlayer.DualSpec;

            if (dualSpec == null)
            {
                SendMessage("You don't have any dual spec saved.");
                return;
            }

            string spec = args[2] == "1" ? dualSpec.Spec1 : dualSpec.Spec2;
            SendMessage($"Spec #{args[2]}: {spec}");
        }
                
        private void ActivateSpec(string[] args)
        {
            if (args.Length < 3 || (args[2] != "1" && args[2] != "2")) {
                SendMessage("Usage: /dualspec activate [1|2]");
                return;
            }

            if (_btPlayer.DualSpec == null)
            {
                SendMessage("You don't have any dual spec saved.");
                return;
            }

            _newSpecId = int.Parse(args[2]);

            if (_btPlayer.DualSpec.ActiveSpec == _newSpecId)
            {
                SendMessage("Spec is already active.");
                return;
            }

            _client.Out.SendCustomDialog("WARNING: This will bring you back to Character Screen. Are you sure you want to change your specialization?", new CustomDialogResponse(OnActivateSpec));
        }

        private void OnActivateSpec(GamePlayer player, byte response)
        {
            if (response == 0x00)
            {
                return;
            }

            // Disconnect the player immediately
            _btPlayer.Out.SendPlayerQuit(false);
            
            // Change the active spec
            _btPlayer.DualSpec.ActiveSpec = _newSpecId;
            _btPlayer.DualSpec.Dirty = true;

            string activeSecString = _btPlayer.DualSpec.ActiveSpec == 1 ? _btPlayer.DualSpec.Spec1 : _btPlayer.DualSpec.Spec2;
            _btPlayer.LoadClassSpecFromString(activeSecString);

            // Save the changes
            GameServer.Database.SaveObject(_btPlayer.DualSpec);
            _btPlayer.SaveIntoDatabase();

            // Remove the client from server
            _btPlayer.Quit(true);
        }

        private void SendMessage(string message)
        {
            _client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }                   
}