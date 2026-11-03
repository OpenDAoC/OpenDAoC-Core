using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DOL.Database;
using DOL.GS.Scripts;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS;

internal class ItemTemplateLookupPerformanceTests : TestBase
{
    private const int DefaultLookupCount = 1000;
    private const int SalvageMaterialLookupCount = 100000;
    private const string TestItemIdPrefix = "bt_perf_item_template_lookup_";

    [Test]
    [Explicit("Performance probe for comparing hot-path item template lookups. Run manually when evaluating inventory endpoint changes.")]
    public void CompareFindObjectByKeyToPreloadedDictionaryForItemTemplates()
    {
        string itemIdPrefix = $"{TestItemIdPrefix}{Guid.NewGuid():N}_";
        List<DbItemTemplate> templates = CreateTestItemTemplates(itemIdPrefix, DefaultLookupCount);

        try
        {
            List<string> itemIds = templates
                .Select(template => template.Id_nb)
                .ToList();

            Dictionary<string, DbItemTemplate> itemTemplateById = templates
                .ToDictionary(template => template.Id_nb, StringComparer.OrdinalIgnoreCase);

            int databaseWarmupHits = CountFindObjectByKeyHits(itemIds);
            int dictionaryWarmupHits = CountDictionaryHits(itemIds, itemTemplateById);
            ClassicAssert.AreEqual(DefaultLookupCount, databaseWarmupHits);
            ClassicAssert.AreEqual(DefaultLookupCount, dictionaryWarmupHits);

            TimeSpan databaseLookupTime = Measure(() => CountFindObjectByKeyHits(itemIds), out int databaseHits);
            TimeSpan dictionaryLookupTime = Measure(() => CountDictionaryHits(itemIds, itemTemplateById), out int dictionaryHits);

            TestContext.WriteLine($"Lookups: {DefaultLookupCount:n0}");
            TestContext.WriteLine($"Seeded item prefix: {itemIdPrefix}");
            TestContext.WriteLine($"FindObjectByKey hits: {databaseHits:n0}, elapsed: {databaseLookupTime.TotalMilliseconds:n3}ms");
            TestContext.WriteLine($"Dictionary hits:      {dictionaryHits:n0}, elapsed: {dictionaryLookupTime.TotalMilliseconds:n3}ms");

            if (dictionaryLookupTime.Ticks > 0)
            {
                TestContext.WriteLine($"FindObjectByKey / dictionary ratio: {databaseLookupTime.TotalMilliseconds / dictionaryLookupTime.TotalMilliseconds:n2}x");
            }

            ClassicAssert.AreEqual(DefaultLookupCount, databaseHits);
            ClassicAssert.AreEqual(DefaultLookupCount, dictionaryHits);
        }
        finally
        {
            DeleteTestItemTemplates(templates);
        }
    }

    [Test]
    [Explicit("Before/after performance probe for salvage material template lookup. Seeds 1,000 material templates and compares DB lookup to StartDbCache lookup.")]
    public void CompareSalvageMaterialLookupBeforeAndAfterCache()
    {
        string itemIdPrefix = $"{TestItemIdPrefix}salvage_{Guid.NewGuid():N}_";
        List<DbItemTemplate> templates = CreateTestItemTemplates(itemIdPrefix, DefaultLookupCount);

        try
        {
            List<string> salvageMaterialIds = templates
                .Select(template => template.Id_nb)
                .ToList();
            List<string> repeatedSalvageMaterialIds = Enumerable
                .Range(0, SalvageMaterialLookupCount)
                .Select(index => salvageMaterialIds[index % salvageMaterialIds.Count])
                .ToList();

            int databaseWarmupHits = CountFindObjectByKeyHits(salvageMaterialIds);
            int cachedWarmupHits = CountStartDbCacheHits(salvageMaterialIds);
            ClassicAssert.AreEqual(DefaultLookupCount, databaseWarmupHits);
            ClassicAssert.AreEqual(DefaultLookupCount, cachedWarmupHits);

            TimeSpan beforeLookupTime = Measure(() => CountFindObjectByKeyHits(repeatedSalvageMaterialIds), out int beforeHits);
            TimeSpan afterLookupTime = Measure(() => CountStartDbCacheHits(repeatedSalvageMaterialIds), out int afterHits);

            TestContext.WriteLine($"Seeded salvage material templates: {DefaultLookupCount:n0}");
            TestContext.WriteLine($"Salvage material lookups: {SalvageMaterialLookupCount:n0}");
            TestContext.WriteLine($"Seeded item prefix: {itemIdPrefix}");
            TestContext.WriteLine($"Before - FindObjectByKey hits: {beforeHits:n0}, elapsed: {beforeLookupTime.TotalMilliseconds:n3}ms");
            TestContext.WriteLine($"After  - StartDbCache hits:   {afterHits:n0}, elapsed: {afterLookupTime.TotalMilliseconds:n3}ms");

            if (afterLookupTime.Ticks > 0)
            {
                TestContext.WriteLine($"Before / after ratio: {beforeLookupTime.TotalMilliseconds / afterLookupTime.TotalMilliseconds:n2}x");
            }

            ClassicAssert.AreEqual(SalvageMaterialLookupCount, beforeHits);
            ClassicAssert.AreEqual(SalvageMaterialLookupCount, afterHits);
        }
        finally
        {
            DeleteTestItemTemplates(templates);
        }
    }

    private static int CountFindObjectByKeyHits(IEnumerable<string> itemIds)
    {
        int hits = 0;
        foreach (string itemId in itemIds)
        {
            if (GameServer.Database.FindObjectByKey<DbItemTemplate>(itemId) != null)
            {
                hits++;
            }
        }

        return hits;
    }

    private static int CountDictionaryHits(IEnumerable<string> itemIds, IReadOnlyDictionary<string, DbItemTemplate> itemTemplateById)
    {
        int hits = 0;
        foreach (string itemId in itemIds)
        {
            if (itemTemplateById.ContainsKey(itemId))
            {
                hits++;
            }
        }

        return hits;
    }

    private static int CountStartDbCacheHits(IEnumerable<string> itemIds)
    {
        int hits = 0;
        foreach (string itemId in itemIds)
        {
            if (StartDbCache.GetItemTemplate(itemId) != null)
            {
                hits++;
            }
        }

        return hits;
    }

    private static TimeSpan Measure(Func<int> action, out int result)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Stopwatch stopwatch = Stopwatch.StartNew();
        result = action();
        stopwatch.Stop();

        return stopwatch.Elapsed;
    }

    private static List<DbItemTemplate> CreateTestItemTemplates(string itemIdPrefix, int count)
    {
        List<DbItemTemplate> templates = new(count);

        for (int i = 0; i < count; i++)
        {
            DbItemTemplate template = new()
            {
                Id_nb = $"{itemIdPrefix}{i:D4}",
                Name = $"BT Perf Lookup Template {i:D4}",
                Level = 1,
                Quality = 100,
                Model = 488,
                Object_Type = 0,
                Item_Type = 0,
                MaxCount = 1,
                PackSize = 1,
                IsDropable = false,
                IsPickable = false,
                IsTradable = false,
                CanDropAsLoot = false,
            };

            ClassicAssert.IsTrue(GameServer.Database.AddObject(template), $"Failed to seed item template {template.Id_nb}.");
            templates.Add(template);
        }

        return templates;
    }

    private static void DeleteTestItemTemplates(IEnumerable<DbItemTemplate> templates)
    {
        foreach (DbItemTemplate template in templates)
        {
            DbItemTemplate persistedTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(template.Id_nb);
            if (persistedTemplate != null)
            {
                GameServer.Database.DeleteObject(persistedTemplate);
            }
        }
    }
}
