using System;
using System.Diagnostics;
using System.Linq;
using Blackthorn.GS;

namespace DOL.GS.Commands
{
    [Cmd(
        "&memory",
        ePrivLevel.Admin,
        "Shows current process, cache, and NPC manager memory statistics.",
        "/memory")]
    public class MemoryCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client == null || !client.IsPlaying)
                return;

            Process process = Process.GetCurrentProcess();
            GCMemoryInfo gcInfo = GC.GetGCMemoryInfo();
            LocalPathfindingMgr.GetLoadedNavMeshStats(out int navMeshCount, out long navMeshSourceBytes);
            var cacheCategories = BTCache.GetCategoryCounts();
            TriggerPredicateMemoryStats triggerStats = TriggerManager.GetPredicateMemoryStats();
            NpcMgrMemoryStats npcStats = NpcMgr.GetMemoryStats();

            DisplayMessage(client, $"BTCache: {BTCache.Count:n0} live entries (exact retained bytes are not exposed by MemoryCache).");
            DisplayMessage(client, $"Loaded navmeshes: {navMeshCount:n0}; source files: {FormatBytes(navMeshSourceBytes)} (native retained bytes may differ).");
            DisplayMessage(client, $"Process working set: {FormatBytes(process.WorkingSet64)}.");
            DisplayMessage(client, $"Managed heap: {FormatBytes(GC.GetTotalMemory(false))}; GC committed: {FormatBytes(gcInfo.TotalCommittedBytes)}.");
            DisplayMessage(client, $"Trigger predicates: {triggerStats.TriggerCount:n0} triggers; source strings approximately {FormatBytes(triggerStats.EstimatedSourceBytes)}.");
            DisplayMessage(client, $"  Player sources: {triggerStats.PlayerPredicateSourceCount:n0}, compiled: {triggerStats.CompiledPlayerPredicateCount:n0}; action sources: {triggerStats.ActionPredicateSourceCount:n0}, static: {triggerStats.StaticActionPredicateCount:n0}, Roslyn: {triggerStats.DynamicActionPredicateCount:n0}.");
            DisplayMessage(client, $"  Predicate assemblies: {triggerStats.PredicateAssemblyCount:n0}; compiled delegate/JIT bytes are not exposed by .NET.");
            DisplayMessage(client, $"NpcMgr: {npcStats.TrackedNpcCount:n0} tracked ({npcStats.ActiveNpcCount:n0} active, {npcStats.InactiveNpcCount:n0} inactive, {npcStats.DeletedNpcCount:n0} deleted); {npcStats.FrontierNpcCount:n0} frontier; {npcStats.InternalIdEntryCount:n0} internal-ID entries.");
            DisplayMessage(client, $"  Name index: {npcStats.NameMembershipCount:n0} memberships in {npcStats.NameBucketCount:n0} buckets; zone index: {npcStats.ZoneMembershipCount:n0} memberships in {npcStats.ZoneBucketCount:n0} buckets; {npcStats.ZoneReverseEntryCount:n0} reverse entries.");

            if (cacheCategories.Count > 0)
            {
                DisplayMessage(client, "BTCache entries by creator (top 10):");
                foreach (var category in cacheCategories.Take(10))
                    DisplayMessage(client, $"  {category.Key}: {category.Value:n0}");

                if (cacheCategories.Count > 10)
                    DisplayMessage(client, $"  Other creators: {cacheCategories.Skip(10).Sum(category => category.Value):n0}");
            }
        }

        private static string FormatBytes(long bytes)
        {
            const double BytesPerKiB = 1024d;
            const double BytesPerMiB = 1024d * 1024d;
            const double BytesPerGiB = BytesPerMiB * 1024d;

            return bytes >= BytesPerGiB
                ? $"{bytes / BytesPerGiB:n2} GiB"
                : bytes >= BytesPerMiB
                    ? $"{bytes / BytesPerMiB:n1} MiB"
                    : $"{bytes / BytesPerKiB:n1} KiB";
        }
    }
}
