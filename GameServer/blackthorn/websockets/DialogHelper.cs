using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Helper class for creating and sending dialogs to players
    /// </summary>
    public static class DialogHelper
    {
        /// <summary>
        /// Sends a simple message dialog to a player
        /// </summary>
        /// <param name="player">The player to send the dialog to</param>
        /// <param name="title">The title of the dialog</param>
        /// <param name="content">The content/message of the dialog</param>
        /// <param name="buttonText">Optional custom text for the OK button</param>
        /// <param name="callbackId">Optional callback identifier</param>
        /// <returns>True if the dialog was sent successfully, false otherwise</returns>
        public static bool SendMessageDialog(BTPlayer player, string title, string content, string buttonText = "OK", string callbackId = null)
        {
            if (player?.WebSocket == null)
            {
                return false;
            }

            MessageDialog dialog = new MessageDialog
            {
                Title = title,
                Content = content,
                ButtonText = buttonText,
                CallbackId = callbackId
            };

            player.WebSocket.SendDialog(dialog);
            return true;
        }

        /// <summary>
        /// Sends a confirmation dialog with Yes/No buttons to a player
        /// </summary>
        /// <param name="player">The player to send the dialog to</param>
        /// <param name="title">The title of the dialog</param>
        /// <param name="content">The content/message of the dialog</param>
        /// <param name="yesButtonText">Optional custom text for the Yes button</param>
        /// <param name="noButtonText">Optional custom text for the No button</param>
        /// <param name="callbackId">Optional callback identifier</param>
        /// <returns>True if the dialog was sent successfully, false otherwise</returns>
        public static bool SendConfirmationDialog(BTPlayer player, string title, string content, string yesButtonText = "Yes", string noButtonText = "No", string callbackId = null)
        {
            if (player?.WebSocket == null)
            {
                return false;
            }

            ConfirmationDialog dialog = new ConfirmationDialog
            {
                Title = title,
                Content = content,
                YesButtonText = yesButtonText,
                NoButtonText = noButtonText,
                CallbackId = callbackId
            };

            player.WebSocket.SendDialog(dialog);
            return true;
        }

        /// <summary>
        /// Sends a dialog with custom button options to a player
        /// </summary>
        /// <param name="player">The player to send the dialog to</param>
        /// <param name="title">The title of the dialog</param>
        /// <param name="content">The content/message of the dialog</param>
        /// <param name="buttons">List of button options</param>
        /// <param name="callbackId">Optional callback identifier</param>
        /// <returns>True if the dialog was sent successfully, false otherwise</returns>
        public static bool SendOptionsDialog(BTPlayer player, string title, string content, List<DialogButton> buttons, string callbackId = null)
        {
            if (player?.WebSocket == null || buttons == null || buttons.Count == 0)
            {
                return false;
            }

            OptionsDialog dialog = new OptionsDialog
            {
                Title = title,
                Content = content,
                Buttons = buttons,
                CallbackId = callbackId
            };

            player.WebSocket.SendDialog(dialog);
            return true;
        }

        /// <summary>
        /// Sends a dialog with a text input field to a player
        /// </summary>
        /// <param name="player">The player to send the dialog to</param>
        /// <param name="title">The title of the dialog</param>
        /// <param name="content">The content/message of the dialog</param>
        /// <param name="placeholder">Optional placeholder text for the input field</param>
        /// <param name="defaultValue">Optional default value for the input field</param>
        /// <param name="maxLength">Optional maximum length for the input</param>
        /// <param name="submitButtonText">Optional custom text for the submit button</param>
        /// <param name="cancelButtonText">Optional custom text for the cancel button</param>
        /// <param name="callbackId">Optional callback identifier</param>
        /// <returns>True if the dialog was sent successfully, false otherwise</returns>
        public static bool SendTextInputDialog(BTPlayer player, string title, string content, string placeholder = "", string defaultValue = "", int maxLength = 100, string submitButtonText = "Submit", string cancelButtonText = "Cancel", string callbackId = null)
        {
            if (player?.WebSocket == null)
            {
                return false;
            }

            TextInputDialog dialog = new TextInputDialog
            {
                Title = title,
                Content = content,
                Placeholder = placeholder,
                DefaultValue = defaultValue,
                MaxLength = maxLength,
                SubmitButtonText = submitButtonText,
                CancelButtonText = cancelButtonText,
                CallbackId = callbackId
            };

            player.WebSocket.SendDialog(dialog);
            return true;
        }

        /// <summary>
        /// Sends a dialog with a numeric input field to a player
        /// </summary>
        /// <param name="player">The player to send the dialog to</param>
        /// <param name="title">The title of the dialog</param>
        /// <param name="content">The content/message of the dialog</param>
        /// <param name="placeholder">Optional placeholder text for the input field</param>
        /// <param name="defaultValue">Optional default value for the input field</param>
        /// <param name="minValue">Optional minimum allowed value</param>
        /// <param name="maxValue">Optional maximum allowed value</param>
        /// <param name="submitButtonText">Optional custom text for the submit button</param>
        /// <param name="cancelButtonText">Optional custom text for the cancel button</param>
        /// <param name="callbackId">Optional callback identifier</param>
        /// <returns>True if the dialog was sent successfully, false otherwise</returns>
        public static bool SendNumberInputDialog(BTPlayer player, string title, string content, string placeholder = "", int defaultValue = 0, int minValue = 0, int maxValue = 100, string submitButtonText = "Submit", string cancelButtonText = "Cancel", string callbackId = null)
        {
            if (player?.WebSocket == null)
            {
                return false;
            }

            NumberInputDialog dialog = new NumberInputDialog
            {
                Title = title,
                Content = content,
                Placeholder = placeholder,
                DefaultValue = defaultValue,
                MinValue = minValue,
                MaxValue = maxValue,
                SubmitButtonText = submitButtonText,
                CancelButtonText = cancelButtonText,
                CallbackId = callbackId
            };

            player.WebSocket.SendDialog(dialog);
            return true;
        }

        /// <summary>
        /// Sends a custom form dialog with multiple inputs to a player
        /// </summary>
        /// <param name="player">The player to send the dialog to</param>
        /// <param name="title">The title of the dialog</param>
        /// <param name="content">The content/message of the dialog</param>
        /// <param name="fields">List of form fields</param>
        /// <param name="submitButtonText">Optional custom text for the submit button</param>
        /// <param name="cancelButtonText">Optional custom text for the cancel button</param>
        /// <param name="callbackId">Optional callback identifier</param>
        /// <returns>True if the dialog was sent successfully, false otherwise</returns>
        public static bool SendFormDialog(BTPlayer player, string title, string content, List<FormField> fields, string submitButtonText = "Submit", string cancelButtonText = "Cancel", string callbackId = null)
        {
            if (player?.WebSocket == null || fields == null || fields.Count == 0)
            {
                return false;
            }

            FormDialog dialog = new FormDialog
            {
                Title = title,
                Content = content,
                Fields = fields,
                SubmitButtonText = submitButtonText,
                CancelButtonText = cancelButtonText,
                CallbackId = callbackId
            };

            player.WebSocket.SendDialog(dialog);
            return true;
        }

        /// <summary>
        /// Creates a button for use in an options dialog
        /// </summary>
        /// <param name="text">Text to display on the button</param>
        /// <param name="value">Value to return when this button is clicked</param>
        /// <param name="style">Optional style of the button (primary, secondary, danger, etc.)</param>
        /// <returns>A DialogButton object</returns>
        public static DialogButton CreateButton(string text, string value, string style = "primary")
        {
            return new DialogButton
            {
                Text = text,
                Value = value,
                Style = style
            };
        }

        /// <summary>
        /// Creates a text input field for use in a form dialog
        /// </summary>
        /// <param name="label">Label for the field</param>
        /// <param name="placeholder">Optional placeholder text</param>
        /// <param name="defaultValue">Optional default value</param>
        /// <param name="required">Whether the field is required</param>
        /// <param name="maxLength">Optional maximum length</param>
        /// <returns>A FormField object</returns>
        public static FormField CreateTextField(string label, string placeholder = "", string defaultValue = "", bool required = false, int? maxLength = null)
        {
            return new FormField
            {
                Label = label,
                Type = FormFieldType.Text,
                Placeholder = placeholder,
                DefaultValue = defaultValue,
                Required = required,
                MaxLength = maxLength
            };
        }

        /// <summary>
        /// Creates a number input field for use in a form dialog
        /// </summary>
        /// <param name="label">Label for the field</param>
        /// <param name="placeholder">Optional placeholder text</param>
        /// <param name="defaultValue">Optional default value</param>
        /// <param name="required">Whether the field is required</param>
        /// <param name="minValue">Optional minimum value</param>
        /// <param name="maxValue">Optional maximum value</param>
        /// <returns>A FormField object</returns>
        public static FormField CreateNumberField(string label, string placeholder = "", int defaultValue = 0, bool required = false, int? minValue = null, int? maxValue = null)
        {
            return new FormField
            {
                Label = label,
                Type = FormFieldType.Number,
                Placeholder = placeholder,
                DefaultValue = defaultValue,
                Required = required,
                MinValue = minValue,
                MaxValue = maxValue
            };
        }

        /// <summary>
        /// Creates a select dropdown field for use in a form dialog
        /// </summary>
        /// <param name="label">Label for the field</param>
        /// <param name="options">List of options for the dropdown</param>
        /// <param name="defaultValue">Optional default selected value</param>
        /// <param name="required">Whether the field is required</param>
        /// <returns>A FormField object</returns>
        public static FormField CreateSelectField(string label, List<SelectOption> options, string defaultValue = null, bool required = false)
        {
            return new FormField
            {
                Label = label,
                Type = FormFieldType.Select,
                DefaultValue = defaultValue,
                Required = required,
                Options = options
            };
        }

        /// <summary>
        /// Creates a checkbox field for use in a form dialog
        /// </summary>
        /// <param name="label">Label for the field</param>
        /// <param name="defaultValue">Optional default checked state</param>
        /// <returns>A FormField object</returns>
        public static FormField CreateCheckboxField(string label, bool defaultValue = false)
        {
            return new FormField
            {
                Label = label,
                Type = FormFieldType.Checkbox,
                DefaultValue = defaultValue
            };
        }

        /// <summary>
        /// Creates a select option for use in a select field
        /// </summary>
        /// <param name="text">Text to display for the option</param>
        /// <param name="value">Value of the option</param>
        /// <returns>A SelectOption object</returns>
        public static SelectOption CreateSelectOption(string text, string value)
        {
            return new SelectOption
            {
                Text = text,
                Value = value
            };
        }
    }
}
