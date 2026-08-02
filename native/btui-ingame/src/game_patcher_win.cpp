#include <windows.h>
#include <bcrypt.h>

#include <algorithm>
#include <array>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <optional>
#include <span>
#include <string>
#include <vector>

namespace {
constexpr std::array<std::uint8_t, 32> kSupportedSha256 = {
    0x82, 0x95, 0x97, 0x7b, 0x3e, 0x35, 0xa6, 0x08,
    0xd2, 0x4c, 0xc7, 0x86, 0x8d, 0x23, 0x96, 0x38,
    0x42, 0x43, 0x22, 0xf2, 0xed, 0x42, 0x96, 0x04,
    0x5e, 0xa6, 0x06, 0x5c, 0xa1, 0x6d, 0x7a, 0xde,
};
constexpr std::array<std::uint8_t, 32> kPatchedSha256 = {
    0x66, 0x52, 0xb7, 0x1d, 0xf9, 0xfa, 0x64, 0x2c,
    0xd9, 0xe7, 0xa0, 0x75, 0x25, 0x8b, 0xb5, 0xa1,
    0x5d, 0xae, 0x79, 0x8f, 0xbf, 0x44, 0x13, 0xb1,
    0x07, 0xef, 0xc2, 0x4c, 0x95, 0xa9, 0xbc, 0x16,
};

std::uint32_t AlignUp(std::uint32_t value, std::uint32_t alignment)
{
    return (value + alignment - 1U) / alignment * alignment;
}

template <typename T>
T* At(std::vector<std::uint8_t>& data, std::size_t offset)
{
    if (offset > data.size() || sizeof(T) > data.size() - offset) return nullptr;
    return reinterpret_cast<T*>(data.data() + offset);
}

std::optional<std::vector<std::uint8_t>> ReadAll(const std::filesystem::path& path)
{
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    if (!input) return std::nullopt;
    const auto size = input.tellg();
    if (size <= 0) return std::nullopt;
    std::vector<std::uint8_t> data(static_cast<std::size_t>(size));
    input.seekg(0);
    if (!input.read(reinterpret_cast<char*>(data.data()), size)) return std::nullopt;
    return data;
}

bool WriteAll(const std::filesystem::path& path, std::span<const std::uint8_t> data)
{
    std::ofstream output(path, std::ios::binary | std::ios::trunc);
    return output && output.write(
        reinterpret_cast<const char*>(data.data()),
        static_cast<std::streamsize>(data.size()));
}

std::optional<std::array<std::uint8_t, 32>> Sha256(std::span<const std::uint8_t> data)
{
    BCRYPT_ALG_HANDLE algorithm{};
    BCRYPT_HASH_HANDLE hash{};
    DWORD object_size{};
    DWORD returned{};
    std::array<std::uint8_t, 32> digest{};
    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0) < 0 ||
        BCryptGetProperty(algorithm, BCRYPT_OBJECT_LENGTH,
            reinterpret_cast<PUCHAR>(&object_size), sizeof(object_size), &returned, 0) < 0)
        return std::nullopt;
    std::vector<std::uint8_t> object(object_size);
    const bool ok =
        BCryptCreateHash(algorithm, &hash, object.data(), object_size, nullptr, 0, 0) >= 0 &&
        BCryptHashData(hash, const_cast<PUCHAR>(data.data()),
            static_cast<ULONG>(data.size()), 0) >= 0 &&
        BCryptFinishHash(hash, digest.data(), static_cast<ULONG>(digest.size()), 0) >= 0;
    if (hash) BCryptDestroyHash(hash);
    BCryptCloseAlgorithmProvider(algorithm, 0);
    if (!ok) return std::nullopt;
    return digest;
}

std::optional<std::uint32_t> RvaToOffset(
    const IMAGE_NT_HEADERS32& nt, const IMAGE_SECTION_HEADER* sections,
    std::uint32_t rva)
{
    for (unsigned i = 0; i < nt.FileHeader.NumberOfSections; ++i)
    {
        const auto& section = sections[i];
        const auto size = std::max(section.Misc.VirtualSize, section.SizeOfRawData);
        if (rva >= section.VirtualAddress && rva < section.VirtualAddress + size)
            return section.PointerToRawData + rva - section.VirtualAddress;
    }
    if (rva < nt.OptionalHeader.SizeOfHeaders) return rva;
    return std::nullopt;
}

std::optional<std::uint32_t> FindImportIat(
    std::vector<std::uint8_t>& data, IMAGE_NT_HEADERS32& nt,
    IMAGE_SECTION_HEADER* sections, const char* dll_name, const char* function_name)
{
    const auto directory = nt.OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    const auto directory_offset = RvaToOffset(nt, sections, directory.VirtualAddress);
    if (!directory_offset) return std::nullopt;
    for (std::size_t descriptor_offset = *directory_offset;;
         descriptor_offset += sizeof(IMAGE_IMPORT_DESCRIPTOR))
    {
        const auto* descriptor = At<IMAGE_IMPORT_DESCRIPTOR>(data, descriptor_offset);
        if (!descriptor || descriptor->Name == 0) return std::nullopt;
        const auto name_offset = RvaToOffset(nt, sections, descriptor->Name);
        if (!name_offset || _stricmp(
                reinterpret_cast<const char*>(data.data() + *name_offset), dll_name) != 0)
            continue;
        const std::uint32_t names_rva = descriptor->OriginalFirstThunk
            ? descriptor->OriginalFirstThunk : descriptor->FirstThunk;
        const auto names_offset = RvaToOffset(nt, sections, names_rva);
        if (!names_offset) return std::nullopt;
        for (std::size_t index = 0;; ++index)
        {
            const auto* thunk = At<IMAGE_THUNK_DATA32>(
                data, *names_offset + index * sizeof(IMAGE_THUNK_DATA32));
            if (!thunk || thunk->u1.AddressOfData == 0) return std::nullopt;
            if (IMAGE_SNAP_BY_ORDINAL32(thunk->u1.Ordinal)) continue;
            const auto import_offset = RvaToOffset(nt, sections, thunk->u1.AddressOfData);
            if (!import_offset) return std::nullopt;
            const auto* import = At<IMAGE_IMPORT_BY_NAME>(data, *import_offset);
            if (import && std::strcmp(
                    reinterpret_cast<const char*>(import->Name), function_name) == 0)
                return descriptor->FirstThunk +
                    static_cast<std::uint32_t>(index * sizeof(IMAGE_THUNK_DATA32));
        }
    }
}

void AppendU32(std::vector<std::uint8_t>& bytes, std::uint32_t value)
{
    for (unsigned shift = 0; shift < 32; shift += 8)
        bytes.push_back(static_cast<std::uint8_t>(value >> shift));
}

void PutRel8(std::vector<std::uint8_t>& bytes, std::size_t operand, std::size_t target)
{
    bytes[operand] = static_cast<std::uint8_t>(target - (operand + 1));
}

bool Patch(std::vector<std::uint8_t>& data)
{
    auto* dos = At<IMAGE_DOS_HEADER>(data, 0);
    if (!dos || dos->e_magic != IMAGE_DOS_SIGNATURE) return false;
    auto* nt = At<IMAGE_NT_HEADERS32>(data, dos->e_lfanew);
    if (!nt || nt->Signature != IMAGE_NT_SIGNATURE ||
        nt->FileHeader.Machine != IMAGE_FILE_MACHINE_I386 ||
        nt->OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR32_MAGIC)
        return false;
    auto* sections = IMAGE_FIRST_SECTION(nt);
    const auto section_table_offset = reinterpret_cast<std::uint8_t*>(sections) - data.data();
    const auto new_header_offset = section_table_offset +
        nt->FileHeader.NumberOfSections * sizeof(IMAGE_SECTION_HEADER);
    if (new_header_offset + sizeof(IMAGE_SECTION_HEADER) >
        sections[0].PointerToRawData)
        return false;

    const auto load_library_iat = FindImportIat(
        data, *nt, sections, "KERNEL32.dll", "LoadLibraryA");
    const auto get_proc_address_iat = FindImportIat(
        data, *nt, sections, "KERNEL32.dll", "GetProcAddress");
    if (!load_library_iat || !get_proc_address_iat) return false;

    constexpr std::array<int, 27> signature = {
        0x50, 0xc7, 0x05, -1, -1, -1, -1, 0x02, 0, 0, 0, 0xe8, -1, -1,
        -1, -1, 0x59, 0xc7, 0x05, -1, -1, -1, -1, 0x03, 0, 0, 0};
    std::vector<std::size_t> matches;
    for (std::size_t i = 0; i + signature.size() <= data.size(); ++i)
        if (std::equal(signature.begin(), signature.end(), data.begin() + i,
                [](int expected, std::uint8_t actual) {
                    return expected < 0 || static_cast<std::uint8_t>(expected) == actual;
                }))
            matches.push_back(i);
    if (matches.size() != 1) return false;
    data[matches[0] + 7] = 1;
    data[matches[0] + 23] = 1;

    const auto old_entry_rva = nt->OptionalHeader.AddressOfEntryPoint;
    const auto& last = sections[nt->FileHeader.NumberOfSections - 1];
    const auto new_rva = AlignUp(last.VirtualAddress +
        std::max(last.Misc.VirtualSize, last.SizeOfRawData),
        nt->OptionalHeader.SectionAlignment);
    const auto new_raw = AlignUp(
        static_cast<std::uint32_t>(data.size()), nt->OptionalHeader.FileAlignment);
    const auto image_base = nt->OptionalHeader.ImageBase;

    std::vector<std::uint8_t> stub = {0x9c, 0x60, 0x68}; // pushfd; pushad; push dll
    const std::size_t dll_va_operand = stub.size(); AppendU32(stub, 0);
    stub.insert(stub.end(), {0xff, 0x15});
    AppendU32(stub, image_base + *load_library_iat);
    stub.insert(stub.end(), {0x85, 0xc0, 0x74, 0});
    const std::size_t no_library_jump = stub.size() - 1;
    stub.push_back(0x68); // push exported bootstrap name
    const std::size_t proc_va_operand = stub.size(); AppendU32(stub, 0);
    stub.push_back(0x50); // push module
    stub.insert(stub.end(), {0xff, 0x15});
    AppendU32(stub, image_base + *get_proc_address_iat);
    stub.insert(stub.end(), {0x85, 0xc0, 0x74, 0});
    const std::size_t no_proc_jump = stub.size() - 1;
    stub.insert(stub.end(), {0xff, 0xd0}); // call eax
    const std::size_t restore = stub.size();
    stub.insert(stub.end(), {0x61, 0x9d, 0xe9}); // popad; popfd; jump OEP
    const std::size_t entry_rel_operand = stub.size(); AppendU32(stub, 0);
    const std::size_t dll_string = stub.size();
    constexpr char dll_name[] = "btui_game_bridge.dll";
    stub.insert(stub.end(), dll_name, dll_name + sizeof(dll_name));
    const std::size_t proc_string = stub.size();
    constexpr char proc_name[] = "_BtuiStartBridge@0";
    stub.insert(stub.end(), proc_name, proc_name + sizeof(proc_name));

    const auto stub_va = image_base + new_rva;
    std::memcpy(stub.data() + dll_va_operand, &stub_va, sizeof(stub_va));
    *reinterpret_cast<std::uint32_t*>(stub.data() + dll_va_operand) +=
        static_cast<std::uint32_t>(dll_string);
    std::memcpy(stub.data() + proc_va_operand, &stub_va, sizeof(stub_va));
    *reinterpret_cast<std::uint32_t*>(stub.data() + proc_va_operand) +=
        static_cast<std::uint32_t>(proc_string);
    PutRel8(stub, no_library_jump, restore);
    PutRel8(stub, no_proc_jump, restore);
    const auto entry_delta = static_cast<std::int32_t>(
        image_base + old_entry_rva - (stub_va + entry_rel_operand + 4));
    std::memcpy(stub.data() + entry_rel_operand, &entry_delta, sizeof(entry_delta));

    // Vector growth invalidates all PE pointers, so resize before reacquiring them.
    const auto raw_size = AlignUp(
        static_cast<std::uint32_t>(stub.size()), nt->OptionalHeader.FileAlignment);
    data.resize(new_raw + raw_size, 0);
    dos = At<IMAGE_DOS_HEADER>(data, 0);
    nt = At<IMAGE_NT_HEADERS32>(data, dos->e_lfanew);
    sections = IMAGE_FIRST_SECTION(nt);
    auto* added = &sections[nt->FileHeader.NumberOfSections];
    std::memset(added, 0, sizeof(*added));
    std::memcpy(added->Name, ".btui", 5);
    added->Misc.VirtualSize = static_cast<DWORD>(stub.size());
    added->VirtualAddress = new_rva;
    added->SizeOfRawData = raw_size;
    added->PointerToRawData = new_raw;
    added->Characteristics = IMAGE_SCN_CNT_CODE | IMAGE_SCN_MEM_EXECUTE |
        IMAGE_SCN_MEM_READ;
    ++nt->FileHeader.NumberOfSections;
    nt->OptionalHeader.AddressOfEntryPoint = new_rva;
    nt->OptionalHeader.SizeOfImage = AlignUp(
        new_rva + static_cast<std::uint32_t>(stub.size()),
        nt->OptionalHeader.SectionAlignment);
    nt->OptionalHeader.CheckSum = 0;
    std::copy(stub.begin(), stub.end(), data.begin() + new_raw);
    return true;
}
} // namespace

int wmain(int argc, wchar_t** argv)
{
    if (argc != 3)
    {
        std::wcerr << L"Usage: btui_game_patcher.exe <original-game1127.dll> "
                      L"<patched-game1127.dll>\n";
        return 64;
    }
    const std::filesystem::path source = argv[1];
    const std::filesystem::path destination = argv[2];
    auto data = ReadAll(source);
    if (!data)
    {
        std::wcerr << L"Could not read " << source << L".\n";
        return 1;
    }
    const auto digest = Sha256(*data);
    if (digest && *digest == kPatchedSha256)
    {
        if (!WriteAll(destination, *data)) return 4;
        std::wcout << L"Game is already patched; copied to " << destination << L".\n";
        return 0;
    }
    if (!digest || *digest != kSupportedSha256)
    {
        std::wcerr << L"Refusing to patch an unknown game build. SHA-256: ";
        if (digest)
            for (const auto byte : *digest)
                std::wcerr << std::hex << std::setw(2) << std::setfill(L'0')
                           << static_cast<unsigned>(byte);
        std::wcerr << L"\n";
        return 2;
    }
    if (!Patch(*data))
    {
        std::wcerr << L"The supported game image failed structural validation.\n";
        return 3;
    }
    if (!WriteAll(destination, *data))
    {
        std::wcerr << L"Could not write " << destination << L".\n";
        return 4;
    }
    std::wcout << L"Patched game written to " << destination << L".\n";
    return 0;
}
