using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace DOL.GS
{
    /// <summary>
    /// Represents the base class for all dialog types
    /// </summary>
    public abstract class DialogBase
    {
        /// <summary>
        /// Unique identifier for the dialog
        /// </summary>
        public string Id { get; set; } = Guid.NewGuid().ToString();

        /// <summary>
        /// The title of the dialog
        /// </summary>
        public string Title { get; set; }

        /// <summary>
        /// The main content/message of the dialog
        /// </summary>
        public string Content { get; set; }

        /// <summary>
        /// The type of dialog
        /// </summary>
        public abstract DialogType DialogType { get; }

        /// <summary>
        /// Callback identifier that will be sent back when the dialog is responded to
        /// </summary>
        public string CallbackId { get; set; }
    }

    /// <summary>
    /// Enum representing different types of dialogs
    /// </summary>
    public enum DialogType
    {
        /// <summary>
        /// Simple message dialog with a single OK button
        /// </summary>
        Message,

        /// <summary>
        /// Confirmation dialog with Yes/No buttons
        /// </summary>
        Confirmation,

        /// <summary>
        /// Dialog with custom button options
        /// </summary>
        Options,

        /// <summary>
        /// Dialog with a text input field
        /// </summary>
        TextInput,

        /// <summary>
        /// Dialog with a numeric input field
        /// </summary>
        NumberInput,

        /// <summary>
        /// Custom form dialog with multiple inputs
        /// </summary>
        Form
    }

    /// <summary>
    /// Simple message dialog with a single OK button
    /// </summary>
    public class MessageDialog : DialogBase
    {
        public override DialogType DialogType => DialogType.Message;

        /// <summary>
        /// Text to display on the OK button
        /// </summary>
        public string ButtonText { get; set; } = "OK";
    }

    /// <summary>
    /// Confirmation dialog with Yes/No buttons
    /// </summary>
    public class ConfirmationDialog : DialogBase
    {
        public override DialogType DialogType => DialogType.Confirmation;

        /// <summary>
        /// Text to display on the Yes button
        /// </summary>
        public string YesButtonText { get; set; } = "Yes";

        /// <summary>
        /// Text to display on the No button
        /// </summary>
        public string NoButtonText { get; set; } = "No";
    }

    /// <summary>
    /// Dialog with custom button options
    /// </summary>
    public class OptionsDialog : DialogBase
    {
        public override DialogType DialogType => DialogType.Options;

        /// <summary>
        /// List of button options to display
        /// </summary>
        public List<DialogButton> Buttons { get; set; } = new List<DialogButton>();
    }

    /// <summary>
    /// Dialog with a text input field
    /// </summary>
    public class TextInputDialog : DialogBase
    {
        public override DialogType DialogType => DialogType.TextInput;

        /// <summary>
        /// Placeholder text for the input field
        /// </summary>
        public string Placeholder { get; set; } = "";

        /// <summary>
        /// Default value for the input field
        /// </summary>
        public string DefaultValue { get; set; } = "";

        /// <summary>
        /// Maximum length of the input
        /// </summary>
        public int MaxLength { get; set; } = 100;

        /// <summary>
        /// Text to display on the submit button
        /// </summary>
        public string SubmitButtonText { get; set; } = "Submit";

        /// <summary>
        /// Text to display on the cancel button
        /// </summary>
        public string CancelButtonText { get; set; } = "Cancel";
    }

    /// <summary>
    /// Dialog with a numeric input field
    /// </summary>
    public class NumberInputDialog : DialogBase
    {
        public override DialogType DialogType => DialogType.NumberInput;

        /// <summary>
        /// Placeholder text for the input field
        /// </summary>
        public string Placeholder { get; set; } = "";

        /// <summary>
        /// Default value for the input field
        /// </summary>
        public int DefaultValue { get; set; } = 0;

        /// <summary>
        /// Minimum allowed value
        /// </summary>
        public int MinValue { get; set; } = 0;

        /// <summary>
        /// Maximum allowed value
        /// </summary>
        public int MaxValue { get; set; } = 100;

        /// <summary>
        /// Text to display on the submit button
        /// </summary>
        public string SubmitButtonText { get; set; } = "Submit";

        /// <summary>
        /// Text to display on the cancel button
        /// </summary>
        public string CancelButtonText { get; set; } = "Cancel";
    }

    /// <summary>
    /// Custom form dialog with multiple inputs
    /// </summary>
    public class FormDialog : DialogBase
    {
        public override DialogType DialogType => DialogType.Form;

        /// <summary>
        /// List of form fields to display
        /// </summary>
        public List<FormField> Fields { get; set; } = new List<FormField>();

        /// <summary>
        /// Text to display on the submit button
        /// </summary>
        public string SubmitButtonText { get; set; } = "Submit";

        /// <summary>
        /// Text to display on the cancel button
        /// </summary>
        public string CancelButtonText { get; set; } = "Cancel";
    }

    /// <summary>
    /// Represents a button in a dialog
    /// </summary>
    public class DialogButton
    {
        /// <summary>
        /// Unique identifier for the button
        /// </summary>
        public string Id { get; set; } = Guid.NewGuid().ToString();

        /// <summary>
        /// Text to display on the button
        /// </summary>
        public string Text { get; set; }

        /// <summary>
        /// Value to return when this button is clicked
        /// </summary>
        public string Value { get; set; }

        /// <summary>
        /// Style of the button (primary, secondary, danger, etc.)
        /// </summary>
        public string Style { get; set; } = "primary";
    }

    /// <summary>
    /// Represents a field in a form dialog
    /// </summary>
    public class FormField
    {
        /// <summary>
        /// Unique identifier for the field
        /// </summary>
        public string Id { get; set; } = Guid.NewGuid().ToString();

        /// <summary>
        /// Label for the field
        /// </summary>
        public string Label { get; set; }

        /// <summary>
        /// Type of the field (text, number, select, etc.)
        /// </summary>
        public FormFieldType Type { get; set; }

        /// <summary>
        /// Placeholder text for the field
        /// </summary>
        public string Placeholder { get; set; } = "";

        /// <summary>
        /// Default value for the field
        /// </summary>
        public object DefaultValue { get; set; }

        /// <summary>
        /// Whether the field is required
        /// </summary>
        public bool Required { get; set; } = false;

        /// <summary>
        /// Options for select fields
        /// </summary>
        public List<SelectOption> Options { get; set; } = new List<SelectOption>();

        /// <summary>
        /// Minimum value for number fields
        /// </summary>
        public int? MinValue { get; set; }

        /// <summary>
        /// Maximum value for number fields
        /// </summary>
        public int? MaxValue { get; set; }

        /// <summary>
        /// Maximum length for text fields
        /// </summary>
        public int? MaxLength { get; set; }
    }

    /// <summary>
    /// Enum representing different types of form fields
    /// </summary>
    public enum FormFieldType
    {
        /// <summary>
        /// Text input field
        /// </summary>
        Text,

        /// <summary>
        /// Number input field
        /// </summary>
        Number,

        /// <summary>
        /// Select dropdown field
        /// </summary>
        Select,

        /// <summary>
        /// Checkbox field
        /// </summary>
        Checkbox
    }

    /// <summary>
    /// Represents an option in a select field
    /// </summary>
    public class SelectOption
    {
        /// <summary>
        /// Text to display for the option
        /// </summary>
        public string Text { get; set; }

        /// <summary>
        /// Value of the option
        /// </summary>
        public string Value { get; set; }
    }

    /// <summary>
    /// Represents a dialog response from the client
    /// </summary>
    public class DialogResponse
    {
        /// <summary>
        /// ID of the dialog being responded to
        /// </summary>
        public string DialogId { get; set; }

        /// <summary>
        /// Callback ID associated with the dialog
        /// </summary>
        public string CallbackId { get; set; }

        /// <summary>
        /// Response data (button value, input value, form values, etc.)
        /// </summary>
        public object ResponseData { get; set; }
    }

    /// <summary>
    /// DTO for dialog messages sent over WebSocket
    /// </summary>
    public class WebSocketMessageDto_Dialog : BlackthornLauncher.WebSocketMessageDto
    {
        /// <summary>
        /// The dialog to display
        /// </summary>
        public DialogBase Dialog { get; set; }
    }
}
