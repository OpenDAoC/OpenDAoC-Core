using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using DOL.Database;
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

            DisplayMessage(player, $"Spec swaps: {state.UnlockedSlots}/{state.MaximumSlots} slots available.");

            foreach (DBSpec spec in player.Specs.Where(s => s.SpecId <= state.UnlockedSlots).OrderBy(s => s.SpecId))
            {
                string status = spec.Active ? "active" : "available";
                DisplayMessage(player, $"Spec #{spec.SpecId} ({status}):\n{FormatSerializedSpec(player, spec.SerializedSpecs)}");
            }

            if (!state.ThirdSlotUnlocked)
            {
                DisplayMessage(player, $"Spec #{SpecSwapPolicy.MaximumSpecSlots} opens at realm standing rank {SpecSwapPolicy.ThirdSlotStandingRank}.");
            }
        }

        /// <summary>
        /// Swap to a specific target spec id.
        /// </summary>
        /// <param name="player">The BTPlayer who sent the command</param>
        /// <param name="targetSpecId">The requested target spec id (1-5)</param>
        private void SwapSpec(BTPlayer player, int targetSpecId)
        {
            if (LiveSpecSwapService.RetryPending(player)) return;

            if (!SpecSwapService.TryValidateSwap(player, targetSpecId, out string message))
            {
                DisplayMessage(player, message);
                return;
            }

            Wrapper wrapper = new(player, targetSpecId);
            player.Client.Out.SendCustomDialog(SpecSwapService.BuildSwapPrompt(targetSpecId), new CustomDialogResponse(wrapper.OnActivateSpec));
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
            private readonly int _expectedSpecId;
            private int _handled;

            public Wrapper(BTPlayer player, int newSpecId)
            {
                _player = player;
                _newSpecId = newSpecId;
                _expectedSpecId = SpecSwapService.NormalizeSpecSwapId(player.DBCharacter.SpecSwapId);
            }

            /// <summary>
            /// Response handler for the dialog
            /// </summary>
            /// <param name="player">The BTPlayer who wants to change his spec</param>
            /// <param name="response">Dialog response</param>
            public void OnActivateSpec(GamePlayer player, byte response)
            {
                if (Interlocked.Exchange(ref _handled, 1) != 0 || response != 0x01 || player != _player)
                    return;

                if (SpecSwapService.NormalizeSpecSwapId(_player.DBCharacter.SpecSwapId) != _expectedSpecId)
                {
                    SendSystemMessage("Your active spec has changed. Please request the swap again.");
                    return;
                }

                if (!SpecSwapService.TryValidateSwap(_player, _newSpecId, out string validationMessage))
                {
                    SendSystemMessage(validationMessage);
                    return;
                }

                LiveSpecSwapService.Begin(_player, _newSpecId);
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
