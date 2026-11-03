using System;
using System.Diagnostics;
using DOL.GS.Commands.Structured;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS;

internal sealed class CommandDispatchPerformanceTests
{
    private const int Iterations = 5_000_000;

    private static readonly string[][] ItemCommandInputs =
    {
        new[] { "&item", "create", "fine_steel_sword", "3" },
        new[] { "&item", "count", "25", "40" },
        new[] { "&item", "model", "488", "40" },
        new[] { "&item", "color", "12", "40" },
        new[] { "&item", "salvageinfo", "40" },
        new[] { "&item", "loadpackage", "classic" },
        new[] { "&item", "findname", "shadow blade" },
        new[] { "&item", "updatetemplate", "40" },
    };

    private static readonly CommandSpec ItemCommandSpec = BuildItemCommandSpec();

    [Test]
    [Explicit("Performance probe for structured command dispatch. Compares resolver cost/allocation against the old switch-based command selection style.")]
    public void CompareStructuredItemDispatchToLegacySwitchDispatch()
    {
        int structuredWarmup = CountStructuredMatches(10_000);
        int legacyWarmup = CountLegacyMatches(10_000);
        ClassicAssert.AreEqual(10_000, structuredWarmup);
        ClassicAssert.AreEqual(10_000, legacyWarmup);

        Measurement structured = Measure(() => CountStructuredMatches(Iterations), out int structuredMatches);
        Measurement legacy = Measure(() => CountLegacyMatches(Iterations), out int legacyMatches);

        TestContext.WriteLine($"Iterations: {Iterations:n0}");
        TestContext.WriteLine($"Structured resolver matches: {structuredMatches:n0}");
        TestContext.WriteLine($"Legacy switch matches:       {legacyMatches:n0}");
        TestContext.WriteLine($"Structured elapsed:          {structured.Elapsed.TotalMilliseconds:n3}ms");
        TestContext.WriteLine($"Legacy switch elapsed:       {legacy.Elapsed.TotalMilliseconds:n3}ms");
        TestContext.WriteLine($"Structured allocated:        {structured.AllocatedBytes:n0} bytes");
        TestContext.WriteLine($"Legacy switch allocated:     {legacy.AllocatedBytes:n0} bytes");

        if (legacy.Elapsed.Ticks > 0)
        {
            TestContext.WriteLine($"Structured / legacy elapsed ratio: {structured.Elapsed.TotalMilliseconds / legacy.Elapsed.TotalMilliseconds:n2}x");
        }

        ClassicAssert.AreEqual(Iterations, structuredMatches);
        ClassicAssert.AreEqual(Iterations, legacyMatches);
        ClassicAssert.LessOrEqual(structured.AllocatedBytes, 1024, "Structured command resolution should stay effectively allocation-free.");
    }

    private static int CountStructuredMatches(int iterations)
    {
        int matches = 0;

        for (int i = 0; i < iterations; i++)
        {
            string[] args = ItemCommandInputs[i & 7];
            CommandNode node = CommandDispatcher.Resolve(ItemCommandSpec, args, out int nextArgIndex);

            if (node.Handler != null && nextArgIndex == 2)
            {
                matches++;
            }
        }

        return matches;
    }

    private static int CountLegacyMatches(int iterations)
    {
        int matches = 0;

        for (int i = 0; i < iterations; i++)
        {
            string[] args = ItemCommandInputs[i & 7];

            switch (args[1].ToLower())
            {
                case "create":
                case "count":
                case "model":
                case "color":
                case "salvageinfo":
                case "loadpackage":
                case "findname":
                case "updatetemplate":
                    matches++;
                    break;
            }
        }

        return matches;
    }

    private static Measurement Measure(Func<int> action, out int result)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        Stopwatch stopwatch = Stopwatch.StartNew();
        result = action();
        stopwatch.Stop();
        long allocatedAfter = GC.GetAllocatedBytesForCurrentThread();

        return new Measurement(stopwatch.Elapsed, allocatedAfter - allocatedBefore);
    }

    private static CommandSpec BuildItemCommandSpec()
    {
        static void Noop(CommandContext context)
        {
        }

        return CommandBuilder.Command("&item", ePrivLevel.GM, "GMCommands.Item.Description", root =>
        {
            root.Subcommand("create", c => c.Arg("templateId").OptionalArg("count", CommandArgumentKind.Int).Handler(Noop));
            root.Subcommand("count", c => c.IntArg("count").OptionalArg("slot", CommandArgumentKind.Int).Handler(Noop));
            root.Subcommand("model", c => c.UIntArg("model").OptionalArg("slot", CommandArgumentKind.Int).Handler(Noop));
            root.Subcommand("color", c => c.UIntArg("color").OptionalArg("slot", CommandArgumentKind.Int).Handler(Noop));
            root.Subcommand("salvageinfo", c => c.OptionalArg("slot", CommandArgumentKind.Int).Handler(Noop));
            root.Subcommand("loadpackage", c => c.Arg("packageId").Handler(Noop));
            root.Subcommand("findname", c => c.RemainingText("namePart").Handler(Noop));
            root.Subcommand("update", c => c.Alias("updatetemplate").OptionalArg("slot", CommandArgumentKind.Int).Handler(Noop));
        });
    }

    private readonly record struct Measurement(TimeSpan Elapsed, long AllocatedBytes);
}
