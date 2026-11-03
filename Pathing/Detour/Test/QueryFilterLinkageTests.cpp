#include "DetourNavMeshQuery.h"
#include <iostream>
#include <stdexcept>

static void Require(bool value, const char* message)
{
    if (!value) throw std::runtime_error(message);
}

int main()
{
    try
    {
        dtPoly polygon{};
        polygon.flags = 1;
        polygon.setArea(0);
        dtQueryFilter filter;
        filter.setIncludeFlags(1);
        filter.setExcludeFlags(0);
        Require(filter.passFilter(0, nullptr, &polygon), "Included polygon rejected");
        filter.setExcludeFlags(1);
        Require(!filter.passFilter(0, nullptr, &polygon), "Excluded polygon accepted");
        filter.setExcludeFlags(0);
        filter.setIncludeFlags(2);
        Require(!filter.passFilter(0, nullptr, &polygon), "Nonincluded polygon accepted");

        float start[] = {0, 0, 0}, end[] = {3, 0, 4};
        Require(filter.getCost(start, end, 0, nullptr, nullptr, 0, nullptr, &polygon,
            0, nullptr, nullptr) == 5, "Default traversal cost is incorrect");
        filter.setAreaCost(0, 2);
        Require(filter.getCost(start, end, 0, nullptr, nullptr, 0, nullptr, &polygon,
            0, nullptr, nullptr) == 10, "Area traversal cost is incorrect");
        std::cout << "Shared-library query filter tests passed.\n";
        return 0;
    }
    catch (const std::exception& error)
    {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
