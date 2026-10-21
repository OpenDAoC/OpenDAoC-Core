#include "stats_window_text_win.h"

#include <MinHook.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <map>
#include <string>
#include <unordered_map>
#include <vector>

namespace btui::stats_window_text
{
namespace
{
constexpr wchar_t kGameModuleName[] = L"game1127.dll";
constexpr std::uintptr_t kGameImageBase = 0x00400000U;
constexpr std::uintptr_t kUiSingletonVa = 0x0104c2bcU;
constexpr std::uintptr_t kStatsWindowOffset = 0x104U;

// Bitmap font DrawText(x, y, colour row, text, target, keyed), thiscall. It
// blits each glyph cell from the font strip into the target's image and returns
// the width it advanced. Every bitmap font shares it.
constexpr std::uintptr_t kDrawTextVa = 0x004fe0d4U;
constexpr std::uint8_t kDrawTextPrefix[] = {0x55, 0x8b, 0xec, 0x51, 0x56, 0x57, 0x33, 0xff};

// Bitmap font: +4 strip image holder, +8 colour rows, +0xc first column of each
// glyph, +0x40c the column after it, +0x80c row height. A glyph cell's last
// column is the gap before the next one.
constexpr std::uintptr_t kFontImageOffset = 0x04U;
constexpr std::uintptr_t kFontRowsOffset = 0x08U;
constexpr std::uintptr_t kFontStartOffset = 0x0cU;
constexpr std::uintptr_t kFontEndOffset = 0x40cU;
constexpr std::uintptr_t kFontHeightOffset = 0x80cU;
// Image holders keep their NiPixelData at +0xc.
constexpr std::uintptr_t kHolderObjectOffset = 0x0cU;
// NiPixelData.
constexpr std::uintptr_t kPixelMasksOffset = 0x14U;
constexpr std::uintptr_t kPixelBitsOffset = 0x24U;
constexpr std::uintptr_t kPixelPaletteOffset = 0x30U;
constexpr std::uintptr_t kPixelsOffset = 0x34U;
constexpr std::uintptr_t kPixelWidthsOffset = 0x38U;
constexpr std::uintptr_t kPixelHeightsOffset = 0x3cU;
constexpr std::uintptr_t kPixelLevelOffsetsOffset = 0x40U;
constexpr std::uintptr_t kPixelStrideOffset = 0x48U;
// NiPalette entries, four bytes each in R, G, B, A order.
constexpr std::uintptr_t kPaletteEntriesOffset = 0x18U;
// Native window: its composited image holder and the tiles cut from it.
constexpr std::uintptr_t kWindowImageOffset = 0x20U;
constexpr std::uintptr_t kWindowTilesOffset = 0x40U;
constexpr std::uintptr_t kWindowTileColumnsOffset = 0x44U;
constexpr std::uintptr_t kWindowTileRowsOffset = 0x48U;
// Tile: [1] image holder, [2] holder of its quad batch, [3] x, [4] y.
// Batch +0x10 is the NiTriShape the renderer is handed.
constexpr std::uintptr_t kBatchGeometryOffset = 0x10U;
// Arial's cap height as a fraction of its em.
constexpr float kArialCapHeight = 0.716f;
constexpr std::size_t kMaximumOperations = 1024U;

using DrawTextFn = int(__thiscall*)(void*, int, int, unsigned, const char*, void*, int);

struct Image
{
    std::uint8_t* pixels{};
    int width{};
    int height{};
    int stride{};
    const std::uint8_t* palette{};
};

struct FontInfo
{
    int height{};
    int cap_top{};
    int cap_bottom{};
    bool bold{};
    std::uint32_t key{};
    std::array<int, 256> widths{};
    std::vector<std::uint32_t> colours;
};

struct TextOperation
{
    RECT rect{};
    bool keyed{};
    std::uint32_t colour{};
    std::uint32_t key{};
    int height{};
    int cap_top{};
    int cap_bottom{};
    bool bold{};
    std::string text;
    std::vector<int> widths;
    std::vector<std::uint32_t> drawn;
    // The window pixels under the string before it was drawn: what the copy
    // shows beneath the sharp glyphs, since enlarging the window's own pixels
    // would put the low-resolution glyphs there too.
    std::vector<std::uint32_t> background;
};

struct TileTexture
{
    IDirect3DTexture9* texture{};
    RECT rect{};
    bool dirty{true};
};

LogFunction g_log{};
DrawTextFn g_draw_text_original{};
std::unordered_map<void*, FontInfo> g_fonts;
std::vector<TextOperation> g_operations;
// The window image as last copied, and the copy at g_factor times its size.
std::uint8_t* g_window_pixels{};
int g_window_width{};
int g_window_height{};
std::vector<std::uint32_t> g_mirror;
std::vector<std::uint32_t> g_shadow;
int g_factor{};
std::map<void*, TileTexture> g_tiles;
IDirect3DDevice9* g_device{};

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

std::uintptr_t StatsWindow()
{
    return ReadPointer(ReadPointer(GameAddress(kUiSingletonVa)) + kStatsWindowOffset);
}

bool ReadImage(std::uintptr_t pixel_data, Image* image)
{
    if (pixel_data == 0U) return false;
    const std::uintptr_t widths = ReadPointer(pixel_data + kPixelWidthsOffset);
    const std::uintptr_t heights = ReadPointer(pixel_data + kPixelHeightsOffset);
    const std::uintptr_t offsets = ReadPointer(pixel_data + kPixelLevelOffsetsOffset);
    const std::uintptr_t pixels = ReadPointer(pixel_data + kPixelsOffset);
    std::uint32_t width{};
    std::uint32_t height{};
    std::uint32_t offset{};
    std::uint32_t stride{};
    if (widths == 0U || heights == 0U || offsets == 0U || pixels == 0U ||
        !Read(widths, &width) || !Read(heights, &height) || !Read(offsets, &offset) ||
        !Read(pixel_data + kPixelStrideOffset, &stride))
        return false;
    image->pixels = reinterpret_cast<std::uint8_t*>(pixels + offset);
    image->width = static_cast<int>(width);
    image->height = static_cast<int>(height);
    image->stride = static_cast<int>(stride);
    const std::uintptr_t palette = ReadPointer(pixel_data + kPixelPaletteOffset);
    image->palette = palette != 0U
        ? reinterpret_cast<const std::uint8_t*>(ReadPointer(palette + kPaletteEntriesOffset))
        : nullptr;
    return width > 0U && height > 0U && (stride == 4U || (stride == 1U && image->palette));
}

// RGBA32 with R in the low byte: the only layout the window images use.
bool IsRgbaImage(std::uintptr_t pixel_data)
{
    std::array<std::uint32_t, 4> masks{};
    std::uint32_t bits{};
    return Read(pixel_data + kPixelMasksOffset, &masks) &&
        Read(pixel_data + kPixelBitsOffset, &bits) && bits == 32U &&
        masks[0] == 0x000000ffU && masks[1] == 0x0000ff00U &&
        masks[2] == 0x00ff0000U && masks[3] == 0xff000000U;
}

std::uint32_t PixelAt(const Image& image, int x, int y)
{
    const std::uint8_t* pixel = image.pixels +
        (static_cast<std::size_t>(y) * image.width + x) * image.stride;
    if (image.stride == 4) return *reinterpret_cast<const std::uint32_t*>(pixel);
    return *reinterpret_cast<const std::uint32_t*>(image.palette + *pixel * 4U);
}

std::uintptr_t WindowImageData(std::uintptr_t window)
{
    const std::uintptr_t data = ReadPointer(
        ReadPointer(window + kWindowImageOffset) + kHolderObjectOffset);
    return data != 0U && IsRgbaImage(data) ? data : 0U;
}

const FontInfo* FontFor(void* font)
{
    const auto found = g_fonts.find(font);
    if (found != g_fonts.end()) return &found->second;

    const auto base = reinterpret_cast<std::uintptr_t>(font);
    FontInfo info;
    std::uint32_t rows{};
    std::array<std::uint32_t, 256> starts{};
    std::array<std::uint32_t, 256> ends{};
    std::uint32_t height{};
    Image strip;
    if (!Read(base + kFontRowsOffset, &rows) || !Read(base + kFontStartOffset, &starts) ||
        !Read(base + kFontEndOffset, &ends) || !Read(base + kFontHeightOffset, &height) ||
        height == 0U || rows == 0U || rows > 64U ||
        !ReadImage(ReadPointer(ReadPointer(base + kFontImageOffset) + kHolderObjectOffset),
            &strip) ||
        static_cast<int>(rows * height) > strip.height)
        return nullptr;
    info.height = static_cast<int>(height);
    for (std::size_t c = 0; c < 256; ++c)
        info.widths[c] = ends[c] > starts[c] ? static_cast<int>(ends[c] - starts[c]) : 0;

    // The cell's top-left pixel is background: the colour the blit keys out.
    const int h_left = static_cast<int>(starts['H']);
    const int h_right = static_cast<int>(ends['H']);
    if (h_right <= h_left || h_right > strip.width) return nullptr;
    info.key = PixelAt(strip, h_left, 0);
    info.cap_top = info.height;
    info.cap_bottom = -1;
    for (int y = 0; y < info.height; ++y)
    {
        for (int x = h_left; x < h_right - 1; ++x)
        {
            if (PixelAt(strip, x, y) == info.key) continue;
            info.cap_top = std::min(info.cap_top, y);
            info.cap_bottom = std::max(info.cap_bottom, y);
        }
    }
    if (info.cap_bottom < info.cap_top) return nullptr;
    // A stem two pixels wide is the bold face.
    const int middle = (info.cap_top + info.cap_bottom) / 2;
    info.bold = PixelAt(strip, h_left, middle) != info.key &&
        PixelAt(strip, h_left + 1, middle) != info.key &&
        PixelAt(strip, h_left + 1, info.cap_top) != info.key;
    for (std::uint32_t row = 0; row < rows; ++row)
    {
        std::map<std::uint32_t, int> counts;
        for (int y = 0; y < info.height; ++y)
        {
            for (int x = h_left; x < h_right - 1; ++x)
            {
                const std::uint32_t colour =
                    PixelAt(strip, x, static_cast<int>(row) * info.height + y);
                if (colour != info.key) ++counts[colour];
            }
        }
        std::uint32_t colour = 0xffffffffU;
        int best = 0;
        for (const auto& [value, count] : counts)
        {
            if (count > best) { best = count; colour = value; }
        }
        info.colours.push_back(colour);
    }
    return &g_fonts.emplace(font, std::move(info)).first->second;
}

std::uint32_t Blend(std::uint32_t under, std::uint32_t over, std::uint32_t coverage)
{
    if (coverage == 0U) return under;
    if (coverage >= 255U) return over | 0xff000000U;
    std::uint32_t result = 0U;
    for (int shift = 0; shift < 24; shift += 8)
    {
        const std::uint32_t a = (under >> shift) & 0xffU;
        const std::uint32_t b = (over >> shift) & 0xffU;
        result |= ((a * (255U - coverage) + b * coverage) / 255U) << shift;
    }
    const std::uint32_t alpha = under >> 24;
    result |= (alpha + (255U - alpha) * coverage / 255U) << 24;
    return result;
}

void MarkTilesDirty(const RECT& rect)
{
    for (auto& [_, tile] : g_tiles)
    {
        RECT overlap{};
        if (IntersectRect(&overlap, &tile.rect, &rect)) tile.dirty = true;
    }
}

// Draws one string into the high-resolution copy: set in Arial with its own
// spacing, then fitted to the width the bitmap font gave it, so it still ends
// where the game measured it to and right-aligned numbers stay aligned.
void RenderOperation(const TextOperation& operation)
{
    const int factor = g_factor;
    const int height = operation.height * factor;
    std::wstring text;
    int cells = 0;
    for (std::size_t i = 0; i < operation.text.size(); ++i)
    {
        const auto byte = static_cast<unsigned char>(operation.text[i]);
        if (byte <= 0x1fU || operation.widths[i] <= 0) continue;
        wchar_t character{};
        const char narrow = static_cast<char>(byte);
        MultiByteToWideChar(1252, 0, &narrow, 1, &character, 1);
        text.push_back(character);
        cells += operation.widths[i];
    }
    // The last cell's gap is not part of the string.
    const int target = std::max(1, cells - 1) * factor;
    if (text.empty() || height <= 0) return;

    HDC dc = CreateCompatibleDC(nullptr);
    const int cap = (operation.cap_bottom - operation.cap_top + 1) * factor;
    HFONT font = CreateFontW(
        -static_cast<int>(std::lround(cap / kArialCapHeight)), 0, 0, 0,
        operation.bold ? FW_BOLD : FW_NORMAL, FALSE, FALSE, FALSE, ANSI_CHARSET,
        OUT_TT_PRECIS, CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY,
        VARIABLE_PITCH | FF_SWISS, L"Arial");
    HGDIOBJ old_font = SelectObject(dc, font);
    SIZE natural{};
    GetTextExtentPoint32W(dc, text.c_str(), static_cast<int>(text.size()), &natural);
    const int padding = 2 * factor;
    const int width = static_cast<int>(std::max(1L, natural.cx)) + 2 * padding;

    BITMAPINFO info{};
    info.bmiHeader.biSize = sizeof(info.bmiHeader);
    info.bmiHeader.biWidth = width;
    info.bmiHeader.biHeight = -height;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;
    void* bits{};
    HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (bitmap == nullptr || bits == nullptr)
    {
        SelectObject(dc, old_font);
        DeleteObject(font);
        if (bitmap != nullptr) DeleteObject(bitmap);
        DeleteDC(dc);
        return;
    }
    std::memset(bits, 0, static_cast<std::size_t>(width) * height * 4U);
    HGDIOBJ old_bitmap = SelectObject(dc, bitmap);
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB(255, 255, 255));
    SetTextAlign(dc, TA_BASELINE | TA_LEFT);
    TextOutW(dc, padding, (operation.cap_bottom + 1) * factor, text.c_str(),
        static_cast<int>(text.size()));
    GdiFlush();

    // Within reason the string is stretched to fit; past that, set as it is.
    const float ratio = static_cast<float>(std::max(1L, natural.cx)) / static_cast<float>(target);
    const bool fit = ratio > 0.7f && ratio < 1.4f;
    const int drawn = fit ? target : std::min<int>(natural.cx,
        (operation.rect.right - operation.rect.left) * factor);
    const auto* coverage = static_cast<const std::uint32_t*>(bits);
    const auto level_at = [&](int x, int y) -> float
    {
        if (x < 0 || x >= width) return 0.0f;
        const std::uint32_t sample = coverage[static_cast<std::size_t>(y) * width + x];
        return static_cast<float>(std::max({sample & 0xffU, (sample >> 8) & 0xffU,
            (sample >> 16) & 0xffU}));
    };

    const int shadow_width = g_window_width * factor;
    const int shadow_height = g_window_height * factor;
    const int left = operation.rect.left * factor;
    const int top = operation.rect.top * factor;
    if (!operation.keyed)
    {
        for (int y = top; y < std::min<int>(shadow_height, operation.rect.bottom * factor); ++y)
            for (int x = left; x < std::min<int>(shadow_width, operation.rect.right * factor); ++x)
                g_shadow[static_cast<std::size_t>(y) * shadow_width + x] = operation.key;
    }
    for (int y = 0; y < height; ++y)
    {
        const int sy = top + y;
        if (sy < 0 || sy >= shadow_height) continue;
        for (int px = 0; px < drawn; ++px)
        {
            const int sx = left + px;
            if (sx < 0 || sx >= shadow_width) continue;
            float level;
            if (fit)
            {
                const float source = padding + (px + 0.5f) * ratio - 0.5f;
                const int whole = static_cast<int>(std::floor(source));
                const float part = source - static_cast<float>(whole);
                level = level_at(whole, y) * (1.0f - part) + level_at(whole + 1, y) * part;
            }
            else
            {
                level = level_at(padding + px, y);
            }
            std::uint32_t& pixel = g_shadow[static_cast<std::size_t>(sy) * shadow_width + sx];
            pixel = Blend(pixel, operation.colour & 0x00ffffffU,
                static_cast<std::uint32_t>(std::lround(level)));
        }
    }

    SelectObject(dc, old_font);
    SelectObject(dc, old_bitmap);
    DeleteObject(font);
    DeleteObject(bitmap);
    DeleteDC(dc);
}

std::uint32_t WindowPixel(int x, int y)
{
    return reinterpret_cast<const std::uint32_t*>(g_window_pixels)[
        static_cast<std::size_t>(y) * g_window_width + x];
}

void FillShadow(int x, int y, std::uint32_t colour)
{
    const int factor = g_factor;
    const int shadow_width = g_window_width * factor;
    for (int dy = 0; dy < factor; ++dy)
    {
        std::uint32_t* row = g_shadow.data() +
            static_cast<std::size_t>(y * factor + dy) * shadow_width + x * factor;
        std::fill(row, row + factor, colour);
    }
}

bool OperationStillDrawn(const TextOperation& operation)
{
    std::size_t index = 0;
    for (LONG y = operation.rect.top; y < operation.rect.bottom; ++y)
        for (LONG x = operation.rect.left; x < operation.rect.right; ++x)
            if (WindowPixel(x, y) != operation.drawn[index++]) return false;
    return true;
}

// Lays the pixels from under a string back into the copy, within `clip`.
void FillBackground(const TextOperation& operation, const RECT& clip)
{
    const LONG width = operation.rect.right - operation.rect.left;
    if (operation.background.size() !=
        static_cast<std::size_t>(width) * (operation.rect.bottom - operation.rect.top))
        return;
    RECT area{};
    if (!IntersectRect(&area, &operation.rect, &clip)) return;
    for (LONG y = area.top; y < area.bottom; ++y)
        for (LONG x = area.left; x < area.right; ++x)
            FillShadow(x, y, operation.background[static_cast<std::size_t>(y - operation.rect.top) * width +
                (x - operation.rect.left)]);
}

// Puts a rectangle of the copy back to the enlarged window pixels and draws
// again the strings still standing in it. Sharp strokes reach past a string's
// low-resolution pixels, so when the string goes this is what clears them.
void Restore(const RECT& rect)
{
    for (LONG y = rect.top; y < rect.bottom; ++y)
        for (LONG x = rect.left; x < rect.right; ++x)
            FillShadow(x, y, g_mirror[static_cast<std::size_t>(y) * g_window_width + x]);
    for (const TextOperation& operation : g_operations)
    {
        RECT overlap{};
        if (!IntersectRect(&overlap, &operation.rect, &rect)) continue;
        FillBackground(operation, rect);
        RenderOperation(operation);
    }
    MarkTilesDirty({rect.left * g_factor, rect.top * g_factor,
        rect.right * g_factor, rect.bottom * g_factor});
}

// Copies every pixel the game changed since the last look into the
// high-resolution copy, enlarged, and forgets text that was drawn over.
void SyncShadow()
{
    if (g_factor < 2 || g_window_pixels == nullptr) return;
    RECT changed{LONG_MAX, LONG_MAX, LONG_MIN, LONG_MIN};
    for (int y = 0; y < g_window_height; ++y)
    {
        const auto* live = reinterpret_cast<const std::uint32_t*>(g_window_pixels) +
            static_cast<std::size_t>(y) * g_window_width;
        std::uint32_t* mirror = g_mirror.data() + static_cast<std::size_t>(y) * g_window_width;
        if (std::memcmp(live, mirror, g_window_width * 4U) == 0) continue;
        for (int x = 0; x < g_window_width; ++x)
        {
            if (live[x] == mirror[x]) continue;
            mirror[x] = live[x];
            FillShadow(x, y, live[x]);
            changed.left = std::min<LONG>(changed.left, x);
            changed.right = std::max<LONG>(changed.right, x + 1);
            changed.top = std::min<LONG>(changed.top, y);
            changed.bottom = std::max<LONG>(changed.bottom, y + 1);
        }
    }
    if (changed.left == LONG_MAX) return;
    const RECT scaled{changed.left * g_factor, changed.top * g_factor,
        changed.right * g_factor, changed.bottom * g_factor};
    MarkTilesDirty(scaled);
    std::vector<RECT> gone;
    std::erase_if(g_operations, [&](const TextOperation& operation)
    {
        RECT overlap{};
        const bool erased = IntersectRect(&overlap, &operation.rect, &changed) &&
            !OperationStillDrawn(operation);
        if (erased) gone.push_back(operation.rect);
        return erased;
    });
    for (const RECT& rect : gone) Restore(rect);
}

void ReleaseTiles()
{
    for (auto& [_, tile] : g_tiles)
        if (tile.texture != nullptr) tile.texture->Release();
    g_tiles.clear();
}

// Starts the copy over from the window image, then draws again every string
// that is still on it.
void Rebuild(int factor)
{
    g_factor = factor;
    const std::size_t count = static_cast<std::size_t>(g_window_width) * g_window_height;
    g_mirror.assign(reinterpret_cast<const std::uint32_t*>(g_window_pixels),
        reinterpret_cast<const std::uint32_t*>(g_window_pixels) + count);
    g_shadow.assign(count * factor * factor, 0U);
    for (int y = 0; y < g_window_height; ++y)
        for (int x = 0; x < g_window_width; ++x)
            FillShadow(x, y, g_mirror[static_cast<std::size_t>(y) * g_window_width + x]);
    std::erase_if(g_operations, [](const TextOperation& operation)
    {
        return !OperationStillDrawn(operation);
    });
    for (const TextOperation& operation : g_operations)
    {
        FillBackground(operation, operation.rect);
        RenderOperation(operation);
    }
    ReleaseTiles();
}

bool AttachWindow(std::uintptr_t window)
{
    Image image;
    const std::uintptr_t data = WindowImageData(window);
    if (data == 0U || !ReadImage(data, &image) || image.stride != 4) return false;
    if (image.pixels != g_window_pixels || image.width != g_window_width ||
        image.height != g_window_height)
    {
        g_window_pixels = image.pixels;
        g_window_width = image.width;
        g_window_height = image.height;
        g_operations.clear();
        g_factor = 0;
    }
    return true;
}

int __fastcall DrawTextHook(void* font, void*, int x, int y, unsigned row,
    const char* text, void* target, int keyed)
{
    const std::uintptr_t window = StatsWindow();
    const std::uintptr_t target_data = target != nullptr
        ? ReadPointer(reinterpret_cast<std::uintptr_t>(target) + kHolderObjectOffset) : 0U;
    if (window == 0U || text == nullptr || target_data == 0U ||
        target_data != WindowImageData(window) || !AttachWindow(window))
        return g_draw_text_original(font, x, y, row, text, target, keyed);

    SyncShadow();
    // Where the string will land, from the font's own widths, to keep what is
    // under it.
    std::vector<std::uint32_t> background;
    const FontInfo* measured = FontFor(font);
    if (measured != nullptr)
    {
        int expected = 0;
        for (const char* c = text; *c != '\0'; ++c)
        {
            const auto byte = static_cast<unsigned char>(*c);
            if (byte > 0x1fU) expected += measured->widths[byte];
        }
        if (x >= 0 && y >= 0 && x + expected <= g_window_width &&
            y + measured->height <= g_window_height)
        {
            for (int py = y; py < y + measured->height; ++py)
                for (int px = x; px < x + expected; ++px)
                    background.push_back(WindowPixel(px, py));
        }
    }
    const int width = g_draw_text_original(font, x, y, row, text, target, keyed);
    const FontInfo* info = FontFor(font);
    if (info == nullptr || width <= 0) return width;

    // A string not wholly on the window keeps its enlarged pixels instead.
    if (x < 0 || y < 0 || x + width > g_window_width || y + info->height > g_window_height)
        return width;
    TextOperation operation;
    operation.rect = {x, y, x + width, y + info->height};
    operation.keyed = keyed != 0;
    operation.colour = info->colours[row < info->colours.size() ? row : 0];
    operation.key = info->key;
    operation.height = info->height;
    operation.cap_top = info->cap_top;
    operation.cap_bottom = info->cap_bottom;
    operation.bold = info->bold;
    operation.text = text;
    for (const char c : operation.text)
        operation.widths.push_back(info->widths[static_cast<unsigned char>(c)]);
    const RECT clipped = operation.rect;
    for (LONG py = clipped.top; py < clipped.bottom; ++py)
        for (LONG px = clipped.left; px < clipped.right; ++px)
            operation.drawn.push_back(WindowPixel(px, py));
    operation.background = std::move(background);

    std::vector<RECT> covered;
    std::erase_if(g_operations, [&](const TextOperation& existing)
    {
        RECT overlap{};
        const bool erased = IntersectRect(&overlap, &existing.rect, &clipped) != FALSE;
        if (erased) covered.push_back(existing.rect);
        return erased;
    });
    if (g_factor >= 2)
    {
        // The mirror still holds what was there before this string: clear the
        // strings it replaced back to that.
        for (const RECT& rect : covered) Restore(rect);
        // Take the glyphs' low-resolution pixels as seen so they are not
        // enlarged over the sharp ones, then draw the sharp ones.
        for (LONG py = clipped.top; py < clipped.bottom; ++py)
            for (LONG px = clipped.left; px < clipped.right; ++px)
                g_mirror[static_cast<std::size_t>(py) * g_window_width + px] =
                    WindowPixel(px, py);
        RenderOperation(operation);
        MarkTilesDirty({clipped.left * g_factor, clipped.top * g_factor,
            clipped.right * g_factor, clipped.bottom * g_factor});
    }
    if (g_operations.size() < kMaximumOperations) g_operations.push_back(std::move(operation));
    return width;
}

void UploadTile(TileTexture& tile)
{
    D3DLOCKED_RECT locked{};
    if (FAILED(tile.texture->LockRect(0, &locked, nullptr, 0))) return;
    const int shadow_width = g_window_width * g_factor;
    const int shadow_height = g_window_height * g_factor;
    const int width = tile.rect.right - tile.rect.left;
    const int height = tile.rect.bottom - tile.rect.top;
    for (int y = 0; y < height; ++y)
    {
        auto* out = reinterpret_cast<std::uint32_t*>(
            static_cast<std::uint8_t*>(locked.pBits) + static_cast<std::size_t>(y) * locked.Pitch);
        const int sy = tile.rect.top + y;
        for (int x = 0; x < width; ++x)
        {
            const int sx = tile.rect.left + x;
            std::uint32_t rgba = 0U;
            if (sx < shadow_width && sy < shadow_height)
                rgba = g_shadow[static_cast<std::size_t>(sy) * shadow_width + sx];
            // R, G, B, A bytes to D3DFMT_A8R8G8B8.
            out[x] = (rgba & 0xff00ff00U) | ((rgba & 0xffU) << 16) | ((rgba >> 16) & 0xffU);
        }
    }
    tile.texture->UnlockRect(0);
    tile.dirty = false;
}

void RefreshTiles(IDirect3DDevice9* device, std::uintptr_t window)
{
    std::uint32_t columns{};
    std::uint32_t rows{};
    const std::uintptr_t tiles = ReadPointer(window + kWindowTilesOffset);
    if (tiles == 0U || !Read(window + kWindowTileColumnsOffset, &columns) ||
        !Read(window + kWindowTileRowsOffset, &rows) || columns * rows > 64U)
        return;
    std::map<void*, TileTexture> current;
    for (std::uint32_t i = 0; i < columns * rows; ++i)
    {
        const std::uintptr_t tile = ReadPointer(tiles + 4U * i);
        std::array<std::uint32_t, 5> fields{};
        if (tile == 0U || !Read(tile, &fields)) continue;
        Image image;
        const auto geometry = reinterpret_cast<void*>(ReadPointer(
            ReadPointer(fields[2] + kHolderObjectOffset) + kBatchGeometryOffset));
        if (geometry == nullptr ||
            !ReadImage(ReadPointer(fields[1] + kHolderObjectOffset), &image))
            continue;
        const RECT rect{static_cast<LONG>(fields[3]) * g_factor,
            static_cast<LONG>(fields[4]) * g_factor,
            static_cast<LONG>(fields[3] + image.width) * g_factor,
            static_cast<LONG>(fields[4] + image.height) * g_factor};
        auto found = g_tiles.find(geometry);
        if (found != g_tiles.end() && EqualRect(&found->second.rect, &rect))
        {
            current.emplace(geometry, found->second);
            g_tiles.erase(found);
            continue;
        }
        TileTexture created;
        created.rect = rect;
        if (FAILED(device->CreateTexture(rect.right - rect.left, rect.bottom - rect.top, 1, 0,
                D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &created.texture, nullptr)))
            continue;
        current.emplace(geometry, created);
    }
    ReleaseTiles();
    g_tiles = std::move(current);
    for (auto& [_, tile] : g_tiles)
        if (tile.dirty) UploadTile(tile);
}
}  // namespace

bool Install(LogFunction log)
{
    g_log = log;
    const std::uintptr_t draw_text = GameAddress(kDrawTextVa);
    if (draw_text == 0U || std::memcmp(reinterpret_cast<const void*>(draw_text),
            kDrawTextPrefix, sizeof(kDrawTextPrefix)) != 0)
    {
        if (g_log != nullptr) g_log(L"Stats window text: unexpected game code; not installed.");
        return false;
    }
    if (MH_CreateHook(reinterpret_cast<void*>(draw_text),
            reinterpret_cast<void*>(&DrawTextHook),
            reinterpret_cast<void**>(&g_draw_text_original)) != MH_OK ||
        MH_EnableHook(reinterpret_cast<void*>(draw_text)) != MH_OK)
    {
        if (g_log != nullptr) g_log(L"Stats window text: could not hook DrawText.");
        return false;
    }
    if (g_log != nullptr) g_log(L"Stats window text hook installed.");
    return true;
}

void PrepareFrame(IDirect3DDevice9* device, int factor)
{
    PrepareFonts(device, factor);
    const std::uintptr_t window = StatsWindow();
    if (device == nullptr || factor < 2 || window == 0U || !AttachWindow(window))
    {
        ReleaseTiles();
        g_factor = 0;
        return;
    }
    if (device != g_device)
    {
        ReleaseTiles();
        g_device = device;
    }
    if (factor != g_factor) Rebuild(factor);
    else SyncShadow();
    RefreshTiles(device, window);
}

IDirect3DTexture9* TextureFor(void* geometry)
{
    if (g_factor < 2) return nullptr;
    const auto found = g_tiles.find(geometry);
    return found != g_tiles.end() ? found->second.texture : nullptr;
}
}  // namespace btui::stats_window_text
