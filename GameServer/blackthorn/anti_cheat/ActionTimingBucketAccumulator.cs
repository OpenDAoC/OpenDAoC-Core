using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DOL.Database;

namespace DOL.GS.AntiCheat
{
    /// <summary>
    /// Owned by the persistence worker. Holds totals across five-second flushes, not raw samples.
    /// Pressure drains preserve evidence as additive partial rows instead of growing without bound.
    /// </summary>
    public sealed class ActionTimingBucketAccumulator
    {
        private readonly Dictionary<ActionBucketKey, ActionBucketTotals> actionGroups = new();
        private readonly Dictionary<PairBucketKey, PairBucketTotals> pairGroups = new();
        private readonly Dictionary<ChainBucketKey, ChainBucketTotals> chainGroups = new();
        private readonly int _maximumGroups;

        public ActionTimingBucketAccumulator(int maximumGroups = 50_000)
        {
            if (maximumGroups <= 0) throw new ArgumentOutOfRangeException(nameof(maximumGroups));
            _maximumGroups = maximumGroups;
        }

        public int Count => actionGroups.Count + pairGroups.Count + chainGroups.Count;

        public void Record(DateTime bucketStart, string accountName, string characterId,
            string characterName, ActionTimingFeature feature, bool countSample = true)
        {
            if (countSample)
            {
                var actionKey = new ActionBucketKey(
                    bucketStart,
                    accountName,
                    characterId,
                    characterName,
                    feature.Sample.SessionId ?? string.Empty,
                    feature.Sample.Action.ToString(),
                    feature.Sample.Action.Name ?? string.Empty);
                if (!actionGroups.TryGetValue(actionKey, out ActionBucketTotals actionTotals))
                {
                    actionTotals = new ActionBucketTotals();
                    actionGroups[actionKey] = actionTotals;
                }
                actionTotals.Attempts++;
                if (feature.Sample.Outcome == ActionTimingOutcome.Accepted)
                    actionTotals.Accepted++;
                else if (feature.Sample.Outcome == ActionTimingOutcome.Rejected)
                    actionTotals.Rejected++;
            }

            if (feature.Pair is { } pair && ActionTimingStoragePolicy.DifferentActions(pair.Initiator, pair.Follower))
            {
                var pairKey = new PairBucketKey(
                    bucketStart,
                    accountName,
                    characterId,
                    characterName,
                    feature.Sample.SessionId ?? string.Empty,
                    pair.Initiator.ToString(),
                    pair.Follower.ToString(),
                    pair.Initiator.Name ?? string.Empty,
                    pair.Follower.Name ?? string.Empty);
                if (!pairGroups.TryGetValue(pairKey, out PairBucketTotals pairTotals))
                {
                    pairTotals = new PairBucketTotals();
                    pairGroups[pairKey] = pairTotals;
                }
                pairTotals.Record(pair);
            }

            if (feature.CompletedChain is { } chain && ActionTimingStoragePolicy.HasDifferentActions(chain.Actions))
            {
                string actionChain = string.Join(" → ", Array.ConvertAll(chain.Actions, action => action.ToString()));
                var chainKey = new ChainBucketKey(
                    bucketStart,
                    accountName,
                    characterId,
                    characterName,
                    chain.SessionId,
                    actionChain);
                if (!chainGroups.TryGetValue(chainKey, out ChainBucketTotals chainTotals))
                {
                    chainTotals = new ChainBucketTotals(chain.Actions, chain.GapsMs.Length);
                    chainGroups[chainKey] = chainTotals;
                }
                chainTotals.Record(chain);
            }
        }

        public void Drain(DateTime before, bool force, int maxBatchSize,
            out List<DbActionTimingActionBucket> actions,
            out List<DbActionTimingPairBucket> pairs,
            out List<DbActionTimingChainBucket> chains)
        {
            if (maxBatchSize <= 0) throw new ArgumentOutOfRangeException(nameof(maxBatchSize));
            bool underPressure = Count >= _maximumGroups;
            actions = new List<DbActionTimingActionBucket>(Math.Min(maxBatchSize, actionGroups.Count));
            foreach ((ActionBucketKey key, ActionBucketTotals totals) in actionGroups)
            {
                if (actions.Count >= maxBatchSize) break;
                if (!force && !underPressure && key.BucketStart >= before) continue;
                actions.Add(new DbActionTimingActionBucket
                {
                    BucketStart = key.BucketStart,
                    AccountName = key.AccountName,
                    CharacterID = key.CharacterID,
                    CharacterName = key.CharacterName,
                    SessionID = key.SessionId,
                    ActionKey = key.ActionKey,
                    ActionName = key.ActionName,
                    AttemptCount = totals.Attempts,
                    AcceptedCount = totals.Accepted,
                    RejectedCount = totals.Rejected,
                    ModelVersion = ActionTimingPersistenceService.ModelVersion
                });
                actionGroups.Remove(key);
            }

            pairs = new List<DbActionTimingPairBucket>(Math.Min(maxBatchSize, pairGroups.Count));
            foreach ((PairBucketKey key, PairBucketTotals totals) in pairGroups)
            {
                if (pairs.Count >= maxBatchSize) break;
                if (!force && !underPressure && key.BucketStart >= before) continue;
                pairs.Add(new DbActionTimingPairBucket
                {
                    BucketStart = key.BucketStart,
                    AccountName = key.AccountName,
                    CharacterID = key.CharacterID,
                    CharacterName = key.CharacterName,
                    SessionID = key.SessionId,
                    PairHash = HashPair(key.InitiatorKey, key.FollowerKey),
                    InitiatorKey = key.InitiatorKey,
                    FollowerKey = key.FollowerKey,
                    InitiatorName = key.InitiatorName,
                    FollowerName = key.FollowerName,
                    PairCount = totals.Count,
                    AcceptedPairCount = totals.AcceptedCount,
                    GapSumMs = totals.GapSum,
                    GapSquareSum = totals.GapSquareSum,
                    MinimumGapMs = totals.MinimumGap,
                    MaximumGapMs = totals.MaximumGap,
                    Gap0To20Count = totals.Gap0To20,
                    Gap21To50Count = totals.Gap21To50,
                    Gap51To100Count = totals.Gap51To100,
                    Gap101To200Count = totals.Gap101To200,
                    Gap201To350Count = totals.Gap201To350,
                    ClientClockCount = totals.ClientClockCount,
                    ContinuousSequenceCount = totals.ContinuousSequenceCount,
                    ModelVersion = ActionTimingPersistenceService.ModelVersion
                });
                pairGroups.Remove(key);
            }

            chains = new List<DbActionTimingChainBucket>(Math.Min(maxBatchSize, chainGroups.Count));
            foreach ((ChainBucketKey key, ChainBucketTotals totals) in chainGroups)
            {
                if (chains.Count >= maxBatchSize) break;
                if (!force && !underPressure && key.BucketStart >= before) continue;
                chains.Add(new DbActionTimingChainBucket
                {
                    BucketStart = key.BucketStart,
                    AccountName = key.AccountName,
                    CharacterID = key.CharacterID,
                    CharacterName = key.CharacterName,
                    SessionID = key.SessionId,
                    ChainHash = HashValue(key.ActionChain),
                    ActionChain = key.ActionChain,
                    ActionNamesJson = JsonSerializer.Serialize(
                        Array.ConvertAll(totals.Actions, action => action.Name ?? string.Empty)),
                    ActionCount = totals.StepGapSums.Length + 1,
                    OccurrenceCount = totals.Count,
                    AcceptedCount = totals.AcceptedCount,
                    DurationSumMs = totals.DurationSum,
                    DurationSquareSum = totals.DurationSquareSum,
                    MinimumDurationMs = totals.MinimumDuration,
                    MaximumDurationMs = totals.MaximumDuration,
                    StepGapSumsJson = JsonSerializer.Serialize(totals.StepGapSums),
                    StepGapSquareSumsJson = JsonSerializer.Serialize(totals.StepGapSquareSums),
                    ModelVersion = ActionTimingPersistenceService.ModelVersion
                });
                chainGroups.Remove(key);
            }
        }

        private static string HashPair(string initiator, string follower)
            => HashValue($"{initiator}>{follower}");

        private static string HashValue(string value)
        {
            byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(value));
            return Convert.ToHexString(digest);
        }

        private sealed class ActionBucketTotals
        {
            public int Attempts;
            public int Accepted;
            public int Rejected;
        }

        private sealed class PairBucketTotals
        {
            public int Count;
            public int AcceptedCount;
            public long GapSum;
            public double GapSquareSum;
            public int MinimumGap = int.MaxValue;
            public int MaximumGap;
            public int Gap0To20;
            public int Gap21To50;
            public int Gap51To100;
            public int Gap101To200;
            public int Gap201To350;
            public int ClientClockCount;
            public int ContinuousSequenceCount;

            public void Record(ActionTimingPair pair)
            {
                Count++;
                if (pair.BothAccepted) AcceptedCount++;
                GapSum += pair.GapMs;
                GapSquareSum += (double)pair.GapMs * pair.GapMs;
                MinimumGap = Math.Min(MinimumGap, pair.GapMs);
                MaximumGap = Math.Max(MaximumGap, pair.GapMs);
                if (pair.GapMs <= 20) Gap0To20++;
                else if (pair.GapMs <= 50) Gap21To50++;
                else if (pair.GapMs <= 100) Gap51To100++;
                else if (pair.GapMs <= 200) Gap101To200++;
                else Gap201To350++;
                if (pair.UsedClientClock) ClientClockCount++;
                if (pair.SequenceContinuous) ContinuousSequenceCount++;
            }
        }

        private sealed class ChainBucketTotals
        {
            public int Count;
            public int AcceptedCount;
            public long DurationSum;
            public double DurationSquareSum;
            public int MinimumDuration = int.MaxValue;
            public int MaximumDuration;
            public long[] StepGapSums { get; }
            public double[] StepGapSquareSums { get; }
            public ActionTimingKey[] Actions { get; }

            public ChainBucketTotals(ActionTimingKey[] actions, int stepCount)
            {
                Actions = actions;
                StepGapSums = new long[stepCount];
                StepGapSquareSums = new double[stepCount];
            }

            public void Record(ActionTimingChain chain)
            {
                Count++;
                if (chain.AllAccepted) AcceptedCount++;
                int duration = chain.TotalDurationMs;
                DurationSum += duration;
                DurationSquareSum += (double)duration * duration;
                MinimumDuration = Math.Min(MinimumDuration, duration);
                MaximumDuration = Math.Max(MaximumDuration, duration);
                for (int i = 0; i < chain.GapsMs.Length; i++)
                {
                    int gap = chain.GapsMs[i];
                    StepGapSums[i] += gap;
                    StepGapSquareSums[i] += (double)gap * gap;
                }
            }
        }

        private readonly record struct ActionBucketKey(
            DateTime BucketStart,
            string AccountName,
            string CharacterID,
            string CharacterName,
            string SessionId,
            string ActionKey,
            string ActionName);
        private readonly record struct PairBucketKey(
            DateTime BucketStart,
            string AccountName,
            string CharacterID,
            string CharacterName,
            string SessionId,
            string InitiatorKey,
            string FollowerKey,
            string InitiatorName,
            string FollowerName);
        private readonly record struct ChainBucketKey(
            DateTime BucketStart,
            string AccountName,
            string CharacterID,
            string CharacterName,
            string SessionId,
            string ActionChain);

    }
}
