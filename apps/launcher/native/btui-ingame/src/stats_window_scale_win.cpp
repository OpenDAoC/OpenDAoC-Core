#include "stats_window_scale_win.h"

#include "stats_window_text_win.h"
#include "btui/tooltip_placement.h"

#include <d3d9.h>
#include <d3dcompiler.h>
#include <windowsx.h>
#include <MinHook.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <mutex>
#include <string>
#include <vector>

namespace btui::stats_window
{
// The interface has finished drawing its windows for this frame (defined below).
void OnInterfaceDrawn();

namespace
{
constexpr wchar_t kGameModuleName[] = L"game1127.dll";
constexpr std::uintptr_t kGameImageBase = 0x00400000U;

constexpr std::uintptr_t kUiSingletonVa = 0x0104c2bcU;
// The Stats panel is several windows the UI manager keeps together: the native
// inventory page (+0x68, a wrapper around the window at +0x104), the XML tab
// bar across its top (+0xec) and the XML pages the other tabs show. They share
// one origin, the tab bar's top-left corner, and are scaled as one.
constexpr std::uintptr_t kInventoryAdapterOffset = 0x68U;
constexpr std::uintptr_t kTabBarAdapterOffset = 0xecU;
constexpr std::array<std::uintptr_t, 7> kPanelAdapterOffsets = {
    0x68U, 0xecU, 0xf0U, 0xf4U, 0x370c8U, 0x370ccU, 0x370d0U,
};
// The manager draws every window, native and XML alike, from one list in
// z-order: `mov eax, [edi]; mov ecx, edi; call [eax + 0x20]` with the window's
// adapter in EDI. Adapters share an interface: +0x10 GetPos(int*, int*),
// +0x14 width, +0x18 height, +0x20 draw.
constexpr std::uintptr_t kAdapterDrawCallVa = 0x004cf1d7U;
constexpr std::uint8_t kAdapterDrawCall[] = {0x8b, 0x07, 0x8b, 0xcf, 0xff, 0x50, 0x20};
// `call 0x4b8dc4` (manager in ESI = its +0x168): draws the item held on the
// cursor, last, over every window. Its position comes from the cursor DAoC was
// handed, which over the panel is the remapped one.
constexpr std::uintptr_t kHeldItemDrawCallVa = 0x004cf1f2U;
constexpr std::uintptr_t kHeldItemDrawVa = 0x004b8dc4U;
// `call 0x4d4262`, right after it: draws the tooltip, which DAoC also places
// from the remapped cursor.
constexpr std::uintptr_t kTooltipDrawCallVa = 0x004cf1f7U;
constexpr std::uintptr_t kTooltipDrawVa = 0x004d4262U;
// Submits one UI quad batch's NiTriShape to the renderer with the screen-space
// camera. Batches have no parent and pixel-space vertices, so the renderer
// draws them through their world transform alone.
constexpr std::uintptr_t kRenderGeometryVa = 0x00576061U;
// Draws one quad batch (in EAX): `mov eax, [eax + 0x10]; test eax, eax;
// je; push eax; call 0x576061; ret`. Taken over whole so the render hook knows
// which batch, and so which texture, a geometry belongs to.
constexpr std::uintptr_t kBatchDrawVa = 0x00517b8aU;
constexpr std::uint8_t kBatchDraw[] = {
    0x8b, 0x40, 0x10, 0x85, 0xc0, 0x74, 0x06, 0x50, 0xe8, 0xca, 0xe4, 0x05, 0x00, 0xc3};
// `call [GetCursorPos]` in the mouse event handler 0x42795b, which is the only
// place DAoC turns the cursor into the UI coordinates its windows hit-test.
constexpr std::uintptr_t kCursorCallVa = 0x00427975U;
constexpr std::uintptr_t kGetCursorPosImportVa = 0x0079c388U;
constexpr std::uintptr_t kGameWindowVa = 0x00aa5a70U;
constexpr std::uintptr_t kUiWidthVa = 0x0167be74U;
constexpr std::uintptr_t kUiHeightVa = 0x0167be78U;

// NiAVObject world transform; NiTriShape +0xd4 is its data: vertex count
// (u16) at +0xc and positions at +0x20.
constexpr std::uintptr_t kGeometryDataOffset = 0xd4U;
constexpr std::uintptr_t kDataVertexCountOffset = 0x0cU;
constexpr std::uintptr_t kDataVerticesOffset = 0x20U;
constexpr std::uintptr_t kWorldTranslateOffset = 0x90U;
constexpr std::uintptr_t kWorldScaleOffset = 0x9cU;
// Every UI quad lies on this z plane; the transform keeps it there.
constexpr float kUiPlaneZ = 1.0f;
constexpr DWORD kSamplerCount = 8U;

struct DrawnWindow
{
    void* adapter{};
    RECT rect{};
    bool panel{};
};

using AdapterGetPosFn = void(__thiscall*)(void*, int*, int*);
using AdapterSizeFn = int(__thiscall*)(void*);
using RenderGeometryFn = void(__stdcall*)(void*);
using GetCursorPosFn = BOOL(WINAPI*)(LPPOINT);
using SetSamplerStateFn = HRESULT(WINAPI*)(
    IDirect3DDevice9*, DWORD, D3DSAMPLERSTATETYPE, DWORD);
using SetTextureFn = HRESULT(WINAPI*)(IDirect3DDevice9*, DWORD, IDirect3DBaseTexture9*);
using SetPixelShaderFn = HRESULT(WINAPI*)(IDirect3DDevice9*, IDirect3DPixelShader9*);

LogFunction g_log{};
RenderGeometryFn g_render_geometry_original{};
SetSamplerStateFn g_set_sampler_state_original{};
SetTextureFn g_set_texture_original{};
SetPixelShaderFn g_set_pixel_shader_original{};
// The game's patched call reads its target through this slot.
GetCursorPosFn g_cursor_pos_slot{};

// Everything below is touched by the game thread only (window draws, the
// renderer, the window procedure and EndScene all run there), but the mutex
// keeps the bridge honest if that ever stops being true.
std::mutex g_mutex;
float g_scale{1.0f};
std::vector<DrawnWindow> g_frame_windows;
std::vector<DrawnWindow> g_last_frame_windows;
std::optional<Layout> g_frame_layout;
std::optional<Layout> g_last_layout;
// Nonzero between a panel window's draw beginning and ending.
int g_panel_draw_depth{};
Layout g_active_layout;
// How far the last cursor read was moved, real minus remapped; the held item is
// drawn shifted back by it so it stays under the real pointer.
POINT g_cursor_offset{};
bool g_cursor_mapped{};
// The last cursor read as it really was and as DAoC was handed it, UI pixels.
POINT g_cursor_real{};
POINT g_cursor_native{};
// Popups opened from the panel, such as the money chooser: DAoC placed them
// at the remapped cursor, inside the panel's unscaled rectangle, so they are
// drawn and hit-tested as part of the panel until they close.
std::vector<void*> g_adopted;
bool g_held_item_drawing{};
void* g_held_item_draw_original{};
bool g_tooltip_drawing{};
// screen = offset + p * scale for the tooltip being drawn, fixed by its first quad.
struct TooltipTransform
{
    float scale{1.0f};
    float offset_x{};
    float offset_y{};
};
std::optional<TooltipTransform> g_tooltip_transform;

void* g_tooltip_draw_original{};
bool g_frame_prepared{};
void* g_current_batch{};
void* g_render_geometry_entry{};

// While a scaled panel quad draws, the device is given different state from
// what DAoC asked for; what it asked for is kept so it can be put back, since
// its renderer skips setting state it believes is already set.
IDirect3DDevice9* g_device{};
std::array<std::array<DWORD, 2>, kSamplerCount> g_requested_filters{};
DWORD g_forced_filter{};
IDirect3DBaseTexture9* g_requested_texture{};
IDirect3DPixelShader9* g_requested_shader{};
// A tile of the window image redrawn at high resolution, bound instead of the
// game's tile.
IDirect3DTexture9* g_texture_override{};
// Sharp bilinear for everything else on the panel: each texel stays a solid
// block and only the seam between two is blended, so pixel art enlarges by any
// amount without the doubled rows and columns of point sampling or the blur of
// plain bilinear.
bool g_sharp_active{};
float g_sharp_scale{1.0f};
std::vector<std::uint8_t> g_sharp_bytecode;
IDirect3DPixelShader9* g_sharp_shader{};
IDirect3DDevice9* g_sharp_shader_device{};

constexpr char kSharpShader[] = R"(
sampler2D image : register(s0);
float4 size : register(c0);
float4 scale : register(c1);
float4 main(float2 uv : TEXCOORD0, float4 colour : COLOR0) : COLOR
{
    float2 texel = uv * size.xy;
    float2 whole = floor(texel);
    float2 from_centre = texel - whole - 0.5;
    float range = 0.5 - 0.5 / scale.x;
    float2 blend = (from_centre - clamp(from_centre, -range, range)) * scale.x + 0.5;
    return tex2D(image, (whole + blend) * size.zw) * colour;
}
)";

void Log(const wchar_t* message)
{
    if (g_log != nullptr) g_log(message);
}

std::uintptr_t GameAddress(std::uintptr_t va)
{
    const HMODULE game = GetModuleHandleW(kGameModuleName);
    return game == nullptr ? 0U :
        reinterpret_cast<std::uintptr_t>(game) + va - kGameImageBase;
}

bool ReadU32(std::uintptr_t address, std::uint32_t* value)
{
    __try
    {
        *value = *reinterpret_cast<const std::uint32_t*>(address);
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

void* PanelAdapter(std::uintptr_t offset)
{
    std::uint32_t manager{};
    std::uint32_t adapter{};
    if (!ReadU32(GameAddress(kUiSingletonVa), &manager) || manager == 0U ||
        !ReadU32(manager + offset, &adapter))
        return nullptr;
    return reinterpret_cast<void*>(static_cast<std::uintptr_t>(adapter));
}

bool IsPanelAdapter(void* adapter)
{
    if (adapter == nullptr) return false;
    for (const std::uintptr_t offset : kPanelAdapterOffsets)
    {
        if (PanelAdapter(offset) == adapter) return true;
    }
    return false;
}

bool CallAdapterRect(void* adapter, RECT* rect)
{
    __try
    {
        const auto* vtable = *reinterpret_cast<void* const* const*>(adapter);
        int x = -1;
        int y = -1;
        reinterpret_cast<AdapterGetPosFn>(vtable[4])(adapter, &x, &y);
        const int width = reinterpret_cast<AdapterSizeFn>(vtable[5])(adapter);
        const int height = reinterpret_cast<AdapterSizeFn>(vtable[6])(adapter);
        if (width <= 0 || height <= 0) return false;
        *rect = {x, y, x + width, y + height};
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

// The whole panel: the tab bar's corner and the inventory page's size, which
// already includes the strip the tab bar covers.
bool PanelRect(RECT* rect)
{
    void* tab_bar = PanelAdapter(kTabBarAdapterOffset);
    void* inventory = PanelAdapter(kInventoryAdapterOffset);
    RECT tab_rect{};
    RECT inventory_rect{};
    if (tab_bar == nullptr || inventory == nullptr ||
        !CallAdapterRect(tab_bar, &tab_rect) ||
        !CallAdapterRect(inventory, &inventory_rect))
        return false;
    *rect = {tab_rect.left, tab_rect.top,
        tab_rect.left + (inventory_rect.right - inventory_rect.left),
        tab_rect.top + (inventory_rect.bottom - inventory_rect.top)};
    return true;
}

float MaximumScaleFor(LONG width, LONG height)
{
    const SIZE ui = UiSize();
    float maximum = kMaximumScale;
    if (width > 0 && ui.cx > 0)
        maximum = std::min(maximum, static_cast<float>(ui.cx) / static_cast<float>(width));
    if (height > 0 && ui.cy > 0)
        maximum = std::min(maximum, static_cast<float>(ui.cy) / static_cast<float>(height));
    return std::max(kMinimumScale, maximum);
}

Layout MakeLayout(RECT native, float scale)
{
    const LONG width = native.right - native.left;
    const LONG height = native.bottom - native.top;
    scale = std::clamp(scale, kMinimumScale, MaximumScaleFor(width, height));
    const LONG drawn_width = static_cast<LONG>(std::lround(width * scale));
    const LONG drawn_height = static_cast<LONG>(std::lround(height * scale));
    const SIZE ui = UiSize();
    LONG left = native.left;
    LONG top = native.top;
    if (ui.cx > 0) left = std::clamp(left, 0L, std::max(0L, ui.cx - drawn_width));
    if (ui.cy > 0) top = std::clamp(top, 0L, std::max(0L, ui.cy - drawn_height));
    Layout layout;
    layout.native = native;
    layout.drawn = {left, top, left + drawn_width, top + drawn_height};
    layout.scale = scale;
    return layout;
}

RECT ToDrawn(const Layout& layout, RECT rect)
{
    const auto map = [&](LONG value, LONG native, LONG drawn)
    {
        return drawn + static_cast<LONG>(std::lround((value - native) * layout.scale));
    };
    return {
        map(rect.left, layout.native.left, layout.drawn.left),
        map(rect.top, layout.native.top, layout.drawn.top),
        map(rect.right, layout.native.left, layout.drawn.left),
        map(rect.bottom, layout.native.top, layout.drawn.top),
    };
}

bool Contains(const RECT& rect, POINT point)
{
    return point.x >= rect.left && point.x < rect.right &&
        point.y >= rect.top && point.y < rect.bottom;
}

bool TopmostLocked(POINT ui)
{
    if (!g_last_layout) return false;
    for (auto it = g_last_frame_windows.rbegin(); it != g_last_frame_windows.rend(); ++it)
    {
        if (Contains(it->rect, ui)) return it->panel;
    }
    return false;
}

std::filesystem::path ScalePath()
{
    const DWORD required = GetEnvironmentVariableW(L"LOCALAPPDATA", nullptr, 0);
    if (required <= 1) return {};
    std::wstring value(required, L'\0');
    const DWORD written = GetEnvironmentVariableW(L"LOCALAPPDATA", value.data(), required);
    if (written == 0 || written >= required) return {};
    value.resize(written);
    // Beside the BTUI windows' own .scale files.
    return std::filesystem::path(value) / L"Blackthorn" / L"btui-cef-layout" /
        L"native-stats.scale";
}

float LoadScale()
{
    const std::filesystem::path path = ScalePath();
    if (path.empty()) return 1.0f;
    std::ifstream input(path);
    float scale = 1.0f;
    if (!(input >> scale) || !std::isfinite(scale)) return 1.0f;
    return std::clamp(scale, kMinimumScale, kMaximumScale);
}

// Returns whether this draw entered the Stats panel; the stub hands the answer
// back to EndAdapterDraw.
int __cdecl BeginAdapterDraw(void* adapter)
{
    std::scoped_lock lock(g_mutex);
    if (g_panel_draw_depth > 0 || adapter == nullptr) return 0;
    RECT rect{};
    if (!CallAdapterRect(adapter, &rect)) return 0;
    RECT panel{};
    const bool has_panel = PanelRect(&panel);
    bool member = has_panel && IsPanelAdapter(adapter);
    if (has_panel && !member && g_scale > 1.0f)
    {
        const bool adopted = std::find(g_adopted.begin(), g_adopted.end(), adapter) != g_adopted.end();
        const bool was_drawn = std::any_of(g_last_frame_windows.begin(), g_last_frame_windows.end(),
            [&](const DrawnWindow& drawn) { return drawn.adapter == adapter; });
        // Touching the unscaled rectangle, or just beside it: tooltips are
        // placed against its edge.
        RECT reach = panel;
        InflateRect(&reach, 48, 48);
        RECT overlap{};
        // Popups only: nothing as large as the panel itself.
        const bool popup_sized = (rect.right - rect.left) * (rect.bottom - rect.top) <
            (panel.right - panel.left) * (panel.bottom - panel.top) / 2;
        if (adopted || (!was_drawn && popup_sized && g_cursor_mapped &&
                IntersectRect(&overlap, &reach, &rect)))
        {
            if (!adopted)
            {
                g_adopted.push_back(adapter);
                wchar_t message[160];
                swprintf_s(message, L"Stats panel adopted window %p at %ld,%ld,%ld,%ld",
                    adapter, rect.left, rect.top, rect.right, rect.bottom);
                Log(message);
            }
            member = true;
        }
    }
    if (!member)
    {
        g_frame_windows.push_back({adapter, rect, false});
        return 0;
    }
    const Layout layout = MakeLayout(panel, g_scale);
    if (!g_frame_prepared)
    {
        g_frame_prepared = true;
        const int factor = layout.scale > 1.0f
            ? std::clamp(static_cast<int>(std::ceil(layout.scale - 0.01f)), 2, 4) : 0;
        stats_window_text::PrepareFrame(g_device, factor);
    }
    g_frame_windows.push_back({adapter, ToDrawn(layout, rect), true});
    g_frame_layout = layout;
    g_active_layout = layout;
    ++g_panel_draw_depth;
    return 1;
}

void __cdecl EndAdapterDraw(int entered)
{
    if (entered == 0) return;
    std::scoped_lock lock(g_mutex);
    if (g_panel_draw_depth > 0) --g_panel_draw_depth;
}

// Replaces the loop's `mov eax, [edi]; mov ecx, edi; call [eax + 0x20]`. The
// loop keeps nothing in EAX, ECX or EDX across that call.
__declspec(naked) void AdapterDrawStub()
{
    __asm
    {
        push edi
        call BeginAdapterDraw
        add esp, 4
        push eax
        mov eax, [edi]
        mov ecx, edi
        call dword ptr [eax + 0x20]
        call EndAdapterDraw
        add esp, 4
        ret
    }
}

void __cdecl BeginHeldItemDraw()
{
    std::scoped_lock lock(g_mutex);
    g_held_item_drawing = true;
}

void __cdecl BeginTooltipDraw()
{
    // Every window has been drawn by now and the tooltip goes over them all:
    // the frame's windows are complete, and the grip goes on top of them.
    OnInterfaceDrawn();
    std::scoped_lock lock(g_mutex);
    g_tooltip_drawing = true;
    g_tooltip_transform.reset();
}

void __cdecl EndTooltipDraw()
{
    std::scoped_lock lock(g_mutex);
    g_tooltip_drawing = false;
}

__declspec(naked) void TooltipDrawStub()
{
    __asm
    {
        call BeginTooltipDraw
        call dword ptr [g_tooltip_draw_original]
        push eax
        push ecx
        push edx
        call EndTooltipDraw
        pop edx
        pop ecx
        pop eax
        ret
    }
}

void __cdecl EndHeldItemDraw()
{
    std::scoped_lock lock(g_mutex);
    g_held_item_drawing = false;
}

// Replaces `call 0x4b8dc4`, which takes the manager in ESI and returns nothing
// the caller reads; EAX, ECX and EDX are kept anyway.
__declspec(naked) void HeldItemDrawStub()
{
    __asm
    {
        call BeginHeldItemDraw
        call dword ptr [g_held_item_draw_original]
        push eax
        push ecx
        push edx
        call EndHeldItemDraw
        pop edx
        pop ecx
        pop eax
        ret
    }
}

__declspec(naked) void BatchDrawStub()
{
    __asm
    {
        mov dword ptr [g_current_batch], eax
        mov eax, [eax + 0x10]
        test eax, eax
        je done
        push eax
        call dword ptr [g_render_geometry_entry]
    done:
        mov dword ptr [g_current_batch], 0
        ret
    }
}

void SetFilter(IDirect3DDevice9* device, DWORD sampler, D3DSAMPLERSTATETYPE type, DWORD value)
{
    if (g_set_sampler_state_original != nullptr)
        g_set_sampler_state_original(device, sampler, type, value);
}

int FilterIndex(D3DSAMPLERSTATETYPE type)
{
    return type == D3DSAMP_MAGFILTER ? 0 : type == D3DSAMP_MINFILTER ? 1 : -1;
}

HRESULT WINAPI SetSamplerStateHook(
    IDirect3DDevice9* device, DWORD sampler, D3DSAMPLERSTATETYPE type, DWORD value)
{
    const int index = FilterIndex(type);
    if (index >= 0 && sampler < kSamplerCount)
    {
        g_device = device;
        g_requested_filters[sampler][index] = value;
        if (g_forced_filter != 0U) value = g_forced_filter;
    }
    return g_set_sampler_state_original(device, sampler, type, value);
}

void ForceFilter(IDirect3DDevice9* device, DWORD filter)
{
    g_forced_filter = filter;
    for (DWORD sampler = 0; sampler < kSamplerCount; ++sampler)
    {
        SetFilter(device, sampler, D3DSAMP_MAGFILTER,
            filter != 0U ? filter : g_requested_filters[sampler][0]);
        SetFilter(device, sampler, D3DSAMP_MINFILTER,
            filter != 0U ? filter : g_requested_filters[sampler][1]);
    }
}

// Points the sharp shader at the texture being drawn, or steps aside for a
// quad with none, which the fixed pipeline draws in its vertex colour.
void BindSharpShader(IDirect3DDevice9* device, IDirect3DBaseTexture9* texture)
{
    D3DSURFACE_DESC description{};
    if (g_sharp_shader == nullptr || texture == nullptr ||
        texture->GetType() != D3DRTYPE_TEXTURE ||
        FAILED(static_cast<IDirect3DTexture9*>(texture)->GetLevelDesc(0, &description)) ||
        description.Width == 0U || description.Height == 0U)
    {
        g_set_pixel_shader_original(device, g_requested_shader);
        return;
    }
    const float size[4] = {
        static_cast<float>(description.Width), static_cast<float>(description.Height),
        1.0f / static_cast<float>(description.Width),
        1.0f / static_cast<float>(description.Height)};
    const float scale[4] = {g_sharp_scale, 0.0f, 0.0f, 0.0f};
    device->SetPixelShaderConstantF(0, size, 1);
    device->SetPixelShaderConstantF(1, scale, 1);
    g_set_pixel_shader_original(device, g_sharp_shader);
}

HRESULT WINAPI SetTextureHook(IDirect3DDevice9* device, DWORD stage, IDirect3DBaseTexture9* texture)
{
    if (stage != 0U) return g_set_texture_original(device, stage, texture);
    g_device = device;
    g_requested_texture = texture;
    if (g_texture_override != nullptr) texture = g_texture_override;
    const HRESULT result = g_set_texture_original(device, stage, texture);
    if (g_sharp_active) BindSharpShader(device, texture);
    return result;
}

HRESULT WINAPI SetPixelShaderHook(IDirect3DDevice9* device, IDirect3DPixelShader9* shader)
{
    g_requested_shader = shader;
    if (g_sharp_active) return S_OK;
    return g_set_pixel_shader_original(device, shader);
}

void EnsureSharpShader(IDirect3DDevice9* device)
{
    if (g_sharp_shader_device == device || g_sharp_bytecode.empty()) return;
    if (g_sharp_shader != nullptr) g_sharp_shader->Release();
    g_sharp_shader = nullptr;
    g_sharp_shader_device = device;
    device->CreatePixelShader(
        reinterpret_cast<const DWORD*>(g_sharp_bytecode.data()), &g_sharp_shader);
}

void CompileSharpShader()
{
    const HMODULE compiler = LoadLibraryW(L"d3dcompiler_47.dll");
    const auto compile = compiler != nullptr
        ? reinterpret_cast<pD3DCompile>(GetProcAddress(compiler, "D3DCompile")) : nullptr;
    ID3DBlob* code{};
    ID3DBlob* errors{};
    if (compile == nullptr ||
        FAILED(compile(kSharpShader, sizeof(kSharpShader) - 1U, "stats-sharp", nullptr,
            nullptr, "main", "ps_2_0", 0, 0, &code, &errors)) || code == nullptr)
    {
        Log(L"Stats window scale: sharp filter unavailable; using point sampling.");
    }
    else
    {
        const auto* bytes = static_cast<const std::uint8_t*>(code->GetBufferPointer());
        g_sharp_bytecode.assign(bytes, bytes + code->GetBufferSize());
    }
    if (code != nullptr) code->Release();
    if (errors != nullptr) errors->Release();
}

bool GeometryBounds(void* geometry, RECT* bounds)
{
    __try
    {
        const auto data = *reinterpret_cast<const std::uintptr_t*>(
            reinterpret_cast<std::uintptr_t>(geometry) + kGeometryDataOffset);
        if (data == 0U) return false;
        const std::uint16_t count =
            *reinterpret_cast<const std::uint16_t*>(data + kDataVertexCountOffset);
        const auto* vertices =
            *reinterpret_cast<const float* const*>(data + kDataVerticesOffset);
        if (count == 0U || vertices == nullptr) return false;
        // A batch is allocated whole and its unused quads sit flat at the
        // origin: only quads with an area are part of what is drawn.
        bool found = false;
        float left = 0.0f, right = 0.0f, top = 0.0f, bottom = 0.0f;
        for (std::uint16_t quad = 0; quad + 3U < count; quad += 4U)
        {
            const float* v = vertices + static_cast<std::size_t>(quad) * 3U;
            const float quad_left = std::min({v[0], v[3], v[6], v[9]});
            const float quad_right = std::max({v[0], v[3], v[6], v[9]});
            const float quad_top = std::min({v[1], v[4], v[7], v[10]});
            const float quad_bottom = std::max({v[1], v[4], v[7], v[10]});
            if (quad_right - quad_left < 1.0f || quad_bottom - quad_top < 1.0f) continue;
            left = found ? std::min(left, quad_left) : quad_left;
            right = found ? std::max(right, quad_right) : quad_right;
            top = found ? std::min(top, quad_top) : quad_top;
            bottom = found ? std::max(bottom, quad_bottom) : quad_bottom;
            found = true;
        }
        if (!found) return false;
        *bounds = {static_cast<LONG>(left), static_cast<LONG>(top),
            static_cast<LONG>(right), static_cast<LONG>(bottom)};
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

// Where a tooltip shown for the panel belongs, at the panel's scale. DAoC put
// it beside the panel's unscaled rectangle or at the remapped cursor: one beside
// the panel keeps its gap to the panel's edge and moves down to the hovered row,
// one at the cursor moves with it. Either way it stays on screen.
TooltipTransform MakeTooltipTransform(const RECT& tooltip, const Layout& layout)
{
    const float scale = layout.scale;
    float anchor_x = static_cast<float>(tooltip.left);
    const float anchor_y = static_cast<float>(tooltip.top);
    float target_x = TooltipCursorAnchor(anchor_x, static_cast<float>(g_cursor_native.x),
        static_cast<float>(g_cursor_real.x), scale);
    float target_y = TooltipCursorAnchor(anchor_y, static_cast<float>(g_cursor_native.y),
        static_cast<float>(g_cursor_real.y), scale);
    if (tooltip.right <= layout.native.left)
    {
        anchor_x = static_cast<float>(tooltip.right);
        target_x = static_cast<float>(layout.drawn.left) -
            static_cast<float>(layout.native.left - tooltip.right) * scale;
        target_y = static_cast<float>(layout.drawn.top) +
            static_cast<float>(tooltip.top - layout.native.top) * scale;
    }
    else if (tooltip.left >= layout.native.right)
    {
        target_x = static_cast<float>(layout.drawn.right) +
            static_cast<float>(tooltip.left - layout.native.right) * scale;
        target_y = static_cast<float>(layout.drawn.top) +
            static_cast<float>(tooltip.top - layout.native.top) * scale;
    }
    TooltipTransform transform;
    transform.scale = scale;
    transform.offset_x = target_x - anchor_x * scale;
    transform.offset_y = target_y - anchor_y * scale;
    // Keep the scaled rectangle on screen.
    const SIZE ui = UiSize();
    const float right = transform.offset_x + tooltip.right * scale;
    if (ui.cx > 0 && right > ui.cx) transform.offset_x -= right - ui.cx;
    const float left = transform.offset_x + tooltip.left * scale;
    if (left < 0.0f) transform.offset_x -= left;
    const float bottom = transform.offset_y + tooltip.bottom * scale;
    if (ui.cy > 0 && bottom > ui.cy) transform.offset_y -= bottom - ui.cy;
    const float top = transform.offset_y + tooltip.top * scale;
    if (top < 0.0f) transform.offset_y -= top;
    // Screen-edge clamping can move a scaled equipment tooltip back over the
    // hovered slot. Apply the exclusion in final UI coordinates, after scaling.
    const TooltipBounds drawn{
        transform.offset_x + tooltip.left * scale,
        transform.offset_y + tooltip.top * scale,
        transform.offset_x + tooltip.right * scale,
        transform.offset_y + tooltip.bottom * scale};
    const TooltipBounds clear = KeepTooltipOffPointer(drawn,
        static_cast<float>(g_cursor_real.x), static_cast<float>(g_cursor_real.y),
        static_cast<float>(ui.cx), static_cast<float>(ui.cy), 32.0f * scale);
    transform.offset_x += clear.left - drawn.left;
    transform.offset_y += clear.top - drawn.top;
    return transform;
}

void __stdcall RenderGeometryHook(void* geometry)
{
    float scale = 1.0f;
    float offset_x = 0.0f;
    float offset_y = 0.0f;
    IDirect3DTexture9* high_resolution{};
    IDirect3DDevice9* device = g_device;
    {
        std::scoped_lock lock(g_mutex);
        if (g_held_item_drawing && g_panel_draw_depth == 0)
        {
            // At the panel's scale, about the point DAoC drew it from, which
            // lands on the real cursor.
            if (g_last_layout) scale = g_last_layout->scale;
            offset_x = static_cast<float>(g_cursor_real.x) - scale * static_cast<float>(g_cursor_native.x);
            offset_y = static_cast<float>(g_cursor_real.y) - scale * static_cast<float>(g_cursor_native.y);
            const auto batch = static_cast<std::uint8_t*>(g_current_batch);
            if (scale != 1.0f && batch != nullptr && *reinterpret_cast<void**>(batch + 0x10) == geometry)
                high_resolution = stats_window_text::FontTextureFor(batch);
        }
        else if (g_tooltip_drawing && g_panel_draw_depth == 0)
        {
            RECT bounds{};
            const bool measured = !g_tooltip_transform && geometry != nullptr &&
                g_cursor_mapped && g_last_layout && g_last_layout->scale != 1.0f &&
                GeometryBounds(geometry, &bounds);
            if (measured) g_tooltip_transform = MakeTooltipTransform(bounds, *g_last_layout);
            if (g_tooltip_transform)
            {
                scale = g_tooltip_transform->scale;
                offset_x = g_tooltip_transform->offset_x;
                offset_y = g_tooltip_transform->offset_y;
                const auto batch = static_cast<std::uint8_t*>(g_current_batch);
                if (batch != nullptr && *reinterpret_cast<void**>(batch + 0x10) == geometry)
                    high_resolution = stats_window_text::FontTextureFor(batch);
            }
        }
        else if (g_panel_draw_depth > 0 && g_active_layout.scale != 1.0f)
        {
            scale = g_active_layout.scale;
            offset_x = static_cast<float>(g_active_layout.drawn.left) -
                scale * static_cast<float>(g_active_layout.native.left);
            offset_y = static_cast<float>(g_active_layout.drawn.top) -
                scale * static_cast<float>(g_active_layout.native.top);
            high_resolution = stats_window_text::TextureFor(geometry);
            const auto batch = static_cast<std::uint8_t*>(g_current_batch);
            if (high_resolution == nullptr && batch != nullptr &&
                *reinterpret_cast<void**>(batch + 0x10) == geometry)
                high_resolution = stats_window_text::FontTextureFor(batch);
        }
    }
    if (geometry == nullptr || (scale == 1.0f && offset_x == 0.0f && offset_y == 0.0f))
    {
        g_render_geometry_original(geometry);
        return;
    }

    // screen = drawn + (p - native) * scale, composed onto whatever transform
    // the batch already has, with z held on the UI plane.
    auto* translate = reinterpret_cast<float*>(
        reinterpret_cast<std::uintptr_t>(geometry) + kWorldTranslateOffset);
    auto* world_scale = reinterpret_cast<float*>(
        reinterpret_cast<std::uintptr_t>(geometry) + kWorldScaleOffset);
    float saved_translate[3];
    std::memcpy(saved_translate, translate, sizeof(saved_translate));
    const float saved_scale = *world_scale;
    translate[0] = scale * saved_translate[0] + offset_x;
    translate[1] = scale * saved_translate[1] + offset_y;
    translate[2] = scale * saved_translate[2] + kUiPlaneZ * (1.0f - scale);
    *world_scale = saved_scale * scale;

    const bool restyle = scale != 1.0f && device != nullptr;
    float saved_constants[8]{};
    if (restyle)
    {
        // What the device holds now is what DAoC believes it holds.
        IDirect3DBaseTexture9* texture{};
        if (SUCCEEDED(device->GetTexture(0, &texture)) && texture != nullptr) texture->Release();
        IDirect3DPixelShader9* shader{};
        if (SUCCEEDED(device->GetPixelShader(&shader)) && shader != nullptr) shader->Release();
        g_requested_texture = texture;
        g_requested_shader = shader;
        for (DWORD sampler = 0; sampler < kSamplerCount; ++sampler)
        {
            device->GetSamplerState(sampler, D3DSAMP_MAGFILTER, &g_requested_filters[sampler][0]);
            device->GetSamplerState(sampler, D3DSAMP_MINFILTER, &g_requested_filters[sampler][1]);
        }
        device->GetPixelShaderConstantF(0, saved_constants, 2);
        ForceFilter(device, D3DTEXF_LINEAR);
        if (high_resolution != nullptr)
        {
            g_texture_override = high_resolution;
            g_set_texture_original(device, 0, high_resolution);
        }
        else
        {
            EnsureSharpShader(device);
            if (g_sharp_shader != nullptr)
            {
                g_sharp_scale = scale;
                g_sharp_active = true;
                BindSharpShader(device, texture);
            }
            else
            {
                ForceFilter(device, D3DTEXF_POINT);
            }
        }
    }
    g_render_geometry_original(geometry);
    if (restyle)
    {
        g_texture_override = nullptr;
        g_sharp_active = false;
        g_set_texture_original(device, 0, g_requested_texture);
        g_set_pixel_shader_original(device, g_requested_shader);
        device->SetPixelShaderConstantF(0, saved_constants, 2);
        ForceFilter(device, 0U);
    }
    std::memcpy(translate, saved_translate, sizeof(saved_translate));
    *world_scale = saved_scale;
}

POINT UiToClient(HWND window, POINT ui)
{
    RECT client{};
    const SIZE size = UiSize();
    if (!GetClientRect(window, &client) || size.cx <= 0 || size.cy <= 0) return ui;
    return {
        static_cast<LONG>(static_cast<std::int64_t>(ui.x) * client.right / size.cx),
        static_cast<LONG>(static_cast<std::int64_t>(ui.y) * client.bottom / size.cy),
    };
}

// Hands DAoC the point it would have seen on an unscaled panel, so its own
// hit-testing, tooltips and drag and drop line up with what is drawn.
BOOL WINAPI GameCursorPos(LPPOINT point)
{
    if (!GetCursorPos(point)) return FALSE;
    std::uint32_t handle{};
    if (!ReadU32(GameAddress(kGameWindowVa), &handle)) return TRUE;
    const HWND window = reinterpret_cast<HWND>(static_cast<std::uintptr_t>(handle));
    POINT client = *point;
    if (window == nullptr || !ScreenToClient(window, &client)) return TRUE;
    const POINT ui = ClientToUi(window, client);
    POINT native{};
    {
        std::scoped_lock lock(g_mutex);
        g_cursor_offset = {};
        g_cursor_mapped = false;
        g_cursor_real = ui;
        g_cursor_native = ui;
        if (!g_last_layout || g_last_layout->scale == 1.0f || !TopmostLocked(ui))
            return TRUE;
        const Layout& layout = *g_last_layout;
        native.x = layout.native.left + static_cast<LONG>(std::floor(
            static_cast<float>(ui.x - layout.drawn.left) / layout.scale));
        native.y = layout.native.top + static_cast<LONG>(std::floor(
            static_cast<float>(ui.y - layout.drawn.top) / layout.scale));
        g_cursor_offset = {ui.x - native.x, ui.y - native.y};
        g_cursor_mapped = true;
        g_cursor_native = native;
    }
    POINT mapped = UiToClient(window, native);
    if (!ClientToScreen(window, &mapped)) return TRUE;
    *point = mapped;
    return TRUE;
}

bool PatchBytes(std::uintptr_t address, const void* bytes, std::size_t size)
{
    DWORD old_protection{};
    if (!VirtualProtect(reinterpret_cast<void*>(address), size,
            PAGE_EXECUTE_READWRITE, &old_protection))
        return false;
    std::memcpy(reinterpret_cast<void*>(address), bytes, size);
    DWORD ignored{};
    VirtualProtect(reinterpret_cast<void*>(address), size, old_protection, &ignored);
    FlushInstructionCache(GetCurrentProcess(), reinterpret_cast<void*>(address), size);
    return true;
}
}  // namespace

bool Install(LogFunction log, const DeviceMethods& device_methods)
{
    g_log = log;
    {
        std::scoped_lock lock(g_mutex);
        g_scale = LoadScale();
    }

    const std::uintptr_t draw_call = GameAddress(kAdapterDrawCallVa);
    const std::uintptr_t render_geometry = GameAddress(kRenderGeometryVa);
    const std::uintptr_t cursor_call = GameAddress(kCursorCallVa);
    const std::uintptr_t held_item_call = GameAddress(kHeldItemDrawCallVa);
    const std::uintptr_t tooltip_call = GameAddress(kTooltipDrawCallVa);
    const std::uintptr_t batch_draw = GameAddress(kBatchDrawVa);
    if (held_item_call == 0U || tooltip_call == 0U || batch_draw == 0U || draw_call == 0U ||
        render_geometry == 0U || cursor_call == 0U ||
        device_methods.set_sampler_state == nullptr ||
        device_methods.set_texture == nullptr || device_methods.set_pixel_shader == nullptr)
        return false;

    // Refuse anything that is not the build these addresses came from.
    constexpr std::uint8_t kRenderGeometryPrefix[] = {0x55, 0x8b, 0xec, 0x51, 0x8b, 0x4d, 0x08};
    const auto* cursor_bytes = reinterpret_cast<const std::uint8_t*>(cursor_call);
    std::uint32_t cursor_import{};
    std::memcpy(&cursor_import, cursor_bytes + 2, sizeof(cursor_import));
    if (std::memcmp(reinterpret_cast<const void*>(draw_call),
            kAdapterDrawCall, sizeof(kAdapterDrawCall)) != 0 ||
        std::memcmp(reinterpret_cast<const void*>(batch_draw),
            kBatchDraw, 8) != 0 ||
        batch_draw + 13U + *reinterpret_cast<const std::int32_t*>(batch_draw + 9) !=
            render_geometry ||
        std::memcmp(reinterpret_cast<const void*>(render_geometry),
            kRenderGeometryPrefix, sizeof(kRenderGeometryPrefix)) != 0 ||
        cursor_bytes[0] != 0xffU || cursor_bytes[1] != 0x15U ||
        cursor_import != GameAddress(kGetCursorPosImportVa) ||
        *reinterpret_cast<const std::uint8_t*>(held_item_call) != 0xe8U ||
        held_item_call + 5U + *reinterpret_cast<const std::int32_t*>(held_item_call + 1) !=
            GameAddress(kHeldItemDrawVa) ||
        *reinterpret_cast<const std::uint8_t*>(tooltip_call) != 0xe8U ||
        tooltip_call + 5U + *reinterpret_cast<const std::int32_t*>(tooltip_call + 1) !=
            GameAddress(kTooltipDrawVa))
    {
        Log(L"Stats window scale: unexpected game code; not installed.");
        return false;
    }

    if (MH_CreateHook(reinterpret_cast<void*>(render_geometry),
            reinterpret_cast<void*>(&RenderGeometryHook),
            reinterpret_cast<void**>(&g_render_geometry_original)) != MH_OK ||
        MH_CreateHook(device_methods.set_sampler_state,
            reinterpret_cast<void*>(&SetSamplerStateHook),
            reinterpret_cast<void**>(&g_set_sampler_state_original)) != MH_OK ||
        MH_CreateHook(device_methods.set_texture,
            reinterpret_cast<void*>(&SetTextureHook),
            reinterpret_cast<void**>(&g_set_texture_original)) != MH_OK ||
        MH_CreateHook(device_methods.set_pixel_shader,
            reinterpret_cast<void*>(&SetPixelShaderHook),
            reinterpret_cast<void**>(&g_set_pixel_shader_original)) != MH_OK ||
        MH_EnableHook(reinterpret_cast<void*>(render_geometry)) != MH_OK ||
        MH_EnableHook(device_methods.set_sampler_state) != MH_OK ||
        MH_EnableHook(device_methods.set_texture) != MH_OK ||
        MH_EnableHook(device_methods.set_pixel_shader) != MH_OK)
    {
        Log(L"Stats window scale: could not create hooks.");
        return false;
    }

    g_cursor_pos_slot = &GameCursorPos;
    const auto slot = static_cast<std::uint32_t>(
        reinterpret_cast<std::uintptr_t>(&g_cursor_pos_slot));
    std::uint8_t draw_patch[sizeof(kAdapterDrawCall)] = {0xe8, 0, 0, 0, 0, 0x90, 0x90};
    const auto delta = static_cast<std::uint32_t>(
        reinterpret_cast<std::uintptr_t>(&AdapterDrawStub) - (draw_call + 5U));
    std::memcpy(draw_patch + 1, &delta, sizeof(delta));
    g_held_item_draw_original = reinterpret_cast<void*>(GameAddress(kHeldItemDrawVa));
    std::uint8_t held_item_patch[5] = {0xe8};
    const auto held_item_delta = static_cast<std::uint32_t>(
        reinterpret_cast<std::uintptr_t>(&HeldItemDrawStub) - (held_item_call + 5U));
    std::memcpy(held_item_patch + 1, &held_item_delta, sizeof(held_item_delta));
    g_tooltip_draw_original = reinterpret_cast<void*>(GameAddress(kTooltipDrawVa));
    std::uint8_t tooltip_patch[5] = {0xe8};
    const auto tooltip_delta = static_cast<std::uint32_t>(
        reinterpret_cast<std::uintptr_t>(&TooltipDrawStub) - (tooltip_call + 5U));
    std::memcpy(tooltip_patch + 1, &tooltip_delta, sizeof(tooltip_delta));
    g_render_geometry_entry = reinterpret_cast<void*>(render_geometry);
    std::uint8_t batch_patch[5] = {0xe9};
    const auto batch_delta = static_cast<std::uint32_t>(
        reinterpret_cast<std::uintptr_t>(&BatchDrawStub) - (batch_draw + 5U));
    std::memcpy(batch_patch + 1, &batch_delta, sizeof(batch_delta));
    if (!PatchBytes(batch_draw, batch_patch, sizeof(batch_patch)) ||
        !PatchBytes(tooltip_call, tooltip_patch, sizeof(tooltip_patch)) ||
        !PatchBytes(cursor_call + 2, &slot, sizeof(slot)) ||
        !PatchBytes(held_item_call, held_item_patch, sizeof(held_item_patch)) ||
        !PatchBytes(draw_call, draw_patch, sizeof(draw_patch)))
    {
        Log(L"Stats window scale: could not patch the game.");
        return false;
    }
    CompileSharpShader();
    stats_window_text::Install(log);
    Log(L"Stats window scale hooks installed.");
    return true;
}

void EndFrame()
{
    std::scoped_lock lock(g_mutex);
    // DAoC presents some frames without drawing its interface; those leave
    // the last drawn frame standing.
    if (g_frame_windows.empty()) return;
    g_last_frame_windows.swap(g_frame_windows);
    g_frame_windows.clear();
    // A popup that was not drawn this frame has closed.
    std::erase_if(g_adopted, [](void* adapter)
    {
        return std::none_of(g_last_frame_windows.begin(), g_last_frame_windows.end(),
            [&](const DrawnWindow& drawn) { return drawn.adapter == adapter; });
    });
    g_last_layout = g_frame_layout;
    g_frame_layout.reset();
    g_panel_draw_depth = 0;
    g_frame_prepared = false;
}

std::optional<Layout> VisibleLayout()
{
    std::scoped_lock lock(g_mutex);
    return g_last_layout;
}

bool IsTopmostAt(POINT ui)
{
    std::scoped_lock lock(g_mutex);
    return TopmostLocked(ui);
}

RECT GripRect(const Layout& layout)
{
    // Twelve unscaled pixels, over the corner ornament.
    const LONG size = static_cast<LONG>(std::lround(12.0f * layout.scale));
    return {layout.drawn.right - size, layout.drawn.top,
        layout.drawn.right, layout.drawn.top + size};
}

SIZE UiSize()
{
    std::uint32_t width{};
    std::uint32_t height{};
    if (!ReadU32(GameAddress(kUiWidthVa), &width) ||
        !ReadU32(GameAddress(kUiHeightVa), &height))
        return {};
    return {static_cast<LONG>(width), static_cast<LONG>(height)};
}

POINT ClientToUi(HWND window, POINT client)
{
    RECT rect{};
    const SIZE size = UiSize();
    if (!GetClientRect(window, &rect) || rect.right <= 0 || rect.bottom <= 0 ||
        size.cx <= 0 || size.cy <= 0)
        return client;
    return {
        static_cast<LONG>(static_cast<std::int64_t>(client.x) * size.cx / rect.right),
        static_cast<LONG>(static_cast<std::int64_t>(client.y) * size.cy / rect.bottom),
    };
}

float Scale()
{
    std::scoped_lock lock(g_mutex);
    return g_scale;
}

void SetScale(float scale)
{
    std::scoped_lock lock(g_mutex);
    if (!std::isfinite(scale)) return;
    if (g_last_layout)
    {
        const RECT& native = g_last_layout->native;
        scale = std::min(scale, MaximumScaleFor(
            native.right - native.left, native.bottom - native.top));
        g_last_layout = MakeLayout(native, scale);
    }
    g_scale = std::clamp(scale, kMinimumScale, kMaximumScale);
}

void SaveScale()
{
    const std::filesystem::path path = ScalePath();
    if (path.empty()) return;
    std::error_code error;
    std::filesystem::create_directories(path.parent_path(), error);
    if (error) return;
    std::ofstream output(path, std::ios::trunc);
    if (output) output << Scale();
}

// The resize grip, its drag and the window procedure it is handled in. This
// DLL is loaded by the launcher's startup patch on its own, so it draws and
// takes input itself rather than through the btui bridge.
namespace
{
constexpr std::uintptr_t kGameWindowHandleVa = 0x00aa5a70U;
constexpr DWORD kGripFvf = D3DFVF_XYZRHW | D3DFVF_DIFFUSE;

struct GripVertex
{
    float x;
    float y;
    float z;
    float rhw;
    D3DCOLOR colour;
};

struct GripDrag
{
    POINT pointer_origin{};
    float initial_scale{1.0f};
    LONG base_width{};
    LONG base_height{};
};

std::optional<GripDrag> g_grip_drag;
bool g_grip_hover{};
HWND g_subclassed_window{};
WNDPROC g_previous_window_proc{};
HCURSOR g_cursor_before_grip{};

void AppendLine(std::vector<GripVertex>& vertices, float ax, float ay, float bx, float by,
    float thickness, D3DCOLOR colour)
{
    const float dx = bx - ax;
    const float dy = by - ay;
    const float length = std::sqrt(dx * dx + dy * dy);
    if (length <= 0.0f) return;
    const float nx = -dy / length * thickness * 0.5f;
    const float ny = dx / length * thickness * 0.5f;
    const GripVertex a1{ax + nx, ay + ny, 0.0f, 1.0f, colour};
    const GripVertex a2{ax - nx, ay - ny, 0.0f, 1.0f, colour};
    const GripVertex b1{bx + nx, by + ny, 0.0f, 1.0f, colour};
    const GripVertex b2{bx - nx, by - ny, 0.0f, 1.0f, colour};
    vertices.insert(vertices.end(), {a1, b1, a2, a2, b1, b2});
}

// Drawn in the middle of DAoC's own frame, so every piece of device state it
// touches is put back exactly. No state block: those would have to be
// released around a device reset this DLL does not see.
void DrawGrip(IDirect3DDevice9* device)
{
    const auto layout = VisibleLayout();
    const SIZE ui = UiSize();
    D3DVIEWPORT9 viewport{};
    if (!layout || ui.cx <= 0 || ui.cy <= 0 || FAILED(device->GetViewport(&viewport))) return;
    const RECT grip = GripRect(*layout);
    const float scale_x = static_cast<float>(viewport.Width) / static_cast<float>(ui.cx);
    const float scale_y = static_cast<float>(viewport.Height) / static_cast<float>(ui.cy);
    const float left = static_cast<float>(grip.left) * scale_x - 0.5f;
    const float top = static_cast<float>(grip.top) * scale_y - 0.5f;
    const float right = static_cast<float>(grip.right) * scale_x - 0.5f;
    const float bottom = static_cast<float>(grip.bottom) * scale_y - 0.5f;
    const float size = right - left;
    const float line = std::max(1.0f, size / 9.0f);
    const bool active = g_grip_hover || g_grip_drag.has_value();
    const D3DCOLOR backing = active ? 0xC0000000U : 0x80000000U;
    const D3DCOLOR ridge = active ? 0xFFF4DEA0U : 0xFFC8A868U;
    const D3DCOLOR shadow = 0xFF201408U;
    std::vector<GripVertex> vertices;
    vertices.push_back({left, top, 0.0f, 1.0f, backing});
    vertices.push_back({right, top, 0.0f, 1.0f, backing});
    vertices.push_back({right, bottom, 0.0f, 1.0f, backing});
    for (const float fraction : {0.3f, 0.6f, 0.9f})
    {
        const float reach = size * fraction;
        AppendLine(vertices, right - reach + line, top + line, right, top + reach + line, line, shadow);
        AppendLine(vertices, right - reach, top, right, top + reach, line, ridge);
    }

    constexpr std::array<D3DRENDERSTATETYPE, 14> kRenderStates = {
        D3DRS_ZENABLE, D3DRS_ZWRITEENABLE, D3DRS_LIGHTING, D3DRS_FOGENABLE, D3DRS_CULLMODE,
        D3DRS_ALPHATESTENABLE, D3DRS_ALPHABLENDENABLE, D3DRS_SRCBLEND, D3DRS_DESTBLEND,
        D3DRS_BLENDOP, D3DRS_SEPARATEALPHABLENDENABLE, D3DRS_SCISSORTESTENABLE,
        D3DRS_STENCILENABLE, D3DRS_SRGBWRITEENABLE};
    constexpr std::array<D3DTEXTURESTAGESTATETYPE, 4> kStageStates = {
        D3DTSS_COLOROP, D3DTSS_COLORARG2, D3DTSS_ALPHAOP, D3DTSS_ALPHAARG2};
    std::array<DWORD, kRenderStates.size()> render_states{};
    std::array<DWORD, kStageStates.size()> stage_states{};
    DWORD stage_one_colour{};
    for (std::size_t i = 0; i < kRenderStates.size(); ++i)
        device->GetRenderState(kRenderStates[i], &render_states[i]);
    for (std::size_t i = 0; i < kStageStates.size(); ++i)
        device->GetTextureStageState(0, kStageStates[i], &stage_states[i]);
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
    // Colours are premultiplied.
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    device->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE);
    device->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);
    device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    device->SetRenderState(D3DRS_SRGBWRITEENABLE, FALSE);
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE);
    g_set_texture_original(device, 0, nullptr);
    g_set_pixel_shader_original(device, nullptr);
    device->SetVertexShader(nullptr);
    device->SetFVF(kGripFvf);
    device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, static_cast<UINT>(vertices.size() / 3U),
        vertices.data(), sizeof(GripVertex));

    for (std::size_t i = 0; i < kRenderStates.size(); ++i)
        device->SetRenderState(kRenderStates[i], render_states[i]);
    for (std::size_t i = 0; i < kStageStates.size(); ++i)
        device->SetTextureStageState(0, kStageStates[i], stage_states[i]);
    device->SetTextureStageState(1, D3DTSS_COLOROP, stage_one_colour);
    g_set_texture_original(device, 0, texture);
    g_set_pixel_shader_original(device, pixel_shader);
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

void SetGripCursor()
{
    if (g_cursor_before_grip == nullptr) g_cursor_before_grip = GetCursor();
    SetCursor(LoadCursorW(nullptr, IDC_SIZENESW));
}

void RestoreCursor()
{
    if (g_cursor_before_grip != nullptr) SetCursor(g_cursor_before_grip);
    g_cursor_before_grip = nullptr;
}

void EndGripDrag()
{
    if (!g_grip_drag) return;
    g_grip_drag.reset();
    SaveScale();
}

// The panel grows from its top-left corner, so dragging right is what follows
// the grip. Dragging up grows it too, for a panel against the right edge of
// the screen. A double click puts it back to its native size.
bool HandleGripMessage(HWND window, UINT message, LPARAM l_param)
{
    const bool pointer_message = message == WM_MOUSEMOVE ||
        (message >= WM_LBUTTONDOWN && message <= WM_MBUTTONDBLCLK);
    if (message == WM_SETCURSOR && (g_grip_hover || g_grip_drag))
    {
        SetGripCursor();
        return true;
    }
    if (message == WM_CAPTURECHANGED || message == WM_KILLFOCUS || message == WM_CANCELMODE)
        EndGripDrag();
    if (!pointer_message) return false;
    const POINT ui = ClientToUi(window, {GET_X_LPARAM(l_param), GET_Y_LPARAM(l_param)});

    if (g_grip_drag)
    {
        if (message == WM_MOUSEMOVE || message == WM_LBUTTONUP)
        {
            const float grown = std::max(
                static_cast<float>(ui.x - g_grip_drag->pointer_origin.x) /
                    static_cast<float>(g_grip_drag->base_width),
                static_cast<float>(g_grip_drag->pointer_origin.y - ui.y) /
                    static_cast<float>(g_grip_drag->base_height));
            SetScale(g_grip_drag->initial_scale + grown);
            SetGripCursor();
        }
        if (message == WM_LBUTTONUP)
        {
            EndGripDrag();
            if (GetCapture() == window) ReleaseCapture();
        }
        return true;
    }

    const auto layout = VisibleLayout();
    const RECT grip = layout ? GripRect(*layout) : RECT{};
    const bool over = layout && ui.x >= grip.left && ui.x < grip.right &&
        ui.y >= grip.top && ui.y < grip.bottom && IsTopmostAt(ui);
    if (!over)
    {
        if (g_grip_hover && message == WM_MOUSEMOVE) RestoreCursor();
        g_grip_hover = false;
        return false;
    }
    g_grip_hover = true;
    SetGripCursor();
    if (message == WM_LBUTTONDBLCLK)
    {
        SetScale(1.0f);
        SaveScale();
    }
    else if (message == WM_LBUTTONDOWN)
    {
        g_grip_drag = GripDrag{ui, layout->scale, layout->native.right - layout->native.left,
            layout->native.bottom - layout->native.top};
        SetCapture(window);
    }
    // Nothing on the grip reaches DAoC: the tab under its corner included.
    return true;
}

LRESULT CALLBACK GripWindowProc(HWND window, UINT message, WPARAM w_param, LPARAM l_param)
{
    if (HandleGripMessage(window, message, l_param)) return message == WM_SETCURSOR ? TRUE : 0;
    return CallWindowProcW(g_previous_window_proc, window, message, w_param, l_param);
}

void EnsureWindowSubclass()
{
    if (g_subclassed_window != nullptr) return;
    std::uint32_t handle{};
    if (!ReadU32(GameAddress(kGameWindowHandleVa), &handle) || handle == 0U) return;
    const HWND window = reinterpret_cast<HWND>(static_cast<std::uintptr_t>(handle));
    const auto previous = reinterpret_cast<WNDPROC>(SetWindowLongPtrW(
        window, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(&GripWindowProc)));
    if (previous == nullptr) return;
    g_previous_window_proc = previous;
    g_subclassed_window = window;
    Log(L"Stats window resize grip input installed.");
}
}  // namespace

void OnInterfaceDrawn()
{
    EndFrame();
    EnsureWindowSubclass();
    if (g_device != nullptr) DrawGrip(g_device);
}
}  // namespace btui::stats_window
