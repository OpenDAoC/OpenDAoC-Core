using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class RealmStandingActionDto
    {
        public int? realm { get; set; }
        public int? rank { get; set; }
        public string bonus { get; set; }
        public bool? confirm { get; set; }
    }

    /// <summary>
    /// Shared plumbing for the standing write routes. Each one is a thin shim over the same
    /// <see cref="RealmStandingService"/> call the /standing command uses, so the two cannot drift.
    /// </summary>
    public abstract class RealmStandingActionRouteHandler : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        protected abstract RealmStandingResult Execute(string accountName, eRealm realm, RealmStandingActionDto dto);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || string.IsNullOrWhiteSpace(AccountName))
            {
                taskCompletionSource.SetResult();
                return;
            }

            if (!RealmStandingService.IsAllowedForPrivLevel(AccountPrivLevel))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Realm standing is currently disabled."
                });

                taskCompletionSource.SetResult();
                return;
            }

            using StreamReader reader = new(c.Request.Body);
            RealmStandingActionDto dto = JsonConvert.DeserializeObject<RealmStandingActionDto>(await reader.ReadToEndAsync()) ?? new RealmStandingActionDto();

            if (!TryResolveRealm(dto, out eRealm realm))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Log in to a character or name a realm before changing your realm standing."
                });

                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<RealmStandingResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            // Standing changes republish the bonus lookup the game loop reads, so they run on it.
            GameLoopService.Instance.Post(static state =>
            {
                var (handler, accountName, realm, dto, completionSource) = state;

                try
                {
                    completionSource.SetResult(handler.Execute(accountName, realm, dto));
                }
                catch (System.Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (this, AccountName, realm, dto, completionSource));

            RealmStandingResult result = await completionSource.Task;

            await c.Response.WriteAsJsonAsync(new
            {
                success = result.Success,
                message = result.Message,
                error = result.Success ? string.Empty : result.Message,
                standing = RealmStandingStatusBuilder.Build(AccountName, Player)
            });

            taskCompletionSource.SetResult();
        }

        private bool TryResolveRealm(RealmStandingActionDto dto, out eRealm realm)
        {
            int realmId = dto.realm ?? (Player == null ? 0 : (int)Player.Realm);
            realm = (eRealm)realmId;
            return RealmStandingState.IsPlayableRealm(realmId);
        }
    }

    [APIRoute(APIMethod.POST, "/realm/standing/advance", "Rise one realm standing rank and take that rank's bonus")]
    public class PostRealmStandingAdvance : RealmStandingActionRouteHandler
    {
        protected override RealmStandingResult Execute(string accountName, eRealm realm, RealmStandingActionDto dto)
        {
            return RealmStandingService.TryAdvance(accountName, realm, dto.bonus);
        }
    }

    [APIRoute(APIMethod.POST, "/realm/standing/choose", "Set or change the bonus for a realm standing rank already held")]
    public class PostRealmStandingChoose : RealmStandingActionRouteHandler
    {
        protected override RealmStandingResult Execute(string accountName, eRealm realm, RealmStandingActionDto dto)
        {
            if (!dto.rank.HasValue)
                return RealmStandingResult.Fail("Name the rank whose bonus you want to set.");

            return RealmStandingService.TryChooseBonus(accountName, realm, dto.rank.Value, dto.bonus);
        }
    }

    /// <summary>
    /// Buys a change of an earlier rank's bonus. Unlike its siblings this one needs the player in
    /// game, because the coin comes off the character they are on.
    /// </summary>
    [APIRoute(APIMethod.POST, "/realm/standing/change", "Buy the right to change the bonus chosen at a realm standing rank")]
    public class PostRealmStandingChange : RealmStandingActionRouteHandler
    {
        public override bool RequiresPlayerInGame => true;

        protected override RealmStandingResult Execute(string accountName, eRealm realm, RealmStandingActionDto dto)
        {
            if (!dto.rank.HasValue)
                return RealmStandingResult.Fail("Name the rank whose bonus you want to change.");

            return RealmStandingService.TryBuyChoiceChange(Player, realm, dto.rank.Value);
        }
    }

    [APIRoute(APIMethod.POST, "/realm/standing/swear", "Swear loyalty to a realm")]
    public class PostRealmStandingSwear : RealmStandingActionRouteHandler
    {
        protected override RealmStandingResult Execute(string accountName, eRealm realm, RealmStandingActionDto dto)
        {
            return RealmStandingService.TrySwear(accountName, realm);
        }
    }

    [APIRoute(APIMethod.POST, "/realm/standing/forsake", "Break the sworn oath")]
    public class PostRealmStandingForsake : RealmStandingActionRouteHandler
    {
        protected override RealmStandingResult Execute(string accountName, eRealm realm, RealmStandingActionDto dto)
        {
            if (dto.confirm != true)
                return RealmStandingResult.Fail("Send confirm to break your oath. It drops that realm to the unsworn ceiling and starts a cooldown.");

            return RealmStandingService.TryForsake(accountName);
        }
    }
}
