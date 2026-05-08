using System;
using System.Collections.Generic;
using DOL.GS.Quests;
using Newtonsoft.Json.Linq;

namespace Blackthorn.GS
{
	[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
	public sealed class JsonQuestCustomStepAttribute : Attribute
	{
		public JsonQuestCustomStepAttribute(string name)
		{
			Name = string.IsNullOrWhiteSpace(name)
				? throw new ArgumentException("Custom step name is required.", nameof(name))
				: name.Trim();
		}

		public string Name { get; }
	}

	public interface IJsonQuestCustomStep
	{
		JsonQuestCustomStepDefinition Build(JsonQuestCustomStepContext context);
	}

	public sealed class JsonQuestCustomStepContext
	{
		public int StepId { get; init; }
		public string Name { get; init; }
		public string Type { get; init; }
		public int Order { get; init; }
		public string Description { get; init; }
		public int TargetCount { get; init; }
		public JObject RawStep { get; init; }
	}

	public sealed class JsonQuestCustomStepDefinition
	{
		public DQRQuestGoal.GoalType GoalType { get; init; } = DQRQuestGoal.GoalType.Unknown;
		public List<JsonQuestCustomTriggerDefinition> Triggers { get; init; } = new();
	}

	public sealed class JsonQuestCustomTriggerDefinition
	{
		public string TriggerType { get; init; }
		public string Target { get; init; }
		public string PlayerPredicate { get; init; }
		public string CustomActionPredicate { get; init; }
		public string Metadata { get; init; }
		public List<JsonQuestCustomTriggerResultDefinition> Results { get; init; } = new();
	}

	public sealed class JsonQuestCustomTriggerResultDefinition
	{
		public string Type { get; init; }
		public string Data { get; init; }
		public string Data2 { get; init; }
	}
}