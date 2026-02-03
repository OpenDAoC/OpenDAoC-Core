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
        "/spec list | show | info - shows all specs and your active one last.",
        "/spec swap - swap to your other spec"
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
                case "show":
                case "list":
                case "info":
                    ShowSpecs(player);
                    break;
                case "swap":
                    SwapSpec(player);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        /// <summary>
        /// Shows the specs of the player and which one is currently active
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        private void ShowSpecs(BTPlayer player)
        {
            DBSpec activeSpec = player.Specs.FirstOrDefault(s => s.Active);
            if (activeSpec == null)
            {
                DisplayMessage(player, "You don't have any active spec.");
                return;
            }

            var otherSpec = player.Specs.FirstOrDefault(s => !s.Active);
            if (otherSpec == null)
                DisplayMessage(player, "You haven't unlocked your second spec yet.");
            else
                DisplayMessage(player, $"Your non-active spec #{otherSpec.SpecId}:\n{FormatSerializedSpec(player, otherSpec.SerializedSpecs)}");

            DisplayMessage(player, $"Your active spec is #{activeSpec.SpecId}:\n{FormatSerializedSpec(player, activeSpec.SerializedSpecs)}");
        }

        /// <summary>
        /// Swap to the other spec that is not currently active
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        private void SwapSpec(BTPlayer player)
        {
            var otherSpec = player.Specs.FirstOrDefault(s => !s.Active);
            if (otherSpec == null)
            {
                DisplayMessage(player, "You don't have another spec to swap to.");
                return;
            }

            Wrapper wrapper = new(player, otherSpec.SpecId);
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
                _player.Client.Account.ActiveSpecId = (byte)_newSpecId;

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
               
                DBSpec currentActiveSpec = _player.Specs.FirstOrDefault(s => s.Active);
                DBSpec newSpec = _player.Specs.FirstOrDefault(s => s.SpecId == _newSpecId);

                if (currentActiveSpec != null && newSpec != null)
                {
                    // Disable the current active spec
                    currentActiveSpec.Active = false;
                    currentActiveSpec.Dirty = true;

                    // Activate the new spec
                    newSpec.Active = true;
                    newSpec.Dirty = true;

                    // Save the changes
                    GameServer.Database.SaveObject(_player.Specs);

                    _player.StopAllEffects(true);
                    _player.CancelAllConcentrationEffects();
                }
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