using System;
using System.IO;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Quests;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/chat/links/create", "Create a shareable item, wiki, location or quest link")]
    public sealed class CreateChatLink : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
        {
            try
            {
                await base.HandleRequest(c, completion);
                if (Player == null || c.Response.HasStarted) return;
                if (c.Request.ContentLength > 4096) { c.Response.StatusCode = 413; return; }
                using var reader = new StreamReader(c.Request.Body);
                char[] buffer = new char[4097];
                int length = 0, read;
                while (length < buffer.Length && (read = await reader.ReadAsync(buffer, length, buffer.Length - length)) > 0) length += read;
                if (length > 4096) { c.Response.StatusCode = 413; return; }
                var request = JObject.Parse(new string(buffer, 0, length));
                string kind = (string)request["kind"];
                var pending = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously);
                GameLoopService.Instance.Post(_ =>
                {
                    try { pending.SetResult(Capture(Player, request, kind)); }
                    catch (Exception e) { pending.SetException(e); }
                }, 0);
                var payload = await pending.Task;
                if (payload == null)
                {
                    c.Response.StatusCode = 400;
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "This link is unavailable. Select the item or destination again." });
                    return;
                }
                var link = ChatLinkService.Create(payload);
                c.Response.ContentType = "application/json";
                await c.Response.WriteAsync(new JObject { ["success"] = true, ["link"] = link }.ToString(Formatting.None));
            }
            catch (JsonException) { c.Response.StatusCode = 400; }
            finally { completion.TrySetResult(); }
        }

        private static JObject Capture(BTPlayer player, JObject request, string kind)
        {
            if (player.Client == null || player.ObjectState != GameObject.eObjectState.Active) return null;
            var result = new JObject { ["kind"] = kind };
            switch (kind)
            {
                case "item":
                    int slot = (int?)request["slot"] ?? -1;
                    if (slot < (int)eInventorySlot.MinEquipable || slot > (int)eInventorySlot.LastBackpack) return null;
                    var item = player.Inventory.GetItem((eInventorySlot)slot);
                    if (item == null || !string.Equals(item.Name, (string)request["expectedName"], StringComparison.Ordinal)) return null;
                    result["label"] = item.Name;
                    // Serialize on the owning game loop, then retain only values,
                    // never a mutable inventory/template object or account fields.
                    result["item"] = JObject.Parse(JsonConvert.SerializeObject(new AppInventoryItem(item)));
                    break;
                case "wiki":
                    string pageId = (string)request["pageId"];
                    var page = WikiService.GetPage(pageId ?? "", player.Client.Account.Name);
                    if (page == null) return null;
                    result["label"] = page.Title;
                    result["pageId"] = page.Id;
                    break;
                case "location":
                    int zoneId = (int?)request["zoneId"] ?? -1;
                    if (zoneId < 0 || zoneId > ushort.MaxValue) return null;
                    var zone = WorldMgr.GetZone((ushort)zoneId);
                    double x = (double?)request["x"] ?? double.NaN, y = (double?)request["y"] ?? double.NaN;
                    double z = (double?)request["z"] ?? 0;
                    if (zone == null || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z) ||
                        x < 0 || y < 0 || x > 65535 || y > 65535 || z < -65535 || z > 65535) return null;
                    result["label"] = zone.Description + " " + (int)x + ", " + (int)y;
                    result["location"] = new JObject { ["zoneId"] = zoneId, ["zoneName"] = zone.Description,
                        ["regionId"] = zone.ZoneRegion.ID, ["x"] = (int)x, ["y"] = (int)y, ["z"] = (int)z };
                    break;
                case "quest":
                    int questId = (int?)request["questId"] ?? -1;
                    string questName = GetQuests.GetChatLinkQuestName(player, questId);
                    if (questName == null) return null;
                    result["label"] = questName;
                    result["questId"] = questId;
                    return result;
                default: return null;
            }
            return result;
        }
    }

    [APIRoute(APIMethod.GET, "/chat/links", "Resolve an immutable chat link")]
    public sealed class ResolveChatLink : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
        {
            try
            {
                await base.HandleRequest(c, completion);
                if (Player == null || c.Response.HasStarted) return;
                var link = ChatLinkService.Resolve(c.Request.Query["id"].ToString());
                if (link == null) { c.Response.StatusCode = 404; return; }
                c.Response.ContentType = "application/json";
                await c.Response.WriteAsync(new JObject { ["success"] = true, ["link"] = link,
                    ["playerLevel"] = Player.Level }.ToString(Formatting.None));
            }
            finally { completion.TrySetResult(); }
        }
    }
    // Target of the fixed "patchnotes" chat link sent on login: opens the
    // caller's own Patch Notes window, nothing else.
    [APIRoute(APIMethod.POST, "/patchnotes/open", "Open the Patch Notes window")]
    public sealed class OpenPatchNotes : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
        {
            try
            {
                await base.HandleRequest(c, completion);
                if (Player == null || c.Response.HasStarted) return;
                var player = Player;
                GameLoopService.Instance.Post(_ =>
                {
                    if (player.Client != null && player.ObjectState == GameObject.eObjectState.Active)
                        DOL.GS.Commands.ServerNewsCommandHandler.SendPatchNotesWindow(player, notifyOnMissingLauncher: false);
                }, 0);
                c.Response.ContentType = "application/json";
                await c.Response.WriteAsync("{\"success\":true}");
            }
            finally { completion.TrySetResult(); }
        }
    }
}
