#include "DetourInterface.hpp"
#include "DetourAlloc.h"
#include <cstring>
#include <map>
#include <tuple>
#include <vector>

static bool validTileSize(const dtMeshHeader& h, int size)
{
    const int counts[] = { h.vertCount, h.polyCount, h.maxLinkCount, h.detailMeshCount,
        h.detailVertCount, h.detailTriCount, h.bvNodeCount, h.offMeshConCount };
    const size_t strides[] = { sizeof(float)*3, sizeof(dtPoly), sizeof(dtLink), sizeof(dtPolyDetail),
        sizeof(float)*3, 4, sizeof(dtBVNode), sizeof(dtOffMeshConnection) };
    size_t expected = (sizeof(dtMeshHeader) + 3) & ~size_t(3);
    for (int i = 0; i < 8; ++i)
    {
        if (counts[i] < 0 || counts[i] > size) return false;
        expected += (size_t(counts[i]) * strides[i] + 3) & ~size_t(3);
        if (expected > size_t(size)) return false;
    }
    return expected == size_t(size) && h.vertCount > 0 && h.polyCount > 0 && h.maxLinkCount > 0 &&
        h.offMeshBase >= 0 && h.offMeshBase <= h.polyCount && h.offMeshConCount == h.polyCount - h.offMeshBase;
}

DLLEXPORT bool CloneNavMeshWithTiles(const dtNavMesh* mesh, const unsigned char* records, int length, dtNavMesh** result)
{
    if (!result) return false;
    *result = nullptr;
    if (!mesh || !records || length < 0) return false;
    using Key = std::tuple<int, int, int>;
    std::map<Key, std::vector<unsigned char>> changes;
    int offset = 0;
    while (offset < length)
    {
        if (length - offset < 16) return false;
        int fields[4];
        std::memcpy(fields, records + offset, 16);
        offset += 16;
        const int size = fields[3];
        if (size < 0 || size > length - offset || (size && size < (int)sizeof(dtMeshHeader))) return false;
        Key key(fields[0], fields[1], fields[2]);
        if (changes.count(key)) return false;
        if (size)
        {
            dtMeshHeader header;
            std::memcpy(&header, records + offset, sizeof(header));
            if (header.magic != DT_NAVMESH_MAGIC || header.version != DT_NAVMESH_VERSION ||
                header.x != fields[0] || header.y != fields[1] || header.layer != fields[2] ||
                !validTileSize(header, size)) return false;
        }
        changes.emplace(key, std::vector<unsigned char>(records + offset, records + offset + size));
        offset += size;
    }

    dtNavMesh* next = dtAllocNavMesh();
    if (!next) return false;
    auto fail = [&]() { dtFreeNavMesh(next); return false; };
    if (dtStatusFailed(next->init(mesh->getParams()))) return fail();
    auto add = [&](const unsigned char* data, int size, dtTileRef ref)
    {
        unsigned char* copy = (unsigned char*)dtAlloc(size, DT_ALLOC_PERM);
        if (!copy) return false;
        std::memcpy(copy, data, size);
        if (dtStatusFailed(next->addTile(copy, size, DT_TILE_FREE_DATA, ref, nullptr)))
        { dtFree(copy); return false; }
        return true;
    };
    // Preserve untouched references and flags (including closed doors).
    for (int i = 0; i < mesh->getMaxTiles(); ++i)
    {
        const dtMeshTile* tile = mesh->getTile(i);
        if (!tile || !tile->header) continue;
        const auto* h = tile->header;
        if (!changes.count(Key(h->x, h->y, h->layer)) &&
            !add(tile->data, tile->dataSize, mesh->getTileRef(tile))) return fail();
    }
    for (const auto& change : changes)
        if (!change.second.empty() && !add(change.second.data(), (int)change.second.size(), 0)) return fail();
    *result = next;
    return true;
}
