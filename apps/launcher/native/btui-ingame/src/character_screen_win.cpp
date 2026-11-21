#include "character_screen_win.h"

#include "character_select_art_win.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <initializer_list>

namespace btui::character_screen
{
namespace
{
// Where share `x` of the zoomed art (below 0 on a wide window's left) samples
// the art: as it is, and left of it the wall's left strip, mirrored back and
// forth.
float WallU(float x)
{
    if (x >= 0.0f) return x;
    const float t = std::fmod(-x, 2.0f * kWallZone);
    return t <= kWallZone ? t : 2.0f * kWallZone - t;
}

// The tint at share `x` of the zoomed art: darkening across the wall laid out
// to its left.
D3DCOLOR EdgeShade(float x, float side)
{
    float brightness = 1.0f;
    if (side > 0.0f && x < 0.0f)
        brightness = 1.0f - kEdgeDarkening * std::pow(std::clamp(-x / side, 0.0f, 1.0f), 1.3f);
    const auto level = static_cast<DWORD>(std::lround(255.0f * brightness));
    return 0xFF000000U | (level << 16U) | (level << 8U) | level;
}
}  // namespace

void AppendQuad(std::vector<Vertex>& vertices, float left, float top, float right, float bottom,
    D3DCOLOR colour, float u0, float v0, float u1, float v1)
{
    const Vertex a{left, top, 0.0f, 1.0f, colour, u0, v0};
    const Vertex b{right, top, 0.0f, 1.0f, colour, u1, v0};
    const Vertex c{left, bottom, 0.0f, 1.0f, colour, u0, v1};
    const Vertex d{right, bottom, 0.0f, 1.0f, colour, u1, v1};
    vertices.insert(vertices.end(), {a, b, c, c, b, d});
}

// Drawn inside DAoC's frame, so every piece of device state it touches is put
// back exactly. No state block: those would have to be released around a
// device reset this DLL does not see.
void Draw(IDirect3DDevice9* device, const DrawList& list, DWORD filter)
{
    constexpr std::array<D3DRENDERSTATETYPE, 14> kRenderStates = {
        D3DRS_ZENABLE, D3DRS_ZWRITEENABLE, D3DRS_LIGHTING, D3DRS_FOGENABLE, D3DRS_CULLMODE,
        D3DRS_ALPHATESTENABLE, D3DRS_ALPHABLENDENABLE, D3DRS_SRCBLEND, D3DRS_DESTBLEND,
        D3DRS_BLENDOP, D3DRS_SEPARATEALPHABLENDENABLE, D3DRS_SCISSORTESTENABLE,
        D3DRS_STENCILENABLE, D3DRS_SRGBWRITEENABLE};
    constexpr std::array<D3DTEXTURESTAGESTATETYPE, 7> kStageStates = {
        D3DTSS_COLOROP, D3DTSS_COLORARG1, D3DTSS_COLORARG2, D3DTSS_ALPHAOP, D3DTSS_ALPHAARG1,
        D3DTSS_ALPHAARG2, D3DTSS_TEXCOORDINDEX};
    constexpr std::array<D3DSAMPLERSTATETYPE, 4> kSamplerStates = {
        D3DSAMP_MINFILTER, D3DSAMP_MAGFILTER, D3DSAMP_ADDRESSU, D3DSAMP_ADDRESSV};
    std::array<DWORD, kRenderStates.size()> render_states{};
    std::array<DWORD, kStageStates.size()> stage_states{};
    std::array<DWORD, kSamplerStates.size()> sampler_states{};
    DWORD stage_one_colour{};
    for (std::size_t i = 0; i < kRenderStates.size(); ++i)
        device->GetRenderState(kRenderStates[i], &render_states[i]);
    for (std::size_t i = 0; i < kStageStates.size(); ++i)
        device->GetTextureStageState(0, kStageStates[i], &stage_states[i]);
    for (std::size_t i = 0; i < kSamplerStates.size(); ++i)
        device->GetSamplerState(0, kSamplerStates[i], &sampler_states[i]);
    device->GetTextureStageState(1, D3DTSS_COLOROP, &stage_one_colour);
    IDirect3DBaseTexture9* texture{};
    IDirect3DPixelShader9* pixel_shader{};
    IDirect3DVertexShader9* vertex_shader{};
    IDirect3DVertexDeclaration9* declaration{};
    IDirect3DVertexBuffer9* stream{};
    UINT stream_offset{};
    UINT stream_stride{};
    DWORD fvf{};
    device->GetTexture(0, &texture);
    device->GetPixelShader(&pixel_shader);
    device->GetVertexShader(&vertex_shader);
    device->GetVertexDeclaration(&declaration);
    device->GetStreamSource(0, &stream, &stream_offset, &stream_stride);
    device->GetFVF(&fvf);

    device->SetRenderState(D3DRS_ZENABLE, FALSE);
    device->SetRenderState(D3DRS_ZWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_LIGHTING, FALSE);
    device->SetRenderState(D3DRS_FOGENABLE, FALSE);
    device->SetRenderState(D3DRS_CULLMODE, D3DCULL_NONE);
    device->SetRenderState(D3DRS_ALPHATESTENABLE, FALSE);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_SRCALPHA);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    device->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE);
    device->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);
    device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    device->SetRenderState(D3DRS_SRGBWRITEENABLE, FALSE);
    device->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE);
    device->SetTextureStageState(0, D3DTSS_TEXCOORDINDEX, 0);
    device->SetSamplerState(0, D3DSAMP_MINFILTER, filter);
    device->SetSamplerState(0, D3DSAMP_MAGFILTER, filter);
    device->SetSamplerState(0, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    device->SetSamplerState(0, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    device->SetPixelShader(nullptr);
    device->SetVertexShader(nullptr);
    device->SetFVF(kVertexFvf);

    if (!list.plain.empty())
    {
        device->SetTexture(0, nullptr);
        device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
        device->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
        device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
        device->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
        device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, static_cast<UINT>(list.plain.size() / 3U),
            list.plain.data(), sizeof(Vertex));
    }
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_MODULATE);
    device->SetTextureStageState(0, D3DTSS_COLORARG1, D3DTA_TEXTURE);
    device->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG1, D3DTA_TEXTURE);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    for (const auto& [quad_texture, vertices] : list.textured)
    {
        device->SetTexture(0, quad_texture);
        device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, static_cast<UINT>(vertices.size() / 3U),
            vertices.data(), sizeof(Vertex));
    }

    for (std::size_t i = 0; i < kRenderStates.size(); ++i)
        device->SetRenderState(kRenderStates[i], render_states[i]);
    for (std::size_t i = 0; i < kStageStates.size(); ++i)
        device->SetTextureStageState(0, kStageStates[i], stage_states[i]);
    for (std::size_t i = 0; i < kSamplerStates.size(); ++i)
        device->SetSamplerState(0, kSamplerStates[i], sampler_states[i]);
    device->SetTextureStageState(1, D3DTSS_COLOROP, stage_one_colour);
    device->SetTexture(0, texture);
    device->SetPixelShader(pixel_shader);
    device->SetVertexShader(vertex_shader);
    if (declaration != nullptr) device->SetVertexDeclaration(declaration);
    else device->SetFVF(fvf);
    // DrawPrimitiveUP leaves stream 0 unbound; DAoC's renderer believes its own
    // buffer is still there.
    device->SetStreamSource(0, stream, stream_offset, stream_stride);
    for (IUnknown* held : std::initializer_list<IUnknown*>{
             texture, pixel_shader, vertex_shader, declaration, stream})
        if (held != nullptr) held->Release();
}

UiArea FitArea(const D3DVIEWPORT9& viewport, int ui_width, int ui_height)
{
    const float width = static_cast<float>(viewport.Width);
    const float height = static_cast<float>(viewport.Height);
    const float scale = std::min(width / static_cast<float>(ui_width), height / static_cast<float>(ui_height));
    // Whole pixels for the fitted rectangle, so text stays on the pixel grid.
    const float fitted_width = std::round(static_cast<float>(ui_width) * scale);
    const float fitted_height = std::round(static_cast<float>(ui_height) * scale);
    UiArea area;
    area.left = std::floor((width - fitted_width) * 0.5f) / width;
    area.top = std::floor((height - fitted_height) * 0.5f) / height;
    area.width = fitted_width / width;
    area.height = fitted_height / height;
    return area;
}

// How far the window reaches past the 4:3 rectangle on each side, in UI
// pixels (0 on a 4:3 or taller window).
float StageSide(const UiArea& area, int ui_width)
{
    if (area.width <= 0.0f || area.left <= 0.0f) return 0.0f;
    return area.left / area.width * static_cast<float>(ui_width);
}


// How far the art is zoomed in on this window (1 on a 4:3 one).
float Zoom(const UiArea& area)
{
    if (area.width <= 0.0f || area.left <= 0.0f) return 1.0f;
    return std::clamp(1.0f + (1.0f / area.width - 1.0f) * kZoomPerWidth, 1.0f, kMaxZoom);
}

// The zoomed art's left edge, as a share of the window: against the right
// edge on a wide window, centred otherwise.
float ArtLeftShare(const UiArea& area, float zoom)
{
    const float art_width = area.width * zoom;
    return art_width < 1.0f ? 1.0f - art_width : area.left - (art_width - area.width) * 0.5f;
}

// A point of the 800 x 600 art, as a share of the fitted 4:3 rectangle (the UI
// space), once zoomed and placed.
float ArtShareX(float art_x, float zoom, const UiArea& area)
{
    if (area.width <= 0.0f) return art_x / 800.0f;
    const float window = ArtLeftShare(area, zoom) + art_x / 800.0f * area.width * zoom;
    return (window - area.left) / area.width;
}

float ArtShareY(float art_y, float zoom)
{
    return art_y / 600.0f * zoom - (zoom - 1.0f) * kZoomCropTop;
}

// The classic background, zoomed a little on a wide window and against its
// right edge, the wall carried on to its left edge; the night behind the
// archway first.
void DrawBackground(IDirect3DDevice9* device, const D3DVIEWPORT9& viewport, const UiArea& area)
{
    const auto art = character_select_art::Get(device, character_select_art::Image::Background);
    const auto backdrop = character_select_art::Get(device, character_select_art::Image::Backdrop);
    if (art.texture == nullptr) return;
    const float x0 = static_cast<float>(viewport.X);
    const float y0 = static_cast<float>(viewport.Y);
    const float width = static_cast<float>(viewport.Width);
    const float height = static_cast<float>(viewport.Height);
    const float zoom = Zoom(area);
    // The zoomed art, in window pixels.
    const float fitted_height = height * area.height;
    const float art_width = width * area.width * zoom;
    const float art_height = fitted_height * zoom;
    const float art_left = std::round(x0 + width * ArtLeftShare(area, zoom));
    const float art_top = y0 + height * area.top - (art_height - fitted_height) * kZoomCropTop;
    const float u_full = static_cast<float>(art.width) / static_cast<float>(art.texture_width);
    const float v_full = static_cast<float>(art.height) / static_cast<float>(art.texture_height);
    // Only the rows in the window.
    const float top = std::max(art_top, y0);
    const float bottom = std::min(art_top + art_height, y0 + height);
    const float v0 = (top - art_top) / art_height * v_full;
    const float v1 = (bottom - art_top) / art_height * v_full;
    const float side = std::max(0.0f, (art_left - x0) / art_width);

    DrawList list;
    // Night under everything, should any sliver of the window go uncovered.
    AppendQuad(list.plain, x0 - 0.5f, y0 - 0.5f, x0 + width - 0.5f, y0 + height - 0.5f, 0xFF050407U);
    if (backdrop.texture != nullptr)
    {
        const float bu = static_cast<float>(backdrop.width) / static_cast<float>(backdrop.texture_width);
        const float bv = static_cast<float>(backdrop.height) / static_cast<float>(backdrop.texture_height);
        const float night_left = art_left + kOpeningLeft / 800.0f * art_width;
        // As far as the window, or the backdrop's own right edge.
        const float night_right =
            std::min(std::max(x0 + width, art_left + art_width), night_left + (1.0f - kBackdropU0) * art_width);
        const float u1 = kBackdropU0 + (night_right - night_left) / art_width;
        std::vector<Vertex> night;
        AppendQuad(night, night_left - 0.5f, art_top - 0.5f, night_right - 0.5f, art_top + art_height - 0.5f,
            kBackdropTint, kBackdropU0 * bu, 0.0f, u1 * bu, bv);
        list.textured.emplace_back(backdrop.texture, std::move(night));
    }

    // Column edges: each mirrored copy of the wall's strip one piece (its
    // sampling is linear within it), the art itself one piece.
    std::vector<float> edges;
    const float right = std::min(art_left + art_width, x0 + width);
    const float step = art_width * kWallZone;
    edges.push_back(x0);
    for (float edge = art_left; edge > x0 + 0.5f && step > 0.0f; edge -= step) edges.push_back(edge);
    if (right > x0 + 0.5f) edges.push_back(right);
    std::sort(edges.begin(), edges.end());
    edges.erase(std::unique(edges.begin(), edges.end()), edges.end());
    std::vector<Vertex> quads;
    for (std::size_t i = 0; i + 1 < edges.size(); ++i)
    {
        const float a = edges[i];
        const float b = edges[i + 1];
        const float share_a = (a - art_left) / art_width;
        const float share_b = (b - art_left) / art_width;
        // Each piece lies between two turns of the mirroring, so its
        // sampling is linear.
        const float ua = WallU(share_a) * u_full;
        const float ub = WallU(share_b) * u_full;
        const D3DCOLOR ca = EdgeShade(share_a, side);
        const D3DCOLOR cb = EdgeShade(share_b, side);
        const Vertex tl{a - 0.5f, top - 0.5f, 0.0f, 1.0f, ca, ua, v0};
        const Vertex tr{b - 0.5f, top - 0.5f, 0.0f, 1.0f, cb, ub, v0};
        const Vertex bl{a - 0.5f, bottom - 0.5f, 0.0f, 1.0f, ca, ua, v1};
        const Vertex br{b - 0.5f, bottom - 0.5f, 0.0f, 1.0f, cb, ub, v1};
        quads.insert(quads.end(), {tl, tr, bl, bl, tr, br});
    }
    list.textured.emplace_back(art.texture, std::move(quads));
    Draw(device, list, D3DTEXF_LINEAR);
}
}  // namespace btui::character_screen
