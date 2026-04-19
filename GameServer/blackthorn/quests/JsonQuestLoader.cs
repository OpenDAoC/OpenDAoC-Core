using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using Newtonsoft.Json;

namespace Blackthorn.GS
{
	public static class JsonQuestLoader
	{
		private const int StepIdMultiplier = 100;

		private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		private static readonly object SyncRoot = new();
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

			[JsonProperty("moneyReward")]
			public long MoneyReward { get; set; }

			[JsonProperty("expReward")]
			public long ExpReward { get; set; }

			[JsonProperty("repeatable")]
			public bool Repeatable { get; set; }

			[JsonProperty("startNpcIds")]
			public List<string> StartNpcIds { get; set; } = new();

			[JsonProperty("finishNpcIds")]
			public List<string> FinishNpcIds { get; set; } = new();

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

			[JsonProperty("mobName")]
			public string MobName { get; set; }

			[JsonProperty("itemId")]
			public string ItemId { get; set; }

			[JsonProperty("triggers")]
			public List<JsonQuestTriggerFile> Triggers { get; set; } = new();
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

			int questId = ResolveQuestId(filePath, rawQuest.Id, occupiedQuestIds, batchLoadedByFilePath, snapshot);
			List<string> startNpcIds = NormalizeNpcIds(rawQuest.StartNpcIds);
			if (startNpcIds.Count == 0)
			{
				error = "Quest must define at least one startNpcIds entry.";
				return false;
			}

			List<string> finishNpcIds = NormalizeNpcIds(rawQuest.FinishNpcIds);
			if (finishNpcIds.Count == 0)
			{
				finishNpcIds = startNpcIds;
			}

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
				RecommendedLevel = ToByte((rawQuest.MinLevel + rawQuest.MaxLevel) / 2, rawQuest.MinLevel),
				RewardMoney = rawQuest.MoneyReward,
				RewardXP = rawQuest.ExpReward,
				StartObject = JsonConvert.SerializeObject(new Dictionary<string, object>
				{
					["InternalID"] = string.Join(",", startNpcIds),
				}),
				FinishInternalIDs = string.Join(",", finishNpcIds),
				EndTime = DateTime.UtcNow.AddYears(25),
				Category = "json",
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

		private static DBRewardQuestStep BuildQuestStep(int questId, JsonQuestStepFile rawStep)
		{
			int stepId = checked(questId * StepIdMultiplier + Math.Max(1, rawStep.Order));
			int targetCount = Math.Max(1, rawStep.TargetCount);
			List<StepTriggerDefinition> triggerDefinitions = BuildStepTriggerDefinitions(stepId, rawStep);
			string primaryTarget = triggerDefinitions
				.Select(definition => definition.Trigger?.Target)
				.FirstOrDefault(target => !string.IsNullOrWhiteSpace(target)) ?? string.Empty;
			DQRQuestGoal.GoalType goalType = InferGoalType(triggerDefinitions);

			DBRewardQuestStep step = new DBRewardQuestStep
			{
				ID = stepId,
				QuestID = questId,
				Index = Math.Max(1, rawStep.Order),
				Description = string.IsNullOrWhiteSpace(rawStep.Description) ? "Complete this step." : rawStep.Description.Trim(),
				StepType = (byte)goalType,
				RepeatNo = (ushort)targetCount,
				TargetName = primaryTarget,
				AllowAdd = true,
			};

			step.TriggersJson = DQRewardQ.SerializeStepTriggers(
				step.ID,
				triggerDefinitions.Select(definition => (definition.Trigger, (IEnumerable<DBTriggerResult>)definition.Results)).ToArray());

			return step;
		}

		private static List<StepTriggerDefinition> BuildStepTriggerDefinitions(int stepId, JsonQuestStepFile rawStep)
		{
			if (!string.IsNullOrWhiteSpace(rawStep.Type))
			{
				return BuildLegacyStepTriggerDefinitions(stepId, rawStep);
			}

			if (rawStep.Triggers != null && rawStep.Triggers.Count > 0)
			{
				return rawStep.Triggers.Select(trigger => BuildTriggerDefinition(stepId, rawStep, trigger)).ToList();
			}

			return BuildLegacyStepTriggerDefinitions(stepId, rawStep);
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
				PlayerPredicate = NormalizeOptionalText(rawTrigger.PlayerPredicate),
				CustomActionPredicate = NormalizeOptionalText(rawTrigger.CustomActionPredicate),
				Metadata = NormalizeOptionalText(rawTrigger.Metadata),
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

			string resultType = rawResult.Type?.Trim();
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

		private static List<StepTriggerDefinition> BuildLegacyStepTriggerDefinitions(int stepId, JsonQuestStepFile rawStep)
		{
			string normalizedType = rawStep.Type?.Trim().ToLowerInvariant();
			if (string.IsNullOrWhiteSpace(normalizedType))
			{
				throw new InvalidOperationException($"Quest step '{rawStep.StepId ?? rawStep.Order.ToString()}' must define triggers.");
			}

			switch (normalizedType)
			{
				case "kill_enemies":
					return new List<StepTriggerDefinition>
					{
						CreateLegacyTrigger(
							stepId,
							EPlayerAction.KillMob.GetStringValue(),
							GetKillEnemyTarget(rawStep),
								$"args => args.Target.Name == \"{EscapePredicateString(ResolveLegacyTarget(GetKillEnemyTarget(rawStep)))}\"",
							new[] { CreateAdvanceQuestStepResult() })
					};

				case "talk_to_npc":
				case "return_to_npc":
					return new List<StepTriggerDefinition>
					{
						CreateLegacyTrigger(
							stepId,
							EPlayerAction.InteractWithNPC.GetStringValue(),
							RequireNpcId(rawStep),
							$"args => args.Target.InternalID == \"{EscapePredicateString(RequireNpcId(rawStep))}\"",
							new[] { CreateAdvanceQuestStepResult() })
					};

				case "give_item_to_npc":
					return new List<StepTriggerDefinition>
					{
						CreateLegacyTrigger(
							stepId,
							EPlayerAction.GiveItemToNPC.GetStringValue(),
							RequireNpcId(rawStep),
							$"args => args.Target.InternalID == \"{EscapePredicateString(RequireNpcId(rawStep))}\" && args.Item.Id_nb == \"{EscapePredicateString(RequireItemId(rawStep))}\"",
							new[]
							{
								CreateAdvanceQuestStepResult(),
								new DBTriggerResult
								{
									ObjectId = Guid.NewGuid().ToString(),
									Type = ETriggerResult.DestroyItem.GetStringValue(),
									Data = RequireItemId(rawStep),
									AllowAdd = true,
								}
							})
					};

				case "use_item":
					return new List<StepTriggerDefinition>
					{
						CreateLegacyTrigger(
							stepId,
							EPlayerAction.UseItem.GetStringValue(),
							RequireItemId(rawStep),
							$"args => args.Item.Id_nb == \"{EscapePredicateString(RequireItemId(rawStep))}\"",
							new[] { CreateAdvanceQuestStepResult() })
					};

				default:
					throw new InvalidOperationException($"Unsupported quest step type '{rawStep.Type}'.");
			}
		}

		private static StepTriggerDefinition CreateLegacyTrigger(int stepId, string triggerType, string targetValue, string customActionPredicate, IEnumerable<DBTriggerResult> results)
		{
			string resolvedTarget = ResolveLegacyTarget(targetValue);

			DBTrigger trigger = new DBTrigger
			{
				ObjectId = Guid.NewGuid().ToString(),
				OwnerType = "quest_step",
				OwnerID = stepId.ToString(),
				Type = triggerType,
				Target = resolvedTarget,
				CustomActionPredicate = customActionPredicate,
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
				return DQRQuestGoal.GoalType.Kill;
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

		private static string GetKillEnemyTarget(JsonQuestStepFile rawStep)
		{
			return string.IsNullOrWhiteSpace(rawStep.MobName)
				? RequireNpcId(rawStep)
				: rawStep.MobName.Trim();
		}

		private static string ResolveLegacyTarget(string value)
		{
			if (string.IsNullOrWhiteSpace(value))
			{
				return string.Empty;
			}

			GameNPC targetNpc = WorldMgr.GetNPCByInternalID(value.Trim());
			return targetNpc?.Name ?? value.Trim();
		}

		private static string NormalizeOptionalText(string value)
		{
			return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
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
			HashSet<int> occupiedQuestIds,
			IDictionary<string, ImportedQuestDefinition> batchLoadedByFilePath,
			LoaderSnapshot snapshot)
		{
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
			return ushort.MaxValue - DQRewardQ.DQREWARDQ_CLIENTOFFSET;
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
