#include "btmod/patch.h"

#include "btmod/patch_registry.h"

#include <windows.h>

#include <MinHook.h>

#include <cstdio>
#include <string>

namespace btmod
{
namespace
{
// One claim table per game process, shared by every btmod DLL in it.
class SharedClaims
{
public:
    static SharedClaims& Get()
    {
        static SharedClaims claims;
        return claims;
    }

    // Locks the table; nullptr if shared memory could not be set up.
    PatchClaimTable* Lock()
    {
        if (table_ == nullptr || mutex_ == nullptr) return nullptr;
        const DWORD wait = WaitForSingleObject(mutex_, 5000);
        return wait == WAIT_OBJECT_0 || wait == WAIT_ABANDONED ? table_ : nullptr;
    }

    void Unlock() { ReleaseMutex(mutex_); }

private:
    SharedClaims()
    {
        wchar_t name[64]{};
        const DWORD pid = GetCurrentProcessId();
        swprintf_s(name, L"Local\\btmod-claims-mutex-%lu", pid);
        mutex_ = CreateMutexW(nullptr, FALSE, name);
        swprintf_s(name, L"Local\\btmod-claims-%lu", pid);
        mapping_ = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0,
            sizeof(PatchClaimTable), name);
        if (mapping_ != nullptr)
            table_ = static_cast<PatchClaimTable*>(
                MapViewOfFile(mapping_, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(PatchClaimTable)));
        // A new mapping is zero-filled, which is an empty table of version 0.
    }

    HANDLE mutex_{};
    HANDLE mapping_{};
    PatchClaimTable* table_{};
};

std::wstring Widen(const std::string& text)
{
    return std::wstring(text.begin(), text.end());
}

std::string Hex(std::uintptr_t value)
{
    char buffer[16]{};
    std::snprintf(buffer, sizeof(buffer), "0x%08x", static_cast<unsigned>(value));
    return buffer;
}

bool EnsureMinHook()
{
    const MH_STATUS status = MH_Initialize();
    return status == MH_OK || status == MH_ERROR_ALREADY_INITIALIZED;
}
}  // namespace

std::vector<std::uint8_t> RelativeBranch(std::uint8_t opcode, std::uintptr_t from,
    std::uintptr_t to, std::size_t pad_to)
{
    std::vector<std::uint8_t> bytes(pad_to < 5 ? 5 : pad_to, 0x90);
    bytes[0] = opcode;
    const auto delta = static_cast<std::uint32_t>(to - (from + 5U));
    std::memcpy(bytes.data() + 1, &delta, sizeof(delta));
    return bytes;
}

Patcher::Patcher(const char* owner, LogFunction log) : owner_(owner), log_(log) {}

void Patcher::LogLine(const std::string& text) const
{
    const std::wstring wide = Widen(text);
    if (log_ != nullptr) log_(wide.c_str());
    btmod::Log(Widen(owner_).c_str(), wide.c_str());
}

void Patcher::Fail(const std::string& name, const char* why)
{
    failed_ = true;
    LogLine("cannot patch " + name + ": " + why);
}

void Patcher::QueueHook(const FunctionSymbol& symbol, void* detour, void** original)
{
    Request request;
    request.kind = Kind::Hook;
    request.name = symbol.name;
    request.address = game::Address(symbol.va);
    request.expected.assign(symbol.bytes, symbol.bytes + symbol.size);
    request.detour = detour;
    request.original = original;
    request.claim_size = 5;
    if (symbol.size < 5) Fail(request.name, "symbol has fewer than 5 checked bytes");
    requests_.push_back(std::move(request));
}

void Patcher::QueueExternalHook(const char* name, void* target, void* detour, void** original)
{
    Request request;
    request.kind = Kind::ExternalHook;
    request.name = name;
    request.address = reinterpret_cast<std::uintptr_t>(target);
    request.detour = detour;
    request.original = original;
    request.claim_size = 5;
    requests_.push_back(std::move(request));
}

void Patcher::QueueBytes(const char* name, std::uintptr_t va, const std::uint8_t* expected,
    std::size_t expected_size, std::vector<std::uint8_t> replacement)
{
    Request request;
    request.kind = Kind::Bytes;
    request.name = name;
    request.address = game::Address(va);
    request.expected.assign(expected, expected + expected_size);
    request.claim_size = replacement.size();
    if (replacement.size() > expected_size)
        Fail(request.name, "replacement is longer than the checked bytes");
    request.replacement = std::move(replacement);
    requests_.push_back(std::move(request));
}

void Patcher::RedirectCall(const CallSiteSymbol& symbol, const void* new_target)
{
    if (symbol.size < 5 || symbol.bytes[0] != 0xe8)
    {
        Fail(symbol.name, "not a call rel32 site");
        return;
    }
    const std::uintptr_t live = game::Address(symbol.va);
    QueueBytes(symbol.name, symbol.va, symbol.bytes, 5,
        RelativeBranch(0xe8, live, reinterpret_cast<std::uintptr_t>(new_target), 5));
}

void Patcher::RedirectIndirectCall(const CallSiteSymbol& symbol, const void* slot)
{
    if (symbol.size < 6 || symbol.bytes[0] != 0xff || symbol.bytes[1] != 0x15)
    {
        Fail(symbol.name, "not a call [abs32] site");
        return;
    }
    std::vector<std::uint8_t> replacement{0xff, 0x15, 0, 0, 0, 0};
    const auto address = static_cast<std::uint32_t>(reinterpret_cast<std::uintptr_t>(slot));
    std::memcpy(replacement.data() + 2, &address, sizeof(address));
    QueueBytes(symbol.name, symbol.va, symbol.bytes, 6, std::move(replacement));
}

void Patcher::CallFrom(const CodeSymbol& symbol, const void* new_target)
{
    const std::uintptr_t live = game::Address(symbol.va);
    QueueBytes(symbol.name, symbol.va, symbol.bytes, symbol.size,
        RelativeBranch(0xe8, live, reinterpret_cast<std::uintptr_t>(new_target), symbol.size));
}

void Patcher::JumpFrom(const CodeSymbol& symbol, const void* new_target)
{
    const std::uintptr_t live = game::Address(symbol.va);
    QueueBytes(symbol.name, symbol.va, symbol.bytes, symbol.size,
        RelativeBranch(0xe9, live, reinterpret_cast<std::uintptr_t>(new_target), 5));
}

void Patcher::Write(const CodeSymbol& symbol, std::vector<std::uint8_t> replacement)
{
    QueueBytes(symbol.name, symbol.va, symbol.bytes, symbol.size, std::move(replacement));
}

bool Patcher::Check(const Request& request)
{
    if (request.address == 0U)
    {
        Fail(request.name, "game1127.dll is not loaded");
        return false;
    }
    if (!request.expected.empty())
    {
        std::vector<std::uint8_t> live(request.expected.size());
        if (!ReadBytes(request.address, live.data(), live.size()))
        {
            Fail(request.name, "address is unreadable");
            return false;
        }
        if (live != request.expected)
        {
            Fail(request.name + " at " + Hex(request.address),
                "bytes differ from the recorded client (wrong build or already patched)");
            return false;
        }
    }
    return true;
}

bool Patcher::Apply(Request& request)
{
    switch (request.kind)
    {
    case Kind::Hook:
    case Kind::ExternalHook:
    {
        void* target = reinterpret_cast<void*>(request.address);
        if (MH_CreateHook(target, request.detour, request.original) != MH_OK) return false;
        if (MH_EnableHook(target) != MH_OK)
        {
            MH_RemoveHook(target);
            return false;
        }
        break;
    }
    case Kind::Bytes:
        request.saved.resize(request.replacement.size());
        if (!ReadBytes(request.address, request.saved.data(), request.saved.size()) ||
            !WriteBytes(request.address, request.replacement.data(), request.replacement.size()))
            return false;
        break;
    }
    request.applied = true;
    return true;
}

void Patcher::Unapply(Request& request)
{
    if (!request.applied) return;
    if (request.kind == Kind::Bytes)
        WriteBytes(request.address, request.saved.data(), request.saved.size());
    else
        MH_RemoveHook(reinterpret_cast<void*>(request.address));
    request.applied = false;
}

void Patcher::ReleaseClaims()
{
    SharedClaims& shared = SharedClaims::Get();
    PatchClaimTable* table = shared.Lock();
    if (table == nullptr) return;
    for (Request& request : requests_)
    {
        if (!request.claimed) continue;
        const auto start = static_cast<std::uint32_t>(request.address);
        RemoveClaim(*table, start, start + static_cast<std::uint32_t>(request.claim_size),
            owner_.c_str());
        request.claimed = false;
    }
    shared.Unlock();
}

bool Patcher::Commit()
{
    if (committed_)
    {
        LogLine("Commit called twice; ignored");
        return true;
    }
    if (!failed_ && !game::IsExpectedBuild())
        Fail("game1127.dll", "not the client build in game1127_symbols.generated.h");
    if (!failed_ && !EnsureMinHook()) Fail("MinHook", "could not initialise");
    for (const Request& request : requests_)
    {
        if (failed_) break;
        Check(request);
    }
    if (failed_) return false;

    // Claim every range before touching anything.
    SharedClaims& shared = SharedClaims::Get();
    PatchClaimTable* table = shared.Lock();
    if (table == nullptr)
    {
        Fail("claim table", "shared memory unavailable");
        return false;
    }
    for (Request& request : requests_)
    {
        const auto start = static_cast<std::uint32_t>(request.address);
        const auto end = start + static_cast<std::uint32_t>(request.claim_size);
        if (const PatchClaim* other = FindCollision(*table, start, end))
        {
            failed_ = true;
            LogLine("cannot patch " + request.name + " at " + Hex(request.address) +
                ": already patched by " + std::string(other->owner, strnlen(other->owner,
                    kOwnerNameLength)));
            break;
        }
        request.claimed = AddClaim(*table, start, end, owner_.c_str());
        if (!request.claimed)
        {
            Fail(request.name, "claim table is full");
            break;
        }
    }
    shared.Unlock();
    if (failed_)
    {
        ReleaseClaims();
        return false;
    }

    for (Request& request : requests_)
    {
        if (Apply(request)) continue;
        Fail(request.name + " at " + Hex(request.address), "write or hook failed; rolled back");
        for (Request& applied : requests_) Unapply(applied);
        ReleaseClaims();
        return false;
    }
    committed_ = true;
    LogLine("applied " + std::to_string(requests_.size()) + " patches");
    return true;
}

void Patcher::Revert()
{
    for (auto it = requests_.rbegin(); it != requests_.rend(); ++it) Unapply(*it);
    ReleaseClaims();
    committed_ = false;
}
}  // namespace btmod
