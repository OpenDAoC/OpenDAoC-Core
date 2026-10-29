#include "btui/fixed_pointer_map.h"
#include "btui/chat_item_links.h"
#include <array>
#include <cstdio>
#include <cstdlib>
#include <new>
namespace { std::size_t allocations{}; bool track{}; }
void* operator new(std::size_t n) { if(track)++allocations; if(auto* p=std::malloc(n?n:1))return p; throw std::bad_alloc(); }
void operator delete(void* p) noexcept {std::free(p);}
void operator delete(void* p,std::size_t) noexcept {std::free(p);}
int main()
{
    btui::FixedPointerMap<void*,int,64> map;
    std::array<int,512> objects{};
    std::array<bool,512> present{};
    track=true;
    auto* calibration=::operator new(64);::operator delete(calibration);
    if(allocations!=1)return 9;
    allocations=0;
    for(int i=0;i<64;++i) { if(!map.InsertOrAssign(&objects[i],i))return 1;present[i]=true; }
    if(!map.Full()||map.GetOrInsert(&objects[100])!=nullptr)return 2;
    // Exercise wraparound clusters, capacity exhaustion, reuse, and absent keys.
    unsigned random=1234567;
    for(int iteration=0;iteration<100000;++iteration)
    {
        random=random*1664525U+1013904223U;const auto id=(random>>8)%objects.size();
        if(present[id]) { if(!map.Erase(&objects[id]))return 3;present[id]=false; }
        else if(!map.Full()) { if(!map.InsertOrAssign(&objects[id],static_cast<int>(id)))return 4;present[id]=true; }
        if(iteration%997==0)for(std::size_t i=0;i<objects.size();++i) {
            auto* value=map.Find(&objects[i]);if((value!=nullptr)!=present[i]||(value&&*value!=i))return 5;
        }
    }
    map.Clear();if(map.Size()!=0||map.Find(&objects[0]))return 6;
    auto* fresh=map.GetOrInsert(&objects[0]);if(!fresh||*fresh!=0)return 7;
    btui::ChatLinkValidationCache validation;
    char token[25]{};
    for(unsigned i=0;i<5000;++i)
    {
        std::snprintf(token,sizeof(token),"%024u",i);
        unsigned request{};
        if(validation.Check(token,i+1,[&](unsigned id){request=id;return true;}))return 10;
        validation.Resolve(token,request,true,i+1);
        if(!validation.Check(token,i+2,[](unsigned){return false;}))return 11;
    }
    if(validation.Check(std::string_view("xxxxxxxxxxxxxxxxxxxxxxxxx",25),1,[](unsigned){return true;}))return 12;
    track=false;
    if(allocations)return 8;
    std::puts("PASS: fixed map survives 100000 map churn operations and 5000 validation evictions with zero C++ heap allocations");
}
