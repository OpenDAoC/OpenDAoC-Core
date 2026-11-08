// btmod overlay: drawing on top of the DAoC interface from a frame hook.
// Screen-space quads, outlined GDI text cached as textures, and a guard that
// saves and restores every device state it touches.
#pragma once

#include <d3d9.h>

#include <cstdint>
#include <map>
#include <string>
#include <tuple>

namespace btmod::overlay
{
// Device calls that bypass a feature's own hooks on the same methods, so the
// overlay neither trips nor disturbs them. Null members use the device.
struct DeviceCalls
{
    HRESULT(WINAPI* set_texture)(IDirect3DDevice9*, DWORD, IDirect3DBaseTexture9*){};
    HRESULT(WINAPI* set_pixel_shader)(IDirect3DDevice9*, IDirect3DPixelShader9*){};
    HRESULT(WINAPI* set_sampler_state)(IDirect3DDevice9*, DWORD, D3DSAMPLERSTATETYPE, DWORD){};
};

// Premultiplied colour from straight RGB and an opacity.
inline D3DCOLOR Premultiplied(std::uint8_t r, std::uint8_t g, std::uint8_t b, float alpha)
{
    if (alpha <= 0.0f) return 0U;
    if (alpha > 1.0f) alpha = 1.0f;
    const auto scale = [alpha](std::uint8_t v) { return static_cast<D3DCOLOR>(v * alpha + 0.5f); };
    return (static_cast<D3DCOLOR>(alpha * 255.0f + 0.5f) << 24) | (scale(r) << 16) |
        (scale(g) << 8) | scale(b);
}

// Saves the state overlay drawing changes and puts it back when destroyed:
// DAoC's renderer skips state it believes is already set.
class StateGuard
{
public:
    StateGuard(IDirect3DDevice9* device, const DeviceCalls& calls);
    ~StateGuard();
    StateGuard(const StateGuard&) = delete;
    StateGuard& operator=(const StateGuard&) = delete;

    // Untextured, premultiplied-alpha triangles in screen pixels.
    void BeginColour();
    // Textured triangles: texture colour times vertex colour, both premultiplied.
    void BeginTextured(IDirect3DBaseTexture9* texture, bool smooth);

    IDirect3DDevice9* device() const { return device_; }

private:
    void SetTexture(IDirect3DBaseTexture9* texture) const;
    void SetPixelShader(IDirect3DPixelShader9* shader) const;
    void SetSampler(D3DSAMPLERSTATETYPE type, DWORD value) const;

    IDirect3DDevice9* device_;
    DeviceCalls calls_;
    DWORD render_[14]{};
    DWORD stage_[6]{};
    DWORD sampler_[4]{};
    DWORD stage_one_{};
    IDirect3DBaseTexture9* texture_{};
    IDirect3DPixelShader9* pixel_shader_{};
    IDirect3DVertexShader9* vertex_shader_{};
    IDirect3DVertexDeclaration9* declaration_{};
    IDirect3DVertexBuffer9* stream_{};
    UINT stream_offset_{};
    UINT stream_stride_{};
    DWORD fvf_{};
};

// Screen-space vertex for BeginColour drawing.
struct ColourVertex
{
    float x, y, z, rhw;
    D3DCOLOR colour;
};

// Draws a triangle list (3 vertices per triangle). BeginColour first.
void DrawTriangles(StateGuard& guard, const ColourVertex* vertices, std::size_t count);

// Fills [left, right) x [top, bottom) with a premultiplied colour. BeginColour first.
void FillRect(StateGuard& guard, float left, float top, float right, float bottom, D3DCOLOR colour);
void OutlineRect(StateGuard& guard, float left, float top, float right, float bottom,
    float thickness, D3DCOLOR colour);

struct TextStyle
{
    std::wstring font{L"Palatino Linotype"};
    int pixels{32};
    int weight{FW_BOLD};
    bool italic{};
    int outline{};  // dark outline radius in pixels, 0 for none
    int padding{};

    bool operator<(const TextStyle& other) const
    {
        return std::tie(font, pixels, weight, italic, outline, padding) <
            std::tie(other.font, other.pixels, other.weight, other.italic, other.outline,
                other.padding);
    }
};

struct TextImage
{
    IDirect3DTexture9* texture{};
    int width{};
    int height{};
};

// White text (tinted by the vertex colour when drawn) with a black outline,
// rendered by GDI once per string and style and kept for reuse.
class TextCache
{
public:
    explicit TextCache(std::size_t capacity = 128) : capacity_(capacity) {}
    ~TextCache() { Clear(); }
    TextCache(const TextCache&) = delete;
    TextCache& operator=(const TextCache&) = delete;

    // Null image on failure. Multi-line text is fine.
    const TextImage* Get(IDirect3DDevice9* device, const std::string& text, const TextStyle& style);
    void Clear();

private:
    struct Entry
    {
        TextImage image;
        std::uint64_t used{};
    };
    std::size_t capacity_;
    IDirect3DDevice9* device_{};
    std::uint64_t clock_{};
    std::map<std::pair<TextStyle, std::string>, Entry> entries_;
};

// Draws a text image centred on (x, y), scaled, tinted by a premultiplied
// colour. BeginTextured with the image's texture first.
void DrawImage(StateGuard& guard, const TextImage& image, float centre_x, float centre_y,
    float scale, D3DCOLOR colour);
// Same, with the top-left corner at (left, top) and no scaling.
void DrawImageAt(StateGuard& guard, const TextImage& image, float left, float top, D3DCOLOR colour);
// A part of the bound texture (u, v in 0..1) stretched over a screen rectangle.
// BeginTextured with the texture first.
void DrawTexture(StateGuard& guard, float left, float top, float right, float bottom,
    float u0, float v0, float u1, float v1, D3DCOLOR colour);
}  // namespace btmod::overlay
