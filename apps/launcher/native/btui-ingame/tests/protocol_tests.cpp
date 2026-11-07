#include "btui/spec_swap.h"
#include "btui/hidden_browser_lifetime.h"
#include "btui/shared_surface.h"
#include "btui/window_registry.h"
#include "btui/chat_item_links.h"
#include "btui/chat_coordinate_map.h"

#include <cstdint>
#include <filesystem>
#include <iostream>
#include <string>
#include <vector>

namespace
{
bool Check(bool condition, const char* message)
{
    if (!condition)
    {
        std::cerr << "FAILED: " << message << '\n';
    }
    return condition;
}
} // namespace

int main()
{
    const std::filesystem::path path =
        std::filesystem::temp_directory_path() / "blackthorn-btui-protocol-test.surface";
    const std::filesystem::path registry_path =
        std::filesystem::temp_directory_path() / "blackthorn-btui-protocol-test.registry";
    std::error_code ignored;
    std::filesystem::remove(path, ignored);
    std::filesystem::remove(registry_path, ignored);

    bool passed = true;
    {
        const btui::ChatPixelRect link{40, 900, 240, 920};
        for (const auto& map : {btui::ChatCoordinateMap{1920,1080,1920,1080},
                btui::ChatCoordinateMap{1536,864,1920,1080},
                btui::ChatCoordinateMap{1280,720,1920,1080},
                btui::ChatCoordinateMap{960,540,1920,1080}})
        {
            // A link near the bottom must be hovered at its drawn position,
            // rather than at the old unscaled position farther up the chat.
            const int logical_y = map.ui_height - 24;
            const auto shown = map.ToDisplay({40, logical_y, 240, logical_y + 16});
            passed &= Check(shown.top == map.display_height - 24 * map.display_height / map.ui_height &&
                shown.bottom == map.display_height - 8 * map.display_height / map.ui_height,
                "chat link bounds follow 1x, 1.25x, 1.5x and 2x UI scaling");
            if (map.ui_height != map.display_height)
                passed &= Check(logical_y < shown.top,
                    "the unscaled phantom hover position is outside the displayed link");
        }
        const auto identity = btui::ChatCoordinateMap{1920,1080,1920,1080}.ToDisplay(link);
        passed &= Check(identity.left == 40 && identity.top == 900 && identity.right == 240 && identity.bottom == 920,
            "1x chat link geometry stays unchanged");
        const auto fractional = btui::ChatCoordinateMap{1280,720,1920,1080}.ToDisplay({-1,1,3,3});
        passed &= Check(fractional.left == -2 && fractional.top == 1 && fractional.right == 5 && fractional.bottom == 5,
            "fractional and clipped link bounds round outward");
        const auto resized = btui::ChatCoordinateMap{1280,720,2560,1080}.ToDisplay({10,20,30,40});
        passed &= Check(resized.left == 20 && resized.top == 30 && resized.right == 60 && resized.bottom == 60,
            "horizontal and vertical viewport ratios are applied independently");
        const auto invalid = btui::ChatCoordinateMap{0,720,1920,1080};
        passed &= Check(!invalid.Valid() && invalid.ToDisplay(link).bottom == 0,
            "unavailable UI dimensions cannot create a hover target");
    }
    {
        btui::DecodedChatMessage message;
        passed &= Check(btui::DecodeChatMessage("Two [Sword|0123456789abcdef01234567] [Sword|abcdef0123456789abcdef01]", message) &&
            std::string(message.text.data(), message.length) == "Two [Sword] [Sword]" && message.count == 2 &&
            message.links[0].begin == 4 && message.links[0].end == 11 && message.links[1].begin == 12 &&
            std::string(message.links[0].token.data()) != std::string(message.links[1].token.data()),
            "native layout hides reference bytes while preserving independent label spans");
        passed &= Check(!btui::DecodeChatMessage("Keep [Sword] and [Sword|broken]", message) &&
            std::string(message.text.data(), message.length) == "Keep [Sword] and [Sword|broken]",
            "ordinary text and damaged references retain their native display");
    }
    {
        // Assert protocol slots, not just which local name buffer was read.
        constexpr int worn[] = {21,22,23,24,25,26,27,28,29,32,33,34,35,36,37};
        for (int weapon = 0; weapon < 4; ++weapon)
            passed &= Check(btui::NativeInventoryHitServerSlot(weapon + 1) == 10 + weapon,
                "equipped weapon gestures request the correct server slot");
        for (int slot : worn)
            passed &= Check(btui::NativeInventoryHitServerSlot(slot - 10) == slot,
                "armor and jewelry gestures request their real server slots");
        for (int slot = 40; slot <= 79; ++slot)
            passed &= Check(btui::NativeInventoryHitServerSlot(slot) == slot,
                "backpack slot identities remain unchanged");
        for (int slot : {0,5,10,20,21,28,39,80,1000})
            passed &= Check(btui::NativeInventoryHitServerSlot(slot) == -1,
                "unused equipment and non-inventory control slots are rejected");
    }
    {
        passed &= Check(btui::MakeChatItemLink(L"Brimstone Hammer of Chaos") ==
            L"[Brimstone Hammer of Chaos]", "inventory click creates the existing chat link format");
        passed &= Check(btui::MakeChatItemLink(L"").empty() &&
            btui::MakeChatItemLink(L"Sword\n/say unintended").empty() &&
            btui::MakeChatItemLink(L"Sword] [Other").empty(),
            "empty and malformed inventory names cannot inject commands or additional links");
        passed &= Check(btui::NativeInventoryNameOffset(40) == 0x4e4c0 &&
            btui::NativeInventoryNameOffset(79) == 0x4e4c0 + 39 * 0xfc &&
            btui::NativeInventoryNameOffset(1) == 0x4cc24 &&
            btui::NativeInventoryNameOffset(14) == 0x4d5fc,
            "backpack and equipment slots resolve to the native name records");
        passed &= Check(btui::NativeInventoryNameOffset(0) == 0 &&
            btui::NativeInventoryNameOffset(39) == 0 &&
            btui::NativeInventoryNameOffset(80) == 0 &&
            btui::NativeInventoryNameOffset(1000) == 0,
            "vault and non-item controls cannot become player-inventory chat links");
    }
    {
        btui::ChatLinkValidationCache cache;
        std::uint32_t request{};
        int sent = 0;
        const auto send = [&](std::uint32_t id) { request = id; ++sent; return true; };
        passed &= Check(!cache.Check("Sword", 100, send), "unvalidated brackets have no tint");
        passed &= Check(!cache.Check("Sword", 101, send) && sent == 1, "pending validation is deduplicated");
        cache.Resolve("Sword", request + 1, true, 102);
        passed &= Check(!cache.Check("Sword", 103, send), "stale validation cannot enable a link");
        cache.Resolve("Sword", request, true, 104);
        passed &= Check(cache.Check("Sword", 105, send), "successful item lookup enables tint");
        const int successfulRequests = sent;
        passed &= Check(cache.Check("Sword", 86400105, send) && sent == successfulRequests,
            "immutable successful links do not revalidate even after a day");
        cache.Resolve("Sword", request, false, 106);
        passed &= Check(!cache.Check("Sword", 107, send), "invalid item result removes tint");
        const int failedRequests = sent;
        passed &= Check(!cache.Check("Sword", 60105, send) && sent == failedRequests,
            "negative validation backs off for a minute");
        passed &= Check(!cache.Check("Sword", 60106, send) && sent == failedRequests + 1,
            "negative validation eventually retries");
        const auto revision = cache.Revision();
        cache.Reset();
        passed &= Check(cache.Revision() != revision, "session reset invalidates cached tint state");
        cache.Resolve("Sword", request, true, 108);
        passed &= Check(!cache.Check("Sword", 109, send), "session reset rejects prior item results");
    }
    {
        const std::wstring line = L"You say, look at [Brimstone Hammer of Chaos|0123456789abcdef01234567]";
        std::vector<int> positions(line.size() + 1);
        passed &= Check(btui::BuildChatGlyphPositions(line, 20, positions.data(),
            [](wchar_t character) { return character == L' ' ? 4 : 9; }),
            "chat positions accept native pen advances including glyph spacing");
        btui::VisitChatItemRanges(line, [&](const btui::ChatItemRange& range) {
            const auto chaos = line.find(L"Chaos");
            passed &= Check(positions[range.end] > positions[chaos + 4] &&
                positions[range.end] == positions.back(),
                "hover covers Chaos and its closing bracket at the full rendered width");
            passed &= Check(line.substr(range.begin + 1, range.end - range.begin - 2) ==
                L"Brimstone Hammer of Chaos|0123456789abcdef01234567", "tint span excludes both brackets");
        });
    }
    {
        btui::ChatHoverLifetime hover;
        hover.Confirm(1000);
        passed &= Check(hover.Keep(1016, true, true) && hover.Keep(1032, true, true) &&
            hover.Keep(1160, true, true), "extra render passes preserve the tooltip hover delay");
        hover.Confirm(1200);
        passed &= Check(hover.Keep(1400, true, true), "chat redraw renews the hover");
        passed &= Check(!hover.Keep(1450, true, true), "hidden chat hover expires");
        hover.Confirm(1500);
        passed &= Check(!hover.Keep(1501, false, true), "leaving the link hides immediately");
        hover.Confirm(1600);
        passed &= Check(!hover.Keep(1601, true, false), "focus loss or overlay occlusion hides immediately");
    }
    {
        std::vector<btui::ChatItemRange> links;
        btui::VisitChatItemRanges(L"Look at [Sword|0123456789abcdef01234567] and [Sword|abcdef0123456789abcdef01]", [&](auto link) { links.push_back(link); });
        passed &= Check(links.size() == 2 && links[0].name == L"0123456789abcdef01234567" &&
            links[0].begin == 8 && links[0].end == 40 && links[1].name == L"abcdef0123456789abcdef01",
            "identically named items retain separate snapshot identities");
        links.clear();
        btui::VisitChatItemRanges(L"Plain [Sword] [Sword|short] [Sword|0123456789abcdef0123456z] [] [unfinished", [&](auto link) { links.push_back(link); });
        passed &= Check(links.empty(), "empty or incomplete names are not hover targets");
        const std::wstring oversized = L"[" + std::wstring(161, L'x') + L"]";
        btui::VisitChatItemRanges(oversized, [&](auto link) { links.push_back(link); });
        passed &= Check(links.empty(), "oversized chat names are rejected");
    }
    {
        passed &= Check(btui::DecodeSpecCharacterByte('T', 0) == 'T' &&
            btui::DecodeSpecCharacterByte(0x56, 1) == 'e',
            "current-character identity follows the native alternating-nibble decoder");
        const std::string id(32, 'a');
        const std::string other(32, 'b');
        std::string character, parsed;
        passed &= Check(btui::ParseSpecProfile("Tester|" + id, character, parsed) &&
            character == "Tester" && parsed == id, "live spec native identity validates");
        passed &= Check(!btui::ParseSpecProfile("../Tester|" + id, character, parsed),
            "live spec identity refuses paths");
        passed &= Check(!btui::ParseSpecProfile("Tester|short", character, parsed),
            "live spec identity requires a full transaction ID");
        btui::SpecSwapBarrier barrier;
        barrier.Arm(id);
        passed &= Check(!barrier.Ready(id), "reload waits for the game packet stream");
        passed &= Check(!barrier.Observe("[BT-SPEC-READY:" + other + "]"),
            "stale game markers cannot unlock another swap");
        passed &= Check(!barrier.Observe("[BT-SPEC-READY:" + id), "truncated markers are ignored");
        passed &= Check(barrier.Observe("[BT-SPEC-READY:" + id + "]") && barrier.Ready(id),
            "matching marker allows reload");
        barrier.Arm(other);
        passed &= Check(!barrier.Ready(other) && !barrier.Ready(id),
            "new preparation clears previous packet barrier");
    }
    {
        using namespace std::chrono_literals;
        const btui::HiddenBrowserLifetime::Clock::time_point start{};
        btui::HiddenBrowserLifetime lifetime(5min);
        lifetime.Observe(false, start);
        passed &= Check(!lifetime.ShouldClose(start + 299s),
            "hidden browser remains cached before five minutes");
        lifetime.Observe(true, start + 299s);
        passed &= Check(!lifetime.ShouldClose(start + 10min),
            "showing a browser cancels hidden eviction");
        lifetime.Observe(false, start + 11min);
        passed &= Check(!lifetime.ShouldClose(start + 15min + 59s),
            "a second hide starts a fresh eviction period");
        passed &= Check(lifetime.ShouldClose(start + 16min),
            "hidden browser expires after five minutes");
    }
    {
        std::string error;
        btui::SharedSurface writer = btui::SharedSurface::Create(path, 8, 4, &error);
        passed &= Check(writer.IsOpen(), "writer mapping opens");
        if (!writer.IsOpen())
        {
            std::cerr << error << '\n';
            return 1;
        }
        writer.SetPosition(25, 40);
        writer.SetKeyboardCapture(true);

        btui::SharedSurface reader = btui::SharedSurface::Open(path, &error);
        passed &= Check(reader.IsOpen(), "reader mapping opens");
        if (!reader.IsOpen())
        {
            std::cerr << error << '\n';
            return 1;
        }

        std::vector<std::uint8_t> first_frame(8U * 4U * 4U, 0x31U);
        passed &= Check(writer.Publish(first_frame, 8, 4, 32), "first frame publishes");

        btui::FrameSnapshot snapshot{};
        passed &= Check(reader.ReadLatest(snapshot), "first frame reads");
        passed &= Check(snapshot.sequence == 1, "first sequence is one");
        passed &= Check(snapshot.width == 8 && snapshot.height == 4, "frame dimensions match");
        passed &= Check(snapshot.pixels[0] == 0x31U && snapshot.pixels.back() == 0x31U,
            "frame pixels round-trip");
        passed &= Check(!reader.ReadLatest(snapshot, snapshot.sequence),
            "reader does not report the same sequence twice");

        std::vector<std::uint8_t> second_frame(8U * 4U * 4U, 0xA7U);
        passed &= Check(writer.Publish(second_frame, 8, 4, 32), "second frame publishes");
        passed &= Check(reader.ReadLatest(snapshot, 1), "second frame reads");
        passed &= Check(snapshot.sequence == 2 && snapshot.pixels[17] == 0xA7U,
            "second frame is complete");

        btui::FrameView frame_view{};
        passed &= Check(reader.AcquireLatest(frame_view), "latest frame can be viewed directly");
        passed &= Check(frame_view.sequence == snapshot.sequence &&
            frame_view.pixels[17] == 0xA7U, "direct frame view is complete");
        // The first publish can use the other slot while the reader holds the
        // current one. The next publish would overwrite the held slot and is
        // therefore dropped until the reader releases it.
        passed &= Check(writer.Publish(first_frame, 8, 4, 32),
            "publisher can use the free frame slot");
        passed &= Check(!writer.Publish(second_frame, 8, 4, 32),
            "publisher does not overwrite an acquired frame slot");
        reader.ReleaseLatest(frame_view);
        passed &= Check(writer.Publish(second_frame, 8, 4, 32),
            "publisher resumes after the frame view is released");

        const btui::SurfaceState state = reader.GetState();
        passed &= Check(state.x == 25 && state.y == 40, "surface position round-trips");
        passed &= Check(state.keyboard_capture, "keyboard capture round-trips");
        passed &= Check(state.host_heartbeat == 0U, "host heartbeat starts at zero");
        writer.TickHeartbeat();
        passed &= Check(reader.GetState().host_heartbeat == 1U,
            "host heartbeat round-trips");
        passed &= Check(state.base_width == 8 && state.base_height == 4,
            "base view dimensions round-trip");
        passed &= Check(reader.RequestViewSize(6, 3), "view resize request publishes");
        const btui::SurfaceState resized_state = writer.GetState();
        passed &= Check(resized_state.requested_view_width == 6 &&
            resized_state.requested_view_height == 3 &&
            resized_state.requested_view_sequence == 1,
            "view resize request round-trips");
        passed &= Check(!reader.RequestViewSize(9, 3),
            "view resize request cannot exceed surface capacity");
        passed &= Check(writer.SetBaseSize(4, 2, 8, 4),
            "logical surface resize publishes");
        const btui::SurfaceState logical_resized_state = reader.GetState();
        passed &= Check(logical_resized_state.base_width == 4 &&
            logical_resized_state.base_height == 2 &&
            logical_resized_state.requested_view_width == 8 &&
            logical_resized_state.requested_view_height == 4 &&
            logical_resized_state.requested_view_sequence == 2,
            "logical surface resize round-trips");
        passed &= Check(!writer.SetBaseSize(9, 2, 9, 2),
            "logical surface resize cannot exceed surface capacity");
        passed &= Check(reader.RequestWindowDrag(), "window drag request publishes");
        passed &= Check(writer.GetState().window_drag_request_sequence == 1,
            "window drag request round-trips");
        passed &= Check(reader.RequestCenterX(), "centre request publishes");
        passed &= Check(reader.RequestCenterX(), "centre request republishes");
        // Counted rather than flagged: the bridge serves a centring by seeing a
        // sequence it has not seen before, so asking twice has to ask twice.
        passed &= Check(writer.GetState().window_center_x_request_sequence == 2,
            "centre requests round-trip as a rising sequence");
        passed &= Check(writer.GetState().window_drag_request_sequence == 1,
            "centring does not disturb the drag request");
        passed &= Check(writer.GetState().window_move_request_sequence == 0U,
            "no window move is asked for until a page asks");
        passed &= Check(reader.RequestWindowPosition(310, 96),
            "window move request publishes");
        const btui::SurfaceState moved_state = writer.GetState();
        passed &= Check(moved_state.window_move_request_sequence == 1U &&
            moved_state.requested_window_x == 310 &&
            moved_state.requested_window_y == 96,
            "window move request round-trips");
        // Counted like centring: a window put back where it already is still has
        // to move after the player has dragged it away in between.
        passed &= Check(reader.RequestWindowPosition(310, 96),
            "window move request republishes");
        passed &= Check(writer.GetState().window_move_request_sequence == 2U,
            "repeating a position round-trips as a rising sequence");
        passed &= Check(reader.RequestWindowPosition(-20, 80),
            "a position off the screen publishes");
        const btui::SurfaceState clamped_state = writer.GetState();
        passed &= Check(clamped_state.requested_window_x == 0 &&
            clamped_state.requested_window_y == 80,
            "a coordinate off the screen folds to the edge rather than wrapping");
        passed &= Check(writer.GetState().window_center_x_request_sequence == 2,
            "moving does not disturb the centre request");
        // The counter shares its field with the coordinates and has four bits
        // to itself. It only ever has to differ from the one the bridge served
        // last, so it wraps rather than growing - and wrapping must not disturb
        // the position it is packed beside.
        for (int ask = 0; ask < 16; ++ask)
        {
            passed &= Check(reader.RequestWindowPosition(1200, 640),
                "window move request keeps publishing");
        }
        const btui::SurfaceState wrapped_state = writer.GetState();
        passed &= Check(wrapped_state.requested_window_x == 1200 &&
            wrapped_state.requested_window_y == 640,
            "a position survives the counter wrapping beside it");
        passed &= Check(reader.RequestWindowPosition(99999, 640),
            "a position past the far edge publishes");
        passed &= Check(writer.GetState().requested_window_x == 16383,
            "a coordinate past the far edge folds to the edge");
        passed &= Check(
            reader.GetState().window_anchor == btui::protocol::WindowAnchor::None,
            "windows start unanchored");
        passed &= Check(
            writer.SetWindowAnchor(btui::protocol::WindowAnchor::BottomRight),
            "window anchor publishes");
        passed &= Check(
            reader.GetState().window_anchor == btui::protocol::WindowAnchor::BottomRight,
            "window anchor round-trips");
        // Desired state, not a request: the bridge re-reads it every pass, so
        // writing the same corner twice must leave the same corner set.
        passed &= Check(
            writer.SetWindowAnchor(btui::protocol::WindowAnchor::BottomRight) &&
                reader.GetState().window_anchor ==
                    btui::protocol::WindowAnchor::BottomRight,
            "window anchor is idempotent");
        passed &= Check(
            writer.SetWindowAnchor(btui::protocol::WindowAnchor::CenterX) &&
                reader.GetState().window_anchor ==
                    btui::protocol::WindowAnchor::CenterX,
            "the horizontal centre round-trips");
        passed &= Check(
            !writer.SetWindowAnchor(static_cast<btui::protocol::WindowAnchor>(99)),
            "an unknown anchor is refused");
        passed &= Check(
            writer.SetWindowAnchor(btui::protocol::WindowAnchor::BottomRight),
            "a known anchor still publishes after a refused one");
        passed &= Check(
            reader.GetState().window_anchor == btui::protocol::WindowAnchor::BottomRight,
            "a refused anchor leaves the current one alone");
        passed &= Check(
            writer.SetWindowAnchor(btui::protocol::WindowAnchor::None) &&
                reader.GetState().window_anchor == btui::protocol::WindowAnchor::None,
            "window anchor clears");

        btui::protocol::InputEvent outgoing{};
        outgoing.type = btui::protocol::InputEventType::Character;
        outgoing.character = U'B';
        outgoing.x = 7;
        outgoing.y = 3;
        passed &= Check(reader.PushInput(outgoing), "input event enqueues");

        btui::protocol::InputEvent incoming{};
        passed &= Check(writer.PopInput(incoming), "input event dequeues");
        passed &= Check(incoming.type == outgoing.type &&
            incoming.character == outgoing.character &&
            incoming.x == outgoing.x && incoming.y == outgoing.y,
            "input event round-trips");
        passed &= Check(!writer.PopInput(incoming), "empty input queue is reported");

        btui::protocol::InputEvent move{};
        move.type = btui::protocol::InputEventType::MouseMove;
        move.x = 10;
        passed &= Check(reader.PushInput(move), "first mouse move enqueues");
        move.x = 20;
        passed &= Check(reader.PushInput(move), "second mouse move enqueues");
        move.x = 30;
        passed &= Check(reader.PushInput(move), "latest mouse move enqueues");
        passed &= Check(writer.PopInput(incoming) &&
            incoming.type == btui::protocol::InputEventType::MouseMove &&
            incoming.x == 30,
            "stale mouse moves are coalesced");

        move.x = 40;
        passed &= Check(reader.PushInput(move), "mouse move before wheel enqueues");
        btui::protocol::InputEvent wheel{};
        wheel.type = btui::protocol::InputEventType::MouseWheel;
        wheel.delta_y = -120;
        passed &= Check(reader.PushInput(wheel), "wheel after mouse move enqueues");
        wheel.x = 41;
        wheel.delta_y = -120;
        passed &= Check(reader.PushInput(wheel), "second wheel enqueues");
        move.x = 50;
        passed &= Check(reader.PushInput(move), "mouse move after wheel enqueues");
        passed &= Check(writer.PopInput(incoming) &&
            incoming.type == btui::protocol::InputEventType::MouseWheel &&
            incoming.delta_y == -240 && incoming.x == 41,
            "wheel events are coalesced past stale mouse moves");
        passed &= Check(writer.PopInput(incoming) &&
            incoming.type == btui::protocol::InputEventType::MouseMove &&
            incoming.x == 50,
            "mouse movement after an action is retained");
    }

    {
        std::string error;
        btui::SharedWindowRegistry writer =
            btui::SharedWindowRegistry::Create(registry_path, &error);
        passed &= Check(writer.IsOpen(), "window registry writer opens");
        if (!writer.IsOpen())
        {
            std::cerr << error << '\n';
            return 1;
        }
        btui::SharedWindowRegistry reader =
            btui::SharedWindowRegistry::Open(registry_path, &error);
        passed &= Check(reader.IsOpen(), "window registry reader opens");
        passed &= Check(reader.GetAccessTokenGeneration() == 0, "empty auth generation reads without a token copy");
        passed &= Check(writer.SetAccessToken("first-token"), "access token publishes");
        passed &= Check(reader.GetAccessTokenGeneration() == 1, "scalar auth generation follows first publish");
        btui::AccessTokenState token = reader.GetAccessToken();
        passed &= Check(token.generation == 1 && token.token == "first-token",
            "access token round-trips");
        passed &= Check(writer.SetAccessToken("second-token"), "access token updates");
        passed &= Check(reader.GetAccessTokenGeneration() == 2, "scalar auth generation follows token updates");
        token = reader.GetAccessToken();
        passed &= Check(token.generation == 2 && token.token == "second-token",
            "updated access token round-trips");
        passed &= Check(reader.BridgeHeartbeat() == 0U,
            "bridge heartbeat starts at zero");
        writer.TickBridgeHeartbeat();
        passed &= Check(reader.BridgeHeartbeat() == 1U,
            "bridge heartbeat publishes across mappings");
        passed &= Check(writer.RequestNameplateRange(2500U),
            "nameplate range request publishes");
        btui::NameplateRequestState nameplates = reader.GetNameplateRequest();
        passed &= Check(nameplates.request_sequence == 1U &&
            nameplates.monster_range == 2500U && nameplates.applied_sequence == 0U,
            "nameplate request round-trips");
        passed &= Check(reader.CompleteNameplateRequest(
            nameplates.request_sequence, true), "nameplate request completes");
        nameplates = writer.GetNameplateRequest();
        passed &= Check(nameplates.applied_sequence == 1U && nameplates.status == 1U,
            "nameplate completion round-trips");
        passed &= Check(!writer.RequestNameplateRange(5000U),
            "invalid nameplate range is rejected");

        const std::uint32_t profile_sequence = writer.RequestProfileIni(
            btui::protocol::ProfileIniOperation::Save, "Hero");
        const btui::ProfileIniRequestState profile = reader.GetProfileIniRequest();
        passed &= Check(profile_sequence != 0U &&
                profile.request_sequence == profile_sequence &&
                profile.operation == btui::protocol::ProfileIniOperation::Save &&
                profile.character_name == "Hero",
            "profile INI request round-trips");
        passed &= Check(reader.CompleteProfileIniRequest(profile_sequence, true),
            "profile INI request completes");
        const btui::ProfileIniRequestState completed_profile =
            writer.GetProfileIniRequest();
        passed &= Check(completed_profile.applied_sequence == profile_sequence &&
                completed_profile.status == 1U,
            "profile INI completion round-trips");
        passed &= Check(!writer.RequestProfileIni(
                btui::protocol::ProfileIniOperation::Reload, std::string(64, 'x')),
            "oversized profile character is rejected");
        const std::uint32_t keyboard_sequence = writer.RequestProfileIni(
            btui::protocol::ProfileIniOperation::LoadKeyboard, "keyboard");
        passed &= Check(keyboard_sequence != 0U &&
                reader.GetProfileIniRequest().operation ==
                    btui::protocol::ProfileIniOperation::LoadKeyboard,
            "keyboard reload request round-trips");
        passed &= Check(writer.RequestProfileIni(
                btui::protocol::ProfileIniOperation::SaveKeyboard, "keyboard") != 0U,
            "keyboard save request is accepted");
        passed &= Check(!writer.RequestProfileIni(
                static_cast<btui::protocol::ProfileIniOperation>(8U), "keyboard"),
            "unknown profile operation is rejected");

        const std::filesystem::path map_path =
            std::filesystem::temp_directory_path() / "btui-map.surface";
        const std::filesystem::path map_native_path =
            std::filesystem::temp_directory_path() / "btui-map-native.surface";
        const std::filesystem::path craft_path =
            std::filesystem::temp_directory_path() / "btui-craft.surface";
        const std::filesystem::path items_path =
            std::filesystem::temp_directory_path() / "btui-items.surface";
        const std::uint32_t map_id = writer.RegisterWindow(
            "map", map_path, map_native_path);
        const std::uint32_t craft_id = writer.RegisterWindow("craft", craft_path, craft_path);
        const std::uint32_t items_id = writer.RegisterWindow("items", items_path, items_path);
        passed &= Check(map_id != 0 && craft_id != 0 && items_id != 0,
            "three windows register with unique IDs");
        passed &= Check(map_id != craft_id && craft_id != items_id && map_id != items_id,
            "window IDs are distinct");

        std::vector<btui::WindowDescriptor> windows = reader.ListWindows();
        passed &= Check(windows.size() == 3, "reader discovers all registered windows");
        passed &= Check(windows[0].key == "map" && windows[1].key == "craft" &&
            windows[2].key == "items", "initial z-order follows registration order");
        passed &= Check(windows[0].surface_path == map_path &&
            windows[1].surface_path == craft_path && windows[2].surface_path == items_path,
            "UTF-8 surface paths round-trip through the registry");
        passed &= Check(windows[0].native_surface_path == map_native_path,
            "native and bridge paths remain distinct");

        passed &= Check(writer.RaiseWindow(map_id), "a window can be raised");
        windows = reader.ListWindows();
        passed &= Check(windows.back().window_id == map_id,
            "raised window is returned at the top of z-order");
        writer.SetFocusedWindow(craft_id);
        passed &= Check(reader.FocusedWindowId() == craft_id,
            "single focused-window ownership round-trips");
        passed &= Check(writer.PublishToggleWindow("craft"),
            "game bridge window toggle publishes");
        btui::protocol::WindowCommand toggle{};
        passed &= Check(reader.ConsumeCommand(toggle),
            "game bridge window toggle is consumed");
        passed &= Check(toggle.type == static_cast<std::uint32_t>(
                btui::protocol::WindowCommandType::Toggle) &&
            std::string(toggle.key) == "craft",
            "game bridge window toggle retains its semantic target");
        passed &= Check(writer.PublishNativeChatHover("Sword", 30, 50, 44, 16), "native item hover publishes");
        passed &= Check(reader.ConsumeCommand(toggle) &&
            toggle.type == static_cast<std::uint32_t>(btui::protocol::WindowCommandType::NativeChatHover) &&
            std::string(toggle.url) == "Sword" && toggle.x == 30 && toggle.y == 50 &&
            toggle.width == 44 && toggle.height == 16, "native item and bounds round-trip");
        passed &= Check(writer.PublishNativeChatHover("", 0, 0, 0, 0) &&
            reader.ConsumeCommand(toggle) && toggle.url[0] == '\0', "leaving a native link clears the hover");
        passed &= Check(!writer.PublishNativeChatHover(std::string(161, 'x'), 0, 0, 0, 0), "overlong hover is rejected");
        passed &= Check(writer.PublishNativeChatHover("Sword", 1, 2, 30, 12) &&
            writer.PublishNativeChatHover("Shield", 3, 4, 30, 12) &&
            writer.PublishNativeChatHover("", 0, 0, 0, 0) &&
            reader.ConsumeCommand(toggle) && toggle.url[0] == '\0' &&
            !reader.ConsumeCommand(toggle), "queued pointer changes coalesce to the latest hide");
        using CommandType = btui::protocol::WindowCommandType;
        passed &= Check(writer.PublishNativeChatHover("Sword", 17, 0, 1, 0, CommandType::NativeChatResolved) &&
            writer.PublishNativeChatHover("Shield", 18, 0, 0, 0, CommandType::NativeChatValidate),
            "validation results and requests can coexist");
        passed &= Check(reader.ConsumeCommand(toggle) && toggle.type == static_cast<unsigned>(CommandType::NativeChatValidate) &&
            std::string(toggle.url) == "Shield" && !reader.ConsumeCommand(toggle),
            "CEF consumes requests without stealing bridge validation results");
        passed &= Check(reader.ConsumeCommand(toggle, true) && toggle.x == 17 && toggle.width == 1 &&
            std::string(toggle.url) == "Sword" && !reader.ConsumeCommand(toggle, true),
            "bridge consumes the matching validation result");
        passed &= Check(writer.PublishNativeChatHover("Sword", 21, 0, 0, 0, CommandType::NativeChatValidate) &&
            writer.PublishNativeChatHover("Shield", 22, 0, 0, 0, CommandType::NativeChatValidate) &&
            reader.ConsumeCommand(toggle) && toggle.x == 21 && reader.ConsumeCommand(toggle) && toggle.x == 22,
            "validation requests for different links are not coalesced away");
        passed &= Check(writer.PublishNativeChatHover("[Sword|0123456789abcdef01234567]", 0, 123, 0, 0, CommandType::ChatLinkInsert) &&
            writer.PublishNativeChatHover("Sword", 40, 123, 0, 0, CommandType::ChatLinkItem) &&
            reader.ConsumeCommand(toggle) && toggle.type == static_cast<unsigned>(CommandType::ChatLinkItem) &&
            !reader.ConsumeCommand(toggle) && reader.ConsumeCommand(toggle, true) &&
            toggle.type == static_cast<unsigned>(CommandType::ChatLinkInsert) && toggle.y == 123,
            "slot requests reach the host and draft insertions reach only the bridge");
        passed &= Check(writer.UnregisterWindow(craft_id), "window unregisters");
        passed &= Check(reader.ListWindows().size() == 2,
            "unregistered window disappears from discovery");
        passed &= Check(reader.FocusedWindowId() == 0,
            "unregistering the focused window releases ownership");
    }

    std::filesystem::remove(path, ignored);
    std::filesystem::remove(registry_path, ignored);
    if (!passed)
    {
        return 1;
    }
    std::cout << "BTUI shared protocol tests passed.\n";
    return 0;
}
