#pragma once
#include <cstddef>
namespace btui::chat_profile {
enum class Kind { Draw, Split, Bind, Publish, Count };
#ifdef BTUI_CHAT_PROFILE
void Start(void* module);
void Frame(); // Primary EndScene intervals; not GPU/display presentation time.
bool Bypass();
void Allocation(std::size_t bytes);
class Scope
{
    int previous_;
    long long start_{};
    Kind kind_;
    bool enabled_{};
public:
    explicit Scope(Kind kind);
    ~Scope();
};
#else
inline void Start(void*) {} inline bool Bypass(){return false;}
class Scope { public: explicit Scope(Kind) {} };
#endif
}
