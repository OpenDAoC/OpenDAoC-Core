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
        "/spec active - shows your current active spec (/spec active)",
        "/spec activate # - active a spec by id (/spec activate 1)", // TODO: change this its annoying
        "/spec swap - swap to your other spec",
        "/spec show # - view a spec by id (/spec show 2)"
    )]
    public class spec : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger LOG = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Player is not BTPlayer player)
            {
                return;
            }

            // Ensure the player has at least one spec
            if (player.Specs == null)
            {
                DisplayMessage(player, "You don't have any spec saved.");
                return;
            }

            // Player only sent /spec -> show how to use the command
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            var command = args[1].ToLower();
            switch (command)
            {
                case "active":
                    ShowActiveSpec(player);
                    break;
                case "show":
                    if (args.Length < 3 || !int.TryParse(args[2], out int specId))
                    {
                        DisplaySyntax(client, "show");
                        return;
                    }

                    ShowSpec(player, specId);
                    break;
                case "activate":
                    if (args.Length < 3 || !int.TryParse(args[2], out int newSpecId))
                    {
                        DisplaySyntax(client, "activate");
                        return;
                    }

                    ActivateSpec(player, newSpecId);
                    break;
                case "swap":
                    var otherSpec = player.Specs.FirstOrDefault(s => !s.Active);
                    if (otherSpec == null)
                    {
                        DisplayMessage(player, "You don't have another spec to swap to.");
                        return;
                    }
                    ActivateSpec(player, otherSpec.SpecId);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        /// <summary>
        /// Show the current active spec
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        private void ShowActiveSpec(BTPlayer player)
        {
            DBSpec activeSpec = player.Specs.Where(s => s.Active).FirstOrDefault();

            if (activeSpec == null)
            {
                DisplayMessage(player, "You don't have any active spec.");
                return;
            }

            DisplayMessage(player, $"Your active spec is #{activeSpec.SpecId}:\n{FormatSerializedSpec(player, activeSpec.SerializedSpecs)}");
        }

        /// <summary>
        /// Show the spec with the given specId
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        /// <param name="specId">The ID of the spec</param>
        private void ShowSpec(BTPlayer player, int specId)
        {

            DBSpec spec = player.Specs.Where(s => s.SpecId == specId).FirstOrDefault();

            if (spec == null)
            {
                DisplayMessage(player, "Spec not found.");
                return;
            }

            DisplayMessage(player, $"Spec #{specId}:\n{FormatSerializedSpec(player, spec.SerializedSpecs)}");
        }

        /// <summary>
        /// Activate the spec with the given specId
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        /// <param name="newSpecId">The ID of the spec to activate</param>
        private void ActivateSpec(BTPlayer player, int newSpecId)
        {
            // Check if the spec exists
            DBSpec newSpec = player.Specs.FirstOrDefault(s => s.SpecId == newSpecId);
            if (newSpec == null)
            {
                DisplayMessage(player, "Spec not found.");
                return;
            }

            bool isSpecAlreadyActive = player.Specs.Any(s => s.Active && s.SpecId == newSpecId);
            if (isSpecAlreadyActive)
            {
                DisplayMessage(player, "Spec is already active.");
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
                }

                string line = spec[0];
                string value = spec[1];

                builder.Append($"{line}: {value}\n");
            }

            return builder.ToString();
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

                if (player is BTPlayer btPlayer)
                {
                    // we need to know what the specId is before they quit, because the save will happen after the specs happen
                    var unused = btPlayer.SpecIdBeforeSwitching;
                }
                _player.GamePlayerQuit += OnPlayerQuit;
                _player.GamePlayerQuitCancelled += OnPlayerQuitCancelled;

                if (player.CurrentRegion.IsCapitalCity)
                {
                    GameServiceUtils.KickPlayerToCharScreen(_player);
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
                DBSpec newSpec = _player.Specs.Where(s => s.SpecId == _newSpecId).FirstOrDefault();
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