#include "character_select_art_win.h"

#include <algorithm>
#include <cstdint>
#include <cstring>
#include <map>
#include <vector>

namespace btui::character_select_art
{
namespace
{
struct Pixels
{
    int width{};
    int height{};
    std::vector<std::uint32_t> bgra;
};

IDirect3DDevice9* g_device{};
std::map<int, Texture> g_textures;

HMODULE ThisModule()
{
    HMODULE module{};
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&ThisModule), &module);
    return module;
}

// Uncompressed TGA: colour-mapped (type 1, 8-bit indices into a 24-bit
// palette), as the classic art ships, or true colour (type 2, 24 or 32 bits),
// for the words cut out with alpha.
bool DecodeTga(const std::uint8_t* data, std::size_t size, Pixels& pixels)
{
    if (size < 18U) return false;
    const std::size_t id_length = data[0];
    const bool mapped = data[1] == 1U && data[2] == 1U && data[16] == 8U;
    const bool true_colour = data[1] == 0U && data[2] == 2U && (data[16] == 24U || data[16] == 32U);
    if (!mapped && !true_colour) return false;
    const int map_first = data[3] | (data[4] << 8);
    const int map_length = mapped ? data[5] | (data[6] << 8) : 0;
    if (mapped && data[7] != 24U) return false;
    pixels.width = data[12] | (data[13] << 8);
    pixels.height = data[14] | (data[15] << 8);
    const bool top_down = (data[17] & 0x20U) != 0U;
    if (pixels.width <= 0 || pixels.height <= 0) return false;
    const std::size_t palette_at = 18U + id_length;
    const std::size_t pixels_at = palette_at + static_cast<std::size_t>(map_length) * 3U;
    const std::size_t bytes = mapped ? 1U : data[16] / 8U;
    if (size < pixels_at + static_cast<std::size_t>(pixels.width) * pixels.height * bytes) return false;
    pixels.bgra.resize(static_cast<std::size_t>(pixels.width) * pixels.height);
    for (int y = 0; y < pixels.height; ++y)
    {
        const int row = top_down ? y : pixels.height - 1 - y;
        for (int x = 0; x < pixels.width; ++x)
        {
            const std::uint8_t* source = data + pixels_at + (static_cast<std::size_t>(row) * pixels.width + x) * bytes;
            const std::uint8_t* entry = source;
            std::uint32_t colour = 0xff000000U;
            if (mapped)
            {
                const int index = source[0] - map_first;
                entry = index >= 0 && index < map_length ? data + palette_at + static_cast<std::size_t>(index) * 3U
                                                         : nullptr;
            }
            else if (bytes == 4U)
                colour = static_cast<std::uint32_t>(source[3]) << 24U;
            if (entry != nullptr)
                colour |= static_cast<std::uint32_t>(entry[0]) | (static_cast<std::uint32_t>(entry[1]) << 8U) |
                    (static_cast<std::uint32_t>(entry[2]) << 16U);
            pixels.bgra[static_cast<std::size_t>(y) * pixels.width + x] = colour;
        }
    }
    return true;
}

bool LoadResource(int id, Pixels& pixels)
{
    const HMODULE module = ThisModule();
    const HRSRC resource = FindResourceW(module, MAKEINTRESOURCEW(id), MAKEINTRESOURCEW(10));
    const HGLOBAL loaded = resource != nullptr ? ::LoadResource(module, resource) : nullptr;
    const void* data = loaded != nullptr ? LockResource(loaded) : nullptr;
    return data != nullptr &&
        DecodeTga(static_cast<const std::uint8_t*>(data), SizeofResource(module, resource), pixels);
}

int PowerOfTwo(int value)
{
    int size = 1;
    while (size < value) size <<= 1;
    return size;
}

Texture Upload(IDirect3DDevice9* device, const Pixels& pixels)
{
    Texture result;
    result.width = pixels.width;
    result.height = pixels.height;
    result.texture_width = PowerOfTwo(pixels.width);
    result.texture_height = PowerOfTwo(pixels.height);
    IDirect3DTexture9* texture{};
    D3DLOCKED_RECT locked{};
    if (FAILED(device->CreateTexture(static_cast<UINT>(result.texture_width),
            static_cast<UINT>(result.texture_height), 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &texture,
            nullptr)) ||
        FAILED(texture->LockRect(0, &locked, nullptr, 0)))
    {
        if (texture != nullptr) texture->Release();
        return {};
    }
    for (int y = 0; y < result.texture_height; ++y)
    {
        auto* row = reinterpret_cast<std::uint32_t*>(static_cast<std::uint8_t*>(locked.pBits) + y * locked.Pitch);
        // Edge pixels repeat into the padding, so filtering at the border
        // does not pull in black.
        const int source_y = std::min(y, pixels.height - 1);
        for (int x = 0; x < result.texture_width; ++x)
            row[x] = pixels.bgra[static_cast<std::size_t>(source_y) * pixels.width + std::min(x, pixels.width - 1)];
    }
    texture->UnlockRect(0);
    result.texture = texture;
    return result;
}

void UseDevice(IDirect3DDevice9* device)
{
    if (device == g_device) return;
    Clear();
    g_device = device;
}
}  // namespace

Texture Get(IDirect3DDevice9* device, Image image)
{
    if (device == nullptr) return {};
    UseDevice(device);
    const int id = static_cast<int>(image);
    const auto found = g_textures.find(id);
    if (found != g_textures.end()) return found->second;
    Pixels pixels;
    const Texture texture = LoadResource(id, pixels) ? Upload(device, pixels) : Texture{};
    g_textures.emplace(id, texture);
    return texture;
}

void Clear()
{
    for (auto& [id, texture] : g_textures)
        if (texture.texture != nullptr) texture.texture->Release();
    g_textures.clear();
    g_device = nullptr;
}
}  // namespace btui::character_select_art
