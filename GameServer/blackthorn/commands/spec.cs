using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using log4net;

namespace DOL.GS.Commands
{
    [Cmd(
        "&spec", 
        ePrivLevel.Player, 
        "Spec command", 
        "/spec current",
        "/spec activate #",
        "/spec show #"
    )]
    public class spec : ICommandHandler
    {
        private static ILog LOG = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private GameClient _client;
        private BTPlayer _btPlayer;
        private int _newSpecId;

        public spec()
        {
            int i = 0;
        }

        public void OnCommand(GameClient client, string[] args)
        {
            _client = client;
            _btPlayer = client.Player as BTPlayer;

            if (args.Length < 2)
            {
                SendMessage("Usage: \n/spec current\n/spec activate #\n/spec show #");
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
                    SendMessage("Usage: /spec current");
                    break;
            }
        }

        private void ShowCurrentSpec()
        {
            IList<DBSpec> spec = _btPlayer.Specs;

            if (spec == null)
            {
                SendMessage("You don't have any spec saved.");
                return;
            }

            DBSpec activeSpec = spec.Where(s => s.Active).FirstOrDefault();

            if (activeSpec == null)
            {
                SendMessage("You don't have any active spec.");
                return;
            }

            SendMessage($"Your active spec is #{activeSpec.SpecNumber}:\n{FormatSerializedSpec(activeSpec.SerializedSpecs)}");
        }

        private void ShowSpecs(string[] args)
        {
            if (args.Length < 3)
            {
                SendMessage("Usage: /spec show #");
                return;
            }

            if (_btPlayer.Specs == null)
            {
                SendMessage("You don't have any spec saved.");
                return;
            }

            int specNumber = int.Parse(args[2]);
            DBSpec spec = _btPlayer.Specs.Where(s => s.SpecNumber == specNumber).FirstOrDefault();

            if (spec == null)
            {
                SendMessage("Spec not found.");
                return;
            }

            SendMessage($"Spec #{specNumber}: {FormatSerializedSpec(spec.SerializedSpecs)}");
        }
                
        private void ActivateSpec(string[] args)
        {
            if (args.Length < 3) {
                SendMessage("Usage: /spec activate #");
                return;
            }

            if (_btPlayer.Specs == null)
            {
                SendMessage("You don't have any spec saved.");
                return;
            }

            _newSpecId = int.Parse(args[2]);

            // Check if the spec exists
            DBSpec newSpec = _btPlayer.Specs.Where(s => s.SpecNumber == _newSpecId).FirstOrDefault();

            if (newSpec == null) 
            {
                SendMessage("Spec not found.");
                return;
            }

            _newSpecId = int.Parse(args[2]);
            DBSpec currentAcctiveSpec = _btPlayer.Specs.Where(s => s.Active).FirstOrDefault();

            if (currentAcctiveSpec.SpecNumber == _newSpecId)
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

            _btPlayer.GamePlayerQuitEventHandler += OnPlayerQuit;
            _btPlayer.Quit(false);

            // Disconnect the player immediately
            _btPlayer.Out.SendPlayerQuit(false);
            
        }

        private void OnPlayerQuit(object sender, GamePlayerEvent e)
        {
            if (e != GamePlayerEvent.Quit)
            {
                return;
            }

            if (sender != _btPlayer)
            {
                return;
            }

            _btPlayer.GamePlayerQuitEventHandler -= OnPlayerQuit;

            // Disable the current active spec
            DBSpec currentActiveSpec = _btPlayer.Specs.Where(s => s.Active).FirstOrDefault();
            currentActiveSpec.Active = false;
            currentActiveSpec.Dirty = true;

            // Activate the new spec
            DBSpec newSpec = _btPlayer.Specs.Where(s => s.SpecNumber == _newSpecId).FirstOrDefault();
            newSpec.Active = true;
            newSpec.Dirty = true;

            _btPlayer.LoadClassSpecFromString(newSpec.SerializedSpecs);

            // Save the changes
            GameServer.Database.SaveObject(_btPlayer.Specs);
            _btPlayer.SaveIntoDatabase();
        }

        private string FormatSerializedSpec(string serializedSpec)
        {
            StringBuilder builder = new();
            List<string> specLines = Util.SplitCSV(serializedSpec);

            foreach (string specLine in specLines)
            {
                string[] spec = specLine.Split('|');

                if (spec.Length != 2)
                {
                    LOG.Error($"Invalid spec configuration for character {_btPlayer.DBCharacter.ObjectId} -> {serializedSpec}");
                    throw new Exception("Invalid spec configuration. For details see logs");
                }

                string line = spec[0];
                string value = spec[1];

                builder.AppendLine($"{line}: {value}");
            }

            return builder.ToString();
        }

        private void SendMessage(string message)
        {
            _client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}