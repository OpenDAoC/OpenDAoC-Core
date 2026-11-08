#include "btmod/overlay.h"

#include <windows.h>

#include <algorithm>
#include <cmath>
#include <cstring>
#include <initializer_list>
#include <vector>

namespace btmod::overlay
{
namespace
{
constexpr DWORD kColourFvf = D3DFVF_XYZRHW | D3DFVF_DIFFUSE;
constexpr DWORD kTexturedFvf = D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1;

constexpr D3DRENDERSTATETYPE kRenderStates[14] = {
    D3DRS_ZENABLE, D3DRS_ZWRITEENABLE, D3DRS_LIGHTING, D3DRS_FOGENABLE, D3DRS_CULLMODE,
    D3DRS_ALPHATESTENABLE, D3DRS_ALPHABLENDENABLE, D3DRS_SRCBLEND, D3DRS_DESTBLEND,
    D3DRS_BLENDOP, D3DRS_SEPARATEALPHABLENDENABLE, D3DRS_SCISSORTESTENABLE,
    D3DRS_STENCILENABLE, D3DRS_SRGBWRITEENABLE};
constexpr D3DTEXTURESTAGESTATETYPE kStageStates[6] = {
    D3DTSS_COLOROP, D3DTSS_COLORARG1, D3DTSS_COLORARG2, D3DTSS_ALPHAOP, D3DTSS_ALPHAARG1,
    D3DTSS_ALPHAARG2};
constexpr D3DSAMPLERSTATETYPE kSamplerStates[4] = {
    D3DSAMP_MINFILTER, D3DSAMP_MAGFILTER, D3DSAMP_ADDRESSU, D3DSAMP_ADDRESSV};

struct TexturedVertex
{
    float x, y, z, rhw;
    D3DCOLOR colour;
    float u, v;
};
}  // namespace

StateGuard::StateGuard(IDirect3DDevice9* device, const DeviceCalls& calls)
    : device_(device), calls_(calls)
{
    for (std::size_t i = 0; i < std::size(kRenderStates); ++i)
        device_->GetRenderState(kRenderStates[i], &render_[i]);
    for (std::size_t i = 0; i < std::size(kStageStates); ++i)
        device_->GetTextureStageState(0, kStageStates[i], &stage_[i]);
    device_->GetTextureStageState(1, D3DTSS_COLOROP, &stage_one_);
    for (std::size_t i = 0; i < std::size(kSamplerStates); ++i)
        device_->GetSamplerState(0, kSamplerStates[i], &sampler_[i]);
    device_->GetTexture(0, &texture_);
    device_->GetPixelShader(&pixel_shader_);
    device_->GetVertexShader(&vertex_shader_);
    device_->GetVertexDeclaration(&declaration_);
    device_->GetStreamSource(0, &stream_, &stream_offset_, &stream_stride_);
    device_->GetFVF(&fvf_);

    device_->SetRenderState(D3DRS_ZENABLE, FALSE);
    device_->SetRenderState(D3DRS_ZWRITEENABLE, FALSE);
    device_->SetRenderState(D3DRS_LIGHTING, FALSE);
    device_->SetRenderState(D3DRS_FOGENABLE, FALSE);
    device_->SetRenderState(D3DRS_CULLMODE, D3DCULL_NONE);
    device_->SetRenderState(D3DRS_ALPHATESTENABLE, FALSE);
    device_->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device_->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device_->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device_->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    device_->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE);
    device_->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);
    device_->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    device_->SetRenderState(D3DRS_SRGBWRITEENABLE, FALSE);
    device_->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE);
    SetPixelShader(nullptr);
    device_->SetVertexShader(nullptr);
}

StateGuard::~StateGuard()
{
    for (std::size_t i = 0; i < std::size(kRenderStates); ++i)
        device_->SetRenderState(kRenderStates[i], render_[i]);
    for (std::size_t i = 0; i < std::size(kStageStates); ++i)
        device_->SetTextureStageState(0, kStageStates[i], stage_[i]);
    device_->SetTextureStageState(1, D3DTSS_COLOROP, stage_one_);
    for (std::size_t i = 0; i < std::size(kSamplerStates); ++i)
        SetSampler(kSamplerStates[i], sampler_[i]);
    SetTexture(texture_);
    SetPixelShader(pixel_shader_);
    device_->SetVertexShader(vertex_shader_);
    if (declaration_ != nullptr) device_->SetVertexDeclaration(declaration_);
    else device_->SetFVF(fvf_);
    // DrawPrimitiveUP leaves stream 0 unbound; DAoC's renderer believes its
    // own buffer is still there.
    device_->SetStreamSource(0, stream_, stream_offset_, stream_stride_);
    for (IUnknown* held : std::initializer_list<IUnknown*>{
             texture_, pixel_shader_, vertex_shader_, declaration_, stream_})
        if (held != nullptr) held->Release();
}

void StateGuard::SetTexture(IDirect3DBaseTexture9* texture) const
{
    if (calls_.set_texture != nullptr) calls_.set_texture(device_, 0, texture);
    else device_->SetTexture(0, texture);
}

void StateGuard::SetPixelShader(IDirect3DPixelShader9* shader) const
{
    if (calls_.set_pixel_shader != nullptr) calls_.set_pixel_shader(device_, shader);
    else device_->SetPixelShader(shader);
}

void StateGuard::SetSampler(D3DSAMPLERSTATETYPE type, DWORD value) const
{
    if (calls_.set_sampler_state != nullptr) calls_.set_sampler_state(device_, 0, type, value);
    else device_->SetSamplerState(0, type, value);
}

void StateGuard::BeginColour()
{
    device_->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
    device_->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    device_->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    device_->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    SetTexture(nullptr);
    device_->SetFVF(kColourFvf);
}

void StateGuard::BeginTextured(IDirect3DBaseTexture9* texture, bool smooth)
{
    device_->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_MODULATE);
    device_->SetTextureStageState(0, D3DTSS_COLORARG1, D3DTA_TEXTURE);
    device_->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    device_->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE);
    device_->SetTextureStageState(0, D3DTSS_ALPHAARG1, D3DTA_TEXTURE);
    device_->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    const DWORD filter = smooth ? D3DTEXF_LINEAR : D3DTEXF_POINT;
    SetSampler(D3DSAMP_MINFILTER, filter);
    SetSampler(D3DSAMP_MAGFILTER, filter);
    SetSampler(D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    SetSampler(D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    SetTexture(texture);
    device_->SetFVF(kTexturedFvf);
}

void DrawTriangles(StateGuard& guard, const ColourVertex* vertices, std::size_t count)
{
    if (count < 3) return;
    guard.device()->DrawPrimitiveUP(D3DPT_TRIANGLELIST, static_cast<UINT>(count / 3U), vertices,
        sizeof(ColourVertex));
}

void FillRect(StateGuard& guard, float left, float top, float right, float bottom, D3DCOLOR colour)
{
    const ColourVertex quad[6] = {
        {left, top, 0.0f, 1.0f, colour}, {right, top, 0.0f, 1.0f, colour},
        {right, bottom, 0.0f, 1.0f, colour}, {left, top, 0.0f, 1.0f, colour},
        {right, bottom, 0.0f, 1.0f, colour}, {left, bottom, 0.0f, 1.0f, colour}};
    guard.device()->DrawPrimitiveUP(D3DPT_TRIANGLELIST, 2, quad, sizeof(ColourVertex));
}

void OutlineRect(StateGuard& guard, float left, float top, float right, float bottom,
    float thickness, D3DCOLOR colour)
{
    FillRect(guard, left, top, right, top + thickness, colour);
    FillRect(guard, left, bottom - thickness, right, bottom, colour);
    FillRect(guard, left, top + thickness, left + thickness, bottom - thickness, colour);
    FillRect(guard, right - thickness, top + thickness, right, bottom - thickness, colour);
}

const TextImage* TextCache::Get(IDirect3DDevice9* device, const std::string& text,
    const TextStyle& style)
{
    if (device == nullptr || text.empty()) return nullptr;
    if (device != device_)
    {
        Clear();
        device_ = device;
    }
    const auto key = std::make_pair(style, text);
    if (auto found = entries_.find(key); found != entries_.end())
    {
        found->second.used = ++clock_;
        return &found->second.image;
    }
    if (entries_.size() >= capacity_)
    {
        auto oldest = std::min_element(entries_.begin(), entries_.end(),
            [](const auto& a, const auto& b) { return a.second.used < b.second.used; });
        if (oldest->second.image.texture != nullptr) oldest->second.image.texture->Release();
        entries_.erase(oldest);
    }

    HDC dc = CreateCompatibleDC(nullptr);
    HFONT font = CreateFontW(-style.pixels, 0, 0, 0, style.weight, style.italic, FALSE, FALSE,
        DEFAULT_CHARSET, OUT_TT_PRECIS, CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY,
        DEFAULT_PITCH, style.font.c_str());
    HGDIOBJ old_font = SelectObject(dc, font);
    const std::wstring wide(text.begin(), text.end());
    RECT measure{0, 0, 0, 0};
    DrawTextW(dc, wide.c_str(), static_cast<int>(wide.size()), &measure, DT_CALCRECT | DT_NOPREFIX);
    const int margin = style.padding + style.outline;
    // Italic glyphs overhang their advance.
    const int slant = style.italic ? style.pixels / 4 : 0;
    const int width = measure.right + margin * 2 + slant;
    const int height = measure.bottom + margin * 2;

    BITMAPINFO info{};
    info.bmiHeader.biSize = sizeof(info.bmiHeader);
    info.bmiHeader.biWidth = width;
    info.bmiHeader.biHeight = -height;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;
    void* bits{};
    HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
    TextImage image;
    if (bitmap != nullptr && width > 0 && height > 0)
    {
        HGDIOBJ old_bitmap = SelectObject(dc, bitmap);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, RGB(255, 255, 255));
        const std::size_t pixels = static_cast<std::size_t>(width) * height;
        auto* source = static_cast<std::uint32_t*>(bits);
        const auto draw = [&](int dx, int dy) {
            RECT area{margin + dx, margin + dy, width - margin + dx + slant, height - margin + dy};
            DrawTextW(dc, wide.c_str(), static_cast<int>(wide.size()), &area, DT_NOPREFIX);
        };
        // Outline mask: the text stamped round a circle of the outline radius.
        std::vector<std::uint8_t> outline(pixels, 0);
        if (style.outline > 0)
        {
            std::memset(bits, 0, pixels * 4U);
            const int r = style.outline;
            for (int dy = -r; dy <= r; ++dy)
                for (int dx = -r; dx <= r; ++dx)
                    if (dx * dx + dy * dy <= r * r + r) draw(dx, dy);
            GdiFlush();
            for (std::size_t i = 0; i < pixels; ++i) outline[i] = static_cast<std::uint8_t>(source[i] & 0xffU);
        }
        std::memset(bits, 0, pixels * 4U);
        draw(0, 0);
        GdiFlush();

        IDirect3DTexture9* texture{};
        D3DLOCKED_RECT locked{};
        if (SUCCEEDED(device->CreateTexture(width, height, 1, 0, D3DFMT_A8R8G8B8,
                D3DPOOL_MANAGED, &texture, nullptr)) &&
            SUCCEEDED(texture->LockRect(0, &locked, nullptr, 0)))
        {
            for (int y = 0; y < height; ++y)
            {
                auto* row = reinterpret_cast<std::uint32_t*>(
                    static_cast<std::uint8_t*>(locked.pBits) + static_cast<std::ptrdiff_t>(y) * locked.Pitch);
                for (int x = 0; x < width; ++x)
                {
                    const std::size_t i = static_cast<std::size_t>(y) * width + x;
                    const std::uint32_t fill = source[i] & 0xffU;
                    const std::uint32_t alpha = std::max<std::uint32_t>(fill, outline[i]);
                    // Premultiplied white fill over a black outline.
                    row[x] = (alpha << 24) | (fill << 16) | (fill << 8) | fill;
                }
            }
            texture->UnlockRect(0);
            image = {texture, width, height};
        }
        else if (texture != nullptr)
        {
            texture->Release();
        }
        SelectObject(dc, old_bitmap);
        DeleteObject(bitmap);
    }
    SelectObject(dc, old_font);
    DeleteObject(font);
    DeleteDC(dc);
    if (image.texture == nullptr) return nullptr;
    auto [it, inserted] = entries_.emplace(key, Entry{image, ++clock_});
    return &it->second.image;
}

void TextCache::Clear()
{
    for (auto& [key, entry] : entries_)
        if (entry.image.texture != nullptr) entry.image.texture->Release();
    entries_.clear();
    device_ = nullptr;
}

void DrawImage(StateGuard& guard, const TextImage& image, float centre_x, float centre_y,
    float scale, D3DCOLOR colour)
{
    const float half_w = image.width * scale * 0.5f;
    const float half_h = image.height * scale * 0.5f;
    const float l = centre_x - half_w - 0.5f;
    const float t = centre_y - half_h - 0.5f;
    const float r = centre_x + half_w - 0.5f;
    const float b = centre_y + half_h - 0.5f;
    const TexturedVertex quad[6] = {
        {l, t, 0.0f, 1.0f, colour, 0.0f, 0.0f}, {r, t, 0.0f, 1.0f, colour, 1.0f, 0.0f},
        {r, b, 0.0f, 1.0f, colour, 1.0f, 1.0f}, {l, t, 0.0f, 1.0f, colour, 0.0f, 0.0f},
        {r, b, 0.0f, 1.0f, colour, 1.0f, 1.0f}, {l, b, 0.0f, 1.0f, colour, 0.0f, 1.0f}};
    guard.device()->DrawPrimitiveUP(D3DPT_TRIANGLELIST, 2, quad, sizeof(TexturedVertex));
}

void DrawTexture(StateGuard& guard, float left, float top, float right, float bottom,
    float u0, float v0, float u1, float v1, D3DCOLOR colour)
{
    const float l = left - 0.5f, t = top - 0.5f, r = right - 0.5f, b = bottom - 0.5f;
    const TexturedVertex quad[6] = {
        {l, t, 0.0f, 1.0f, colour, u0, v0}, {r, t, 0.0f, 1.0f, colour, u1, v0},
        {r, b, 0.0f, 1.0f, colour, u1, v1}, {l, t, 0.0f, 1.0f, colour, u0, v0},
        {r, b, 0.0f, 1.0f, colour, u1, v1}, {l, b, 0.0f, 1.0f, colour, u0, v1}};
    guard.device()->DrawPrimitiveUP(D3DPT_TRIANGLELIST, 2, quad, sizeof(TexturedVertex));
}

void DrawImageAt(StateGuard& guard, const TextImage& image, float left, float top, D3DCOLOR colour)
{
    DrawImage(guard, image, std::floor(left) + image.width * 0.5f + 0.5f,
        std::floor(top) + image.height * 0.5f + 0.5f, 1.0f, colour);
}
}  // namespace btmod::overlay
