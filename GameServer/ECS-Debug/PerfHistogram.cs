using System;

namespace ECS.Debug
{
    /// <summary>
    /// Fixed-size log-scale histogram of millisecond timings. Every value is counted, however long the
    /// capture runs, and percentiles are accurate to about 4.5% (16 buckets per doubling from 1us to ~134s).
    /// </summary>
    public sealed class PerfHistogram
    {
        private const double MinValueMs = 0.001;
        private const int BucketsPerDoubling = 16;
        private const int Doublings = 27;
        private const int BucketCount = 1 + Doublings * BucketsPerDoubling;

        private readonly long[] _buckets = new long[BucketCount];

        public long Count { get; private set; }
        public double MaxMs { get; private set; }

        public void Record(double valueMs)
        {
            _buckets[GetBucketIndex(valueMs)]++;
            Count++;

            if (valueMs > MaxMs)
                MaxMs = valueMs;
        }

        public void Reset()
        {
            Array.Clear(_buckets);
            Count = 0;
            MaxMs = 0;
        }

        /// <param name="quantile">0..1, e.g. 0.99.</param>
        public double GetPercentile(double quantile)
        {
            if (Count == 0)
                return 0;

            long rank = Math.Max((long) Math.Ceiling(quantile * Count), 1);
            long seen = 0;

            for (int i = 0; i < BucketCount; i++)
            {
                seen += _buckets[i];

                if (seen >= rank)
                    return Math.Min(GetBucketUpperBound(i), MaxMs);
            }

            return MaxMs;
        }

        private static int GetBucketIndex(double valueMs)
        {
            if (!(valueMs > MinValueMs))
                return 0;

            int index = 1 + (int) (Math.Log2(valueMs / MinValueMs) * BucketsPerDoubling);
            return Math.Min(index, BucketCount - 1);
        }

        private static double GetBucketUpperBound(int index)
        {
            return index == 0 ? MinValueMs : MinValueMs * Math.Pow(2, (double) index / BucketsPerDoubling);
        }
    }
}
