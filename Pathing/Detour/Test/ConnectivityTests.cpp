#include "DetourInterface.hpp"
#include "DetourNavMeshBuilder.h"
#include <iostream>
#include <stdexcept>
#include <cmath>

static void Require(bool value, const char* message)
{
    if (!value) throw std::runtime_error(message);
}

static dtNavMesh* Mesh()
{
    unsigned short vertices[] = {0,0,0, 0,0,10, 10,0,10, 10,0,0, 20,0,10, 20,0,0,
        30,0,10, 30,0,0, 50,0,0, 50,0,10, 60,0,10, 60,0,0};
    unsigned short polygons[] = {0,1,2,3, 0xffff,0xffff,1,0xffff,
        3,2,4,5, 0,0xffff,2,0xffff, 5,4,6,7, 1,0xffff,0xffff,0xffff,
        8,9,10,11, 0xffff,0xffff,0xffff,0xffff};
    unsigned short flags[] = {1,1,1,1};
    unsigned char areas[] = {0,0,0,0};
    dtNavMeshCreateParams parameters{};
    parameters.verts=vertices; parameters.vertCount=12; parameters.polys=polygons;
    parameters.polyCount=4; parameters.nvp=4; parameters.polyFlags=flags; parameters.polyAreas=areas;
    parameters.cs=1; parameters.ch=1; parameters.walkableHeight=2; parameters.walkableClimb=1;
    parameters.bmax[0]=60; parameters.bmax[1]=2; parameters.bmax[2]=10; parameters.buildBvTree=true;
    unsigned char* data=nullptr; int size=0;
    Require(dtCreateNavMeshData(&parameters,&data,&size),"Could not build connectivity fixture");
    dtNavMesh* mesh=dtAllocNavMesh();
    Require(dtStatusSucceed(mesh->init(data,size,DT_TILE_FREE_DATA)),"Could not initialize fixture");
    return mesh;
}

static dtPolyRef Component(dtNavMeshQuery* query, float x, std::uint64_t revision, int& complete, unsigned short exclude=0xc0)
{
    float position[]={x,0,5}, extents[]={0.1f,1,0.1f};
    dtPolyFlags flags[]={static_cast<dtPolyFlags>(ALL^DISABLED),static_cast<dtPolyFlags>(exclude)};
    dtPolyRef component=0;
    const auto status=GetConnectivityComponent(query,position,extents,flags,revision,&component,&complete);
    return dtStatusSucceed(status)?component:0;
}

static dtNavMesh* PrecisionMesh()
{
    unsigned short vertices[]={0,0,0, 0,0,100, 100,0,100, 100,0,0};
    unsigned short polygons[]={0,1,2, 0xffff,0xffff,1, 0,2,3, 0,0xffff,0xffff};
    unsigned short flags[]={1,1}; unsigned char areas[]={0,0};
    dtNavMeshCreateParams p{};p.verts=vertices;p.vertCount=4;p.polys=polygons;p.polyCount=2;p.nvp=3;
    p.polyFlags=flags;p.polyAreas=areas;p.cs=.2f;p.ch=.2f;p.walkableHeight=2;p.walkableClimb=1;
    p.bmin[0]=23400;p.bmin[2]=28400;p.bmax[0]=23420;p.bmax[1]=2;p.bmax[2]=28420;p.buildBvTree=true;
    unsigned char* data=nullptr;int size=0;Require(dtCreateNavMeshData(&p,&data,&size),"Precision fixture build failed");
    auto mesh=dtAllocNavMesh();Require(dtStatusSucceed(mesh->init(data,size,DT_TILE_FREE_DATA)),"Precision fixture init failed");return mesh;
}

static void PrecisionSteps()
{
    auto mesh=PrecisionMesh();dtNavMeshQuery* query=nullptr;Require(CreateNavMeshQuery(mesh,&query),"Precision query failed");
    dtPolyFlags flags[]={static_cast<dtPolyFlags>(1),static_cast<dtPolyFlags>(0xc0)};float extents[]={1,1,1};int falseFloatRays=0;
    for(int i=0;i<4000;i++)
    {
        float distance=1+(i%100)*.17f;
        float start[]={23400+distance,0,28400+distance};
        float angle=(i%37)*.17f;float end[]={start[0]+std::cos(angle)*.02f,0,start[2]+std::sin(angle)*.02f};
        dtPolyRef ref=0;dtQueryFilter filter;filter.setIncludeFlags(1);filter.setExcludeFlags(0xc0);
        query->findNearestPoly(start,extents,&filter,&ref,nullptr);dtRaycastHit hit{};
        query->raycast(ref,start,end,&filter,0,&hit,0);if(hit.t<1)falseFloatRays++;
        bool clear=false;float output[3];
        Require(dtStatusSucceed(HasLineOfSight(query,start,end,extents,flags,&clear,output))&&clear,"A short step on connected ground was rejected");
        Require(dtStatusSucceed(MoveAlongSurface(query,start,end,extents,flags,output)),"Precision surface query failed");
        Require(dtVdist2DSqr(output,end)<.0001f,"Precision surface did not reach the requested point");
    }
    const dtMeshTile* tile=static_cast<const dtNavMesh*>(mesh)->getTile(0);
    mesh->setPolyFlags(mesh->getPolyRefBase(tile)|1,0x81);
    float start[]={23405,0,28406},end[]={23406,0,28405},output[3];bool clear=true;
    HasLineOfSight(query,start,end,extents,flags,&clear,output);
    Require(!clear,"Precision fallback crossed a filtered wall");
    std::cout<<"Precision steps passed; recovered float-ray failures="<<falseFloatRays<<".\n";
    FreeNavMeshQuery(query);FreeNavMesh(mesh);
}

static void ActualStalledEdge()
{
    unsigned short vertices[]={45,0,0, 18,0,0, 0,0,39, 45,0,96};
    unsigned short polygon[]={0,1,2,3, 0xffff,0xffff,0xffff,0xffff};
    unsigned short flags[]={1};unsigned char areas[]={0};
    dtNavMeshCreateParams p{};p.verts=vertices;p.vertCount=4;p.polys=polygon;p.polyCount=1;p.nvp=4;
    p.polyFlags=flags;p.polyAreas=areas;p.cs=.1f;p.ch=.1f;p.walkableHeight=2;p.walkableClimb=1;
    p.bmin[0]=750652.8f/32;p.bmin[2]=910832.44f/32;p.bmax[0]=p.bmin[0]+4.5f;p.bmax[1]=2;p.bmax[2]=p.bmin[2]+9.6f;p.buildBvTree=true;
    unsigned char* data=nullptr;int size=0;Require(dtCreateNavMeshData(&p,&data,&size),"Actual edge fixture build failed");
    auto mesh=dtAllocNavMesh();Require(dtStatusSucceed(mesh->init(data,size,DT_TILE_FREE_DATA)),"Actual edge init failed");
    dtNavMeshQuery* query=nullptr;Require(CreateNavMeshQuery(mesh,&query),"Actual edge query failed");
    float start[]={750695.7f/32,0,910864.3f/32},end[]={750695.6f/32,0,910864.5f/32},extents[]={1,2,1},output[3];
    dtPolyFlags filters[]={static_cast<dtPolyFlags>(1),static_cast<dtPolyFlags>(0xc0)};bool clear=false;
    dtQueryFilter rawFilter;rawFilter.setIncludeFlags(1);rawFilter.setExcludeFlags(0xc0);
    dtPolyRef source=0;query->findNearestPoly(start,extents,&rawFilter,&source,nullptr);dtRaycastHit rawHit{};
    query->raycast(source,start,end,&rawFilter,0,&rawHit,0);
    Require(rawHit.t<1,"Actual edge fixture must reproduce the original float-ray rejection");
    HasLineOfSight(query,start,end,extents,filters,&clear,output);
    Require(clear,"The actual stalled Skona edge must permit a fractional movement step");
    // A point materially outside the ground must still be rejected.
    float outside[]={start[0]-.1f,0,start[2]};
    HasLineOfSight(query,start,outside,extents,filters,&clear,output);
    Require(!clear,"Precision tolerance must not permit movement several units outside terrain");
    FreeNavMeshQuery(query);FreeNavMesh(mesh);
}

static void ObstacleCorner()
{
    unsigned short vertices[]={0,0,0, 0,0,10, 10,0,10, 10,0,0, 20,0,10, 20,0,0, 10,0,20, 20,0,20};
    unsigned short polygons[]={0,1,2,3, 0xffff,0xffff,1,0xffff,
        3,2,4,5, 0,2,0xffff,0xffff, 2,6,7,4, 0xffff,0xffff,0xffff,1};
    unsigned short flags[]={1,1,1};unsigned char areas[]={0,0,0};
    dtNavMeshCreateParams p{};p.verts=vertices;p.vertCount=8;p.polys=polygons;p.polyCount=3;p.nvp=4;
    p.polyFlags=flags;p.polyAreas=areas;p.cs=1;p.ch=1;p.walkableHeight=2;p.walkableClimb=1;
    p.bmax[0]=20;p.bmax[1]=2;p.bmax[2]=20;p.buildBvTree=true;
    unsigned char* data=nullptr;int size=0;Require(dtCreateNavMeshData(&p,&data,&size),"Corner fixture build failed");
    auto mesh=dtAllocNavMesh();Require(dtStatusSucceed(mesh->init(data,size,DT_TILE_FREE_DATA)),"Corner fixture init failed");
    dtNavMeshQuery* query=nullptr;Require(CreateNavMeshQuery(mesh,&query),"Corner query failed");
    dtPolyFlags filters[]={static_cast<dtPolyFlags>(1),static_cast<dtPolyFlags>(0xc0)};
    float start[]={8,0,9},end[]={11,0,12},extents[]={1,2,1},output[3];bool clear=true;
    HasLineOfSight(query,start,end,extents,filters,&clear,output);
    Require(!clear,"A curved path around an obstacle must not validate a straight through-wall chord");
    float clearStart[]={8,0,5},clearEnd[]={15,0,15};
    HasLineOfSight(query,clearStart,clearEnd,extents,filters,&clear,output);
    Require(clear,"An unobstructed straight path through the corner corridor must remain walkable");
    FreeNavMeshQuery(query);FreeNavMesh(mesh);
}

static void GroundHeights()
{
    auto mesh=Mesh();dtNavMeshQuery* query=nullptr;Require(CreateNavMeshQuery(mesh,&query),"Ground-height query failed");
    dtPolyFlags filters[]={static_cast<dtPolyFlags>(1),static_cast<dtPolyFlags>(0xc0)};
    float start[]={5,.4f,5},end[]={6,.8f,5},extents[]={1,2,1},output[3];
    Require(dtStatusSucceed(MoveAlongSurface(query,start,end,extents,filters,output)),"Ground projection query failed");
    Require(std::abs(output[1])<.001f,"Surface movement must project height onto ground rather than retain the requested height");
    float points[MAX_POLY*3];dtPolyFlags pointFlags[MAX_POLY];int count=0;
    Require(dtStatusSucceed(PathStraight(query,start,end,extents,filters,DT_STRAIGHTPATH_ALL_CROSSINGS,&count,points,pointFlags)),"Ground waypoint query failed");
    Require(count>0,"Ground waypoint query returned no points");
    for(int i=0;i<count;i++)Require(std::abs(points[i*3+1])<.001f,"Ground waypoints must use detailed surface height");
    FreeNavMeshQuery(query);FreeNavMesh(mesh);
}

static void DetailedBoundaryHeights()
{
    unsigned short vertices[]={0,0,0, 0,0,10, 10,0,10, 10,0,0};
    unsigned short polygon[]={0,1,2,3, 0xffff,0xffff,0xffff,0xffff};
    unsigned short flags[]={1};unsigned char areas[]={0};
    unsigned int details[]={0,5,0,3};
    float detailVertices[]={0,0,0, 0,0,10, 10,0,10, 10,0,0, 0,2,5};
    unsigned char triangles[]={0,4,3,17, 4,2,3,4, 4,1,2,5};
    dtNavMeshCreateParams p{};p.verts=vertices;p.vertCount=4;p.polys=polygon;p.polyCount=1;p.nvp=4;
    p.polyFlags=flags;p.polyAreas=areas;p.cs=1;p.ch=1;p.walkableHeight=2;p.walkableClimb=1;
    p.bmax[0]=10;p.bmax[1]=3;p.bmax[2]=10;p.buildBvTree=true;
    p.detailMeshes=details;p.detailVerts=detailVertices;p.detailVertsCount=5;p.detailTris=triangles;p.detailTriCount=3;
    unsigned char* data=nullptr;int size=0;Require(dtCreateNavMeshData(&p,&data,&size),"Detailed boundary fixture build failed");
    auto mesh=dtAllocNavMesh();Require(dtStatusSucceed(mesh->init(data,size,DT_TILE_FREE_DATA)),"Detailed boundary init failed");
    dtNavMeshQuery* query=nullptr;Require(CreateNavMeshQuery(mesh,&query),"Detailed boundary query failed");
    dtPolyFlags filters[]={static_cast<dtPolyFlags>(1),static_cast<dtPolyFlags>(0xc0)};
    float start[]={0,1.8f,4},end[]={0,1.8f,6},extents[]={1,2,1},output[3];
    Require(dtStatusSucceed(MoveAlongSurface(query,start,end,extents,filters,output)),"Detailed boundary surface query failed");
    Require(std::abs(output[1]-1.6f)<.001f,"Surface steps on polygon edges must use detailed boundary height");
    float points[MAX_POLY*3];dtPolyFlags pointFlags[MAX_POLY];int count=0;
    Require(dtStatusSucceed(PathStraight(query,start,end,extents,filters,DT_STRAIGHTPATH_ALL_CROSSINGS,&count,points,pointFlags)),"Detailed boundary path failed");
    Require(count>0,"Detailed boundary path returned no points");
    for(int i=0;i<count;i++)Require(std::abs(points[i*3+1]-1.6f)<.001f,"Funnel corners on polygon edges must use detailed boundary height");
    FreeNavMeshQuery(query);FreeNavMesh(mesh);
}

int main()
{
    try
    {
        PrecisionSteps();
        ActualStalledEdge();
        ObstacleCorner();
        GroundHeights();
        DetailedBoundaryHeights();
        dtNavMesh* mesh=Mesh(); dtNavMeshQuery* query=nullptr;
        Require(CreateNavMeshQuery(mesh,&query),"Could not create fixture query");
        int complete=0;
        const auto left=Component(query,5,1,complete);
        Require(left && complete==1,"Ground connectivity must be exhaustive");
        Require(Component(query,25,1,complete)==left,"Adjacent polygons must be connected");
        Require(Component(query,55,1,complete)!=left,"An isolated island must stay separate");
        const dtMeshTile* tile=static_cast<const dtNavMesh*>(mesh)->getTile(0);
        const dtPolyRef middle=mesh->getPolyRefBase(tile)|1;
        Require(dtStatusSucceed(mesh->setPolyFlags(middle,0x81)),"Could not mask fixture wall");
        const auto blockedLeft=Component(query,5,2,complete);
        Require(blockedLeft && Component(query,25,2,complete)!=blockedLeft,"Revision must rebuild connectivity after wall changes");
        Require(Component(query,15,2,complete)==0,"Masked polygons must not have a walkable component");
        Require(Component(query,5,2,complete,0)==Component(query,25,2,complete,0),"Filter changes must rebuild connectivity");
        Require(dtStatusSucceed(mesh->setPolyFlags(middle,1)),"Could not restore fixture wall");
        Require(Component(query,5,3,complete)==Component(query,25,3,complete),"Restored connectivity must be visible");

        dtLink* backward=nullptr;
        const dtPolyRef first=mesh->getPolyRefBase(tile);
        for(unsigned int i=tile->polys[1].firstLink;i!=DT_NULL_LINK;i=tile->links[i].next)
            if(tile->links[i].ref==first) {backward=&tile->links[i];break;}
        Require(backward!=nullptr,"Fixture reverse link is missing");
        backward->ref=0;
        Require(Component(query,5,4,complete)!=0 && complete==0,"Directed links must retain the full-search fallback");
        Require(Component(query,5,4,complete)!=Component(query,25,4,complete),"A one-way edge cannot prove a bidirectional component");
        backward->ref=first;
        Require(Component(query,5,1,complete)==Component(query,25,1,complete),"Fixture must be connected before release");
        FreeNavMeshQuery(query); FreeNavMesh(mesh);

        mesh=Mesh(); query=nullptr; Require(CreateNavMeshQuery(mesh,&query),"Could not recreate fixture");
        tile=static_cast<const dtNavMesh*>(mesh)->getTile(0);
        mesh->setPolyFlags(mesh->getPolyRefBase(tile)|1,0x81);
        Require(Component(query,5,1,complete)!=Component(query,25,1,complete),"Released meshes must not retain stale cache entries");
        FreeNavMeshQuery(query); FreeNavMesh(mesh);
        std::cout<<"Connectivity tests passed: adjacency, islands, wall revisions, filters, directed links, and mesh lifetime.\n";
        return 0;
    }
    catch(const std::exception& error) {std::cerr<<error.what()<<'\n';return 1;}
}
