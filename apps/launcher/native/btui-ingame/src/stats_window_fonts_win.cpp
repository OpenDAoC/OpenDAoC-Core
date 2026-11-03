// Sharp text on the Stats panel's XML pages.
//
// The XML UI draws a string as one quad per glyph, cut from a font atlas: the
// TGA a <Font> names, uploaded as it is. The atlases of the Arial fonts are
// drawn again here at the panel's factor, each glyph in Arial in a cell exactly
// that many times larger, so the game's own UVs land on the same glyphs and the
// atlas can simply be swapped while the panel draws. Decorative fonts (buttons,
// titles, Barbedor) are left to the sharp filter: Arial is not them. The
// TrueType fonts are drawn again from their own font files.
#include "stats_window_text_win.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <map>
#include <string>
#include <vector>

namespace btui::stats_window_text
{
namespace
{
constexpr wchar_t kGameModuleName[] = L"game1127.dll";
constexpr std::uintptr_t kGameImageBase = 0x00400000U;
// XML bitmap font, 0x1810 bytes: +4 a 24-byte record per character (v0, u0,
// v1, u1 as floats) from '!' on, +0x1804 the atlas image holder, +0x1808 the
// holder of its NiSourceTexture.
constexpr std::uintptr_t kXmlFontVtableVa = 0x00951d90U;
constexpr std::uintptr_t kFontRecordsOffset = 0x04U;
constexpr std::size_t kFontRecordSize = 24U;
constexpr std::uintptr_t kFontImageOffset = 0x1804U;
constexpr std::uintptr_t kFontTextureOffset = 0x1808U;
constexpr std::uintptr_t kSourceTextureVtableVa = 0x007b3030U;
constexpr std::uintptr_t kHolderObjectOffset = 0x0cU;
// A quad batch keeps the NiSourceTexture it draws with here.
constexpr std::uintptr_t kBatchTextureOffset = 0x1cU;
constexpr std::uintptr_t kPixelsOffset = 0x34U;
constexpr std::uintptr_t kPixelWidthsOffset = 0x38U;
constexpr std::uintptr_t kPixelHeightsOffset = 0x3cU;
constexpr std::uintptr_t kPixelBitsOffset = 0x24U;
constexpr float kArialCapHeight = 0.716f;
// The plain sans fonts. brit9 is a small sans despite its name (the spell and
// ability lists use it).
constexpr std::array<const wchar_t*, 9> kArialAtlases = {
    L"Arial09.tga", L"Arial09ds.tga", L"Arial11b.tga", L"Arial11ds.tga",
    L"Arial14.tga", L"Arial14ds.tga", L"Arial18.tga",
    L"brit9gry_light.tga", L"brit9gry_sharp.tga",
};

struct Atlas
{
    std::uintptr_t font{};
    bool bold{};
    IDirect3DTexture9* texture{};
};

bool g_scanned{};
// NiSourceTexture -> the Arial font drawn with it.
std::map<std::uintptr_t, Atlas> g_atlases;
int g_atlas_factor{};

std::uintptr_t GameAddress(std::uintptr_t va)
{
    const HMODULE game = GetModuleHandleW(kGameModuleName);
    return game == nullptr ? 0U :
        reinterpret_cast<std::uintptr_t>(game) + va - kGameImageBase;
}

template <typename T>
bool Read(std::uintptr_t address, T* value)
{
    __try
    {
        *value = *reinterpret_cast<const T*>(address);
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

std::uintptr_t ReadPointer(std::uintptr_t address)
{
    std::uint32_t value{};
    return address != 0U && Read(address, &value) ? value : 0U;
}

struct Pixels
{
    const std::uint8_t* data{};
    int width{};
    int height{};
};

bool FontAtlasPixels(std::uintptr_t font, Pixels* pixels)
{
    const std::uintptr_t data = ReadPointer(ReadPointer(font + kFontImageOffset) + kHolderObjectOffset);
    std::uint32_t bits{};
    std::uint32_t width{};
    std::uint32_t height{};
    if (data == 0U || !Read(data + kPixelBitsOffset, &bits) || bits != 32U ||
        !Read(ReadPointer(data + kPixelWidthsOffset), &width) ||
        !Read(ReadPointer(data + kPixelHeightsOffset), &height) ||
        width == 0U || height == 0U || width > 2048U || height > 2048U)
        return false;
    pixels->data = reinterpret_cast<const std::uint8_t*>(ReadPointer(data + kPixelsOffset));
    pixels->width = static_cast<int>(width);
    pixels->height = static_cast<int>(height);
    return pixels->data != nullptr;
}

std::uintptr_t FontSourceTexture(std::uintptr_t font)
{
    const std::uintptr_t texture = ReadPointer(ReadPointer(font + kFontTextureOffset) + kHolderObjectOffset);
    return texture != 0U && ReadPointer(texture) == GameAddress(kSourceTextureVtableVa) ? texture : 0U;
}

// A TGA from ui/fonts as the game holds it: RGBA bytes, top row first.
std::vector<std::uint8_t> LoadAtlasFile(const std::filesystem::path& path, int* width, int* height)
{
    std::ifstream input(path, std::ios::binary);
    std::vector<std::uint8_t> file((std::istreambuf_iterator<char>(input)), {});
    if (file.size() < 18U || file[2] != 2U || file[16] != 32U) return {};
    const int w = file[12] | (file[13] << 8);
    const int h = file[14] | (file[15] << 8);
    const std::size_t start = 18U + file[0];
    if (file.size() < start + static_cast<std::size_t>(w) * h * 4U) return {};
    const bool top_first = (file[17] & 0x20U) != 0U;
    std::vector<std::uint8_t> rgba(static_cast<std::size_t>(w) * h * 4U);
    for (int y = 0; y < h; ++y)
    {
        const std::uint8_t* row = file.data() + start +
            static_cast<std::size_t>(top_first ? y : h - 1 - y) * w * 4U;
        for (int x = 0; x < w; ++x)
        {
            std::uint8_t* out = rgba.data() + (static_cast<std::size_t>(y) * w + x) * 4U;
            out[0] = row[x * 4 + 2];
            out[1] = row[x * 4 + 1];
            out[2] = row[x * 4 + 0];
            out[3] = row[x * 4 + 3];
        }
    }
    *width = w;
    *height = h;
    return rgba;
}

bool SameMemory(const std::uint8_t* live, const std::vector<std::uint8_t>& file)
{
    __try
    {
        return std::memcmp(live, file.data(), file.size()) == 0;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

bool IsFontObject(std::uintptr_t candidate)
{
    Pixels pixels;
    return FontAtlasPixels(candidate, &pixels) && FontSourceTexture(candidate) != 0U;
}

// The first index from `start` holding `value`, or `count`; a page that cannot
// be read ends the search.
std::size_t FindWord(const std::uint32_t* words, std::size_t start, std::size_t count,
    std::uint32_t value)
{
    __try
    {
        for (std::size_t i = start; i < count; ++i)
            if (words[i] == value) return i;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    return count;
}

// The XML fonts are created once the interface loads, which can be before the
// bridge is running; so they are found by their vtable, once.
std::vector<std::uintptr_t> FindObjects(std::uintptr_t vtable_va)
{
    std::vector<std::uintptr_t> fonts;
    const std::uint32_t vtable = static_cast<std::uint32_t>(GameAddress(vtable_va));
    MEMORY_BASIC_INFORMATION region{};
    for (std::uintptr_t address = 0x10000U;
         address < 0x7fff0000U && VirtualQuery(reinterpret_cast<void*>(address), &region, sizeof(region));
         address = reinterpret_cast<std::uintptr_t>(region.BaseAddress) + region.RegionSize)
    {
        if (region.State != MEM_COMMIT || region.Type != MEM_PRIVATE ||
            (region.Protect & (PAGE_READWRITE | PAGE_EXECUTE_READWRITE)) == 0U ||
            (region.Protect & PAGE_GUARD) != 0U)
            continue;
        const auto* words = static_cast<const std::uint32_t*>(region.BaseAddress);
        const std::size_t count = region.RegionSize / 4U;
        for (std::size_t i = FindWord(words, 0, count, vtable); i < count;
             i = FindWord(words, i + 1U, count, vtable))
            fonts.push_back(reinterpret_cast<std::uintptr_t>(words + i));
    }
    return fonts;
}

void ScanFonts()
{
    g_scanned = true;
    wchar_t module_path[MAX_PATH]{};
    GetModuleFileNameW(GetModuleHandleW(kGameModuleName), module_path, MAX_PATH);
    const std::filesystem::path directory =
        std::filesystem::path(module_path).parent_path() / L"ui" / L"fonts";
    std::vector<std::pair<std::wstring, std::vector<std::uint8_t>>> files;
    std::vector<std::pair<int, int>> sizes;
    for (const wchar_t* name : kArialAtlases)
    {
        int width{};
        int height{};
        auto pixels = LoadAtlasFile(directory / name, &width, &height);
        if (pixels.empty()) continue;
        files.emplace_back(name, std::move(pixels));
        sizes.emplace_back(width, height);
    }
    std::vector<std::uintptr_t> fonts = FindObjects(kXmlFontVtableVa);
    std::erase_if(fonts, [](std::uintptr_t font) { return !IsFontObject(font); });
    for (const std::uintptr_t font : fonts)
    {
        Pixels pixels;
        if (!FontAtlasPixels(font, &pixels)) continue;
        for (std::size_t i = 0; i < files.size(); ++i)
        {
            if (sizes[i] != std::pair{pixels.width, pixels.height} ||
                !SameMemory(pixels.data, files[i].second))
                continue;
            Atlas atlas;
            atlas.font = font;
            atlas.bold = files[i].first.find(L"11b") != std::wstring::npos;
            g_atlases[FontSourceTexture(font)] = atlas;
            break;
        }
    }
}

std::uint32_t Pixel(const Pixels& pixels, int x, int y)
{
    if (x < 0 || y < 0 || x >= pixels.width || y >= pixels.height) return 0U;
    return reinterpret_cast<const std::uint32_t*>(pixels.data)[
        static_cast<std::size_t>(y) * pixels.width + x];
}

bool IsGlyph(std::uint32_t rgba) { return (rgba >> 24) > 0x80U && (rgba & 0xffU) > 0x80U; }
bool IsShadow(std::uint32_t rgba) { return (rgba >> 24) > 0x80U && (rgba & 0xffU) < 0x40U; }

struct Cell
{
    int left{};
    int top{};
    int right{};
    int bottom{};
};

bool ReadCell(std::uintptr_t font, unsigned character, const Pixels& pixels, Cell* cell)
{
    std::array<float, 4> record{};
    if (!Read(font + kFontRecordsOffset + character * kFontRecordSize, &record)) return false;
    cell->top = static_cast<int>(std::lround(record[0] * pixels.height));
    cell->left = static_cast<int>(std::lround(record[1] * pixels.width));
    cell->bottom = static_cast<int>(std::lround(record[2] * pixels.height));
    cell->right = static_cast<int>(std::lround(record[3] * pixels.width));
    return cell->right > cell->left && cell->bottom > cell->top &&
        cell->right <= pixels.width && cell->bottom <= pixels.height;
}

IDirect3DTexture9* BuildAtlas(IDirect3DDevice9* device, const Atlas& atlas, int factor)
{
    Pixels pixels;
    Cell h_cell;
    if (!FontAtlasPixels(atlas.font, &pixels) || !ReadCell(atlas.font, 'H', pixels, &h_cell))
        return nullptr;
    // Cap height and baseline from 'H', and whether the font carries a shadow.
    int cap_top = INT_MAX;
    int cap_bottom = -1;
    bool shadow = false;
    for (int y = h_cell.top; y < h_cell.bottom; ++y)
    {
        for (int x = h_cell.left; x < h_cell.right; ++x)
        {
            const std::uint32_t pixel = Pixel(pixels, x, y);
            if (IsShadow(pixel)) shadow = true;
            if (!IsGlyph(pixel)) continue;
            cap_top = std::min(cap_top, y - h_cell.top);
            cap_bottom = std::max(cap_bottom, y - h_cell.top);
        }
    }
    if (cap_bottom < cap_top) return nullptr;

    const int width = pixels.width * factor;
    const int height = pixels.height * factor;
    BITMAPINFO info{};
    info.bmiHeader.biSize = sizeof(info.bmiHeader);
    info.bmiHeader.biWidth = width;
    info.bmiHeader.biHeight = -height;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;
    void* bits{};
    HDC dc = CreateCompatibleDC(nullptr);
    HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (bitmap == nullptr || bits == nullptr)
    {
        if (bitmap != nullptr) DeleteObject(bitmap);
        DeleteDC(dc);
        return nullptr;
    }
    std::memset(bits, 0, static_cast<std::size_t>(width) * height * 4U);
    HFONT font = CreateFontW(
        -static_cast<int>(std::lround((cap_bottom - cap_top + 1) * factor / kArialCapHeight)),
        0, 0, 0, atlas.bold ? FW_BOLD : FW_NORMAL, FALSE, FALSE, FALSE, ANSI_CHARSET,
        OUT_TT_PRECIS, CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, VARIABLE_PITCH | FF_SWISS, L"Arial");
    HGDIOBJ old_bitmap = SelectObject(dc, bitmap);
    HGDIOBJ old_font = SelectObject(dc, font);
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB(255, 255, 255));
    SetTextAlign(dc, TA_BASELINE | TA_LEFT);
    const int shadow_offset = shadow ? factor : 0;
    std::vector<Cell> cells;
    for (unsigned character = 0x21U; character < 0xffU; ++character)
    {
        Cell cell;
        if (!ReadCell(atlas.font, character, pixels, &cell)) continue;
        const Cell scaled{cell.left * factor, cell.top * factor,
            cell.right * factor, cell.bottom * factor};
        cells.push_back(scaled);
        wchar_t wide{};
        const char narrow = static_cast<char>(character);
        MultiByteToWideChar(1252, 0, &narrow, 1, &wide, 1);
        SIZE advance{};
        GetTextExtentPoint32W(dc, &wide, 1, &advance);
        HRGN clip = CreateRectRgn(scaled.left, scaled.top,
            scaled.right - shadow_offset, scaled.bottom - shadow_offset);
        SelectClipRgn(dc, clip);
        const int body = scaled.right - scaled.left - shadow_offset;
        TextOutW(dc, scaled.left + (body - advance.cx) / 2,
            scaled.top + (cap_bottom + 1) * factor, &wide, 1);
        SelectClipRgn(dc, nullptr);
        DeleteObject(clip);
    }
    GdiFlush();

    IDirect3DTexture9* texture{};
    D3DLOCKED_RECT locked{};
    if (SUCCEEDED(device->CreateTexture(width, height, 1, 0, D3DFMT_A8R8G8B8,
            D3DPOOL_MANAGED, &texture, nullptr)) &&
        SUCCEEDED(texture->LockRect(0, &locked, nullptr, 0)))
    {
        const auto* coverage = static_cast<const std::uint32_t*>(bits);
        const auto level = [&](int x, int y) -> std::uint32_t
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return 0U;
            return coverage[static_cast<std::size_t>(y) * width + x] & 0xffU;
        };
        // White text over its own shadow, straight alpha. Empty texels stay
        // white (or black, under a shadow font) so filtering adds no fringe.
        const std::uint32_t empty = shadow ? 0x00000000U : 0x00ffffffU;
        for (int y = 0; y < height; ++y)
        {
            auto* out = reinterpret_cast<std::uint32_t*>(
                static_cast<std::uint8_t*>(locked.pBits) + static_cast<std::size_t>(y) * locked.Pitch);
            std::fill(out, out + width, empty);
        }
        for (const Cell& cell : cells)
        {
            for (int y = cell.top; y < cell.bottom; ++y)
            {
                auto* out = reinterpret_cast<std::uint32_t*>(
                    static_cast<std::uint8_t*>(locked.pBits) + static_cast<std::size_t>(y) * locked.Pitch);
                for (int x = cell.left; x < cell.right; ++x)
                {
                    const float front = level(x, y) / 255.0f;
                    const float back = shadow_offset != 0 &&
                        x - shadow_offset >= cell.left && y - shadow_offset >= cell.top
                        ? level(x - shadow_offset, y - shadow_offset) / 255.0f : 0.0f;
                    const float alpha = front + back * (1.0f - front);
                    if (alpha <= 0.0f) continue;
                    const auto grey = static_cast<std::uint32_t>(std::lround(255.0f * front / alpha));
                    out[x] = (static_cast<std::uint32_t>(std::lround(alpha * 255.0f)) << 24) |
                        (grey << 16) | (grey << 8) | grey;
                }
            }
        }
        texture->UnlockRect(0);
    }
    else if (texture != nullptr)
    {
        texture->Release();
        texture = nullptr;
    }

    SelectObject(dc, old_font);
    SelectObject(dc, old_bitmap);
    DeleteObject(font);
    DeleteObject(bitmap);
    DeleteDC(dc);
    return texture;
}


// TrueType fonts (<TTFFont>, the tooltip's Myriad Pro among them). Each keeps,
// per scale, a glyph cache rasterised on demand into a 512 atlas laid out as a
// grid: the font (vtable 0x94ff58) holds a map at +0x1c (head +0x20) from
// scale to cache; the cache holds pages of 0x1000 twelve-byte entries
// (column, row, width, advance, x offset, y offset, ..., in use at +8), its grid
// at +0x48 (cell width +0x10, height +0x14), its texture holder at +0x70.
// A glyph sits top-aligned at its cell's top-left. They are drawn again at the
// factor in the same cells, from the same font file, whenever the cache grows.
constexpr std::uintptr_t kTtfFontVtableVa = 0x0094ff58U;
constexpr std::uintptr_t kTtfMapHeadOffset = 0x20U;
constexpr std::uintptr_t kTtfPathOffset = 0x48U;
constexpr std::uintptr_t kTtfHeightOffset = 0x64U;
constexpr std::uintptr_t kTtfAtlasSizeOffset = 0x6cU;
constexpr std::uintptr_t kTtfFlagsOffset = 0x70U;
constexpr std::uintptr_t kCacheGridOffset = 0x48U;
constexpr std::uintptr_t kCacheTextureOffset = 0x70U;
constexpr std::uintptr_t kGridCellWidthOffset = 0x10U;
constexpr std::uintptr_t kGridCellHeightOffset = 0x14U;
// Shadowed (2) and outlined (8) fonts are drawn with effects not redone here.
constexpr std::uint32_t kTtfEffectFlags = 0x0aU;
constexpr int kTtfCharacters = 256;

struct TtfAtlas
{
    std::uintptr_t cache{};
    std::wstring face;
    bool bold{};
    int height{};
    int size{};
    int cell_width{};
    int cell_height{};
    // The cache's layout when the copy was drawn: it moves glyphs between
    // cells as text needs them, without necessarily changing how many it holds.
    std::uint64_t layout{};
    IDirect3DTexture9* texture{};
};

std::map<std::uintptr_t, TtfAtlas> g_ttf_atlases;
IDirect3DDevice9* g_font_device{};

// MSVC std::string: inline buffer below 16 characters, else a pointer.
std::string ReadGameString(std::uintptr_t address)
{
    std::uint32_t capacity{};
    std::uint32_t length{};
    if (!Read(address + 0x18U, &capacity) || !Read(address + 0x14U, &length) || length > 512U)
        return {};
    const std::uintptr_t text = capacity >= 16U ? ReadPointer(address + 4U) : address + 4U;
    std::string value(length, '\0');
    for (std::uint32_t i = 0; i < length; ++i)
        if (!Read(text + i, &value[i])) return {};
    return value;
}

// Family name (name ID 1) and whether the face is bold, from the font file's
// own name table: what GDI knows it as once the file is loaded.
bool ReadFontFamily(const std::filesystem::path& path, std::wstring* family, bool* bold)
{
    std::ifstream input(path, std::ios::binary);
    std::vector<std::uint8_t> file((std::istreambuf_iterator<char>(input)), {});
    const auto u16 = [&](std::size_t at) -> std::uint32_t
    {
        return at + 2U <= file.size() ? (file[at] << 8U) | file[at + 1U] : 0U;
    };
    const auto u32 = [&](std::size_t at) -> std::uint32_t
    {
        return (u16(at) << 16U) | u16(at + 2U);
    };
    const std::uint32_t tables = u16(4);
    std::size_t name_table = 0;
    for (std::uint32_t i = 0; i < tables; ++i)
    {
        const std::size_t record = 12U + i * 16U;
        if (record + 16U > file.size()) return false;
        if (std::memcmp(file.data() + record, "name", 4) == 0) name_table = u32(record + 8U);
    }
    if (name_table == 0) return false;
    const std::uint32_t count = u16(name_table + 2U);
    const std::size_t strings = name_table + u16(name_table + 4U);
    std::wstring subfamily;
    for (std::uint32_t i = 0; i < count; ++i)
    {
        const std::size_t record = name_table + 6U + i * 12U;
        if (u16(record) != 3U || u16(record + 2U) != 1U) continue;
        const std::uint32_t id = u16(record + 6U);
        const std::uint32_t length = u16(record + 8U);
        const std::size_t offset = strings + u16(record + 10U);
        if (id != 1U && id != 2U) continue;
        std::wstring text;
        for (std::uint32_t c = 0; c + 1U < length; c += 2U)
            text.push_back(static_cast<wchar_t>(u16(offset + c)));
        (id == 1U ? *family : subfamily) = text;
    }
    *bold = subfamily.find(L"Bold") != std::wstring::npos;
    return !family->empty();
}

void ScanTtfFonts()
{
    wchar_t module_path[MAX_PATH]{};
    GetModuleFileNameW(GetModuleHandleW(kGameModuleName), module_path, MAX_PATH);
    const std::filesystem::path directory = std::filesystem::path(module_path).parent_path();
    std::map<std::string, std::pair<std::wstring, bool>> families;
    for (const std::uintptr_t font : FindObjects(kTtfFontVtableVa))
    {
        std::uint32_t height{};
        std::uint32_t size{};
        std::uint32_t flags{};
        if (!Read(font + kTtfHeightOffset, &height) || !Read(font + kTtfAtlasSizeOffset, &size) ||
            !Read(font + kTtfFlagsOffset, &flags) || height == 0U || height > 64U ||
            size == 0U || size > 1024U || (flags & kTtfEffectFlags) != 0U)
            continue;
        const std::string path = ReadGameString(font + kTtfPathOffset);
        if (path.empty()) continue;
        auto known = families.find(path);
        if (known == families.end())
        {
            const std::filesystem::path file = directory / path;
            std::wstring family;
            bool bold = false;
            if (!std::filesystem::exists(file) || !ReadFontFamily(file, &family, &bold) ||
                AddFontResourceExW(file.c_str(), FR_PRIVATE, nullptr) == 0)
                continue;
            known = families.emplace(path, std::pair{family, bold}).first;
        }
        // The map's nodes, walked from the root; the head is the sentinel.
        const std::uintptr_t head = ReadPointer(font + kTtfMapHeadOffset);
        std::vector<std::uintptr_t> pending{ReadPointer(head + 4U)};
        for (int guard = 0; !pending.empty() && guard < 64; ++guard)
        {
            const std::uintptr_t node = pending.back();
            pending.pop_back();
            if (node == 0U || node == head) continue;
            pending.push_back(ReadPointer(node));
            pending.push_back(ReadPointer(node + 8U));
            float scale{};
            const std::uintptr_t cache = ReadPointer(node + 0x10U);
            if (!Read(node + 0x0cU, &scale) || scale != 1.0f || cache == 0U) continue;
            const std::uintptr_t grid = ReadPointer(cache + kCacheGridOffset);
            const std::uintptr_t texture =
                ReadPointer(ReadPointer(cache + kCacheTextureOffset) + kHolderObjectOffset);
            std::uint32_t cell_width{};
            std::uint32_t cell_height{};
            if (grid == 0U || texture == 0U ||
                ReadPointer(texture) != GameAddress(kSourceTextureVtableVa) ||
                !Read(grid + kGridCellWidthOffset, &cell_width) ||
                !Read(grid + kGridCellHeightOffset, &cell_height) ||
                cell_width == 0U || cell_height == 0U || cell_width > 128U || cell_height > 128U)
                continue;
            TtfAtlas atlas;
            atlas.cache = cache;
            atlas.face = known->second.first;
            atlas.bold = known->second.second;
            atlas.height = static_cast<int>(height);
            atlas.size = static_cast<int>(size);
            atlas.cell_width = static_cast<int>(cell_width);
            atlas.cell_height = static_cast<int>(cell_height);
            g_ttf_atlases[texture] = atlas;
        }
    }
}

struct TtfGlyph
{
    int character{};
    int column{};
    int row{};
    int width{};
    // Where the game puts the bitmap's left edge from the pen, in 1x pixels.
    int left{};
};

std::vector<TtfGlyph> CachedGlyphs(std::uintptr_t cache)
{
    std::vector<TtfGlyph> glyphs;
    const std::uintptr_t page = ReadPointer(cache);
    if (page == 0U) return glyphs;
    for (int character = 0x21; character < kTtfCharacters; ++character)
    {
        std::array<std::uint8_t, 12> entry{};
        if (!Read(page + static_cast<std::uintptr_t>(character) * 12U, &entry)) break;
        if (entry[8] == 0U && entry[9] == 0U && entry[10] == 0U && entry[11] == 0U) continue;
        glyphs.push_back({character, entry[0], entry[1], entry[2],
            static_cast<int>(static_cast<std::int8_t>(entry[4]))});
    }
    return glyphs;
}

IDirect3DTexture9* BuildTtfAtlas(IDirect3DDevice9* device, const TtfAtlas& atlas,
    const std::vector<TtfGlyph>& glyphs, int factor)
{
    const int size = atlas.size * factor;
    IDirect3DTexture9* texture{};
    D3DLOCKED_RECT locked{};
    if (FAILED(device->CreateTexture(size, size, 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED,
            &texture, nullptr)))
        return nullptr;
    if (FAILED(texture->LockRect(0, &locked, nullptr, 0)))
    {
        texture->Release();
        return nullptr;
    }
    for (int y = 0; y < size; ++y)
    {
        auto* row = reinterpret_cast<std::uint32_t*>(
            static_cast<std::uint8_t*>(locked.pBits) + static_cast<std::size_t>(y) * locked.Pitch);
        std::fill(row, row + size, 0x00ffffffU);
    }

    HDC dc = CreateCompatibleDC(nullptr);
    HFONT font = CreateFontW(-atlas.height * factor, 0, 0, 0, atlas.bold ? FW_BOLD : FW_NORMAL,
        FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_TT_PRECIS, CLIP_DEFAULT_PRECIS,
        ANTIALIASED_QUALITY, DEFAULT_PITCH, atlas.face.c_str());
    HGDIOBJ old_font = SelectObject(dc, font);
    const MAT2 identity{{0, 1}, {0, 0}, {0, 0}, {0, 1}};
    std::vector<std::uint8_t> buffer;
    for (const TtfGlyph& glyph : glyphs)
    {
        wchar_t wide{};
        const char narrow = static_cast<char>(glyph.character);
        MultiByteToWideChar(1252, 0, &narrow, 1, &wide, 1);
        GLYPHMETRICS metrics{};
        const DWORD bytes = GetGlyphOutlineW(dc, wide, GGO_GRAY8_BITMAP, &metrics, 0, nullptr, &identity);
        if (bytes == GDI_ERROR || bytes == 0U) continue;
        buffer.resize(bytes);
        if (GetGlyphOutlineW(dc, wide, GGO_GRAY8_BITMAP, &metrics, bytes, buffer.data(), &identity) ==
            GDI_ERROR)
            continue;
        const int source_width = static_cast<int>(metrics.gmBlackBoxX);
        const int source_height = static_cast<int>(metrics.gmBlackBoxY);
        const int pitch = (source_width + 3) & ~3;
        // Top-aligned like the game's bitmap. Across, the game draws the cell
        // from pen + its rounded 1x bearing; the sharp glyph goes at its own
        // bearing from that pen instead, so rounding does not open gaps.
        const int cell_width = std::max(1, glyph.width * factor);
        const int shift = std::clamp(
            static_cast<int>(metrics.gmptGlyphOrigin.x) - glyph.left * factor,
            0, std::max(0, cell_width - source_width));
        const int target_width = std::min(source_width, cell_width - shift);
        const int cell_left = glyph.column * atlas.cell_width * factor;
        const int cell_top = glyph.row * atlas.cell_height * factor;
        const int cell_bottom = std::min(size, cell_top + atlas.cell_height * factor);
        const float ratio = 1.0f;
        for (int y = 0; y < source_height && cell_top + y < cell_bottom; ++y)
        {
            auto* row = reinterpret_cast<std::uint32_t*>(static_cast<std::uint8_t*>(locked.pBits) +
                static_cast<std::size_t>(cell_top + y) * locked.Pitch);
            for (int x = 0; x < target_width && cell_left + x < size; ++x)
            {
                const float source = (x + 0.5f) * ratio - 0.5f;
                const int whole = std::clamp(static_cast<int>(std::floor(source)), 0, source_width - 1);
                const int next = std::min(whole + 1, source_width - 1);
                const float part = std::clamp(source - static_cast<float>(whole), 0.0f, 1.0f);
                const float level = buffer[static_cast<std::size_t>(y) * pitch + whole] * (1.0f - part) +
                    buffer[static_cast<std::size_t>(y) * pitch + next] * part;
                const auto alpha = static_cast<std::uint32_t>(
                    std::clamp(std::lround(level * 255.0f / 64.0f), 0L, 255L));
                if (cell_left + shift + x < size)
                    row[cell_left + shift + x] = (alpha << 24) | 0x00ffffffU;
            }
        }
    }
    SelectObject(dc, old_font);
    DeleteObject(font);
    DeleteDC(dc);
    texture->UnlockRect(0);
    return texture;
}

void ReleaseTtfAtlases()
{
    for (auto& [_, atlas] : g_ttf_atlases)
    {
        if (atlas.texture != nullptr) atlas.texture->Release();
        atlas.texture = nullptr;
        atlas.layout = 0;
    }
}

IDirect3DTexture9* TtfTextureFor(std::uintptr_t source_texture)
{
    const auto found = g_ttf_atlases.find(source_texture);
    if (found == g_ttf_atlases.end() || g_font_device == nullptr) return nullptr;
    TtfAtlas& atlas = found->second;
    const std::vector<TtfGlyph> glyphs = CachedGlyphs(atlas.cache);
    std::uint64_t layout = 1469598103934665603ULL;
    for (const TtfGlyph& glyph : glyphs)
    {
        for (const int value : {glyph.character, glyph.column, glyph.row, glyph.width})
            layout = (layout ^ static_cast<std::uint64_t>(value)) * 1099511628211ULL;
    }
    if (atlas.texture == nullptr || layout != atlas.layout)
    {
        if (atlas.texture != nullptr) atlas.texture->Release();
        atlas.texture = BuildTtfAtlas(g_font_device, atlas, glyphs, g_atlas_factor);
        atlas.layout = layout;
    }
    return atlas.texture;
}

void ReleaseAtlases()
{
    for (auto& [_, atlas] : g_atlases)
    {
        if (atlas.texture != nullptr) atlas.texture->Release();
        atlas.texture = nullptr;
    }
}
}  // namespace

void PrepareFonts(IDirect3DDevice9* device, int factor)
{
    if (device == nullptr || factor < 2)
    {
        ReleaseAtlases();
        ReleaseTtfAtlases();
        g_atlas_factor = 0;
        return;
    }
    g_font_device = device;
    if (!g_scanned)
    {
        ScanFonts();
        ScanTtfFonts();
    }
    if (factor == g_atlas_factor) return;
    ReleaseAtlases();
    ReleaseTtfAtlases();
    g_atlas_factor = factor;
    for (auto& [_, atlas] : g_atlases) atlas.texture = BuildAtlas(device, atlas, factor);
}

IDirect3DTexture9* FontTextureFor(void* batch)
{
    if (batch == nullptr || g_atlas_factor < 2) return nullptr;
    const std::uintptr_t source =
        ReadPointer(reinterpret_cast<std::uintptr_t>(batch) + kBatchTextureOffset);
    const auto found = g_atlases.find(source);
    return found != g_atlases.end() ? found->second.texture : TtfTextureFor(source);
}
}  // namespace btui::stats_window_text
