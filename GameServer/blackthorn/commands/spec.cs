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

        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Player is not BTPlayer player)
            {
                return;
            }

            // Ensure the player has at least one spec
            if (player.Specs == null)
            {
                SendMessage(player, "You don't have any spec saved.");
                return;
            }

            // Player only sent /spec -> show how to use the command
            if (args.Length < 2)
            {
                SendMessage(player, "Usage: \n/spec current\n/spec activate #\n/spec show #");
                return;
            }

            var command = args[1].ToLower();
            switch (command)
            {
                case "current":
                    ShowCurrentSpec(player);
                    break;
                case "show":
                    if (args.Length < 3 || !int.TryParse(args[2], out int specId))
                    {
                        SendMessage(player, "Usage: /spec show #");
                        return;
                    }

                    ShowSpec(player, specId);
                    break;
                case "activate":
                    if (args.Length < 3 || !int.TryParse(args[2], out int newSpecId))
                    {
                        SendMessage(player, "Usage: /spec activate #");
                        return;
                    }

                    ActivateSpec(player, newSpecId);
                    break;
                default:
                    SendMessage(player, "Usage: /spec current");
                    break;
            }
        }

        /// <summary>
        /// Show the current active spec
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        private void ShowCurrentSpec(BTPlayer player)
        {
            DBSpec activeSpec = player.Specs.Where(s => s.Active).FirstOrDefault();

            if (activeSpec == null)
            {
                SendMessage(player, "You don't have any active spec.");
                return;
            }

            SendMessage(player, $"Your active spec is #{activeSpec.SpecNumber}:\n{FormatSerializedSpec(player, activeSpec.SerializedSpecs)}");
        }

        /// <summary>
        /// Show the spec with the given specId
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        /// <param name="specId">The ID of the spec</param>
        private void ShowSpec(BTPlayer player, int specId)
        {

            DBSpec spec = player.Specs.Where(s => s.SpecNumber == specId).FirstOrDefault();

            if (spec == null)
            {
                SendMessage(player, "Spec not found.");
                return;
            }

            SendMessage(player, $"Spec #{specId}:\n{FormatSerializedSpec(player, spec.SerializedSpecs)}");
        }

        /// <summary>
        /// Activate the spec with the given specId
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        /// <param name="newSpecId">The ID of the spec to activatge</param>
        private void ActivateSpec(BTPlayer player, int newSpecId)
        {
            // Check if the spec exists
            DBSpec newSpec = player.Specs.Where(s => s.SpecNumber == newSpecId).FirstOrDefault();

            if (newSpec == null)
            {
                SendMessage(player, "Spec not found.");
                return;
            }

            bool isSpecAlreadyActive = player.Specs.Any(s => s.Active && s.SpecNumber == newSpecId);

            if (isSpecAlreadyActive)
            {
                SendMessage(player, "Spec is already active.");
                return;
            }

            Wrapper wrapper = new(player, newSpecId);
            player.Client.Out.SendCustomDialog("WARNING: This will bring you back to Character Screen. Are you sure you want to change your specialization?", new CustomDialogResponse(wrapper.OnActivateSpec));
        }

        /// <summary>
        /// Format the serialized spec to a human readable format
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        /// <param name="serializedSpec">The ID of the spec</param>
        /// <returns></returns>
        /// <exception cref="Exception"></exception>
        private string FormatSerializedSpec(BTPlayer player, string serializedSpec)
        {
            StringBuilder builder = new();
            List<string> specLines = Util.SplitCSV(serializedSpec);

            foreach (string specLine in specLines)
            {
                string[] spec = specLine.Split('|');

                if (spec.Length != 2)
                {
                    LOG.Error($"Invalid spec configuration for character {player.DBCharacter.ObjectId} -> {serializedSpec}");
                    throw new Exception("Invalid spec configuration. For details see logs");
                }

                string line = spec[0];
                string value = spec[1];

                builder.AppendLine($"{line}: {value}");
            }

            return builder.ToString();
        }

        private void SendMessage(BTPlayer player, string message)
        {
            player.Client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Wrapper class to pass the player and the new spec ID after the dialog
        /// </summary>
        private class Wrapper
        {
            private BTPlayer _player;
            private int _newSpecId;

            public Wrapper(BTPlayer player, int newSpecId)
            {
                _player = player;
                _newSpecId = newSpecId;
            }

            /// <summary>
            /// Response handler for the dialog
            /// </summary>
            /// <param name="player">The BTPlayer who wants to change his spec</param>
            /// <param name="response">Dialog response</param>
            public void OnActivateSpec(GamePlayer player, byte response)
            {
                if (response == 0x00)
                {
                    return;
                }

                _player.GamePlayerQuit += OnPlayerQuit;
                _player.GamePlayerQuitCancelled += OnPlayerQuitCancelled;

                if (player.CurrentRegion.IsCapitalCity)
                {
                    ServiceUtils.KickPlayerToCharScreen(_player);
                    return;
                }

                _player.Quit(false);
            }

            /// <summary>
            /// Event handler for the player quit event
            /// </summary>
            /// <param name="sender"></param>
            /// <param name="e"></param>
            private void OnPlayerQuit(object sender, GamePlayerEvent e)
            {
                if (e != GamePlayerEvent.Quit)
                {
                    return;
                }

                _player.GamePlayerQuit -= OnPlayerQuit;

                // Disable the current active spec
                DBSpec currentActiveSpec = _player.Specs.Where(s => s.Active).FirstOrDefault();
                currentActiveSpec.Active = false;
                currentActiveSpec.Dirty = true;

                // Activate the new spec
                DBSpec newSpec = _player.Specs.Where(s => s.SpecNumber == _newSpecId).FirstOrDefault();
                newSpec.Active = true;
                newSpec.Dirty = true;

                _player.LoadClassSpecFromString(newSpec.SerializedSpecs);

                // Save the changes
                GameServer.Database.SaveObject(_player.Specs);
            }

            /// <summary>
            /// Remove the GamePlayerQuitEventHandler if the player aborts quitting
            /// </summary>
            /// <param name="sender">The player which wanted to quit</param>
            /// <param name="e"></param>
            /// <exception cref="NotImplementedException"></exception>
            private void OnPlayerQuitCancelled(object sender, EventArgs e)
            {
                _player.GamePlayerQuit -= OnPlayerQuit;
            }
        }
    }
}