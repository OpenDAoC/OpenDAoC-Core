using System.Buffers;
using System.Numerics;

namespace OpenDAoC.Pathing
{
    // Game-space query wrapper over a native dtNavMeshQuery.
    // Coordinates are DAoC game units (X/Y horizontal, Z up).
    public sealed class DetourNavMeshQuery : IDisposable
    {
        public const int MAX_POLY = 256;
        private IntPtr _query;
        private bool _disposed;
        private long _generation;

        private QueryLease Acquire()
        {
            Mesh.Synchronization.EnterReadLock();
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _ = Mesh.Handle;
                if (_generation != Mesh.Generation)
                {
                    IntPtr replacement = IntPtr.Zero;
                    if (!DetourNative.CreateNavMeshQuery(Mesh.Handle, ref replacement))
                        throw new InvalidOperationException("Could not refresh query after tile state change.");
                    DetourNative.FreeNavMeshQuery(_query);
                    _query = replacement;
                    _generation = Mesh.Generation;
                }
                return new QueryLease(Mesh.Synchronization);
            }
            catch { Mesh.Synchronization.ExitReadLock(); throw; }
        }

        private readonly struct QueryLease(ReaderWriterLockSlim gate) : IDisposable
        {
            public void Dispose() => gate.ExitReadLock();
        }

        private DetourNavMeshQuery(DetourNavMesh mesh, IntPtr query)
        {
            Mesh = mesh;
            _query = query;
            _generation = mesh.Generation;
        }

        public IntPtr Handle
        {
            get
            {
                using var lease = Acquire();
                return _query;
            }
        }

        public DetourNavMesh Mesh { get; }

        public bool TryGetConnectivityComponent(Vector3 position, Vector3 halfExtents, ReadOnlySpan<EDtPolyFlags> filters,
            ulong revision, out ulong component, out bool complete)
        {
            using var lease = Acquire();
            Span<float> point = stackalloc float[3];
            Span<float> extents = stackalloc float[3];
            RecastCoords.FillRecastFloats(position, point);
            RecastCoords.FillRecastFloats(halfExtents, extents);
            bool success = DetourNative.GetConnectivityComponent(_query, point, extents, filters, revision, out component, out int exhaustive).Succeeded();
            complete = exhaustive != 0;
            return success;
        }

        internal static DetourNavMeshQuery Create(DetourNavMesh mesh)
        {
            IntPtr query = IntPtr.Zero;

            if (!DetourNative.CreateNavMeshQuery(mesh.Handle, ref query) || query == IntPtr.Zero)
                throw new InvalidOperationException("Failed to create navmesh query.");

            return new(mesh, query);
        }

        public PathQueryResult PathStraight(
            Vector3 start,
            Vector3 end,
            Vector3 halfExtents,
            ReadOnlySpan<EDtPolyFlags> filters,
            EDtStraightPathOptions options,
            Span<Vector3> outPositions,
            Span<EDtPolyFlags> outFlags)
        {
            using var lease = Acquire();

            Span<float> startFloats = stackalloc float[3];
            Span<float> endFloats = stackalloc float[3];
            Span<float> extents = stackalloc float[3];
            RecastCoords.FillRecastFloats(start, startFloats);
            RecastCoords.FillRecastFloats(end, endFloats);
            RecastCoords.FillRecastFloats(halfExtents, extents);

            float[] rentedBuffer = ArrayPool<float>.Shared.Rent(MAX_POLY * 3);
            EDtPolyFlags[] rentedFlags = ArrayPool<EDtPolyFlags>.Shared.Rent(MAX_POLY);

            try
            {
                Span<float> buffer = rentedBuffer.AsSpan(0, MAX_POLY * 3);
                Span<EDtPolyFlags> flags = rentedFlags.AsSpan(0, MAX_POLY);

                EDtStatus status = DetourNative.PathStraight(
                    _query, startFloats, endFloats, extents, filters, options,
                    out int pointCount, buffer, flags);

                if (!status.Succeeded())
                    return new(status, 0);

                if (outPositions.Length < pointCount || outFlags.Length < pointCount)
                    return new(status | EDtStatus.DT_BUFFER_TOO_SMALL, pointCount);

                for (int i = 0; i < pointCount; i++)
                {
                    outPositions[i] = RecastCoords.FromRecastFloats(buffer.Slice(i * 3, 3));
                    outFlags[i] = flags[i];
                }

                return new(status, pointCount);
            }
            finally
            {
                ArrayPool<float>.Shared.Return(rentedBuffer);
                ArrayPool<EDtPolyFlags>.Shared.Return(rentedFlags);
            }
        }

        public Vector3? MoveAlongSurface(Vector3 start, Vector3 end, Vector3 halfExtents, ReadOnlySpan<EDtPolyFlags> filters)
        {
            using var lease = Acquire();

            Span<float> startFloats = stackalloc float[3];
            Span<float> endFloats = stackalloc float[3];
            Span<float> extents = stackalloc float[3];
            Span<float> outVec = stackalloc float[3];
            RecastCoords.FillRecastFloats(start, startFloats);
            RecastCoords.FillRecastFloats(end, endFloats);
            RecastCoords.FillRecastFloats(halfExtents, extents);

            EDtStatus status = DetourNative.MoveAlongSurface(_query, startFloats, endFloats, extents, filters, outVec);
            return status.Succeeded() ? RecastCoords.FromRecastFloats(outVec) : null;
        }

        public Vector3? FindRandomPointAroundCircle(Vector3 center, float radius, Vector3 halfExtents, ReadOnlySpan<EDtPolyFlags> filters)
        {
            using var lease = Acquire();

            Span<float> centerFloats = stackalloc float[3];
            Span<float> extents = stackalloc float[3];
            Span<float> outVec = stackalloc float[3];
            RecastCoords.FillRecastFloats(center, centerFloats);
            RecastCoords.FillRecastFloats(halfExtents, extents);

            EDtStatus status = DetourNative.FindRandomPointAroundCircle(
                _query, centerFloats, radius * RecastCoords.ConversionFactor, extents, filters, outVec);

            return status.Succeeded() ? RecastCoords.FromRecastFloats(outVec) : null;
        }

        public Vector3? FindClosestPoint(Vector3 center, Vector3 halfExtents, ReadOnlySpan<EDtPolyFlags> filters)
        {
            using var lease = Acquire();

            Span<float> centerFloats = stackalloc float[3];
            Span<float> extents = stackalloc float[3];
            Span<float> outVec = stackalloc float[3];
            RecastCoords.FillRecastFloats(center, centerFloats);
            RecastCoords.FillRecastFloats(halfExtents, extents);

            EDtStatus status = DetourNative.FindClosestPoint(_query, centerFloats, extents, filters, outVec);
            return status.Succeeded() ? RecastCoords.FromRecastFloats(outVec) : null;
        }

        public Vector3? FindClosestPointInBox(
            Vector3 boxCenter,
            Vector3 boxExtents,
            Vector3 referencePos,
            ReadOnlySpan<EDtPolyFlags> filters)
        {
            using var lease = Acquire();

            Span<float> centerArr = stackalloc float[3];
            Span<float> extentsArr = stackalloc float[3];
            Span<float> refPosArr = stackalloc float[3];
            Span<float> outVec = stackalloc float[3];
            RecastCoords.FillRecastFloats(boxCenter, centerArr);
            RecastCoords.FillRecastFloats(boxExtents, extentsArr);
            RecastCoords.FillRecastFloats(referencePos, refPosArr);

            EDtStatus status = DetourNative.FindClosestPointInBox(
                _query, centerArr, extentsArr, refPosArr, filters, outVec);

            return status.Succeeded() ? RecastCoords.FromRecastFloats(outVec) : null;
        }

        public Vector3? FindClosestPointInBounds(
            Vector3 origin,
            Vector3 minOffset,
            Vector3 maxOffset,
            ReadOnlySpan<EDtPolyFlags> filters)
        {
            if (minOffset.X > maxOffset.X || minOffset.Y > maxOffset.Y || minOffset.Z > maxOffset.Z)
                throw new ArgumentException("minOffset must be <= maxOffset in all components");

            Vector3 relativeCenter = (minOffset + maxOffset) * 0.5f;
            Vector3 worldCenter = origin + relativeCenter;
            Vector3 extents = (maxOffset - minOffset) * 0.5f;
            return FindClosestPointInBox(worldCenter, extents, origin, filters);
        }

        public Vector3? FindHighestPointInBox(
            Vector3 boxCenter,
            Vector3 boxExtents,
            Vector3 referencePos,
            ReadOnlySpan<EDtPolyFlags> filters)
        {
            using var lease = Acquire();

            Span<float> centerFloats = stackalloc float[3];
            Span<float> extents = stackalloc float[3];
            Span<float> referenceFloats = stackalloc float[3];
            Span<float> outVec = stackalloc float[3];
            RecastCoords.FillRecastFloats(boxCenter, centerFloats);
            RecastCoords.FillRecastFloats(boxExtents, extents);
            RecastCoords.FillRecastFloats(referencePos, referenceFloats);

            EDtStatus status = DetourNative.FindHighestPointInBox(
                _query, centerFloats, extents, referenceFloats, filters, outVec);

            return status.Succeeded() ? RecastCoords.FromRecastFloats(outVec) : null;
        }

        public bool HasLineOfSight(Vector3 start, Vector3 end, Vector3 halfExtents, ReadOnlySpan<EDtPolyFlags> filters)
        {
            using var lease = Acquire();

            Span<float> startFloats = stackalloc float[3];
            Span<float> endFloats = stackalloc float[3];
            Span<float> extents = stackalloc float[3];
            Span<float> outVec = stackalloc float[3];
            RecastCoords.FillRecastFloats(start, startFloats);
            RecastCoords.FillRecastFloats(end, endFloats);
            RecastCoords.FillRecastFloats(halfExtents, extents);

            EDtStatus status = DetourNative.HasLineOfSight(
                _query, startFloats, endFloats, extents, filters, out bool hasLos, outVec);

            return status.Succeeded() && hasLos;
        }

        public bool TryGetPolyAt(
            Vector3 center,
            Vector3 halfExtents,
            ReadOnlySpan<EDtPolyFlags> filters,
            out ulong polyRef,
            out Vector3 point)
        {
            using var lease = Acquire();

            Span<float> centerFloats = stackalloc float[3];
            Span<float> extents = stackalloc float[3];
            Span<float> outVec = stackalloc float[3];
            RecastCoords.FillRecastFloats(center, centerFloats);
            RecastCoords.FillRecastFloats(halfExtents, extents);

            EDtStatus status = DetourNative.GetPolyAt(_query, centerFloats, extents, filters, out polyRef, outVec);

            if (!status.Succeeded() || polyRef == 0)
            {
                point = default;
                polyRef = 0;
                return false;
            }

            point = RecastCoords.FromRecastFloats(outVec);
            return true;
        }

        public int GetPolysInBox(
            Vector3 center,
            Vector3 halfExtents,
            ReadOnlySpan<EDtPolyFlags> filters,
            Span<ulong> polyRefs)
        {
            using var lease = Acquire();

            Span<float> centerFloats = stackalloc float[3];
            Span<float> extents = stackalloc float[3];
            RecastCoords.FillRecastFloats(center, centerFloats);
            RecastCoords.FillRecastFloats(halfExtents, extents);

            EDtStatus status = DetourNative.GetPolysInBox(
                _query, centerFloats, extents, filters, polyRefs, out int count, polyRefs.Length);

            if (!status.Succeeded() || count <= 0)
                return 0;

            return count;
        }

        public bool TryGetPolyVertices(ulong polyRef, Span<Vector3> vertices, out int vertexCount, out EDtPolyFlags flags)
        {
            using var lease = Acquire();

            const int maxDetourVertices = 12;
            Span<float> nativeVertices = stackalloc float[maxDetourVertices * 3];
            EDtStatus status = DetourNative.GetPolyVertices(
                Mesh.Handle, polyRef, nativeVertices, out vertexCount, maxDetourVertices, out flags);

            if (!status.Succeeded() || vertexCount <= 0 || vertices.Length < vertexCount)
            {
                vertexCount = 0;
                return false;
            }

            for (int i = 0; i < vertexCount; ++i)
                vertices[i] = RecastCoords.FromRecastFloats(nativeVertices.Slice(i * 3, 3));

            return true;
        }

        public void Dispose()
        {
            lock (Mesh.SyncRoot)
            {
                if (_disposed)
                    return;

                if (_query != IntPtr.Zero)
                {
                    DetourNative.FreeNavMeshQuery(_query);
                    _query = IntPtr.Zero;
                }

                _disposed = true;
                GC.SuppressFinalize(this);
            }
        }
    }

    public readonly record struct PathQueryResult(EDtStatus Status, int PointCount)
    {
        public bool Success => Status.Succeeded();
        public bool Partial => Status.IsPartial();
        public bool BufferTooSmall => (Status & EDtStatus.DT_BUFFER_TOO_SMALL) != 0;
    }
}
