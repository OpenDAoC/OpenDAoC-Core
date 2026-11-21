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
    /// Loads and saves character_map_fog rows. Saves go through one background writer so the game loop
    /// never waits on the database; a zone is written at most once per player save, not per reveal.
    /// </summary>
    public static class MapFogStorage
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(MapFogStorage));

        private sealed record PendingWrite(string CharacterId, ushort ZoneId, string Cells);

        // Latest packed grid per row; a newer save of the same zone replaces an unwritten older one.
        private static readonly ConcurrentDictionary<string, PendingWrite> Pending = new(StringComparer.Ordinal);
        private static readonly AutoResetEvent Signal = new(false);
        private static readonly object LifecycleLock = new();
        private static Thread _writer;
        private static volatile bool _stopping;
        private static int _writing;

        public static List<DBCharacterMapFog> LoadRows(string characterId)
        {
            if (string.IsNullOrEmpty(characterId))
            {
                return new List<DBCharacterMapFog>();
            }

            try
            {
                List<DBCharacterMapFog> rows = GameServer.Database
                    .SelectObjects<DBCharacterMapFog>(DB.Column("CharacterID").IsEqualTo(characterId))
                    .ToList();

                // A save still queued is newer than the row in the database.
                foreach (PendingWrite pending in Pending.Values)
                {
                    if (pending.CharacterId != characterId)
                    {
                        continue;
                    }

                    DBCharacterMapFog row = rows.FirstOrDefault(r => r.ZoneID == pending.ZoneId);
                    if (row == null)
                    {
                        rows.Add(new DBCharacterMapFog { CharacterID = characterId, ZoneID = pending.ZoneId, Cells = pending.Cells });
                    }
                    else
                    {
                        row.Cells = pending.Cells;
                    }
                }

                return rows;
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to load map fog for character {characterId}", ex);
                return new List<DBCharacterMapFog>();
            }
        }

        public static void Save(PlayerMapFog fog)
        {
            List<(ushort ZoneId, string Cells)> dirty = fog?.TakeDirty();
            if (dirty == null)
            {
                return;
            }

            foreach ((ushort zoneId, string cells) in dirty)
            {
                Pending[DBCharacterMapFog.MakeKey(fog.CharacterId, zoneId)] = new PendingWrite(fog.CharacterId, zoneId, cells);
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
                    DBCharacterMapFog row = GameServer.Database.FindObjectByKey<DBCharacterMapFog>(key);
                    if (row == null)
                    {
                        row = new DBCharacterMapFog
                        {
                            CharacterID = write.CharacterId,
                            ZoneID = write.ZoneId,
                            Cells = write.Cells,
                            Updated = DateTime.UtcNow
                        };
                        row.ObjectId = key;
                        GameServer.Database.AddObject(row);
                    }
                    else
                    {
                        row.Cells = write.Cells;
                        row.Updated = DateTime.UtcNow;
                        row.Dirty = true;
                        GameServer.Database.SaveObject(row);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"Failed to save map fog {key}", ex);
                    // Keep it for the next pass unless a newer save already replaced it.
                    Pending.TryAdd(key, write);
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
