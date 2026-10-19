using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace DOL.GS.Services
{
    /// <summary>Single-owner file writer. Accepted records remain queued until a durable batch flush succeeds.</summary>
    internal sealed class BufferedAuditLogWriter : IDisposable
    {
        private readonly object _gate = new();
        private readonly Queue<byte[]> _queue = new();
        private readonly string _directory;
        private readonly int _batchBytes;
        private readonly int _flushIntervalMs;
        private readonly long _maxFileBytes;
        private readonly long _maxPendingBytes;
        private readonly Action<Exception> _reportError;
        private readonly Func<DateTime> _utcNow;
        private readonly Func<string, FileMode, FileStream> _openFile;
        private readonly Thread _worker;
        private long _pendingBytes;
        private bool _stopping;
        private Exception _failure;
        private FileStream _file;
        private string _filePath;
        private DateTime _fileDate;
        private long _committedLength;

        internal BufferedAuditLogWriter(string directory, Action<Exception> reportError,
            int batchBytes = 256 * 1024, int flushIntervalMs = 1000,
            long maxFileBytes = 64 * 1024 * 1024, long maxPendingBytes = 64 * 1024 * 1024,
            Func<DateTime> utcNow = null, Func<string, FileMode, FileStream> openFile = null)
        {
            if (batchBytes <= 0 || flushIntervalMs <= 0 || maxFileBytes <= 0 || maxPendingBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(batchBytes));
            _directory = Path.GetFullPath(directory);
            _batchBytes = (int)Math.Min(batchBytes, maxFileBytes);
            _flushIntervalMs = flushIntervalMs;
            _maxFileBytes = maxFileBytes;
            _maxPendingBytes = maxPendingBytes;
            _reportError = reportError;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            _openFile = openFile ?? ((path, mode) => new FileStream(path, mode, FileAccess.Write, FileShare.Read, 1));
            Directory.CreateDirectory(_directory);
            // Fail initialization immediately if the destination cannot be written.
            OpenNewFile(_utcNow().Date);
            _worker = new Thread(Run) { IsBackground = true, Name = "Audit NDJSON writer" };
            _worker.Start();
        }

        internal bool TryEnqueue(string json)
        {
            if (json == null || json.Contains('\r') || json.Contains('\n'))
                throw new ArgumentException("An audit record must be one JSON line.", nameof(json));
            int length = Encoding.UTF8.GetByteCount(json) + 1;
            lock (_gate)
            {
                if (_stopping || _failure != null || length > _maxPendingBytes - _pendingBytes)
                    return false;
                byte[] bytes = new byte[length];
                Encoding.UTF8.GetBytes(json, 0, json.Length, bytes, 0);
                bytes[length - 1] = (byte)'\n';
                _queue.Enqueue(bytes);
                _pendingBytes += length;
                if (_pendingBytes >= _batchBytes)
                    Monitor.Pulse(_gate);
                return true;
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _stopping = true;
                Monitor.PulseAll(_gate);
            }
            _worker.Join();
            if (_failure != null)
                throw new IOException($"Audit shutdown failed with {_pendingBytes} bytes unwritten.", _failure);
        }

        private void Run()
        {
            byte[] batch = new byte[_batchBytes];
            int length = 0;
            long deadline = Environment.TickCount64 + _flushIntervalMs;
            try
            {
                while (true)
                {
                    lock (_gate)
                    {
                        while (!_stopping && _pendingBytes < _batchBytes && Environment.TickCount64 < deadline)
                            Monitor.Wait(_gate, (int)Math.Max(1, deadline - Environment.TickCount64));
                        if (_stopping && _pendingBytes == 0)
                            break;
                        if (length == 0)
                        {
                            while (_queue.Count > 0)
                            {
                                byte[] next = _queue.Peek();
                                if (length > 0 && next.Length > _batchBytes - length)
                                    break;
                                if (next.Length > batch.Length)
                                    Array.Resize(ref batch, next.Length);
                                Buffer.BlockCopy(next, 0, batch, length, next.Length);
                                length += next.Length;
                                _queue.Dequeue();
                                if (length >= _batchBytes)
                                    break;
                            }
                        }
                    }

                    if (length > 0)
                    {
                        try
                        {
                            WriteBatch(batch, length);
                            lock (_gate)
                                _pendingBytes -= length;
                            length = 0;
                        }
                        catch (Exception ex)
                        {
                            _reportError?.Invoke(ex);
                            lock (_gate)
                            {
                                // Keep the batch for retries, but never hang shutdown on a broken disk.
                                if (_stopping)
                                    throw;
                                long retryAt = Environment.TickCount64 + 5000;
                                while (!_stopping && Environment.TickCount64 < retryAt)
                                    Monitor.Wait(_gate, (int)Math.Max(1, retryAt - Environment.TickCount64));
                            }
                        }
                    }
                    deadline = Environment.TickCount64 + _flushIntervalMs;
                }
            }
            catch (Exception ex)
            {
                lock (_gate)
                    _failure = ex;
            }
            finally
            {
                try { _file?.Dispose(); }
                catch (Exception ex) { lock (_gate) _failure = ex; }
            }
        }

        private void WriteBatch(byte[] batch, int length)
        {
            // Retry the same file at the last confirmed boundary, removing any partial write.
            if (_file == null)
            {
                _file = _openFile(_filePath, FileMode.Open);
            }
            try
            {
                _file.SetLength(_committedLength);
                _file.Position = _committedLength;
                DateTime today = _utcNow().Date;
                if (today != _fileDate || (_committedLength > 0 && length > _maxFileBytes - _committedLength))
                {
                    _file.Dispose();
                    _file = null;
                    OpenNewFile(today);
                }
                _file.Write(batch, 0, length);
                _file.Flush(flushToDisk: true);
                _committedLength += length;
            }
            catch
            {
                try { _file?.Dispose(); }
                catch { /* Preserve the original write failure. */ }
                _file = null;
                throw;
            }
        }

        private void OpenNewFile(DateTime date)
        {
            string path = Path.Combine(_directory, $"audit-{date:yyyyMMdd}-{Guid.NewGuid():N}.ndjson");
            FileStream file = _openFile(path, FileMode.CreateNew);
            _file = file;
            _filePath = path;
            _fileDate = date;
            _committedLength = 0;
        }
    }
}
