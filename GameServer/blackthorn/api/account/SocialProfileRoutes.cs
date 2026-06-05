using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.GET, "/account/social-profile", "Get account social profile")]
	public class GetSocialProfile : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, taskCompletionSource) = state;
				await context.Response.WriteAsJsonAsync(new
				{
					success = true,
					socialProfile = AccountSocialProfileService.GetProfile(accountName),
					socialRecommendations = AccountSocialProfileService.GetRecommendations(accountName)
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	[APIRoute(APIMethod.POST, "/account/social-profile", "Update account social profile")]
	public class SetSocialProfile : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			SocialProfileDto dto = JsonConvert.DeserializeObject<SocialProfileDto>(body);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				bool success = AccountSocialProfileService.TrySaveProfile(accountName, dto, out string error);
				await context.Response.WriteAsJsonAsync(new
				{
					success,
					error = success ? string.Empty : error,
					accountHome = success ? AccountFriendService.GetAccountHome(accountName) : null
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	[APIRoute(APIMethod.GET, "/account/social-recommendations", "Get account social recommendations")]
	public class GetSocialRecommendations : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, taskCompletionSource) = state;
				await context.Response.WriteAsJsonAsync(new
				{
					success = true,
					socialRecommendations = AccountSocialProfileService.GetRecommendations(accountName)
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	[APIRoute(APIMethod.POST, "/account/social-recommendations/dismiss", "Dismiss account social recommendation")]
	public class DismissSocialRecommendation : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			DismissSocialRecommendationDto dto = JsonConvert.DeserializeObject<DismissSocialRecommendationDto>(body);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				string error = string.Empty;
				bool success = dto != null && AccountSocialProfileService.TryDismissRecommendation(accountName, dto.accountName, out error);
				await context.Response.WriteAsJsonAsync(new
				{
					success,
					error = success ? string.Empty : error,
					accountHome = success ? AccountFriendService.GetAccountHome(accountName) : null
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	public class DismissSocialRecommendationDto
	{
		public string accountName { get; set; }
	}
}
