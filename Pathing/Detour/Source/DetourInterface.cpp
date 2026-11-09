#include "DetourInterface.hpp"
#include <cfloat>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <DetourAlloc.h>
#include <DetourCommon.h>
#include <DetourNavMesh.h>
#include <DetourNavMeshQuery.h>
#include <DetourStatus.h>
#include <functional>
#include <random>
#include <mutex>
#include <unordered_map>
#include <vector>
#include <algorithm>
#include <cmath>

namespace
{
bool ProjectGroundHeight(dtNavMeshQuery* query, dtPolyRef ref, float* point)
{
    if (!ref) return false;
    float height;
    if (dtStatusSucceed(query->getPolyHeight(ref, point, &height)))
    {
        point[1] = height;
        return true;
    }
    // getPolyHeight can reject an exact polygon edge. closestPointOnPoly
    // samples the detailed boundary in that case, unlike the funnel's
    // coarse polygon-boundary height.
    float nearest[3];
    if (dtStatusSucceed(query->closestPointOnPoly(ref, point, nearest, nullptr))
        && dtVdist2DSqr(point, nearest) <= 1.0f / (256.0f * 256.0f))
    {
        point[1] = nearest[1];
        return true;
    }
    return false;
}

// Detour's float ray/edge intersection can fail on very short steps at large
// coordinates. Prove the same straight segment against a filtered ground-only
// corridor using double-precision convex clipping. A curved route around an
// obstacle, a disconnected island, and an off-mesh jump cannot satisfy this.
bool StraightGroundCorridor(dtNavMeshQuery* query, const float* start, const float* end,
    const float* extents, const dtQueryFilter& filter)
{
    if (dtVdist2DSqr(start, end) > 32.0f * 32.0f) return false;
    dtPolyRef from = 0, to = 0;
    float first[3], last[3];
    if (dtStatusFailed(query->findNearestPoly(start, extents, &filter, &from, first)) || !from
        || dtStatusFailed(query->findNearestPoly(end, extents, &filter, &to, last)) || !to) return false;
    // Only correct floating-point edge drift (one eighth of a game unit), never
    // use the much wider nearest-polygon search box to bridge missing terrain.
    constexpr float snap = 1.0f / 256.0f;
    if (dtVdist2DSqr(first, start) > snap * snap || dtVdist2DSqr(last, end) > snap * snap) return false;
    dtPolyRef corridor[64]; int count = 0;
    const auto status = query->findPath(from, to, first, last, &filter, corridor, &count, 64);
    if (dtStatusFailed(status) || count == 0 || corridor[count - 1] != to) return false;
    const dtNavMesh* mesh = query->getAttachedNavMesh();
    double covered = 0;
    for (int i = 0; i < count; ++i)
    {
        const dtMeshTile* tile = nullptr; const dtPoly* poly = nullptr;
        if (dtStatusFailed(mesh->getTileAndPolyByRef(corridor[i], &tile, &poly))
            || poly->getType() != DT_POLYTYPE_GROUND || !filter.passFilter(corridor[i], tile, poly)) return false;
        double area = 0;
        for (int edge = 0; edge < poly->vertCount; ++edge)
        {
            const float* a = &tile->verts[poly->verts[edge] * 3];
            const float* b = &tile->verts[poly->verts[(edge + 1) % poly->vertCount] * 3];
            area += (double)a[0] * b[2] - (double)b[0] * a[2];
        }
        if (area == 0) return false;
        const double orientation = area > 0 ? 1 : -1;
        double enter = 0, leave = 1;
        for (int edge = 0; edge < poly->vertCount; ++edge)
        {
            const float* a = &tile->verts[poly->verts[edge] * 3];
            const float* b = &tile->verts[poly->verts[(edge + 1) % poly->vertCount] * 3];
            const double x = (double)b[0] - a[0], y = (double)b[2] - a[2];
            // Float packet coordinates can land just beyond an edge after conversion.
            // Bound the clipping tolerance in distance (not in t), at 0.125 game units.
            const double offset = orientation * (x * ((double)first[2] - a[2]) - y * ((double)first[0] - a[0]))
                + snap * std::sqrt(x * x + y * y);
            const double slope = orientation * (x * ((double)last[2] - first[2]) - y * ((double)last[0] - first[0]));
            if (std::abs(slope) < 1e-12)
            {
                if (offset < -1e-7) return false;
            }
            else if (slope > 0) enter = std::max(enter, -offset / slope);
            else leave = std::min(leave, -offset / slope);
        }
        if (enter > leave + 1e-7 || enter > covered + 1e-7 || leave < -1e-7) return false;
        covered = std::max(covered, leave);
    }
    return covered >= 1.0 - 1e-7;
}

struct ConnectivityCache
{
	std::uint64_t revision = 0;
	unsigned short include = 0, exclude = 0;
	bool complete = false;
	std::unordered_map<dtPolyRef, dtPolyRef> components;
};
std::mutex connectivityMutex;
std::unordered_map<const dtNavMesh*, ConnectivityCache> connectivity;

void BuildConnectivity(const dtNavMesh* mesh, const dtQueryFilter& filter, ConnectivityCache& cache)
{
	struct Polygon { dtPolyRef ref; const dtMeshTile* tile; const dtPoly* poly; };
	std::vector<Polygon> polygons;
	std::vector<unsigned int> parents;
	std::unordered_map<dtPolyRef, unsigned int> indices;
	cache.complete = true;
	for (int slot = 0; slot < mesh->getMaxTiles(); ++slot)
	{
		const dtMeshTile* tile = mesh->getTile(slot);
		if (!tile || !tile->header) continue;
		const dtPolyRef base = mesh->getPolyRefBase(tile);
		for (int i = 0; i < tile->header->polyCount; ++i)
		{
			const dtPoly* poly = &tile->polys[i];
			const dtPolyRef ref = base | static_cast<dtPolyRef>(i);
			if (!filter.passFilter(ref, tile, poly)) continue;
			if (poly->getType() == DT_POLYTYPE_OFFMESH_CONNECTION) { cache.complete = false; continue; }
			const auto index = static_cast<unsigned int>(polygons.size());
			indices.emplace(ref, index);
			polygons.push_back({ref, tile, poly});
			parents.push_back(index);
		}
	}
	auto root = [&](unsigned int node)
	{
		while (parents[node] != node)
		{
			parents[node] = parents[parents[node]];
			node = parents[node];
		}
		return node;
	};
	for (unsigned int i = 0; i < polygons.size(); ++i)
	{
		const auto& current = polygons[i];
		for (unsigned int linkIndex = current.poly->firstLink; linkIndex != DT_NULL_LINK; linkIndex = current.tile->links[linkIndex].next)
		{
			const dtLink& link = current.tile->links[linkIndex];
			const auto neighborIndex = indices.find(link.ref);
			if (neighborIndex == indices.end()) continue;
			const auto& neighbor = polygons[neighborIndex->second];
			bool reverse = false;
			for (unsigned int back = neighbor.poly->firstLink; back != DT_NULL_LINK; back = neighbor.tile->links[back].next)
				if (neighbor.tile->links[back].ref == current.ref) { reverse = true; break; }
			// Only bidirectional ground links prove a component. Directed/off-mesh
			// connections remain available to the ordinary path-search fallback.
			if (!reverse) { cache.complete = false; continue; }
			unsigned int a = root(i), b = root(neighborIndex->second);
			if (a != b) parents[b] = a;
		}
	}
	cache.components.clear();
	cache.components.reserve(polygons.size());
	for (unsigned int i = 0; i < polygons.size(); ++i)
		cache.components.emplace(polygons[i].ref, polygons[root(i)].ref);
}
}

// RAII helper
struct RAII
{
	std::function<void()> cleaner;
	RAII(std::function<void()> cleaner) : cleaner(cleaner) {}
	~RAII() { this->cleaner(); }
};

// missing from Detour?
struct dtNavMeshSetHeader
{
	std::int32_t magic;
	std::int32_t version;
	std::int32_t numTiles;
	dtNavMeshParams params;
};

struct dtNavMeshTileHeader
{
	dtTileRef ref;
	std::int32_t size;
};

DLLEXPORT bool LoadNavMesh(char const *file, dtNavMesh **const mesh)
{
	// load the file
	auto fp = std::fopen(file, "rb");
	if (!fp)
		return false;

	// scope for fp closing
	{
		auto _fpRAII = RAII([=]
							{ std::fclose(fp); });

		dtNavMeshSetHeader header;
		fread(&header, sizeof(header), 1, fp);

		if (header.magic != 0x4d534554 || header.version != 1)
			return false;

		// init mesh and query
		*mesh = dtAllocNavMesh();
		auto status = (*mesh)->init(&header.params);
		if (dtStatusFailed(status))
		{
			dtFreeNavMesh(*mesh);
			*mesh = nullptr;
			return false;
		}
		if (header.numTiles > 0)
		{
			auto tileIdx = 0;
			while (tileIdx < header.numTiles)
			{
				dtNavMeshTileHeader tileHeader;
				fread(&tileHeader, sizeof(tileHeader), 1, fp);
				void *data;
				if (tileHeader.ref == 0 || tileHeader.size == 0 || (data = dtAlloc(tileHeader.size, DT_ALLOC_PERM)) == 0)
					break;
				memset(data, 0, tileHeader.size);
				fread(data, tileHeader.size, 1, fp);
				(*mesh)->addTile((unsigned char *)data, tileHeader.size, 1, tileHeader.ref, nullptr);
				tileIdx += 1;
			}
		}
	}
	return true;
}

DLLEXPORT bool FreeNavMesh(dtNavMesh *meshPtr)
{
	if (meshPtr)
	{
		std::lock_guard<std::mutex> guard(connectivityMutex);
		connectivity.erase(meshPtr);
		dtFreeNavMesh(meshPtr);
	}
	return true;
}

DLLEXPORT dtStatus GetConnectivityComponent(dtNavMeshQuery* query, float position[], float extents[],
	dtPolyFlags flags[], std::uint64_t revision, dtPolyRef* component, int* complete)
{
	if (!query || !component || !complete) return DT_FAILURE | DT_INVALID_PARAM;
	*component = 0;
	*complete = 0;
	dtQueryFilter filter;
	filter.setIncludeFlags(flags[0]);
	filter.setExcludeFlags(flags[1]);
	dtPolyRef ref = 0;
	const dtStatus status = query->findNearestPoly(position, extents, &filter, &ref, nullptr);
	if (dtStatusFailed(status) || !ref) return DT_FAILURE;
	const dtNavMesh* mesh = query->getAttachedNavMesh();
	std::lock_guard<std::mutex> guard(connectivityMutex);
	auto& cache = connectivity[mesh];
	if (cache.revision != revision || cache.include != flags[0] || cache.exclude != flags[1])
	{
		BuildConnectivity(mesh, filter, cache);
		cache.revision = revision;
		cache.include = flags[0];
		cache.exclude = flags[1];
	}
	const auto found = cache.components.find(ref);
	if (found == cache.components.end()) return DT_FAILURE;
	*component = found->second;
	*complete = cache.complete ? 1 : 0;
	return DT_SUCCESS;
}

DLLEXPORT bool CreateNavMeshQuery(dtNavMesh *mesh, dtNavMeshQuery **const query)
{
	*query = dtAllocNavMeshQuery();
	auto status = (*query)->init(mesh, MAX_NODES);
	if (dtStatusFailed(status))
	{
		dtFreeNavMeshQuery(*query);
		*query = nullptr;
		return false;
	}
	return true;
}

DLLEXPORT bool FreeNavMeshQuery(dtNavMeshQuery *queryPtr)
{
	if (queryPtr)
		dtFreeNavMeshQuery(queryPtr);
	return true;
}

DLLEXPORT dtStatus PathStraight(dtNavMeshQuery *query, float start[], float end[], float polyPickExt[], dtPolyFlags queryFilter[], dtStraightPathOptions pathOptions, int *pointCount, float *pointBuffer, dtPolyFlags *pointFlags)
{
	*pointCount = 0;

	dtPolyRef startRef;
	dtPolyRef endRef;
	dtQueryFilter filter;
	filter.setIncludeFlags(queryFilter[0]);
	filter.setExcludeFlags(queryFilter[1]);

	dtStatus status;

	if (dtStatusSucceed(status = query->findNearestPoly(start, polyPickExt, &filter, &startRef, nullptr)) &&
		dtStatusSucceed(status = query->findNearestPoly(end, polyPickExt, &filter, &endRef, nullptr)))
	{
		int npolys = 0;
		dtPolyRef polys[MAX_POLY];
		dtStatus pathStatus = query->findPath(startRef, endRef, start, end, &filter, polys, &npolys, MAX_POLY);

		if (npolys <= 0)
			return pathStatus;

		if (dtStatusSucceed(pathStatus))
		{
			// Partial if findPath said so, OR if the last polygon found is not the target endRef.
			bool isPartialPath = (pathStatus & DT_PARTIAL_RESULT) != 0;
			if (polys[npolys - 1] != endRef)
				isPartialPath = true;

			// Keep the endpoints of every off-mesh polygon in this corridor.
			// findStraightPath's semantic flag only identifies the start of an
			// off-mesh connection and can be lost when the same endpoint is
			// emitted again as an ALL_CROSSINGS portal. The managed pathfinder
			// needs both ends marked as Jump so a multi-stage ladder is treated
			// as one continuous traversal.
			struct OffMeshEndpoints { float start[3]; float end[3]; };
			std::vector<OffMeshEndpoints> offMeshEndpoints;
			const dtNavMesh* attachedMesh = query->getAttachedNavMesh();
			for (int i = 0; i < npolys; ++i)
			{
				const dtOffMeshConnection* connection = attachedMesh->getOffMeshConnectionByRef(polys[i]);
				if (!connection)
					continue;

				OffMeshEndpoints endpoints;
				std::memcpy(endpoints.start, connection->pos, sizeof(endpoints.start));
				std::memcpy(endpoints.end, connection->pos + 3, sizeof(endpoints.end));
				offMeshEndpoints.push_back(endpoints);
			}

			dtPolyRef straightPathPolys[MAX_POLY];
			unsigned char straightPathFlags[MAX_POLY];
			status = query->findStraightPath(start, end, polys, npolys, pointBuffer, straightPathFlags, straightPathPolys, pointCount, MAX_POLY, pathOptions);

			if (dtStatusSucceed(status) && (*pointCount > 0))
			{
				for (int i = 0; i < *pointCount; ++i)
				{
					dtPolyRef ref = straightPathPolys[i];

					// Fall back to closest known corridor poly if ref is null.
					if (ref == 0)
						ref = (i == 0) ? polys[0] : polys[npolys - 1];

					unsigned short flags = 0;
					if (ref != 0)
						query->getAttachedNavMesh()->getPolyFlags(ref, &flags);

					// findStraightPath exposes off-mesh crossings separately from
					// the polygon reference. The reference at an intermediate
					// ladder endpoint is often the ground polygon, so looking only
					// at its stored flags loses the Jump marker. Preserve the
					// connection marker for the managed pathfinder.
					if ((straightPathFlags[i] & DT_STRAIGHTPATH_OFFMESH_CONNECTION) != 0)
						flags |= 0x08; // EDtPolyFlags.Jump

					for (const OffMeshEndpoints& endpoints : offMeshEndpoints)
					{
						const float* point = &pointBuffer[i * 3];
						auto nearEndpoint = [point](const float* endpoint)
						{
							const float dx = point[0] - endpoint[0];
							const float dy = point[1] - endpoint[1];
							const float dz = point[2] - endpoint[2];
							// Recast may snap an off-mesh endpoint to the nearest
							// walkable floor by up to walkableClimb (0.9 units in
							// Recast space). Keep a small margin for that snap.
							return dx * dx + dy * dy + dz * dz <= 1.25f * 1.25f;
						};

						if (nearEndpoint(endpoints.start) || nearEndpoint(endpoints.end))
						{
							flags |= 0x08; // EDtPolyFlags.Jump
							break;
						}
					}

					// Funnel heights interpolate polygon boundaries, not the detailed
					// ground. Ground waypoints must use the same surface as movement;
					// otherwise a bot can keep seeking a corner below a steep slope.
					if ((flags & 0x08) == 0 && ref != 0)
						ProjectGroundHeight(query, ref, &pointBuffer[i * 3]);
					pointFlags[i] = (dtPolyFlags) flags;
				}

				return isPartialPath ? (DT_SUCCESS | DT_PARTIAL_RESULT) : DT_SUCCESS;
			}
		}
		else
			status = pathStatus;
	}

	return status;
}

DLLEXPORT dtStatus MoveAlongSurface(dtNavMeshQuery* query, float start[], float end[], float polyPickExt[], dtPolyFlags queryFilter[], float* outputVector)
{
	dtQueryFilter filter;
	filter.setIncludeFlags(queryFilter[0]);
	filter.setExcludeFlags(queryFilter[1]);

	dtPolyRef startRef;
	dtStatus status = query->findNearestPoly(start, polyPickExt, &filter, &startRef, nullptr);

	if (dtStatusFailed(status))
		return status;

	float resultPos[3];
	dtPolyRef visited[16];
	int nvisited = 0;

	status = query->moveAlongSurface(startRef, start, end, &filter, resultPos, visited, &nvisited, 16);

	// A straight-path corner can lie exactly on a shared polygon vertex. The local
	// surface search may classify that endpoint outside every incident polygon and
	// return a distant wall instead, especially at large world coordinates. A
	// successful mesh raycast proves the requested straight segment is traversable;
	// use it only when the surface search failed to reach the requested XY point.
	if (dtStatusSucceed(status) && dtVdist2DSqr(resultPos, end) > 0.001f * 0.001f)
	{
		dtRaycastHit hit{};
		const dtStatus rayStatus = query->raycast(startRef, start, end, &filter, 0, &hit, 0);
		if ((dtStatusSucceed(rayStatus) && hit.t >= 1.0f) || StraightGroundCorridor(query, start, end, polyPickExt, filter))
			dtVcopy(resultPos, end);
	}

	if (dtStatusSucceed(status))
	{
		// Detour explicitly does not project moveAlongSurface's Y coordinate.
		// Follow the detailed ground rather than accumulating height error from
		// the straight-path chord until nearest-poly selection changes floors.
		dtPolyRef ground = nvisited > 0 ? visited[nvisited - 1] : startRef;
		if (!ProjectGroundHeight(query, ground, resultPos))
		{
			float nearest[3];
			const float tightExtents[] = {1.0f / 256.0f, polyPickExt[1], 1.0f / 256.0f};
			if (dtStatusSucceed(query->findNearestPoly(resultPos, tightExtents, &filter, &ground, nearest)) && ground
				&& dtVdist2DSqr(nearest, resultPos) <= 1.0f / (256.0f * 256.0f))
				resultPos[1] = nearest[1];
		}
		dtVcopy(outputVector, resultPos);
	}

	return status;
}

thread_local std::mt19937 rngMt = std::mt19937(std::random_device{}());
thread_local std::uniform_real_distribution<float> rng(0.0f, 1.0f);

float frand()
{
	return rng(rngMt);
}

DLLEXPORT dtStatus FindRandomPointAroundCircle(dtNavMeshQuery *query, float center[], float radius, float polyPickExt[], dtPolyFlags queryFilter[], float *outputVector)
{
	dtQueryFilter filter;
	filter.setIncludeFlags(queryFilter[0]);
	filter.setExcludeFlags(queryFilter[1]);
	dtPolyRef centerRef;
	auto status = query->findNearestPoly(center, polyPickExt, &filter, &centerRef, nullptr);
	if (dtStatusSucceed(status))
	{
		dtPolyRef outRef;
		status = query->findRandomPointAroundCircle(centerRef, center, radius, &filter, frand, &outRef, outputVector);
	}
	return status;
}

DLLEXPORT dtStatus FindClosestPoint(dtNavMeshQuery *query, float center[], float polyPickExt[], dtPolyFlags queryFilter[], float *outputVector)
{
	dtQueryFilter filter;
	filter.setIncludeFlags(queryFilter[0]);
	filter.setExcludeFlags(queryFilter[1]);
	dtPolyRef centerRef;
	auto status = query->findNearestPoly(center, polyPickExt, &filter, &centerRef, nullptr);
	if (dtStatusSucceed(status))
		status = query->closestPointOnPoly(centerRef, center, outputVector, nullptr);
	return status;
}

DLLEXPORT dtStatus FindClosestPointInBox(dtNavMeshQuery *query, float boxCenter[], float boxExtents[], float referencePos[], dtPolyFlags queryFilter[], float *outputVector)
{
	constexpr int MAX_POLYS = 32; // This limit can easily be reached, but this function shouldn't be used for large boxes.

	dtQueryFilter filter;
	filter.setIncludeFlags(queryFilter[0]);
	filter.setExcludeFlags(queryFilter[1]);

	dtPolyRef polys[MAX_POLYS];
	int polyCount = 0;

	// Find all polygons overlapping the box.
	dtStatus status = query->queryPolygons(boxCenter, boxExtents, &filter, polys, &polyCount, MAX_POLYS);

	// Preserve detail flags from the query status.
	dtStatus detailFlags = status & DT_STATUS_DETAIL_MASK;

	if (dtStatusSucceed(status) && polyCount > 0)
	{
		float minDistSq = FLT_MAX;
		bool found = false;
		float tempVec[3];
		float boxMin[3];
		float boxMax[3];

		for (int axis = 0; axis < 3; ++axis)
		{
			// Small tolerance to handle potential floating point errors on the edges.
			constexpr float BOX_TOLERANCE = 1e-4f;
			boxMin[axis] = boxCenter[axis] - boxExtents[axis] - BOX_TOLERANCE;
			boxMax[axis] = boxCenter[axis] + boxExtents[axis] + BOX_TOLERANCE;
		}

		for (int i = 0; i < polyCount; ++i)
		{
			// Find closest point on this specific polygon.
			query->closestPointOnPoly(polys[i], referencePos, tempVec, nullptr);

			bool isInsideBox = true;
			for (int axis = 0; axis < 3; ++axis)
			{
				if (tempVec[axis] < boxMin[axis] || tempVec[axis] > boxMax[axis])
				{
					isInsideBox = false;
					break;
				}
			}

			if (!isInsideBox)
				continue; // Point is on a valid polygon, but the point itself is outside our volume.

			// Check distance.
			float dx = tempVec[0] - referencePos[0];
			float dy = tempVec[1] - referencePos[1];
			float dz = tempVec[2] - referencePos[2];
			float dSq = dx * dx + dy * dy + dz * dz;

			if (dSq < minDistSq)
			{
				minDistSq = dSq;
				dtVcopy(outputVector, tempVec);
				found = true;
			}
		}

		if (found)
			return DT_SUCCESS | detailFlags;
	}

	return DT_FAILURE | detailFlags;
}

class dtHighestPointQuery : public dtPolyQuery
{
	const dtNavMeshQuery* m_query;
	const float* m_referencePos;
	const float* m_boxMin;
	const float* m_boxMax;
	float m_highest[3]{};
	bool m_found = false;

public:
	dtHighestPointQuery(const dtNavMeshQuery* query, const float* referencePos, const float* boxMin, const float* boxMax)
		: m_query(query), m_referencePos(referencePos), m_boxMin(boxMin), m_boxMax(boxMax)
	{
	}

	void process(const dtMeshTile* tile, dtPoly** polys, dtPolyRef* refs, int count) override
	{
		dtIgnoreUnused(tile);
		for (int i = 0; i < count; ++i)
		{
			if (polys[i]->getType() != DT_POLYTYPE_GROUND)
				continue;

			float point[3];
			if (dtStatusFailed(m_query->closestPointOnPoly(refs[i], m_referencePos, point, nullptr)))
				continue;

			bool isInsideBox = true;
			for (int axis = 0; axis < 3; ++axis)
			{
				constexpr float BOX_TOLERANCE = 1e-4f;
				if (point[axis] < m_boxMin[axis] - BOX_TOLERANCE || point[axis] > m_boxMax[axis] + BOX_TOLERANCE)
				{
					isInsideBox = false;
					break;
				}
			}

			if (isInsideBox && (!m_found || point[1] > m_highest[1]))
			{
				dtVcopy(m_highest, point);
				m_found = true;
			}
		}
	}

	bool found() const { return m_found; }
	const float* highest() const { return m_highest; }
};

DLLEXPORT dtStatus FindHighestPointInBox(dtNavMeshQuery *query, float boxCenter[], float boxExtents[], float referencePos[], dtPolyFlags queryFilter[], float *outputVector)
{
	if (!query || !boxCenter || !boxExtents || !referencePos || !queryFilter || !outputVector)
		return DT_FAILURE | DT_INVALID_PARAM;

	dtQueryFilter filter;
	filter.setIncludeFlags(queryFilter[0]);
	filter.setExcludeFlags(queryFilter[1]);

	float boxMin[3];
	float boxMax[3];
	dtVsub(boxMin, boxCenter, boxExtents);
	dtVadd(boxMax, boxCenter, boxExtents);
	dtHighestPointQuery highestQuery(query, referencePos, boxMin, boxMax);
	dtStatus status = query->queryPolygons(boxCenter, boxExtents, &filter, &highestQuery);
	if (dtStatusFailed(status) || !highestQuery.found())
		return DT_FAILURE | (status & DT_STATUS_DETAIL_MASK);

	dtVcopy(outputVector, highestQuery.highest());
	return DT_SUCCESS | (status & DT_STATUS_DETAIL_MASK);
}

DLLEXPORT dtStatus HasLineOfSight(dtNavMeshQuery* query, float start[], float end[], float polyPickExt[], dtPolyFlags queryFilter[], bool *hasLos, float *outputVector)
{
	dtQueryFilter filter;
	filter.setIncludeFlags(queryFilter[0]);
	filter.setExcludeFlags(queryFilter[1]);

	dtPolyRef startRef;
	dtStatus status = query->findNearestPoly(start, polyPickExt, &filter, &startRef, nullptr);

	if (dtStatusFailed(status))
		return status;

	dtRaycastHit raycastHit{};
	status = query->raycast(startRef, start, end, &filter, 0, &raycastHit, 0);

	if (dtStatusSucceed(status))
	{
		outputVector[0] = start[0] + (end[0] - start[0]) * raycastHit.t;
		outputVector[1] = start[1] + (end[1] - start[1]) * raycastHit.t;
		outputVector[2] = start[2] + (end[2] - start[2]) * raycastHit.t;
		*hasLos = raycastHit.t > 1.0f - 1e-4f;
		if (!*hasLos && StraightGroundCorridor(query, start, end, polyPickExt, filter))
		{
			*hasLos = true;
			dtVcopy(outputVector, end);
		}
	}

	return status;
}

DLLEXPORT dtStatus UpdateFlags(dtNavMesh* navMesh, dtPolyRef polyRefs[], int polyCount, unsigned short flagsToRemove, unsigned short flagsToAdd)
{
	if (polyCount <= 0)
		return DT_SUCCESS;

	dtStatus status;
	std::vector<unsigned short> originalFlags;
	originalFlags.reserve(polyCount);

	for (int i = 0; i < polyCount; ++i)
	{
		unsigned short flags;
		status = navMesh->getPolyFlags(polyRefs[i], &flags);

		if (dtStatusFailed(status))
			return status;

		originalFlags.push_back(flags);
	}

	for (int i = 0; i < polyCount; ++i)
	{
		status = navMesh->setPolyFlags(polyRefs[i], (originalFlags[i] & ~flagsToRemove) | flagsToAdd);

		if (dtStatusFailed(status))
		{
			// Best-effort rollback.
			for (int j = 0; j < i; ++j)
				navMesh->setPolyFlags(polyRefs[j], originalFlags[j]);

			return status;
		}
	}

	return status;
}

DLLEXPORT dtStatus GetPolyAt(dtNavMeshQuery *query, float center[], float polyPickExt[], dtPolyFlags queryFilter[], dtPolyRef polyRef[], float *point)
{
	dtQueryFilter filter;
	filter.setIncludeFlags(queryFilter[0]);
	filter.setExcludeFlags(queryFilter[1]);
	return query->findNearestPoly(center, polyPickExt, &filter, polyRef, point);
}

DLLEXPORT dtStatus GetPolysInBox(dtNavMeshQuery *query, float center[], float polyPickExt[], dtPolyFlags queryFilter[], dtPolyRef polyRefs[], int *polyCount, int maxPolys)
{
	dtQueryFilter filter;
	filter.setIncludeFlags(queryFilter[0]);
	filter.setExcludeFlags(queryFilter[1]);
	return query->queryPolygons(center, polyPickExt, &filter, polyRefs, polyCount, maxPolys);
}

DLLEXPORT dtStatus GetPolyVertices(dtNavMesh *navMesh, dtPolyRef polyRef, float *vertices, int *vertexCount, int maxVertices, unsigned short *flags)
{
	if (!navMesh || !polyRef || !vertices || !vertexCount || maxVertices <= 0)
		return DT_FAILURE | DT_INVALID_PARAM;

	const dtMeshTile *tile = nullptr;
	const dtPoly *poly = nullptr;
	dtStatus status = navMesh->getTileAndPolyByRef(polyRef, &tile, &poly);
	if (dtStatusFailed(status))
		return status;

	if (poly->vertCount > maxVertices)
		return DT_FAILURE | DT_BUFFER_TOO_SMALL;

	for (int i = 0; i < poly->vertCount; ++i)
	{
		const float *vertex = &tile->verts[poly->verts[i] * 3];
		vertices[i * 3] = vertex[0];
		vertices[i * 3 + 1] = vertex[1];
		vertices[i * 3 + 2] = vertex[2];
	}

	*vertexCount = poly->vertCount;
	if (flags)
		*flags = poly->flags;
	return DT_SUCCESS;
}
