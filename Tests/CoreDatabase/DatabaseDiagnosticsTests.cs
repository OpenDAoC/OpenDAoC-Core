using System.Linq;
using System.Runtime.CompilerServices;
using DOL.Database.Diagnostics;
using NUnit.Framework;

namespace DOL.Tests.CoreDatabase
{
    [TestFixture]
    [NonParallelizable]
    public class DatabaseDiagnosticsTests
    {
        [SetUp]
        public void SetUp()
        {
            DatabaseDiagnostics.ConfigureGlobalAggregation(static () => true);
            DatabaseDiagnostics.SetSourceTrackingEnabled(true);
            DatabaseDiagnostics.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            DatabaseDiagnostics.ConfigureGlobalAggregation(static () => true);
            DatabaseDiagnostics.SetSourceTrackingEnabled(false);
            DatabaseDiagnostics.Reset();
        }

        [Test]
        public void Record_AggregatesOperationsBySource()
        {
            DatabaseDiagnostics.Record("InventoryItem", "select", 7, 2, source: "InventoryService.Load");
            DatabaseDiagnostics.Record("InventoryItem", "select", 5, 1, source: "InventoryService.Load");
            DatabaseDiagnostics.Record("InventoryItem", "select", 3, 1, source: "TradeService.Buy");

            DatabaseDiagnosticSourceSnapshot[] snapshots = DatabaseDiagnostics.GetSourceSnapshots().ToArray();

            Assert.That(snapshots, Has.Length.EqualTo(2));
            Assert.Multiple(() =>
            {
                Assert.That(snapshots[0].Source, Is.EqualTo("InventoryService.Load"));
                Assert.That(snapshots[0].Count, Is.EqualTo(2));
                Assert.That(snapshots[0].Rows, Is.EqualTo(3));
                Assert.That(snapshots[0].TotalElapsedMs, Is.EqualTo(12));
                Assert.That(snapshots[0].MaxElapsedMs, Is.EqualTo(7));
                Assert.That(snapshots[1].Source, Is.EqualTo("TradeService.Buy"));
            });
        }

        [Test]
        public void Record_DoesNotCaptureSourcesWhenGlobalAggregationIsDisabled()
        {
            DatabaseDiagnostics.ConfigureGlobalAggregation(static () => false);

            DatabaseDiagnostics.Record("InventoryItem", "select", 7, 2, source: "InventoryService.Load");

            Assert.That(DatabaseDiagnostics.GetSourceSnapshots(), Is.Empty);
        }

        [Test]
        public void Record_DoesNotCaptureSourcesWhenSourceTrackingIsDisabled()
        {
            DatabaseDiagnostics.SetSourceTrackingEnabled(false);

            DatabaseDiagnostics.Record("InventoryItem", "select", 7, 2, source: "InventoryService.Load");

            Assert.That(DatabaseDiagnostics.GetSnapshots(), Has.Count.EqualTo(1));
            Assert.That(DatabaseDiagnostics.GetSourceSnapshots(), Is.Empty);
        }

        [Test]
        public void Record_CapturesTheCallingCodeLocation()
        {
            RecordFromTestCaller();

            DatabaseDiagnosticSourceSnapshot snapshot = DatabaseDiagnostics.GetSourceSnapshots().Single();

            Assert.That(snapshot.Source, Does.EndWith("DatabaseDiagnosticsTests.RecordFromTestCaller"));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RecordFromTestCaller()
        {
            DatabaseDiagnostics.Record("InventoryItem", "select", 7, 2);
        }
    }
}
