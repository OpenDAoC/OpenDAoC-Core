// Transactional patching of game1127.dll for one feature.
//
//   btmod::Patcher patcher("stats-panel", &Log);
//   patcher.Hook(sym::RenderGeometry, &RenderGeometryHook, &g_render_geometry);
//   patcher.RedirectCall(sym::HeldItemDrawCall, &HeldItemDrawStub);
//   if (!patcher.Commit()) return false;   // nothing was changed
//
// Every request is checked against the bytes the symbol table recorded from
// the real client, and claims its byte range in a per-process table shared by
// all btmod DLLs, so two features can never patch the same instruction. Commit
// applies everything or nothing.
#pragma once

#include "btmod/game.h"
#include "btmod/symbols.h"

#include <cstdint>
#include <string>
#include <vector>

namespace btmod
{
class Patcher
{
public:
    // owner: short ASCII name shown in logs and collision reports.
    Patcher(const char* owner, LogFunction log);
    ~Patcher() = default;
    Patcher(const Patcher&) = delete;
    Patcher& operator=(const Patcher&) = delete;

    // Detours a whole function (MinHook): detour runs instead of it, original
    // receives a trampoline that runs the real one.
    // Detour and Fn may differ in calling convention (a __fastcall detour
    // standing in for a __thiscall function), never in stack layout.
    template <typename Detour, typename Fn>
    void Hook(const FunctionSymbol& symbol, Detour detour, Fn* original)
    {
        QueueHook(symbol, reinterpret_cast<void*>(detour), reinterpret_cast<void**>(original));
    }

    // Detours a function that is not in the game image (a D3D9 device method,
    // an import). Not byte-checked; still claimed against other btmod DLLs.
    template <typename Detour, typename Fn>
    void HookExternal(const char* name, void* target, Detour detour, Fn* original)
    {
        QueueExternalHook(name, target, reinterpret_cast<void*>(detour),
            reinterpret_cast<void**>(original));
    }

    // Points one `call rel32` at new_target. The call keeps its argument and
    // return conventions, so new_target must match the original callee (or be
    // an assembly stub that does). The original callee is symbol.target.
    void RedirectCall(const CallSiteSymbol& symbol, const void* new_target);

    // Points one `call [abs32]` at a different pointer slot. *slot must stay
    // valid for the life of the process.
    void RedirectIndirectCall(const CallSiteSymbol& symbol, const void* slot);

    // Replaces the first symbol.size bytes with `call new_target` (E8) and
    // NOPs: for an instruction sequence the stub re-creates itself.
    void CallFrom(const CodeSymbol& symbol, const void* new_target);

    // Replaces the first bytes with `jmp new_target` (E9) and NOPs.
    void JumpFrom(const CodeSymbol& symbol, const void* new_target);

    // Writes raw bytes over the checked range. replacement.size() <= symbol.size.
    void Write(const CodeSymbol& symbol, std::vector<std::uint8_t> replacement);

    // Checks every queued request and applies all of them, or none.
    bool Commit();

    // Undoes everything this patcher applied (only when no game thread can be
    // inside the patched code).
    void Revert();

    bool committed() const { return committed_; }
    const std::string& owner() const { return owner_; }

private:
    enum class Kind
    {
        Hook,
        ExternalHook,
        Bytes,
    };

    struct Request
    {
        Kind kind{};
        std::string name;
        std::uintptr_t address{};  // live
        std::vector<std::uint8_t> expected;  // empty: not checked
        std::vector<std::uint8_t> replacement;  // Kind::Bytes
        std::vector<std::uint8_t> saved;  // Kind::Bytes, filled on apply
        void* detour{};
        void** original{};
        std::size_t claim_size{};
        bool claimed{};
        bool applied{};
    };

    void QueueHook(const FunctionSymbol& symbol, void* detour, void** original);
    void QueueExternalHook(const char* name, void* target, void* detour, void** original);
    void QueueBytes(const char* name, std::uintptr_t va, const std::uint8_t* expected,
        std::size_t expected_size, std::vector<std::uint8_t> replacement);
    void Fail(const std::string& name, const char* why);
    void LogLine(const std::string& text) const;
    bool Check(const Request& request);
    bool Apply(Request& request);
    void Unapply(Request& request);
    void ReleaseClaims();

    std::string owner_;
    LogFunction log_{};
    std::vector<Request> requests_;
    bool failed_{};
    bool committed_{};
};

// Encodes `E8/E9 rel32` from `from` to `to`.
std::vector<std::uint8_t> RelativeBranch(std::uint8_t opcode, std::uintptr_t from,
    std::uintptr_t to, std::size_t pad_to);
}  // namespace btmod
