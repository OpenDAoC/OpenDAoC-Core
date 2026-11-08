using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerTitles;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    internal static class CharacterTitleList
    {
        public static object Build(GamePlayer player)
        {
            IPlayerTitle current = player.CurrentTitle ?? PlayerTitleMgr.ClearTitle;
            var titles = player.Titles
                .Where(t => t != PlayerTitleMgr.ClearTitle && !string.IsNullOrWhiteSpace(t.GetDescription(player)))
                .Select(t => new
                {
                    type = t.GetType().FullName,
                    description = t.GetDescription(player),
                    value = t.GetValue(player, player),
                })
                .OrderBy(t => t.description, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new
            {
                success = true,
                current = current == PlayerTitleMgr.ClearTitle ? null : current.GetType().FullName,
                forced = current.IsForced(player),
                titles,
            };
        }
    }

    // The Character window's Titles tab: the titles the player has earned and the one shown.
    [APIRoute(APIMethod.GET, "/character-titles", "Get the player's titles and the current one")]
    public class GetCharacterTitles : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            BTPlayer player = Player;
            if (player == null)
                return;

            TaskCompletionSource<object> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, done) = state;
                try { done.SetResult(CharacterTitleList.Build(player)); }
                catch { done.SetResult(new { success = false, error = "Failed to read titles" }); }
            }, (player, done));

            await c.Response.WriteAsJsonAsync(await done.Task);
            taskCompletionSource.SetResult();
        }
    }

    // Shows a title (or none, for an empty type), with the same rules as /settitle.
    [APIRoute(APIMethod.POST, "/character-title", "Set the player's shown title")]
    public class SetCharacterTitle : InGameRouteHandler
    {
        private sealed class Body
        {
            public string type { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            BTPlayer player = Player;
            if (player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            Body body = null;
            try { body = JsonConvert.DeserializeObject<Body>(await reader.ReadToEndAsync()); } catch { }

            TaskCompletionSource<object> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, type, done) = state;
                try
                {
                    IPlayerTitle current = player.CurrentTitle;
                    if (current != null && current.IsForced(player))
                    {
                        done.SetResult(new { success = false, error = "You cannot change the current title." });
                        return;
                    }

                    IPlayerTitle next = string.IsNullOrEmpty(type)
                        ? PlayerTitleMgr.ClearTitle
                        : player.Titles.FirstOrDefault(t => t.GetType().FullName == type);
                    if (next == null)
                    {
                        done.SetResult(new { success = false, error = "You do not have that title." });
                        return;
                    }

                    player.CurrentTitle = next;
                    done.SetResult(CharacterTitleList.Build(player));
                }
                catch
                {
                    done.SetResult(new { success = false, error = "Failed to set the title" });
                }
            }, (player, body?.type, done));

            await c.Response.WriteAsJsonAsync(await done.Task);
            taskCompletionSource.SetResult();
        }
    }
}
