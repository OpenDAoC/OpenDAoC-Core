using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.GS.API;
using BlackthornLauncher;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&dialog",
        ePrivLevel.Player,
        "Shows different types of dialogs",
        "/dialog <type>")]
    public class DialogCommand : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Player == null)
                return;

            BTPlayer player = client.Player as BTPlayer;
            if (player == null)
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            string dialogType = args[1].ToLower();

            switch (dialogType)
            {
                case "message":
                    ShowMessageDialog(player);
                    break;
                case "confirm":
                    ShowConfirmationDialog(player);
                    break;
                case "options":
                    ShowOptionsDialog(player);
                    break;
                case "text":
                    ShowTextInputDialog(player);
                    break;
                case "number":
                    ShowNumberInputDialog(player);
                    break;
                case "form":
                    ShowFormDialog(player);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private void ShowMessageDialog(BTPlayer player)
        {
            DialogHelper.SendMessageDialog(
                player,
                "Message Dialog",
                "This is a simple message dialog with an OK button.",
                "Got it!"
            );
        }

        private void ShowConfirmationDialog(BTPlayer player)
        {
            string callbackId = $"confirm_{player.ObjectId}";
            
            // Register a callback to handle the response
            DialogResponseHandler.RegisterCallback(callbackId, (responder, response) => {
                bool confirmed = response.ResponseData?.ToString() == "yes";
                if (confirmed)
                {
                    player.Out.SendMessage("You confirmed the action!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage("You declined the action.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            });

            DialogHelper.SendConfirmationDialog(
                player,
                "Confirmation Dialog",
                "Do you want to proceed with this action?",
                "Yes, proceed",
                "No, cancel",
                callbackId
            );
        }

        private void ShowOptionsDialog(BTPlayer player)
        {
            string callbackId = $"options_{player.ObjectId}";
            
            // Register a callback to handle the response
            DialogResponseHandler.RegisterCallback(callbackId, (responder, response) => {
                string option = response.ResponseData?.ToString();
                player.Out.SendMessage($"You selected: {option}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            });

            List<DialogButton> buttons = new List<DialogButton>
            {
                DialogHelper.CreateButton("Option 1", "option1", "primary"),
                DialogHelper.CreateButton("Option 2", "option2", "secondary"),
                DialogHelper.CreateButton("Option 3", "option3", "danger")
            };

            DialogHelper.SendOptionsDialog(
                player,
                "Options Dialog",
                "Please select one of the following options:",
                buttons,
                callbackId
            );
        }

        private void ShowTextInputDialog(BTPlayer player)
        {
            string callbackId = $"text_{player.ObjectId}";
            
            // Register a callback to handle the response
            DialogResponseHandler.RegisterCallback(callbackId, (responder, response) => {
                string input = response.ResponseData?.ToString();
                if (!string.IsNullOrEmpty(input))
                {
                    player.Out.SendMessage($"You entered: {input}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            });

            DialogHelper.SendTextInputDialog(
                player,
                "Text Input Dialog",
                "Please enter some text:",
                "Type here...",
                "",
                100,
                "Submit",
                "Cancel",
                callbackId
            );
        }

        private void ShowNumberInputDialog(BTPlayer player)
        {
            string callbackId = $"number_{player.ObjectId}";
            
            // Register a callback to handle the response
            DialogResponseHandler.RegisterCallback(callbackId, (responder, response) => {
                if (int.TryParse(response.ResponseData?.ToString(), out int value))
                {
                    player.Out.SendMessage($"You entered: {value}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            });

            DialogHelper.SendNumberInputDialog(
                player,
                "Number Input Dialog",
                "Please enter a number between 1 and 10:",
                "Enter a number...",
                5,
                1,
                10,
                "Submit",
                "Cancel",
                callbackId
            );
        }

        private void ShowFormDialog(BTPlayer player)
        {
            string callbackId = $"form_{player.ObjectId}";
            
            // Register a callback to handle the response
            DialogResponseHandler.RegisterCallback(callbackId, (responder, response) => {
                // The response data will be a dictionary of field IDs to values
                dynamic formData = response.ResponseData;
                string message = "Form submitted with values:";
                
                foreach (var property in formData)
                {
                    message += $"\n- {property.Name}: {property.Value}";
                }
                
                player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            });

            // Create form fields
            List<FormField> fields = new List<FormField>
            {
                DialogHelper.CreateTextField("Name", "Enter your name", "", true, 50),
                DialogHelper.CreateNumberField("Age", "Enter your age", 25, true, 1, 100),
                DialogHelper.CreateSelectField("Class", new List<SelectOption>
                {
                    DialogHelper.CreateSelectOption("Warrior", "warrior"),
                    DialogHelper.CreateSelectOption("Mage", "mage"),
                    DialogHelper.CreateSelectOption("Rogue", "rogue")
                }, "warrior", true),
                DialogHelper.CreateCheckboxField("Subscribe to newsletter", false)
            };

            DialogHelper.SendFormDialog(
                player,
                "Form Dialog",
                "Please fill out the following form:",
                fields,
                "Submit Form",
                "Cancel",
                callbackId
            );
        }
    }
}
