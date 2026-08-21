using System;
using System.Collections.Generic;
using System.IO;
using DOL.GS.Services;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace DOL.UnitTests.Blackthorn
{
	[TestFixture]
	public sealed class AuditLogNdjsonWriterTests
	{
		private string _directory;

		[SetUp]
		public void SetUp()
		{
			_directory = Path.Combine(Path.GetTempPath(), "blackthorn-audit-writer-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(_directory);
		}

		[TearDown]
		public void TearDown()
		{
			if (Directory.Exists(_directory))
				Directory.Delete(_directory, true);
		}

		[Test]
		public void WriteBatch_WritesOwnerIdAsTopLevelExactField()
		{
			DateTime nowUtc = new(2026, 8, 16, 14, 30, 0, DateTimeKind.Utc);
			string configuredPath = Path.Combine(_directory, "audit.ndjson");
			using (AuditLogNdjsonWriter writer = new(configuredPath, 1024 * 1024, 7, () => nowUtc))
			{
				writer.WriteBatch(new List<AuditLogEnvelope>
				{
					CreateEnvelope("event-1", "character-123", "PlayerTradeCompleted"),
					CreateEnvelope("event-2", "character-456", "MarketItemBought")
				});
			}

			string[] files = Directory.GetFiles(_directory, "audit-*.ndjson");
			Assert.That(files, Has.Length.EqualTo(1));
			string file = files[0];
			string[] lines = File.ReadAllLines(file);
			Assert.That(lines, Has.Length.EqualTo(2));

			JObject first = JObject.Parse(lines[0]);
			Assert.Multiple(() =>
			{
				Assert.That((string)first["owner_id"], Is.EqualTo("character-123"));
				Assert.That((string)first["event_type"], Is.EqualTo("PlayerTradeCompleted"));
				Assert.That((string)first["event_id"], Is.EqualTo("event-1"));
				Assert.That((string)first["category"], Is.EqualTo("audit"));
				Assert.That((string)first["details_json"], Is.EqualTo("{\"item\":\"sword\"}"));
				Assert.That(first["details"], Is.Null);
			});
		}

		[Test]
		public void WriteBatch_RotatesBeforeAppendingPastConfiguredSegmentSize()
		{
			DateTime nowUtc = new(2026, 8, 16, 14, 30, 0, DateTimeKind.Utc);
			string configuredPath = Path.Combine(_directory, "audit.ndjson");
			using (AuditLogNdjsonWriter writer = new(configuredPath, 1, 7, () => nowUtc))
			{
				writer.WriteBatch(new List<AuditLogEnvelope>
				{
					CreateEnvelope("event-1", "character-123", "PlayerTradeCompleted"),
					CreateEnvelope("event-2", "character-123", "PlayerTradeCompleted")
				});
			}

			string[] files = Directory.GetFiles(_directory, "audit-20260816-*.ndjson");
			Assert.That(files, Has.Length.EqualTo(2));
			Assert.That(File.ReadAllLines(files[0]), Has.Length.EqualTo(1));
			Assert.That(File.ReadAllLines(files[1]), Has.Length.EqualTo(1));
		}

		[Test]
		public void WriteBatch_RemovesOnlyExpiredMatchingAuditSegments()
		{
			DateTime nowUtc = new(2026, 8, 16, 14, 30, 0, DateTimeKind.Utc);
			string expired = Path.Combine(_directory, "audit-20260809-000.ndjson");
			string retained = Path.Combine(_directory, "audit-20260810-000.ndjson");
			string unrelated = Path.Combine(_directory, "server-20260809-000.ndjson");
			File.WriteAllText(expired, "{}\n");
			File.WriteAllText(retained, "{}\n");
			File.WriteAllText(unrelated, "{}\n");

			using (AuditLogNdjsonWriter writer = new(Path.Combine(_directory, "audit.ndjson"), 1024 * 1024, 7, () => nowUtc))
			{
				writer.WriteBatch(new[] { CreateEnvelope("event-1", "character-123", "PlayerTradeCompleted") });
			}

			Assert.Multiple(() =>
			{
				Assert.That(File.Exists(expired), Is.False);
				Assert.That(File.Exists(retained), Is.True);
				Assert.That(File.Exists(unrelated), Is.True);
			});
		}

		private static AuditLogEnvelope CreateEnvelope(string eventId, string ownerId, string eventType)
		{
			return new AuditLogEnvelope
			{
				Timestamp = "2026-08-16T14:30:00.123456Z",
				EventId = eventId,
				EventType = eventType,
				OwnerId = ownerId,
				OwnerName = "Owner",
				DetailsJson = "{\"item\":\"sword\"}"
			};
		}
	}
}
