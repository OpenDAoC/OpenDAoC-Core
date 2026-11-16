#include "character_select_text_win.h"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <map>
#include <tuple>

namespace btui::character_select_text
{
namespace
{
using Key = std::tuple<std::wstring, Face, int, int, bool>;

IDirect3DDevice9* g_device{};
std::map<Key, Rendered> g_cache;

HFONT CreateFace(Face face, int pixel_height)
{
    (void)face;
    // Georgia ships with Windows; where it is missing (Wine) the nearest serif
    // stands in.
    return CreateFontW(-pixel_height, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_TT_PRECIS,
        CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, VARIABLE_PITCH | FF_ROMAN, L"Georgia");
}

Rendered Create(IDirect3DDevice9* device, const std::wstring& text, Face face, int pixel_height,
    int max_width, bool wrap)
{
    const UINT layout = wrap ? DT_WORDBREAK | DT_NOPREFIX : DT_SINGLELINE | DT_NOPREFIX;
    Rendered rendered;
    HDC dc = CreateCompatibleDC(nullptr);
    HFONT font = dc != nullptr ? CreateFace(face, pixel_height) : nullptr;
    if (font == nullptr)
    {
        if (dc != nullptr) DeleteDC(dc);
        return rendered;
    }
    const HGDIOBJ previous_font = SelectObject(dc, font);
    RECT bounds{0, 0, max_width, 0};
    DrawTextW(dc, text.c_str(), static_cast<int>(text.size()), &bounds, layout | DT_CALCRECT);
    // Room for antialiased edges on either side.
    const int width = std::min(static_cast<int>(bounds.right), max_width) + 2;
    const int height = static_cast<int>(bounds.bottom) + 2;

    BITMAPINFO info{};
    info.bmiHeader.biSize = sizeof(info.bmiHeader);
    info.bmiHeader.biWidth = width;
    info.bmiHeader.biHeight = -height;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;
    void* bits{};
    HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (bitmap != nullptr && width > 2 && height > 2)
    {
        const HGDIOBJ previous_bitmap = SelectObject(dc, bitmap);
        std::memset(bits, 0, static_cast<std::size_t>(width) * height * 4U);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, RGB(255, 255, 255));
        RECT area{1, 1, width - 1, height - 1};
        DrawTextW(dc, text.c_str(), static_cast<int>(text.size()), &area,
            wrap ? layout : layout | DT_END_ELLIPSIS);
        GdiFlush();

        IDirect3DTexture9* texture{};
        D3DLOCKED_RECT locked{};
        if (SUCCEEDED(device->CreateTexture(static_cast<UINT>(width), static_cast<UINT>(height), 1, 0,
                D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &texture, nullptr)) &&
            SUCCEEDED(texture->LockRect(0, &locked, nullptr, 0)))
        {
            // Grayscale antialiasing leaves coverage in every channel.
            const auto* source = static_cast<const std::uint32_t*>(bits);
            for (int y = 0; y < height; ++y)
            {
                auto* row = reinterpret_cast<std::uint32_t*>(static_cast<std::uint8_t*>(locked.pBits) + y * locked.Pitch);
                for (int x = 0; x < width; ++x)
                {
                    const std::uint32_t coverage = (source[y * width + x] >> 8U) & 0xffU;
                    row[x] = (coverage << 24U) | 0x00ffffffU;
                }
            }
            texture->UnlockRect(0);
            rendered = {texture, width, height};
        }
        else if (texture != nullptr)
            texture->Release();
        SelectObject(dc, previous_bitmap);
    }
    if (bitmap != nullptr) DeleteObject(bitmap);
    SelectObject(dc, previous_font);
    DeleteObject(font);
    DeleteDC(dc);
    return rendered;
}
}  // namespace

Rendered Render(IDirect3DDevice9* device, const std::wstring& text, Face face, int pixel_height,
    int max_width, bool wrap)
{
    if (device == nullptr || text.empty() || pixel_height <= 0 || max_width <= 0) return {};
    if (device != g_device)
    {
        Clear();
        g_device = device;
    }
    const Key key{text, face, pixel_height, max_width, wrap};
    const auto found = g_cache.find(key);
    if (found != g_cache.end()) return found->second;
    // The names and locations on one account are few; a size change (a new
    // window size) leaves the old set unused, so start again.
    if (g_cache.size() > 256U) Clear(), g_device = device;
    const Rendered rendered = Create(device, text, face, pixel_height, max_width, wrap);
    if (rendered.texture != nullptr) g_cache.emplace(key, rendered);
    return rendered;
}

void Clear()
{
    for (auto& [key, rendered] : g_cache)
        if (rendered.texture != nullptr) rendered.texture->Release();
    g_cache.clear();
    g_device = nullptr;
}
}  // namespace btui::character_select_text
