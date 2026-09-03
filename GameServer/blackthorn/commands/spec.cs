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
        "/spec swap <id> - swap to a specific spec/swap id"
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

            if (SpecSwapService.TryGetSpecSwapLockedMessage(player, out var lockedMessage))
            {
                DisplayMessage(player, lockedMessage);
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
                    if (args.Length < 3 || int.TryParse(args[2], out var targetSpecId) == false)
                    {
                        DisplayMessage(player, $"Usage: /spec swap <id> (id must be between 1 and {SpecSwapPolicy.MaximumSpecSlots})");
                        return;
                    }

                    SwapSpec(player, targetSpecId);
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
            SpecSwapService.EnsureUnlockedSpecRows(player);
            SpecSwapState state = SpecSwapService.GetState(player);
            DBSpec activeSpec = player.Specs.FirstOrDefault(s => s.Active);
            if (activeSpec == null)
            {
                DisplayMessage(player, "You don't have any active spec.");
                return;
            }

            DisplayMessage(player, $"Spec swaps: {state.UnlockedSlots}/{state.MaximumSlots} slots available. Paid slots made free: {state.InvestedStoneCount}/{state.MaximumPermanentStoneUnlocks}.");

            foreach (DBSpec spec in player.Specs.Where(s => s.SpecId <= state.UnlockedSlots).OrderBy(s => s.SpecId))
            {
                long swapCost = SpecSwapService.GetSwapCost(player, spec.SpecId);
                string status = spec.Active
                    ? "active"
                    : swapCost > 0
                        ? $"available, {Money.GetShortString(swapCost)}"
                        : "available, free";
                DisplayMessage(player, $"Spec #{spec.SpecId} ({status}):\n{FormatSerializedSpec(player, spec.SerializedSpecs)}");
            }

            if (!state.ThirdSlotUnlocked)
            {
                DisplayMessage(player, "Spec #3 is not currently available.");
            }
        }

        /// <summary>
        /// Swap to a specific target spec id.
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        /// <param name="targetSpecId">The requested target spec id (1-5)</param>
        private void SwapSpec(BTPlayer player, int targetSpecId)
        {
            if (!SpecSwapService.TryValidateSwap(player, targetSpecId, out string message))
            {
                DisplayMessage(player, message);
                return;
            }

            Wrapper wrapper = new(player, targetSpecId);
            player.Client.Out.SendCustomDialog(SpecSwapService.BuildSwapPrompt(player, targetSpecId), new CustomDialogResponse(wrapper.OnActivateSpec));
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
            private readonly BTPlayer _player;
            private readonly int _newSpecId;
            private readonly byte _previousActiveSpecId;
            private int _previousSpecSwapId;
            private readonly int _newSpecSwapId;
            private bool _swapCommitted;
            private long _chargedSwapCost;

            public Wrapper(BTPlayer player, int newSpecId)
            {
                _player = player;
                _newSpecId = newSpecId;
                _previousActiveSpecId = player.Client.Account.ActiveSpecId;
                _newSpecSwapId = newSpecId;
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

                if (!SpecSwapService.TryValidateSwap(_player, _newSpecId, out string validationMessage))
                {
                    SendSystemMessage(validationMessage);
                    return;
                }

                if (!SpecSwapService.TryCollectSwapCost(_player, _newSpecId, out _chargedSwapCost, out string paymentMessage))
                {
                    SendSystemMessage(paymentMessage);
                    return;
                }

                if (player is BTPlayer btPlayer)
                {
                    // we need to know what the specId is before they quit, because the save will happen after the specs happen
                    var unused = btPlayer.SpecIdBeforeSwitching;
                }

                _previousSpecSwapId = spec.NormalizeSpecSwapId(_player.DBCharacter.SpecSwapId);

                _player.GamePlayerQuit += OnPlayerQuit;
                _player.GamePlayerQuitCancelled += OnPlayerQuitCancelled;
                _player.DBCharacter.SpecSwapId = (byte)_newSpecSwapId;
                _player.Client.Account.ActiveSpecId = (byte)_newSpecId;

                if (player.CurrentRegion.IsCapitalCity)
                {
                    GameServiceUtils.KickPlayerToCharScreen(_player);
                    return;
                }

                if (!_player.Quit(false))
                {
                    _player.GamePlayerQuit -= OnPlayerQuit;
                    _player.GamePlayerQuitCancelled -= OnPlayerQuitCancelled;
                    RefundSwapCost();
                    RollbackSpecSwap();
                }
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
                _player.GamePlayerQuitCancelled -= OnPlayerQuitCancelled;
               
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

                // Even if a DBSpec row for this target id does not exist, the spec swap
                // id and account active id were intentionally updated before quit.
                _swapCommitted = true;
                _chargedSwapCost = 0;
                _player.WebSocket?.SendSpecSwap(_player.Name, _previousSpecSwapId, _newSpecSwapId);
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
                _player.GamePlayerQuitCancelled -= OnPlayerQuitCancelled;

                if (_swapCommitted)
                {
                    return;
                }

                RefundSwapCost();
                RollbackSpecSwap();
            }

            private void RefundSwapCost()
            {
                if (_chargedSwapCost <= 0)
                    return;

                _player.AddMoney(EMoneySource.Unknown, _chargedSwapCost, "Your failed spec swap refunds {0}.");
                _chargedSwapCost = 0;
            }

            private void RollbackSpecSwap()
            {
                _player.Client.Account.ActiveSpecId = _previousActiveSpecId;
                _player.DBCharacter.SpecSwapId = (byte)_previousSpecSwapId;
            }

            private void SendSystemMessage(string message)
            {
                if (!string.IsNullOrWhiteSpace(message))
                    _player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

        }

        private static int NormalizeSpecSwapId(byte specSwapId)
        {
            return SpecSwapService.NormalizeSpecSwapId(specSwapId);
        }
    }
}
