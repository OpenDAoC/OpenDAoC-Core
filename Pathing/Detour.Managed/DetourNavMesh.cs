namespace OpenDAoC.Pathing
{
    // Owns a loaded native dtNavMesh.
    public sealed class DetourNavMesh : IDisposable
    {
        private IntPtr _mesh;
        private bool _disposed;
        public object SyncRoot { get; } = new();
        internal ReaderWriterLockSlim Synchronization { get; } = new(LockRecursionPolicy.SupportsRecursion);
        internal long Generation { get; private set; }

        private readonly struct WriteLease : IDisposable
        {
            private readonly ReaderWriterLockSlim _gate;
            public WriteLease(ReaderWriterLockSlim gate) { _gate = gate; gate.EnterWriteLock(); }
            public void Dispose() => _gate.ExitWriteLock();
        }

        public void ReplaceTiles(ReadOnlySpan<byte> records, Action? refreshClaims = null)
        {
            lock (SyncRoot)
            {
                using var write = new WriteLease(Synchronization);
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (!DetourNative.CloneNavMeshWithTiles(_mesh, records, records.Length, out IntPtr replacement))
                    throw new InvalidDataException("Could not apply keep-wall tile state; active mesh was not changed.");
                IntPtr previous = _mesh;
                _mesh = replacement;
                Generation++;
                try { refreshClaims?.Invoke(); }
                catch
                {
                    _mesh = previous;
                    Generation++;
                    DetourNative.FreeNavMesh(replacement);
                    throw;
                }
                DetourNative.FreeNavMesh(previous);
            }
        }

        private DetourNavMesh(IntPtr mesh)
        {
            _mesh = mesh;
        }

        public IntPtr Handle
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _mesh;
            }
        }

        public static bool TryProbeNativeLibrary(out Exception? error)
        {
            if (!DetourNativeLibrary.TryLoad(out string? loadedPath, out Exception? loadError))
            {
                error = loadError ?? new DllNotFoundException("Unable to load native Detour library.");
                return false;
            }

            try
            {
                // Exercise a P/Invoke entry point so LibraryImport bindings are fully resolved.
                IntPtr dummy = IntPtr.Zero;
                DetourNative.LoadNavMesh("this file does not exist!", ref dummy);
                error = null;
                _ = loadedPath;
                return true;
            }
            catch (Exception e)
            {
                error = e;
                return false;
            }
        }

        public static DetourNavMesh? TryLoad(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            IntPtr meshPtr = IntPtr.Zero;

            if (!DetourNative.LoadNavMesh(Path.GetFullPath(path), ref meshPtr) || meshPtr == IntPtr.Zero)
                return null;

            return new(meshPtr);
        }

        public static DetourNavMesh Load(string path)
        {
            DetourNavMesh mesh = TryLoad(path) ?? throw new InvalidOperationException($"Failed to load navmesh from '{path}'.");
            return mesh;
        }

        public DetourNavMeshQuery CreateQuery()
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return DetourNavMeshQuery.Create(this);
            }
        }

        public EDtStatus UpdateFlags(ReadOnlySpan<ulong> polyRefs, EDtPolyFlags flagsToRemove, EDtPolyFlags flagsToAdd)
        {
            lock (SyncRoot)
            {
                using var write = new WriteLease(Synchronization);
                ObjectDisposedException.ThrowIf(_disposed, this);
                return polyRefs.IsEmpty ? EDtStatus.DT_SUCCESS : DetourNative.UpdateFlags(_mesh, polyRefs, polyRefs.Length, flagsToRemove, flagsToAdd);
            }
        }

        public void Dispose()
        {
            lock (SyncRoot)
            {
                using var write = new WriteLease(Synchronization);
                if (_disposed)
                    return;

                if (_mesh != IntPtr.Zero)
                {
                    DetourNative.FreeNavMesh(_mesh);
                    _mesh = IntPtr.Zero;
                }

                _disposed = true;
                GC.SuppressFinalize(this);
            }
        }
    }
}