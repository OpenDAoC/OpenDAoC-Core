using System;

namespace Blackthorn.GS
{
    /// <summary>
    /// Attribute used to mark quest step classes that should be automatically added to a quest
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class QuestStepAttribute : Attribute
    {
        /// <summary>
        /// The type of the quest step class to instantiate
        /// </summary>
        public Type StepType { get; }

        /// <summary>
        /// Optional order for the step (lower numbers execute first)
        /// </summary>
        public int Order { get; set; } = 0;

        public QuestStepAttribute(Type stepType)
        {
            if (stepType == null)
                throw new ArgumentNullException(nameof(stepType));
            
            if (!typeof(BlackthornQuestStep).IsAssignableFrom(stepType))
                throw new ArgumentException($"Step type must inherit from BlackthornQuestStep", nameof(stepType));
            
            StepType = stepType;
        }
    }
}