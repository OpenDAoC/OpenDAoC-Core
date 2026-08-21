using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Blackthorn.GS
{
	public static class JsonQuestLoader
	{
		private const int StepIdMultiplier = 100;

		private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		private static readonly object SyncRoot = new();
		private static readonly Lazy<Dictionary<string, IJsonQuestCustomStep>> CustomStepRegistry = new(CreateCustomStepRegistry);
		private static Dictionary<string, ImportedQuestDefinition> _loadedByFilePath = new(StringComparer.OrdinalIgnoreCase);

		public sealed class ImportedQuestDefinition
		{
			public string FilePath { get; init; }
			public string FileName => Path.GetFileName(FilePath);
			public string SourceQuestId { get; init; }
			public DBRewardQuest Quest { get; init; }
			public List<DBRewardQuestStep> Steps { get; init; } = new();
			public List<DBRewardQuestReward> Rewards { get; init; } = new();
		}

		private sealed class JsonQuestFile
		{
			[JsonProperty("id")]
			public string Id { get; set; }

			[JsonProperty("questId")]
			public int QuestId { get; set; }

			[JsonProperty("name")]
			public string Name { get; set; }

			[JsonProperty("storytext")]
			public string StoryText { get; set; }

			[JsonProperty("summary")]
			public string Summary { get; set; }

			[JsonProperty("acceptText")]
			public string AcceptText { get; set; }

			[JsonProperty("finishText")]
			public string FinishText { get; set; }

			[JsonProperty("minLevel")]
			public int MinLevel { get; set; }

			[JsonProperty("maxLevel")]
			public int MaxLevel { get; set; }

			[JsonProperty("recommendedLevel")]
			public int RecommendedLevel { get; set; }

			[JsonProperty("moneyReward")]
			public long MoneyReward { get; set; }

			[JsonProperty("expReward")]
			public long ExpReward { get; set; }

			[JsonProperty("repeatable")]
			public bool Repeatable { get; set; }

			[JsonProperty("category")]
			public string Category { get; set; }

			[JsonProperty("realm")]
			public int Realm { get; set; }

			[JsonProperty("questDependency")]
			public string QuestDependency { get; set; }

			[JsonProperty("startQuestOnFinish")]
			public int StartQuestOnFinish { get; set; }

			[JsonProperty("finishType")]
			public int FinishType { get; set; }

			[JsonProperty("startObject")]
			public Dictionary<string, object> StartObject { get; set; }

			[JsonProperty("startNpcIds")]
			public List<string> StartNpcIds { get; set; } = new();

			[JsonProperty("startNpcNames")]
			public List<string> StartNpcNames { get; set; } = new();

			[JsonProperty("finishNpcIds")]
			public List<string> FinishNpcIds { get; set; } = new();

			[JsonProperty("metadata")]
			public JObject Metadata { get; set; }

			[JsonProperty("itemsToCreate")]
			public List<JObject> ItemsToCreate { get; set; } = new();

			[JsonProperty("steps")]
			public List<JsonQuestStepFile> Steps { get; set; } = new();
		}

		private sealed class JsonQuestStepFile
		{
			[JsonProperty("stepId")]
			public string StepId { get; set; }

			[JsonProperty("order")]
			public int Order { get; set; }

			[JsonProperty("type")]
			public string Type { get; set; }

			[JsonProperty("description")]
			public string Description { get; set; }

			[JsonProperty("targetCount")]
			public int TargetCount { get; set; }

			[JsonProperty("npcId")]
			public string NpcId { get; set; }

			[JsonProperty("npcName")]
			public string NpcName { get; set; }

			[JsonProperty("npcClassType")]
			public string NpcClassType { get; set; }

			[JsonProperty("npcAssignableClassType")]
			public string NpcAssignableClassType { get; set; }

			[JsonProperty("regionId")]
			public int RegionId { get; set; }

			[JsonProperty("minLevel")]
			public int MinLevel { get; set; }

			[JsonProperty("isFrontier")]
			public bool IsFrontier { get; set; }

			[JsonProperty("zoneId")]
			public int? ZoneId { get; set; }

			[JsonProperty("zoneName")]
			public string ZoneName { get; set; }

			[JsonProperty("areaName")]
			public string AreaName { get; set; }

			[JsonProperty("mobName")]
			public string MobName { get; set; }

			[JsonProperty("itemId")]
			public string ItemId { get; set; }

			[JsonProperty("phrase")]
			public string Phrase { get; set; }

			[JsonProperty("command")]
			public string Command { get; set; }

			[JsonProperty("craftSkill")]
			public string CraftSkill { get; set; }

			[JsonProperty("requireSelf")]
			public bool? RequireSelf { get; set; }

			[JsonProperty("prompt")]
			public string Prompt { get; set; }

			[JsonProperty("response")]
			public string Response { get; set; }

			[JsonProperty("prerequisite")]
			public JsonQuestStepPrerequisiteFile Prerequisite { get; set; }

			[JsonProperty("triggerResults")]
			public List<JsonQuestTriggerResultFile> TriggerResults { get; set; } = new();

			[JsonProperty("triggers")]
			public List<JsonQuestTriggerFile> Triggers { get; set; } = new();
		}

		private sealed class JsonQuestStepPrerequisiteFile
		{
			[JsonProperty("type")]
			public string Type { get; set; }

			[JsonProperty("monster")]
			public string Monster { get; set; }

			[JsonProperty("areaName")]
			public string AreaName { get; set; }

			[JsonProperty("minCount")]
			public int MinCount { get; set; }

			[JsonProperty("radius")]
			public int Radius { get; set; }

			[JsonProperty("failMessage")]
			public string FailMessage { get; set; }
		}

		private sealed class JsonQuestTriggerFile
		{
			[JsonProperty("triggerId")]
			public string TriggerId { get; set; }

			[JsonProperty("type")]
			public string Type { get; set; }

			[JsonProperty("target")]
			public string Target { get; set; }

			[JsonProperty("playerPredicate")]
			public string PlayerPredicate { get; set; }

			[JsonProperty("customActionPredicate")]
			public string CustomActionPredicate { get; set; }

			[JsonProperty("metadata")]
			public string Metadata { get; set; }

			[JsonProperty("chance")]
			public int Chance { get; set; }

			[JsonProperty("results")]
			public List<JsonQuestTriggerResultFile> Results { get; set; } = new();
		}

		private sealed class JsonQuestTriggerResultFile
		{
			[JsonProperty("resultId")]
			public string ResultId { get; set; }

			[JsonProperty("type")]
			public string Type { get; set; }

			[JsonProperty("data")]
			public string Data { get; set; }

			[JsonProperty("data2")]
			public string Data2 { get; set; }
		}

		private sealed class StepTriggerDefinition
		{
			public DBTrigger Trigger { get; init; }
			public List<DBTriggerResult> Results { get; init; } = new();
		}

		private sealed class LoaderSnapshot
		{
			public Dictionary<string, ImportedQuestDefinition> ByFilePath { get; init; } = new(StringComparer.OrdinalIgnoreCase);
			public Dictionary<string, ImportedQuestDefinition> BySourceQuestId { get; init; } = new(StringComparer.OrdinalIgnoreCase);
		}

		public static List<ImportedQuestDefinition> LoadAllQuests(IEnumerable<int> occupiedQuestIds)
		{
			string questDirectory = GetQuestDirectoryPath();
			LoaderSnapshot snapshot = CaptureSnapshot();
			HashSet<int> occupiedIds = new((occupiedQuestIds ?? Enumerable.Empty<int>()).Where(IsUsableQuestId));
			Dictionary<string, ImportedQuestDefinition> loadedByFilePath = new(StringComparer.OrdinalIgnoreCase);
			List<ImportedQuestDefinition> loadedQuests = new();

			//temporary disable
			return loadedQuests;
			
			if (!Directory.Exists(questDirectory))
			{
				lock (SyncRoot)
				{
					_loadedByFilePath = new Dictionary<string, ImportedQuestDefinition>(StringComparer.OrdinalIgnoreCase);
				}

				return loadedQuests;
			}

			foreach (string filePath in Directory.GetFiles(questDirectory, "*.json", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
			{
				if (TryBuildQuestDefinition(filePath, occupiedIds, loadedByFilePath, snapshot, out ImportedQuestDefinition importedQuest, out string error))
				{
					loadedByFilePath[filePath] = importedQuest;
					loadedQuests.Add(importedQuest);
					occupiedIds.Add(importedQuest.Quest.ID);
					continue;
				}

				log.Error($"Failed to load JSON quest '{filePath}': {error}");
			}

			lock (SyncRoot)
			{
				_loadedByFilePath = loadedByFilePath;
			}

			if (loadedQuests.Count > 0)
			{
				log.Info($"Loaded {loadedQuests.Count} JSON quest file(s) from {questDirectory}");
			}

			return loadedQuests;
		}

		public static bool TryLoadQuestPreview(string fileName, IEnumerable<int> occupiedQuestIds, out ImportedQuestDefinition importedQuest, out string error)
		{
			importedQuest = null;
			error = null;

			if (!TryResolveQuestFilePath(fileName, out string filePath, out error))
			{
				return false;
			}

			LoaderSnapshot snapshot = CaptureSnapshot();
			HashSet<int> occupiedIds = new((occupiedQuestIds ?? Enumerable.Empty<int>()).Where(IsUsableQuestId));
			if (snapshot.ByFilePath.TryGetValue(filePath, out ImportedQuestDefinition existingQuest))
			{
				occupiedIds.Remove(existingQuest.Quest.ID);
			}

			return TryBuildQuestDefinition(filePath, occupiedIds, new Dictionary<string, ImportedQuestDefinition>(StringComparer.OrdinalIgnoreCase), snapshot, out importedQuest, out error);
		}

		public static bool TryGetLoadedQuestByFileName(string fileName, out ImportedQuestDefinition importedQuest)
		{
			importedQuest = null;

			if (!TryResolveQuestFilePath(fileName, out string filePath, out _))
			{
				return false;
			}

			lock (SyncRoot)
			{
				return _loadedByFilePath.TryGetValue(filePath, out importedQuest);
			}
		}

		private static bool TryBuildQuestDefinition(
			string filePath,
			HashSet<int> occupiedQuestIds,
			IDictionary<string, ImportedQuestDefinition> batchLoadedByFilePath,
			LoaderSnapshot snapshot,
			out ImportedQuestDefinition importedQuest,
			out string error)
		{
			importedQuest = null;
			error = null;

			if (!TryReadQuestFile(filePath, out JsonQuestFile rawQuest, out error))
			{
				return false;
			}

			EnsureItemsToCreate(rawQuest);

			int questId = ResolveQuestId(filePath, rawQuest.Id, rawQuest.QuestId, occupiedQuestIds, batchLoadedByFilePath, snapshot);
			Dictionary<string, object> startObject = BuildStartObject(rawQuest);
			if (startObject.Count == 0)
			{
				error = "Quest must define startObject, startNpcIds, or startNpcNames.";
				return false;
			}

			List<string> finishNpcIds = NormalizeNpcIds(rawQuest.FinishNpcIds);
			int recommendedLevel = rawQuest.RecommendedLevel > 0
				? rawQuest.RecommendedLevel
				: (rawQuest.MinLevel + rawQuest.MaxLevel) / 2;
			QuestMetadata metadata = BuildMetadata(rawQuest);

			var quest = new DBRewardQuest
			{
				ID = questId,
				UUID = rawQuest.Id,
				Creator = nameof(JsonQuestLoader),
				Name = rawQuest.Name.Trim(),
				StoryText = rawQuest.StoryText?.Trim(),
				Summary = string.IsNullOrWhiteSpace(rawQuest.Summary) ? rawQuest.StoryText?.Trim() ?? rawQuest.Name.Trim() : rawQuest.Summary.Trim(),
				AcceptText = rawQuest.AcceptText?.Trim(),
				FinishText = rawQuest.FinishText?.Trim(),
				MaxCount = rawQuest.Repeatable ? (ushort)0 : (ushort)1,
				MinLevel = ToByte(rawQuest.MinLevel, 1),
				MaxLevel = ToByte(rawQuest.MaxLevel, 50),
				RecommendedLevel = ToByte(recommendedLevel, rawQuest.MinLevel),
				RewardMoney = rawQuest.MoneyReward,
				RewardXP = rawQuest.ExpReward,
				Realm = ToByte(rawQuest.Realm, 0),
				QuestDependency = NormalizeOptionalText(rawQuest.QuestDependency),
				StartQuestOnFinish = rawQuest.StartQuestOnFinish,
				StartObject = JsonConvert.SerializeObject(startObject),
				FinishInternalIDs = finishNpcIds.Count == 0 ? null : string.Join(",", finishNpcIds),
				FinishType = rawQuest.FinishType > 0 ? rawQuest.FinishType : (int)eQuestFinishType.Button,
				EndTime = DateTime.UtcNow.AddYears(25),
				Category = string.IsNullOrWhiteSpace(rawQuest.Category) ? "json" : rawQuest.Category.Trim(),
				Metadata = metadata,
				AllowAdd = true,
			};

			List<DBRewardQuestStep> steps = rawQuest.Steps
				.OrderBy(step => step.Order)
				.Select(step => BuildQuestStep(questId, step))
				.ToList();

			importedQuest = new ImportedQuestDefinition
			{
				FilePath = filePath,
				SourceQuestId = rawQuest.Id,
				Quest = quest,
				Steps = steps,
			};

			return true;
		}

		private static void EnsureItemsToCreate(JsonQuestFile rawQuest)
		{
			if (rawQuest?.ItemsToCreate == null || rawQuest.ItemsToCreate.Count == 0)
			{
				return;
			}

			string questIdentifier = !string.IsNullOrWhiteSpace(rawQuest.Id)
				? rawQuest.Id.Trim()
				: rawQuest.Name?.Trim();
			if (string.IsNullOrWhiteSpace(questIdentifier))
			{
				throw new InvalidOperationException("Quest defines itemsToCreate but has no id or name for generated item PackageID ownership.");
			}

			string packageId = $"json_generated_{questIdentifier}";
			foreach (JObject rawItem in rawQuest.ItemsToCreate.Where(item => item != null))
			{
				string itemId = GetItemTemplateId(rawItem);
				if (string.IsNullOrWhiteSpace(itemId))
				{
					throw new InvalidOperationException($"Quest '{rawQuest.Id ?? rawQuest.Name}' defines an item in itemsToCreate without id_nb or id.");
				}

				DbItemTemplate existingItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(itemId);
				if (existingItem != null)
				{
					if (!IsJsonGeneratedPackage(existingItem.PackageID))
					{
						throw new InvalidOperationException($"Quest '{rawQuest.Id ?? rawQuest.Name}' cannot create item '{itemId}' because that id_nb already exists with PackageID '{existingItem.PackageID}' and is not JSON-generated.");
					}

					continue;
				}

				DbItemTemplate item = BuildItemTemplate(rawItem, itemId, packageId);
				GameServer.Database.AddObject(item);
				log.Info($"Created JSON quest item template '{item.Id_nb}' for quest '{rawQuest.Id ?? rawQuest.Name}'.");
			}
		}

		private static bool IsJsonGeneratedPackage(string packageId)
		{
			return !string.IsNullOrWhiteSpace(packageId)
				&& packageId.StartsWith("json_generated_", StringComparison.Ordinal);
		}

		private static string GetItemTemplateId(JObject rawItem)
		{
			foreach (string propertyName in new[] { "id_nb", "Id_nb", "id", "Id" })
			{
				JToken token = rawItem.GetValue(propertyName, StringComparison.OrdinalIgnoreCase);
				string value = token?.Type == JTokenType.Null ? null : token?.ToString();
				if (!string.IsNullOrWhiteSpace(value))
				{
					return value.Trim();
				}
			}

			return null;
		}

		private static DbItemTemplate BuildItemTemplate(JObject rawItem, string itemId, string packageId)
		{
			DbItemTemplate item = new()
			{
				AllowUpdate = true,
				Id_nb = itemId,
				PackageID = packageId
			};

			foreach (JProperty property in rawItem.Properties())
			{
				string propertyName = NormalizeItemTemplatePropertyName(property.Name);
				if (string.Equals(propertyName, nameof(DbItemTemplate.Id_nb), StringComparison.OrdinalIgnoreCase)
					|| string.Equals(propertyName, nameof(DbItemTemplate.PackageID), StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				PropertyInfo targetProperty = typeof(DbItemTemplate).GetProperty(
					propertyName,
					BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
				if (targetProperty == null || !targetProperty.CanWrite)
				{
					throw new InvalidOperationException($"itemsToCreate item '{itemId}' contains unsupported DbItemTemplate property '{property.Name}'.");
				}

				object value = ConvertItemTemplateValue(property.Value, targetProperty.PropertyType, itemId, property.Name);
				targetProperty.SetValue(item, value);
			}

			item.AllowUpdate = false;
			return item;
		}

		private static string NormalizeItemTemplatePropertyName(string propertyName)
		{
			string normalized = propertyName?.Trim();
			if (string.IsNullOrWhiteSpace(normalized))
			{
				return normalized;
			}

			switch (normalized.Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant())
			{
				case "id":
				case "idnb":
					return nameof(DbItemTemplate.Id_nb);
				case "objecttype":
					return nameof(DbItemTemplate.Object_Type);
				case "itemtype":
					return nameof(DbItemTemplate.Item_Type);
				default:
					return normalized;
			}
		}

		private static object ConvertItemTemplateValue(JToken token, Type targetType, string itemId, string propertyName)
		{
			Type nullableType = Nullable.GetUnderlyingType(targetType);
			Type effectiveType = nullableType ?? targetType;

			if (token == null || token.Type == JTokenType.Null)
			{
				if (nullableType != null || !effectiveType.IsValueType)
				{
					return null;
				}

				throw new InvalidOperationException($"itemsToCreate item '{itemId}' property '{propertyName}' cannot be null.");
			}

			try
			{
				if (effectiveType == typeof(string))
				{
					return token.ToString();
				}

				if (effectiveType == typeof(bool))
				{
					return token.Value<bool>();
				}

				if (effectiveType.IsEnum)
				{
					return Enum.Parse(effectiveType, token.ToString(), true);
				}

				return Convert.ChangeType(((JValue)token).Value, effectiveType, CultureInfo.InvariantCulture);
			}
			catch (Exception ex) when (ex is InvalidCastException || ex is FormatException || ex is OverflowException || ex is ArgumentException)
			{
				throw new InvalidOperationException($"itemsToCreate item '{itemId}' property '{propertyName}' could not be converted to {effectiveType.Name}.", ex);
			}
		}

		private static DBRewardQuestStep BuildQuestStep(int questId, JsonQuestStepFile rawStep)
		{
			int stepId = checked(questId * StepIdMultiplier + Math.Max(1, rawStep.Order));
			int targetCount = Math.Max(1, rawStep.TargetCount);
			JsonQuestCustomStepDefinition customStepDefinition = BuildCustomStepDefinition(stepId, rawStep);
			List<StepTriggerDefinition> triggerDefinitions = customStepDefinition != null
				? BuildCustomStepTriggerDefinitions(stepId, rawStep, customStepDefinition)
				: BuildStepTriggerDefinitions(stepId, rawStep);
			string primaryTarget = triggerDefinitions
				.Select(definition => definition.Trigger?.Target)
				.FirstOrDefault(target => !string.IsNullOrWhiteSpace(target)) ?? string.Empty;
			DQRQuestGoal.GoalType goalType = customStepDefinition?.GoalType ?? InferGoalType(triggerDefinitions);

			DBRewardQuestStep step = new DBRewardQuestStep
			{
				ID = stepId,
				QuestID = questId,
				Index = Math.Max(1, rawStep.Order),
				Description = string.IsNullOrWhiteSpace(rawStep.Description) ? "Complete this step." : rawStep.Description.Trim(),
				StepType = (byte)goalType,
				RepeatNo = (ushort)targetCount,
				TargetName = primaryTarget,
				// Named kills and captures are qualified by region, other step types only use regionId to scope their mob lookup.
				TargetRegionID = goalType is DQRQuestGoal.GoalType.KillNamed or DQRQuestGoal.GoalType.CaptureScoutCamp or DQRQuestGoal.GoalType.CaptureKeep
					? (ushort)Math.Clamp(rawStep.RegionId, 0, ushort.MaxValue)
					: (ushort)0,
				AllowAdd = true,
			};

			step.TriggersJson = PlayerRewardQuestProgress.SerializeStepTriggers(
				step.ID,
				triggerDefinitions.Select(definition => (definition.Trigger, (IEnumerable<DBTriggerResult>)definition.Results)).ToArray());

			return step;
		}

		private static JsonQuestCustomStepDefinition BuildCustomStepDefinition(int stepId, JsonQuestStepFile rawStep)
		{
			string customStepName = GetCustomStepName(rawStep?.Type);
			if (string.IsNullOrWhiteSpace(customStepName))
			{
				return null;
			}

			if (!CustomStepRegistry.Value.TryGetValue(customStepName, out IJsonQuestCustomStep customStep))
			{
				throw new InvalidOperationException($"Unsupported custom quest step type '{rawStep.Type}'. No backend handler was registered for '{customStepName}'.");
			}

			JsonQuestCustomStepContext context = new()
			{
				StepId = stepId,
				Name = customStepName,
				Type = rawStep.Type?.Trim(),
				Order = Math.Max(1, rawStep.Order),
				Description = NormalizeOptionalText(rawStep.Description),
				TargetCount = Math.Max(1, rawStep.TargetCount),
				RawStep = JObject.FromObject(rawStep),
			};

			JsonQuestCustomStepDefinition definition = customStep.Build(context);
			if (definition?.Triggers == null || definition.Triggers.Count == 0)
			{
				throw new InvalidOperationException($"Custom quest step '{rawStep.Type}' must return at least one trigger.");
			}

			return definition;
		}

		private static List<StepTriggerDefinition> BuildCustomStepTriggerDefinitions(int stepId, JsonQuestStepFile rawStep, JsonQuestCustomStepDefinition customStepDefinition)
		{
			string stepPlayerPredicate = BuildStepPrerequisitePlayerPredicate(rawStep);
			return customStepDefinition.Triggers.Select(triggerDefinition =>
			{
				if (string.IsNullOrWhiteSpace(triggerDefinition?.TriggerType))
				{
					throw new InvalidOperationException($"Custom quest step '{rawStep.Type}' produced a trigger without a type.");
				}

				return CreateTypedTrigger(
					stepId,
					triggerDefinition.TriggerType.Trim(),
					triggerDefinition.Target ?? string.Empty,
					NormalizeOptionalText(triggerDefinition.CustomActionPredicate),
					BuildCustomStepResults(rawStep, triggerDefinition),
					CombinePlayerPredicates(stepPlayerPredicate, NormalizeOptionalText(triggerDefinition.PlayerPredicate)),
					BuildTriggerMetadata(rawStep, triggerDefinition.Metadata));
			}).ToList();
		}

		private static List<DBTriggerResult> BuildCustomStepResults(JsonQuestStepFile rawStep, JsonQuestCustomTriggerDefinition customTriggerDefinition)
		{
			DBTriggerResult[] customResults = (customTriggerDefinition.Results ?? new List<JsonQuestCustomTriggerResultDefinition>())
				.Select(result => new DBTriggerResult
				{
					ObjectId = Guid.NewGuid().ToString(),
					Type = NormalizeTriggerResultType(result.Type),
					Data = NormalizeOptionalText(result.Data),
					Data2 = NormalizeOptionalText(result.Data2),
					AllowAdd = true,
				})
				.ToArray();

			return BuildTypedStepResults(rawStep, customResults);
		}

		private static string GetCustomStepName(string stepType)
		{
			if (string.IsNullOrWhiteSpace(stepType))
			{
				return null;
			}

			string normalizedType = stepType.Trim();
			if (!normalizedType.StartsWith("custom:", StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}

			string customStepName = normalizedType.Substring("custom:".Length).Trim();
			if (string.IsNullOrWhiteSpace(customStepName))
			{
				throw new InvalidOperationException($"Custom quest step type '{stepType}' must include a backend handler name after 'custom:'.");
			}

			return customStepName;
		}

		private static Dictionary<string, IJsonQuestCustomStep> CreateCustomStepRegistry()
		{
			Dictionary<string, IJsonQuestCustomStep> registry = new(StringComparer.OrdinalIgnoreCase);

			foreach (Type type in Assembly.GetExecutingAssembly().GetTypes())
			{
				if (type.IsAbstract || type.IsInterface || !typeof(IJsonQuestCustomStep).IsAssignableFrom(type))
				{
					continue;
				}

				JsonQuestCustomStepAttribute attribute = type.GetCustomAttribute<JsonQuestCustomStepAttribute>();
				if (attribute == null)
				{
					continue;
				}

				if (type.GetConstructor(Type.EmptyTypes) == null)
				{
					throw new InvalidOperationException($"Custom quest step '{type.FullName}' must declare a public parameterless constructor.");
				}

				IJsonQuestCustomStep instance = (IJsonQuestCustomStep)Activator.CreateInstance(type);
				if (!registry.TryAdd(attribute.Name, instance))
				{
					throw new InvalidOperationException($"Duplicate JSON custom quest step handler '{attribute.Name}' was registered.");
				}
			}

			return registry;
		}

		private static List<StepTriggerDefinition> BuildStepTriggerDefinitions(int stepId, JsonQuestStepFile rawStep)
		{
			if (!string.IsNullOrWhiteSpace(rawStep.Type))
			{
				return BuildTypedStepTriggerDefinitions(stepId, rawStep);
			}

			if (rawStep.Triggers != null && rawStep.Triggers.Count > 0)
			{
				return rawStep.Triggers.Select(trigger => BuildTriggerDefinition(stepId, rawStep, trigger)).ToList();
			}

			return BuildTypedStepTriggerDefinitions(stepId, rawStep);
		}

		private static StepTriggerDefinition BuildTriggerDefinition(int stepId, JsonQuestStepFile rawStep, JsonQuestTriggerFile rawTrigger)
		{
			if (rawTrigger == null)
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' contains an empty trigger definition.");
			}

			string triggerType = rawTrigger.Type?.Trim();
			if (string.IsNullOrWhiteSpace(triggerType))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' has a trigger without a type.");
			}

			if (rawTrigger.Results == null || rawTrigger.Results.Count == 0)
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' trigger '{triggerType}' must define at least one result.");
			}

			DBTrigger trigger = new DBTrigger
			{
				ObjectId = string.IsNullOrWhiteSpace(rawTrigger.TriggerId) ? Guid.NewGuid().ToString() : rawTrigger.TriggerId.Trim(),
				OwnerType = "quest_step",
				OwnerID = stepId.ToString(),
				Type = triggerType,
				Target = rawTrigger.Target?.Trim() ?? string.Empty,
				PlayerPredicate = CombinePlayerPredicates(
					NormalizeOptionalText(rawTrigger.PlayerPredicate),
					BuildStepPrerequisitePlayerPredicate(rawStep)),
				CustomActionPredicate = NormalizeOptionalText(rawTrigger.CustomActionPredicate),
				Metadata = BuildTriggerMetadata(rawStep, rawTrigger.Metadata),
				Chance = Math.Max(0, rawTrigger.Chance),
				AllowAdd = true,
			};

			List<DBTriggerResult> results = rawTrigger.Results.Select(result => BuildTriggerResult(trigger.ObjectId, rawStep, triggerType, result)).ToList();

			return new StepTriggerDefinition
			{
				Trigger = trigger,
				Results = results,
			};
		}

		private static DBTriggerResult BuildTriggerResult(string triggerId, JsonQuestStepFile rawStep, string triggerType, JsonQuestTriggerResultFile rawResult)
		{
			if (rawResult == null)
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' trigger '{triggerType}' contains an empty result definition.");
			}

			if (string.Equals(rawResult.Type?.Trim(), "give_quest_if_qualified", StringComparison.OrdinalIgnoreCase))
			{
				string questId = NormalizeOptionalText(rawResult.Data);
				if (string.IsNullOrWhiteSpace(questId))
				{
					throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' trigger '{triggerType}' give_quest_if_qualified result must define data as the quest id.");
				}

				return new DBTriggerResult
				{
					ObjectId = string.IsNullOrWhiteSpace(rawResult.ResultId) ? Guid.NewGuid().ToString() : rawResult.ResultId.Trim(),
					TriggerID = triggerId,
					Type = ETriggerResult.CustomClass.GetStringValue(),
					Data = "DOL.GS.TriggerResultHandler_GiveQuestIfQualified",
					Data2 = questId,
					AllowAdd = true,
				};
			}

			string resultType = NormalizeTriggerResultType(rawResult.Type);
			if (string.IsNullOrWhiteSpace(resultType))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' trigger '{triggerType}' has a result without a type.");
			}

			return new DBTriggerResult
			{
				ObjectId = string.IsNullOrWhiteSpace(rawResult.ResultId) ? Guid.NewGuid().ToString() : rawResult.ResultId.Trim(),
				TriggerID = triggerId,
				Type = resultType,
				Data = NormalizeOptionalText(rawResult.Data),
				Data2 = NormalizeOptionalText(rawResult.Data2),
				AllowAdd = true,
			};
		}

		private static List<StepTriggerDefinition> BuildTypedStepTriggerDefinitions(int stepId, JsonQuestStepFile rawStep)
		{
			string stepPlayerPredicate = BuildStepPrerequisitePlayerPredicate(rawStep);
			string stepMetadata = BuildTriggerMetadata(rawStep);
			string normalizedType = rawStep.Type?.Trim().ToLowerInvariant();
			if (string.IsNullOrWhiteSpace(normalizedType))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define triggers.");
			}

			ValidateTypedStepRealmRules(rawStep, normalizedType);

			switch (normalizedType)
			{
				case "kill_enemies":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.KillMob.GetStringValue(),
							GetKillEnemyTarget(rawStep),
							BuildKillEnemyPredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "kill_named_enemies":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.KillMob.GetStringValue(),
							string.Empty,
							null,
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							BuildNamedKillMetadata(rawStep, stepMetadata))
					};

				case "capture_scout_camps":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.CaptureScoutCamp.GetStringValue(),
							NormalizeOptionalText(rawStep.AreaName) ?? string.Empty,
							BuildScoutCampCapturePredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							BuildCaptureMetadata(rawStep, stepMetadata))
					};

				case "capture_keeps":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.CaptureKeep.GetStringValue(),
							NormalizeOptionalText(rawStep.AreaName) ?? string.Empty,
							BuildKeepCapturePredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							BuildCaptureMetadata(rawStep, stepMetadata))
					};

				case "talk_to_npc":
				case "return_to_npc":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.InteractWithNPC.GetStringValue(),
							GetNpcTargetLabel(rawStep),
							BuildNpcPredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "whisper_to_npc":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.WhisperToNPC.GetStringValue(),
							GetNpcTargetLabel(rawStep),
							BuildNpcWhisperPredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "dialog_choice_to_npc":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.InteractWithNPC.GetStringValue(),
							GetNpcTargetLabel(rawStep),
							BuildNpcPredicate(rawStep),
							new[]
							{
								CreateNpcSayResult(RequirePrompt(rawStep)),
							},
							stepPlayerPredicate,
							stepMetadata),
						CreateTypedTrigger(
							stepId,
							EPlayerAction.WhisperToNPC.GetStringValue(),
							GetNpcTargetLabel(rawStep),
							BuildNpcWhisperPredicate(rawStep),
							BuildDialogChoiceCompletionResults(rawStep),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "receive_item_from_npc":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.InteractWithNPC.GetStringValue(),
							GetNpcTargetLabel(rawStep),
							BuildNpcPredicate(rawStep),
							BuildTypedStepResults(
								rawStep,
								new DBTriggerResult
								{
									ObjectId = Guid.NewGuid().ToString(),
									Type = ETriggerResult.GiveItem.GetStringValue(),
									Data = RequireItemId(rawStep),
									AllowAdd = true,
								},
								CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "recover_item_from_enemy":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.KillMob.GetStringValue(),
							GetKillEnemyTarget(rawStep),
							BuildKillEnemyPredicate(rawStep),
							BuildTypedStepResults(
								rawStep,
								new DBTriggerResult
								{
									ObjectId = Guid.NewGuid().ToString(),
									Type = ETriggerResult.GiveItem.GetStringValue(),
									Data = RequireItemId(rawStep),
									AllowAdd = true,
								},
								CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "give_item_to_npc":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.GiveItemToNPC.GetStringValue(),
							GetNpcTargetLabel(rawStep),
							$"args => {BuildNpcPredicateBody(rawStep)} && args.Item.Id_nb == \"{EscapePredicateString(RequireItemId(rawStep))}\"",
							BuildTypedStepResults(
								rawStep,
								CreateAdvanceQuestStepResult(),
								new DBTriggerResult
								{
									ObjectId = Guid.NewGuid().ToString(),
									Type = ETriggerResult.DestroyItem.GetStringValue(),
									Data = RequireItemId(rawStep),
									AllowAdd = true,
								}),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "use_item":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.UseItem.GetStringValue(),
							RequireItemId(rawStep),
							$"args => args.Item.Id_nb == \"{EscapePredicateString(RequireItemId(rawStep))}\"",
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "use_command":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.UseCommand.GetStringValue(),
							RequireCommand(rawStep),
							BuildUseCommandPredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "buy_item_from_merchant":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.BuyItemFromMerchant.GetStringValue(),
							RequireItemId(rawStep),
							BuildBuyItemPredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "choose_primary_craft":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.CraftItem.GetStringValue(),
							string.IsNullOrWhiteSpace(rawStep.CraftSkill) ? "primary_craft" : rawStep.CraftSkill.Trim(),
							BuildChoosePrimaryCraftPredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "enhance_item":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.EnhanceItem.GetStringValue(),
							string.IsNullOrWhiteSpace(rawStep.ItemId) ? "enhance_item" : rawStep.ItemId.Trim(),
							BuildEnhanceItemPredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "configure_backup_style":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.ConfigureBackupStyle.GetStringValue(),
							"backup_style",
							null,
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "travel_to_region":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.ChangeRegion.GetStringValue(),
							RequireRegionId(rawStep).ToString(),
							$"args => args.RegionId == {RequireRegionId(rawStep)}",
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "travel_to_zone":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.ChangeZone.GetStringValue(),
							GetZoneTargetLabel(rawStep),
							BuildZonePredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				case "travel_to_area":
					return new List<StepTriggerDefinition>
					{
						CreateTypedTrigger(
							stepId,
							EPlayerAction.EnterNPCArea.GetStringValue(),
							GetAreaTargetLabel(rawStep),
							BuildAreaPredicate(rawStep),
							BuildTypedStepResults(rawStep, CreateAdvanceQuestStepResult()),
							stepPlayerPredicate,
							stepMetadata)
					};

				default:
					throw new InvalidOperationException($"Unsupported quest step type '{rawStep.Type}'.");
			}
		}

		private static void ValidateTypedStepRealmRules(JsonQuestStepFile rawStep, string normalizedType)
		{
			switch (normalizedType)
			{
				case "talk_to_npc":
				case "return_to_npc":
				case "whisper_to_npc":
				case "dialog_choice_to_npc":
				case "receive_item_from_npc":
				case "give_item_to_npc":
					ValidateFriendlyNpcTarget(rawStep);
					return;

				case "kill_enemies":
				case "recover_item_from_enemy":
					ValidateHostileMobTarget(rawStep);
					return;
			}
		}

		private static void ValidateFriendlyNpcTarget(JsonQuestStepFile rawStep)
		{
			if (!string.IsNullOrWhiteSpace(rawStep.NpcId))
			{
				DbMob npc = GameServer.Database.FindObjectByKey<DbMob>(rawStep.NpcId.Trim());
				if (npc == null)
				{
					throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' references npcId '{rawStep.NpcId}' but no matching mob was found.");
				}

				if (npc.Realm <= 0)
				{
					throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' targets '{npc.Name}' as an interactable NPC, but that mob has Realm {npc.Realm} and is treated as a monster.");
				}

				return;
			}

			if (string.IsNullOrWhiteSpace(rawStep.NpcName))
			{
				return;
			}

			var filter = DB.Column("Name").IsEqualTo(rawStep.NpcName.Trim());
			if (rawStep.RegionId > 0)
			{
				filter = filter.And(DB.Column("Region").IsEqualTo(rawStep.RegionId));
			}

			IList<DbMob> matchingMobs = DOLDB<DbMob>.SelectObjects(filter);
			if (matchingMobs == null || matchingMobs.Count == 0)
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' targets NPC '{rawStep.NpcName}' but no matching mob was found in the expected DB scope.");
			}

			if (!matchingMobs.Any(mob => mob.Realm > 0))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' targets '{rawStep.NpcName}' as an interactable NPC, but every matching mob has Realm 0 and is treated as a monster.");
			}
		}

		private static void ValidateHostileMobTarget(JsonQuestStepFile rawStep)
		{
			if (string.IsNullOrWhiteSpace(rawStep.MobName) && string.IsNullOrWhiteSpace(rawStep.NpcId))
			{
				return;
			}

			if (!string.IsNullOrWhiteSpace(rawStep.NpcId))
			{
				DbMob mob = GameServer.Database.FindObjectByKey<DbMob>(rawStep.NpcId.Trim());
				if (mob == null)
				{
					throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' references mob id '{rawStep.NpcId}' but no matching mob was found.");
				}

				if (mob.Realm != 0)
				{
					throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' targets '{mob.Name}' as a kill target, but that mob has Realm {mob.Realm} and is treated as an NPC.");
				}

				return;
			}

			var filter = DB.Column("Name").IsEqualTo(rawStep.MobName.Trim());
			if (rawStep.RegionId > 0)
			{
				filter = filter.And(DB.Column("Region").IsEqualTo(rawStep.RegionId));
			}

			IList<DbMob> matchingMobs = DOLDB<DbMob>.SelectObjects(filter);
			if (matchingMobs == null || matchingMobs.Count == 0)
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' targets monster '{rawStep.MobName}' but no matching mob was found in the expected DB scope.");
			}

			if (!matchingMobs.Any(mob => mob.Realm == 0))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' targets '{rawStep.MobName}' as a kill target, but every matching mob has Realm greater than 0 and is treated as an NPC.");
			}
		}

		private static List<DBTriggerResult> BuildTypedStepResults(JsonQuestStepFile rawStep, params DBTriggerResult[] defaultResults)
		{
			List<DBTriggerResult> results = new();
			if (rawStep.TriggerResults != null && rawStep.TriggerResults.Count > 0)
			{
				results.AddRange(rawStep.TriggerResults.Select(result => BuildTriggerResult(null, rawStep, rawStep.Type, result)));
			}

			if (ShouldAddDefaultAreaTravelMessage(rawStep, results))
			{
				results.Insert(0, CreateDefaultAreaTravelMessageResult(rawStep));
			}

			if (defaultResults != null && defaultResults.Length > 0)
			{
				results.AddRange(defaultResults);
			}

			return results;
		}

		private static List<DBTriggerResult> BuildDialogChoiceCompletionResults(JsonQuestStepFile rawStep)
		{
			List<DBTriggerResult> results = new()
			{
				CreateNpcSayResult(RequireResponse(rawStep)),
			};

			if (rawStep.TriggerResults != null && rawStep.TriggerResults.Count > 0)
			{
				results.AddRange(rawStep.TriggerResults.Select(result => BuildTriggerResult(null, rawStep, rawStep.Type, result)));
			}

			results.Add(CreateAdvanceQuestStepResult());
			return results;
		}

		private static DBTriggerResult CreateNpcSayResult(string message)
		{
			return new DBTriggerResult
			{
				ObjectId = Guid.NewGuid().ToString(),
				Type = ETriggerResult.NPCSay.GetStringValue(),
				Data = message,
				AllowAdd = true,
			};
		}

		private static bool ShouldAddDefaultAreaTravelMessage(JsonQuestStepFile rawStep, List<DBTriggerResult> existingResults)
		{
			if (!string.Equals(rawStep?.Type?.Trim(), "travel_to_area", StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}

			return !existingResults.Any(result => string.Equals(result.Type, ETriggerResult.SendMessage.GetStringValue(), StringComparison.OrdinalIgnoreCase));
		}

		private static DBTriggerResult CreateDefaultAreaTravelMessageResult(JsonQuestStepFile rawStep)
		{
			string areaName = GetAreaTargetLabel(rawStep);
			string message = $"You reach {areaName}. Study what this place is telling you before you move on.";

			return new DBTriggerResult
			{
				ObjectId = Guid.NewGuid().ToString(),
				Type = ETriggerResult.SendMessage.GetStringValue(),
				Data = "CT_Important",
				Data2 = message,
				AllowAdd = true,
			};
		}

		private static StepTriggerDefinition CreateTypedTrigger(int stepId, string triggerType, string targetValue, string customActionPredicate, IEnumerable<DBTriggerResult> results, string playerPredicate = null, string metadata = null)
		{
			string resolvedTarget = ResolveTypedTarget(targetValue);

			DBTrigger trigger = new DBTrigger
			{
				ObjectId = Guid.NewGuid().ToString(),
				OwnerType = "quest_step",
				OwnerID = stepId.ToString(),
				Type = triggerType,
				Target = resolvedTarget,
				PlayerPredicate = NormalizeOptionalText(playerPredicate),
				CustomActionPredicate = customActionPredicate,
				Metadata = NormalizeOptionalText(metadata),
				AllowAdd = true,
			};

			List<DBTriggerResult> normalizedResults = (results ?? Enumerable.Empty<DBTriggerResult>())
				.Select(result => new DBTriggerResult
				{
					ObjectId = string.IsNullOrWhiteSpace(result.ObjectId) ? Guid.NewGuid().ToString() : result.ObjectId,
					TriggerID = trigger.ObjectId,
					Type = result.Type,
					Data = result.Data,
					Data2 = result.Data2,
					AllowAdd = true,
				})
				.ToList();

			return new StepTriggerDefinition
			{
				Trigger = trigger,
				Results = normalizedResults,
			};
		}

		private static DBTriggerResult CreateAdvanceQuestStepResult()
		{
			return new DBTriggerResult
			{
				ObjectId = Guid.NewGuid().ToString(),
				Type = ETriggerResult.AdvanceQuestStep.GetStringValue(),
				AllowAdd = true,
			};
		}

		private static string BuildStepPrerequisitePlayerPredicate(JsonQuestStepFile rawStep)
		{
			if (rawStep?.Prerequisite == null)
			{
				return null;
			}

			string normalizedType = rawStep.Prerequisite.Type?.Trim().Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();
			switch (normalizedType)
			{
				case "benearmonsters":
					return BuildBeNearMonstersPrerequisite(rawStep);
				case "beinarea":
					return BuildBeInAreaPrerequisite(rawStep);
				case "beinzone":
					return BuildBeInZonePrerequisite(rawStep);
				default:
					throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' has unsupported prerequisite type '{rawStep.Prerequisite.Type}'.");
			}
		}

		private static string BuildBeNearMonstersPrerequisite(JsonQuestStepFile rawStep)
		{
			JsonQuestStepPrerequisiteFile prerequisite = rawStep.Prerequisite;
			if (string.IsNullOrWhiteSpace(prerequisite.Monster))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' prerequisite 'BeNearMonsters' must define monster.");
			}

			if (prerequisite.MinCount <= 0)
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' prerequisite 'BeNearMonsters' must define minCount greater than 0.");
			}

			int radius = prerequisite.Radius > 0 ? prerequisite.Radius : 5000;
			string monsterName = EscapePredicateString(prerequisite.Monster.Trim());

			return
				$@"player => {{
					int count = 0;
					foreach (GameNPC npc in player.GetNPCsInRadius({radius}))
					{{
						if (npc == null || !npc.IsAlive)
						{{
							continue;
						}}

						if (!string.Equals(npc.Name, ""{monsterName}"", StringComparison.OrdinalIgnoreCase))
						{{
							continue;
						}}

						if (!GameServer.ServerRules.IsAllowedToAttack(player, npc, true))
						{{
							continue;
						}}

						if (npc is GameTrainingDummy || npc is GameGuard || npc is GameKeepGuard)
						{{
							continue;
						}}

						count++;
						if (count >= {prerequisite.MinCount})
						{{
							return true;
						}}
					}}

					return false;
				}}";
		}

		private static string BuildBeInAreaPrerequisite(JsonQuestStepFile rawStep)
		{
			JsonQuestStepPrerequisiteFile prerequisite = rawStep.Prerequisite;
			if (string.IsNullOrWhiteSpace(prerequisite.AreaName))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' prerequisite 'BeInArea' must define areaName.");
			}

			int radius = prerequisite.Radius > 0 ? prerequisite.Radius : 5000;
			string areaName = EscapePredicateString(prerequisite.AreaName.Trim());
			string regionClause = rawStep.RegionId > 0
				? $@"if (area.CurrentRegionID != {rawStep.RegionId})
						{{
							continue;
						}}"
				: string.Empty;

			return
				$@"player => {{
					foreach (GameNPC npc in player.GetNPCsInRadius({radius}))
					{{
						if (npc is not NPCArea area)
						{{
							continue;
						}}

						if (!string.Equals(area.Name, ""{areaName}"", StringComparison.OrdinalIgnoreCase))
						{{
							continue;
						}}

						{regionClause}

						return true;
					}}

					return false;
				}}";
		}

		private static string BuildBeInZonePrerequisite(JsonQuestStepFile rawStep)
		{
			if (TryGetZoneId(rawStep, out ushort zoneId))
			{
				return $@"player => player.CurrentZone != null && player.CurrentZone.ID == {zoneId}";
			}

			if (string.IsNullOrWhiteSpace(rawStep.ZoneName))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' prerequisite 'BeInZone' must define zoneId or zoneName on the step.");
			}

			string zoneName = EscapePredicateString(rawStep.ZoneName.Trim());
			return $@"player => player.CurrentZone != null && string.Equals(player.CurrentZone.Description, ""{zoneName}"", StringComparison.OrdinalIgnoreCase)";
		}

		private static string CombinePlayerPredicates(string left, string right)
		{
			if (string.IsNullOrWhiteSpace(left))
			{
				return NormalizeOptionalText(right);
			}

			if (string.IsNullOrWhiteSpace(right))
			{
				return NormalizeOptionalText(left);
			}

			return $"player => ({left})(player) && ({right})(player)";
		}

		private static string BuildTriggerMetadata(JsonQuestStepFile rawStep, string existingMetadata = null)
		{
			string failMessage = NormalizeOptionalText(rawStep?.Prerequisite?.FailMessage);
			if (string.IsNullOrWhiteSpace(failMessage))
			{
				return NormalizeOptionalText(existingMetadata);
			}

			JObject metadataObject = TryParseMetadataObject(existingMetadata) ?? new JObject();
			if (!string.IsNullOrWhiteSpace(existingMetadata) && !metadataObject.HasValues)
			{
				metadataObject["rawMetadata"] = existingMetadata.Trim();
			}

			metadataObject["prerequisiteFailMessage"] = failMessage;
			return metadataObject.ToString(Formatting.None);
		}

		private static string BuildNamedKillMetadata(JsonQuestStepFile rawStep, string existingMetadata)
		{
			JObject metadataObject = TryParseMetadataObject(existingMetadata) ?? new JObject();
			metadataObject[NamedKillGoalRule.NamedMetadataKey] = true;

			if (rawStep.MinLevel > 0)
			{
				metadataObject[NamedKillGoalRule.MinLevelMetadataKey] = rawStep.MinLevel;
			}

			if (rawStep.IsFrontier)
			{
				metadataObject[NamedKillGoalRule.FrontierMetadataKey] = true;
			}

			return metadataObject.ToString(Formatting.None);
		}

		private static string BuildCaptureMetadata(JsonQuestStepFile rawStep, string existingMetadata)
		{
			if (rawStep.MinLevel <= 0 && !rawStep.IsFrontier)
			{
				return NormalizeOptionalText(existingMetadata);
			}

			JObject metadataObject = TryParseMetadataObject(existingMetadata) ?? new JObject();

			// minLevel reads as the keep level on a capture step; scouting posts have no level.
			if (rawStep.MinLevel > 0)
			{
				metadataObject[CaptureGoalRule.MinKeepLevelMetadataKey] = rawStep.MinLevel;
			}

			if (rawStep.IsFrontier)
			{
				metadataObject[NamedKillGoalRule.FrontierMetadataKey] = true;
			}

			return metadataObject.ToString(Formatting.None);
		}

		private static JObject TryParseMetadataObject(string metadata)
		{
			if (string.IsNullOrWhiteSpace(metadata))
			{
				return null;
			}

			try
			{
				return JObject.Parse(metadata);
			}
			catch (JsonException)
			{
				return null;
			}
		}

		private static DQRQuestGoal.GoalType InferGoalType(IEnumerable<StepTriggerDefinition> triggerDefinitions)
		{
			List<StepTriggerDefinition> definitions = triggerDefinitions?.Where(definition => definition?.Trigger != null).ToList() ?? new List<StepTriggerDefinition>();
			if (definitions.Any(definition => definition.Results.Any(result => string.Equals(result.Type, ETriggerResult.FinishQuestAtNPC.GetStringValue(), StringComparison.OrdinalIgnoreCase))))
			{
				return DQRQuestGoal.GoalType.InteractFinish;
			}

			HashSet<string> triggerTypes = definitions
				.Select(definition => definition.Trigger.Type)
				.Where(type => !string.IsNullOrWhiteSpace(type))
				.ToHashSet(StringComparer.OrdinalIgnoreCase);

			if (triggerTypes.Contains(EPlayerAction.CaptureScoutCamp.GetStringValue()))
			{
				return DQRQuestGoal.GoalType.CaptureScoutCamp;
			}

			if (triggerTypes.Contains(EPlayerAction.CaptureKeep.GetStringValue()))
			{
				return DQRQuestGoal.GoalType.CaptureKeep;
			}

			if (triggerTypes.Contains(EPlayerAction.GiveItemToNPC.GetStringValue()))
			{
				return DQRQuestGoal.GoalType.InteractDeliver;
			}

			if (triggerTypes.Contains(EPlayerAction.WhisperToNPC.GetStringValue()))
			{
				return DQRQuestGoal.GoalType.InteractWhisper;
			}

			if (triggerTypes.Contains(EPlayerAction.InteractWithNPC.GetStringValue()))
			{
				return DQRQuestGoal.GoalType.Interact;
			}

			if (triggerTypes.Contains(EPlayerAction.KillMob.GetStringValue()))
			{
				bool killsNamed = definitions.Any(definition =>
					string.Equals(definition.Trigger.Type, EPlayerAction.KillMob.GetStringValue(), StringComparison.OrdinalIgnoreCase) &&
					TryParseMetadataObject(definition.Trigger.Metadata)?[NamedKillGoalRule.NamedMetadataKey]?.Value<bool>() == true);

				return killsNamed ? DQRQuestGoal.GoalType.KillNamed : DQRQuestGoal.GoalType.Kill;
			}

			if (triggerTypes.Contains(EPlayerAction.ChangeRegion.GetStringValue()) ||
				triggerTypes.Contains(EPlayerAction.ChangeZone.GetStringValue()) ||
				triggerTypes.Contains(EPlayerAction.EnterNPCArea.GetStringValue()))
			{
				return DQRQuestGoal.GoalType.Search;
			}

			return DQRQuestGoal.GoalType.Unknown;
		}

		private static string RequireNpcId(JsonQuestStepFile rawStep)
		{
			if (string.IsNullOrWhiteSpace(rawStep.NpcId))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define npcId.");
			}

			return rawStep.NpcId.Trim();
		}

		private static string RequireItemId(JsonQuestStepFile rawStep)
		{
			if (string.IsNullOrWhiteSpace(rawStep.ItemId))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define itemId.");
			}

			return rawStep.ItemId.Trim();
		}

		private static string RequirePhrase(JsonQuestStepFile rawStep)
		{
			if (string.IsNullOrWhiteSpace(rawStep.Phrase))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define phrase.");
			}

			return rawStep.Phrase.Trim();
		}

		private static string RequireCommand(JsonQuestStepFile rawStep)
		{
			if (string.IsNullOrWhiteSpace(rawStep.Command))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define command.");
			}

			return rawStep.Command.Trim();
		}

		private static string RequirePrompt(JsonQuestStepFile rawStep)
		{
			if (string.IsNullOrWhiteSpace(rawStep.Prompt))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define prompt.");
			}

			return rawStep.Prompt.Trim();
		}

		private static string RequireResponse(JsonQuestStepFile rawStep)
		{
			if (string.IsNullOrWhiteSpace(rawStep.Response))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define response.");
			}

			return rawStep.Response.Trim();
		}

		private static string GetKillEnemyTarget(JsonQuestStepFile rawStep)
		{
			return string.IsNullOrWhiteSpace(rawStep.MobName)
				? RequireNpcId(rawStep)
				: rawStep.MobName.Trim();
		}

		private static string BuildKillEnemyPredicate(JsonQuestStepFile rawStep)
		{
			string enemyName = EscapePredicateString(ResolveTypedTarget(GetKillEnemyTarget(rawStep)));
			return $"args => args.Target != null && args.Target.Realm == 0 && string.Equals(args.Target.Name, \"{enemyName}\", StringComparison.OrdinalIgnoreCase)";
		}

		private static string BuildUseCommandPredicate(JsonQuestStepFile rawStep)
		{
			string command = EscapePredicateString(RequireCommand(rawStep));
			return $@"args => {{
				string commandText = args.CommandText ?? string.Empty;
				string[] parts = commandText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
				string commandName = parts.Length > 0 ? parts[0] : string.Empty;
				return string.Equals(commandName, ""{command}"", StringComparison.OrdinalIgnoreCase);
			}}";
		}

		private static string BuildBuyItemPredicate(JsonQuestStepFile rawStep)
		{
			string itemId = EscapePredicateString(RequireItemId(rawStep));
			return $"args => args.Item != null && string.Equals(args.Item.Id_nb, \"{itemId}\", StringComparison.OrdinalIgnoreCase)";
		}

		private static string BuildChoosePrimaryCraftPredicate(JsonQuestStepFile rawStep)
		{
			if (string.IsNullOrWhiteSpace(rawStep.CraftSkill))
			{
				return @"args => args.Skill != eCraftingSkill.NoCrafting && args.Skill != eCraftingSkill.BasicCrafting";
			}

			if (!Enum.TryParse(rawStep.CraftSkill.Trim(), true, out eCraftingSkill craftSkill))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' has unsupported craftSkill '{rawStep.CraftSkill}'.");
			}

			return $"args => args.Skill == eCraftingSkill.{craftSkill}";
		}

		private static string BuildEnhanceItemPredicate(JsonQuestStepFile rawStep)
		{
			List<string> clauses = new();
			if (rawStep.RequireSelf.HasValue)
			{
				clauses.Add(rawStep.RequireSelf.Value
					? "args.IsSelfEnhancement"
					: "!args.IsSelfEnhancement");
			}

			if (!string.IsNullOrWhiteSpace(rawStep.CraftSkill))
			{
				if (!Enum.TryParse(rawStep.CraftSkill.Trim(), true, out eCraftingSkill craftSkill))
				{
					throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' has unsupported craftSkill '{rawStep.CraftSkill}'.");
				}

				clauses.Add($"args.CraftSkill == eCraftingSkill.{craftSkill}");
			}

			if (clauses.Count == 0)
			{
				return null;
			}

			return $"args => {string.Join(" && ", clauses)}";
		}

		private static string GetNpcTargetLabel(JsonQuestStepFile rawStep)
		{
			if (!string.IsNullOrWhiteSpace(rawStep.NpcId))
			{
				return rawStep.NpcId.Trim();
			}

			if (!string.IsNullOrWhiteSpace(rawStep.NpcName))
			{
				return rawStep.NpcName.Trim();
			}

			if (!string.IsNullOrWhiteSpace(rawStep.NpcAssignableClassType))
			{
				return rawStep.NpcAssignableClassType.Trim();
			}

			if (!string.IsNullOrWhiteSpace(rawStep.NpcClassType))
			{
				return rawStep.NpcClassType.Trim();
			}

			throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define npcId, npcName, npcClassType, or npcAssignableClassType.");
		}

		private static string BuildNpcPredicate(JsonQuestStepFile rawStep)
		{
			return $"args => {BuildNpcPredicateBody(rawStep)}";
		}

		private static string BuildNpcWhisperPredicate(JsonQuestStepFile rawStep)
		{
			return
				$"args => {BuildNpcPredicateBody(rawStep)} && string.Equals((args.Text ?? string.Empty).Trim(), \"{EscapePredicateString(RequirePhrase(rawStep))}\", StringComparison.OrdinalIgnoreCase)";
		}

		private static string BuildNpcPredicateBody(JsonQuestStepFile rawStep)
		{
			List<string> clauses = new();
			clauses.Add("args.Target != null");
			clauses.Add("args.Target.Realm > 0");

			if (!string.IsNullOrWhiteSpace(rawStep.NpcId))
			{
				clauses.Add($"args.Target.InternalID == \"{EscapePredicateString(rawStep.NpcId.Trim())}\"");
			}

			if (!string.IsNullOrWhiteSpace(rawStep.NpcName))
			{
				clauses.Add($"string.Equals(args.Target.Name, \"{EscapePredicateString(rawStep.NpcName.Trim())}\", StringComparison.OrdinalIgnoreCase)");
			}

			if (!string.IsNullOrWhiteSpace(rawStep.NpcClassType))
			{
				clauses.Add($"args.Target.GetType().FullName == \"{EscapePredicateString(rawStep.NpcClassType.Trim())}\"");
			}

			if (!string.IsNullOrWhiteSpace(rawStep.NpcAssignableClassType))
			{
				clauses.Add($"args.Target is {rawStep.NpcAssignableClassType.Trim()}");
			}

			if (rawStep.RegionId > 0)
			{
				clauses.Add($"args.Target.CurrentRegionID == {rawStep.RegionId}");
			}

			if (clauses.Count == 0)
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define an NPC target.");
			}

			return string.Join(" && ", clauses);
		}

		private static int RequireRegionId(JsonQuestStepFile rawStep)
		{
			if (rawStep.RegionId <= 0)
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define regionId.");
			}

			return rawStep.RegionId;
		}

		private static string GetZoneTargetLabel(JsonQuestStepFile rawStep)
		{
			if (TryGetZoneId(rawStep, out ushort zoneId))
			{
				return zoneId.ToString();
			}

			if (!string.IsNullOrWhiteSpace(rawStep.ZoneName))
			{
				return rawStep.ZoneName.Trim();
			}

			throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define zoneId or zoneName.");
		}

		private static string GetAreaTargetLabel(JsonQuestStepFile rawStep)
		{
			if (!string.IsNullOrWhiteSpace(rawStep.AreaName))
			{
				return rawStep.AreaName.Trim();
			}

			throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define areaName.");
		}

		private static string BuildZonePredicate(JsonQuestStepFile rawStep)
		{
			if (TryGetZoneId(rawStep, out ushort zoneId))
			{
				return $"args => args.NewZone != null && args.NewZone.ID == {zoneId}";
			}

			if (string.IsNullOrWhiteSpace(rawStep.ZoneName))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define zoneId or zoneName.");
			}

			return $"args => args.NewZone != null && string.Equals(args.NewZone.Description, \"{EscapePredicateString(rawStep.ZoneName.Trim())}\", StringComparison.OrdinalIgnoreCase)";
		}

		private static bool TryGetZoneId(JsonQuestStepFile rawStep, out ushort zoneId)
		{
			zoneId = 0;

			int? rawZoneId = rawStep?.ZoneId;

			if (!rawZoneId.HasValue || rawZoneId.Value < ushort.MinValue || rawZoneId.Value > ushort.MaxValue)
			{
				return false;
			}

			zoneId = (ushort)rawZoneId.Value;
			return true;
		}

		private static string BuildAreaPredicate(JsonQuestStepFile rawStep)
		{
			string areaName = EscapePredicateString(GetAreaTargetLabel(rawStep));
			List<string> clauses = new()
			{
				"args.Area != null",
				$"string.Equals(args.Area.Name, \"{areaName}\", StringComparison.OrdinalIgnoreCase)",
				"(args.Area is ExploratonAreaControllerNPC || args.Area is ExplorationAreaControllerNPC)"
			};

			if (rawStep.RegionId > 0)
			{
				clauses.Add($"args.Area.CurrentRegionID == {rawStep.RegionId}");
			}

			return $"args => {string.Join(" && ", clauses)}";
		}

		/// <summary>
		/// Optional name filter for a scout camp capture step. Written as a Target.Name comparison so
		/// it takes the static predicate path instead of being compiled at runtime.
		/// </summary>
		private static string BuildScoutCampCapturePredicate(JsonQuestStepFile rawStep)
		{
			string campName = NormalizeOptionalText(rawStep.AreaName);
			if (string.IsNullOrWhiteSpace(campName))
			{
				return null;
			}

			return $"args => args.Target.Name == \"{EscapePredicateString(campName.Trim())}\"";
		}

		/// <summary>
		/// Optional name filter for a keep capture step. Keeps are not GameObjects, so this one is
		/// compiled against the capture event args.
		/// </summary>
		private static string BuildKeepCapturePredicate(JsonQuestStepFile rawStep)
		{
			string keepName = NormalizeOptionalText(rawStep.AreaName);
			if (string.IsNullOrWhiteSpace(keepName))
			{
				return null;
			}

			return $"args => args.Keep != null && string.Equals(args.Keep.Name, \"{EscapePredicateString(keepName.Trim())}\", StringComparison.OrdinalIgnoreCase)";
		}

		private static string ResolveTypedTarget(string value)
		{
			if (string.IsNullOrWhiteSpace(value))
			{
				return string.Empty;
			}

			GameNPC targetNpc = WorldMgr.GetNPCByInternalID(value.Trim());
			return targetNpc?.Name ?? value.Trim();
		}

		private static Dictionary<string, object> BuildStartObject(JsonQuestFile rawQuest)
		{
			Dictionary<string, object> startObject = rawQuest.StartObject != null
				? new Dictionary<string, object>(rawQuest.StartObject, StringComparer.OrdinalIgnoreCase)
				: new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

			List<string> startNpcIds = NormalizeNpcIds(rawQuest.StartNpcIds);
			if (startNpcIds.Count > 0)
			{
				startObject["InternalID"] = string.Join(",", startNpcIds);
			}

			List<string> startNpcNames = NormalizeNpcIds(rawQuest.StartNpcNames);
			if (startNpcNames.Count == 1)
			{
				startObject["Name"] = startNpcNames[0];
			}

			return startObject
				.Where(pair => pair.Value != null && !string.IsNullOrWhiteSpace(pair.Value.ToString()))
				.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
		}

		private static QuestMetadata BuildMetadata(JsonQuestFile rawQuest)
		{
			JObject metadata = rawQuest.Metadata != null
				? new JObject(rawQuest.Metadata)
				: new JObject();

			if (rawQuest.Realm > 0)
			{
				metadata["Realm"] = rawQuest.Realm;
			}

			if (!string.IsNullOrWhiteSpace(rawQuest.Category))
			{
				metadata["Category"] = rawQuest.Category.Trim();
			}

			return metadata.HasValues ? metadata.ToObject<QuestMetadata>() : null;
		}

		private static string NormalizeOptionalText(string value)
		{
			return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
		}

		private static string NormalizeTriggerResultType(string value)
		{
			if (string.IsNullOrWhiteSpace(value))
			{
				return null;
			}

			string normalized = value.Trim();
			string alias = normalized.Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();
			switch (alias)
			{
				case "npcsay":
					return ETriggerResult.NPCSay.GetStringValue();
				case "sendmessage":
					return ETriggerResult.SendMessage.GetStringValue();
				case "advancequeststep":
					return ETriggerResult.AdvanceQuestStep.GetStringValue();
			}

			foreach (ETriggerResult result in Enum.GetValues(typeof(ETriggerResult)))
			{
				string stringValue = result.GetStringValue();
				if (string.Equals(stringValue, normalized, StringComparison.OrdinalIgnoreCase) ||
					string.Equals(result.ToString(), normalized, StringComparison.OrdinalIgnoreCase))
				{
					return stringValue;
				}
			}

			throw new InvalidOperationException($"Unsupported trigger result type '{value}'.");
		}

		private static bool TryReadQuestFile(string filePath, out JsonQuestFile rawQuest, out string error)
		{
			rawQuest = null;
			error = null;

			try
			{
				rawQuest = JsonConvert.DeserializeObject<JsonQuestFile>(File.ReadAllText(filePath));
				if (rawQuest == null)
				{
					error = "File does not contain a quest definition.";
					return false;
				}

				if (string.IsNullOrWhiteSpace(rawQuest.Id))
				{
					error = "Quest is missing the required 'id' field.";
					return false;
				}

				if (string.IsNullOrWhiteSpace(rawQuest.Name))
				{
					error = "Quest is missing the required 'name' field.";
					return false;
				}

				if (rawQuest.Steps == null || rawQuest.Steps.Count == 0)
				{
					error = "Quest must contain at least one step.";
					return false;
				}

				if (rawQuest.Steps.Any(step => step == null))
				{
					error = "Quest contains an empty step definition.";
					return false;
				}

				return true;
			}
			catch (JsonException ex)
			{
				error = ex.Message;
				return false;
			}
			catch (Exception ex)
			{
				error = ex.Message;
				return false;
			}
		}

		private static int ResolveQuestId(
			string filePath,
			string sourceQuestId,
			int explicitQuestId,
			HashSet<int> occupiedQuestIds,
			IDictionary<string, ImportedQuestDefinition> batchLoadedByFilePath,
			LoaderSnapshot snapshot)
		{
			/*
			if (explicitQuestId > 0)
			{
				if (!IsUsableQuestId(explicitQuestId))
				{
			throw new InvalidOperationException($"JSON quest ID {explicitQuestId} is outside the client-supported reward quest range.");
				}

				if (occupiedQuestIds.Contains(explicitQuestId))
				{
					throw new InvalidOperationException($"JSON quest ID {explicitQuestId} is already occupied.");
				}

				return explicitQuestId;
			}
			*/
			int preferredId = GetPreferredQuestId(filePath, sourceQuestId, batchLoadedByFilePath, snapshot);
			if (IsUsableQuestId(preferredId) && !occupiedQuestIds.Contains(preferredId))
			{
				return preferredId;
			}

			int maxQuestId = GetMaxUsableQuestId();
			int startOffset = (int)(ComputeStableHash(sourceQuestId) % (uint)maxQuestId);

			for (int offset = 0; offset < maxQuestId; offset++)
			{
				int candidate = ((startOffset + offset) % maxQuestId) + 1;
				if (!occupiedQuestIds.Contains(candidate))
				{
					return candidate;
				}
			}

			throw new InvalidOperationException("No free JSON quest IDs remain in the client-supported reward quest range.");
		}

		private static int GetPreferredQuestId(
			string filePath,
			string sourceQuestId,
			IDictionary<string, ImportedQuestDefinition> batchLoadedByFilePath,
			LoaderSnapshot snapshot)
		{
			if (batchLoadedByFilePath.TryGetValue(filePath, out ImportedQuestDefinition batchMatch))
			{
				return batchMatch.Quest.ID;
			}

			if (snapshot.ByFilePath.TryGetValue(filePath, out ImportedQuestDefinition fileMatch))
			{
				return fileMatch.Quest.ID;
			}

			if (snapshot.BySourceQuestId.TryGetValue(sourceQuestId, out ImportedQuestDefinition sourceMatch))
			{
				return sourceMatch.Quest.ID;
			}

			return 0;
		}

		private static LoaderSnapshot CaptureSnapshot()
		{
			lock (SyncRoot)
			{
				return new LoaderSnapshot
				{
					ByFilePath = new Dictionary<string, ImportedQuestDefinition>(_loadedByFilePath, StringComparer.OrdinalIgnoreCase),
					BySourceQuestId = _loadedByFilePath.Values
						.GroupBy(quest => quest.SourceQuestId, StringComparer.OrdinalIgnoreCase)
						.ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase),
				};
			}
		}

		private static bool TryResolveQuestFilePath(string fileName, out string filePath, out string error)
		{
			filePath = null;
			error = null;

			if (string.IsNullOrWhiteSpace(fileName))
			{
				error = "Quest file name is required.";
				return false;
			}

			string normalizedName = fileName.Trim();
			if (!Path.HasExtension(normalizedName))
			{
				normalizedName += ".json";
			}

			string questDirectory = GetQuestDirectoryPath();
			string candidatePath = Path.IsPathRooted(normalizedName)
				? Path.GetFullPath(normalizedName)
				: Path.GetFullPath(Path.Combine(questDirectory, normalizedName));

			if (!candidatePath.StartsWith(questDirectory, StringComparison.OrdinalIgnoreCase))
			{
				error = "Quest file must be inside the quests folder.";
				return false;
			}

			if (!File.Exists(candidatePath))
			{
				error = $"Quest file '{normalizedName}' was not found under {questDirectory}.";
				return false;
			}

			filePath = candidatePath;
			return true;
		}

		private static string GetQuestDirectoryPath()
		{
			string rootDirectory = GameServer.Instance?.Configuration?.RootDirectory;
			if (string.IsNullOrWhiteSpace(rootDirectory))
			{
				rootDirectory = Directory.GetCurrentDirectory();
			}

			return Path.GetFullPath(Path.Combine(rootDirectory, "quests"));
		}

		private static int GetMaxUsableQuestId()
		{
			return ushort.MaxValue - PlayerRewardQuestProgress.REWARD_QUEST_CLIENT_OFFSET;
		}

		private static bool IsUsableQuestId(int questId)
		{
			return questId > 0 && questId <= GetMaxUsableQuestId();
		}

		private static List<string> NormalizeNpcIds(IEnumerable<string> npcIds)
		{
			return (npcIds ?? Enumerable.Empty<string>())
				.Where(id => !string.IsNullOrWhiteSpace(id))
				.Select(id => id.Trim())
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();
		}

		private static byte ToByte(int value, int fallback)
		{
			int normalized = value <= 0 ? fallback : value;
			if (normalized < byte.MinValue)
			{
				normalized = byte.MinValue;
			}
			else if (normalized > byte.MaxValue)
			{
				normalized = byte.MaxValue;
			}

			return (byte)normalized;
		}

		private static string EscapePredicateString(string value)
		{
			return string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\\", "\\\\").Replace("\"", "\\\"");
		}

		private static uint ComputeStableHash(string value)
		{
			const uint offsetBasis = 2166136261;
			const uint prime = 16777619;

			uint hash = offsetBasis;
			foreach (char character in value ?? string.Empty)
			{
				hash ^= character;
				hash *= prime;
			}

			return hash;
		}
	}
}
