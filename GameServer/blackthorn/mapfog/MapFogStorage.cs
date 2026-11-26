using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.Database;
using DOL.Events;

namespace DOL.GS.MapFog
{
    /// <summary>
    /// Loads and saves character_map_regions rows. Saves go through one background writer so the game loop
    /// never waits on the database; a zone is written at most once per player save, not per reveal.
    /// </summary>
    public static class MapFogStorage
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(MapFogStorage));

        /// <summary>Replace: write Revealed as is (a GM reset); otherwise it is OR-merged into the stored mask.</summary>
        private sealed record PendingWrite(string CharacterId, ushort ZoneId, ulong Revealed, bool CompletionRewarded, bool HalfwayRewarded, bool Replace);

        private static long MergeMask(long stored, ulong revealed, bool replace) =>
            replace ? unchecked((long)revealed) : stored | unchecked((long)revealed);

        // Latest mask per row; a newer save of the same zone replaces an unwritten older one.
        private static readonly ConcurrentDictionary<string, PendingWrite> Pending = new(StringComparer.Ordinal);
        private static readonly AutoResetEvent Signal = new(false);
        private static readonly object LifecycleLock = new();
        private static Thread _writer;
        private static volatile bool _stopping;
        private static int _writing;

        /// <summary>The character's rows, or null when the database could not be read (callers must not treat that as "no rows").</summary>
        public static List<DBCharacterMapRegions> LoadRows(string characterId)
        {
            if (string.IsNullOrEmpty(characterId))
            {
                return new List<DBCharacterMapRegions>();
            }

            try
            {
                List<DBCharacterMapRegions> rows = GameServer.Database
                    .SelectObjects<DBCharacterMapRegions>(DB.Column("CharacterID").IsEqualTo(characterId))
                    .ToList();

                // A save still queued is newer than the row in the database.
                foreach (PendingWrite pending in Pending.Values)
                {
                    if (pending.CharacterId != characterId)
                    {
                        continue;
                    }

                    DBCharacterMapRegions row = rows.FirstOrDefault(r => r.ZoneID == pending.ZoneId);
                    if (row == null)
                    {
                        rows.Add(new DBCharacterMapRegions { CharacterID = characterId, ZoneID = pending.ZoneId, Revealed = unchecked((long)pending.Revealed), CompletionRewarded = pending.CompletionRewarded, HalfwayRewarded = pending.HalfwayRewarded });
                    }
                    else
                    {
                        row.Revealed = MergeMask(row.Revealed, pending.Revealed, pending.Replace);
                        row.CompletionRewarded |= pending.CompletionRewarded;
                        row.HalfwayRewarded |= pending.HalfwayRewarded;
                    }
                }

                return rows;
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to load map fog for character {characterId}", ex);
                return null;
            }
        }

        public static void Save(PlayerMapFog fog)
        {
            List<(ushort ZoneId, ulong Revealed, bool CompletionRewarded, bool HalfwayRewarded, bool Replace)> dirty = fog?.TakeDirty();
            if (dirty == null)
            {
                return;
            }

            foreach ((ushort zoneId, ulong revealed, bool rewarded, bool halfway, bool replace) in dirty)
            {
                var write = new PendingWrite(fog.CharacterId, zoneId, revealed, rewarded, halfway, replace);
                // The new mask is the player's whole current state, so it supersedes an unwritten one,
                // but a reset still queued must still replace the stored row.
                Pending.AddOrUpdate(DBCharacterMapRegions.MakeKey(fog.CharacterId, zoneId), write,
                    (_, older) => write with { Replace = write.Replace || older.Replace, CompletionRewarded = write.CompletionRewarded || older.CompletionRewarded, HalfwayRewarded = write.HalfwayRewarded || older.HalfwayRewarded });
            }

            EnsureWriter();
            Signal.Set();
        }

        private static void EnsureWriter()
        {
            if (_writer != null || _stopping)
            {
                return;
            }

            lock (LifecycleLock)
            {
                if (_writer != null || _stopping)
                {
                    return;
                }

                _writer = new Thread(WriterLoop) { IsBackground = true, Name = "MapFogWriter" };
                _writer.Start();
            }
        }

        private static void WriterLoop()
        {
            while (true)
            {
                Signal.WaitOne(5_000);
                WriteAll();
                if (_stopping && Pending.IsEmpty)
                {
                    return;
                }
            }
        }

        private static void WriteAll()
        {
            Interlocked.Increment(ref _writing);
            try
            {
                WritePending();
            }
            finally
            {
                Interlocked.Decrement(ref _writing);
            }
        }

        private static void WritePending()
        {
            foreach (string key in Pending.Keys.ToArray())
            {
                if (!Pending.TryRemove(key, out PendingWrite write))
                {
                    continue;
                }

                try
                {
                    DBCharacterMapRegions row = GameServer.Database.FindObjectByKey<DBCharacterMapRegions>(key);
                    if (row == null)
                    {
                        row = new DBCharacterMapRegions
                        {
                            CharacterID = write.CharacterId,
                            ZoneID = write.ZoneId,
                            Revealed = unchecked((long)write.Revealed),
                            CompletionRewarded = write.CompletionRewarded,
                            HalfwayRewarded = write.HalfwayRewarded,
                            Updated = DateTime.UtcNow
                        };
                        row.ObjectId = key;
                        GameServer.Database.AddObject(row);
                    }
                    else
                    {
                        row.Revealed = MergeMask(row.Revealed, write.Revealed, write.Replace);
                        row.CompletionRewarded |= write.CompletionRewarded;
                        row.HalfwayRewarded |= write.HalfwayRewarded;
                        row.Updated = DateTime.UtcNow;
                        row.Dirty = true;
                        GameServer.Database.SaveObject(row);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"Failed to save map fog {key}", ex);
                    // Keep it for the next pass; a newer save wins, but keeps this one's reset and claim.
                    Pending.AddOrUpdate(key, write,
                        (_, newer) => newer with { Replace = newer.Replace || write.Replace, CompletionRewarded = newer.CompletionRewarded || write.CompletionRewarded, HalfwayRewarded = newer.HalfwayRewarded || write.HalfwayRewarded });
                    return;
                }
            }
        }

        /// <summary>Wakes the writer and waits until every queued save is written (tests, GM tools).</summary>
        public static bool Flush(TimeSpan timeout)
        {
            long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
            while (!Pending.IsEmpty || Volatile.Read(ref _writing) > 0)
            {
                if (Environment.TickCount64 >= deadline)
                {
                    return false;
                }

                EnsureWriter();
                Signal.Set();
                Thread.Sleep(5);
            }

            return true;
        }

        /// <summary>Called at server shutdown after players were saved.</summary>
        public static void Shutdown(TimeSpan timeout)
        {
            _stopping = true;
            Thread writer = _writer;
            if (writer == null)
            {
                WriteAll();
                return;
            }

            Signal.Set();
            writer.Join(timeout);
        }
    }
}
