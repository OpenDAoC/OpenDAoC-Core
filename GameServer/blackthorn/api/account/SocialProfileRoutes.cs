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

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, completionSource) = state;

				try
				{
					completionSource.SetResult(new AccountApiResult
					{
						Success = true,
						SocialProfile = AccountSocialProfileService.GetProfile(accountName),
						SocialRecommendations = AccountSocialProfileService.GetRecommendations(accountName)
					});
				}
				catch (System.Exception e)
				{
					completionSource.SetException(e);
				}
			}, (AccountName, completionSource));

			AccountApiResult response = await completionSource.Task;
			await c.Response.WriteAsJsonAsync(new
			{
				success = response.Success,
				socialProfile = response.SocialProfile,
				socialRecommendations = response.SocialRecommendations
			});

			taskCompletionSource.SetResult();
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

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, dto, completionSource) = state;

				try
				{
					bool success = AccountSocialProfileService.TrySaveProfile(accountName, dto, out string error);
					completionSource.SetResult(new AccountApiResult
					{
						Success = success,
						Error = success ? string.Empty : error
					});
				}
				catch (System.Exception e)
				{
					completionSource.SetException(e);
				}
			}, (AccountName, dto, completionSource));

			AccountApiResult response = await completionSource.Task;
			response.AccountHome = response.Success ? AccountFriendService.GetAccountHome(AccountName) : null;
			await c.Response.WriteAsJsonAsync(new
			{
				success = response.Success,
				error = response.Error,
				accountHome = response.AccountHome
			});

			taskCompletionSource.SetResult();
		}
	}

	[APIRoute(APIMethod.GET, "/account/social-recommendations", "Get account social recommendations")]
	public class GetSocialRecommendations : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, completionSource) = state;

				try
				{
					completionSource.SetResult(new AccountApiResult
					{
						Success = true,
						SocialRecommendations = AccountSocialProfileService.GetRecommendations(accountName)
					});
				}
				catch (System.Exception e)
				{
					completionSource.SetException(e);
				}
			}, (AccountName, completionSource));

			AccountApiResult response = await completionSource.Task;
			await c.Response.WriteAsJsonAsync(new
			{
				success = response.Success,
				socialRecommendations = response.SocialRecommendations
			});

			taskCompletionSource.SetResult();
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

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, dto, completionSource) = state;

				try
				{
					string error = string.Empty;
					bool success = dto != null && AccountSocialProfileService.TryDismissRecommendation(accountName, dto.accountName, out error);
					completionSource.SetResult(new AccountApiResult
					{
						Success = success,
						Error = success ? string.Empty : error
					});
				}
				catch (System.Exception e)
				{
					completionSource.SetException(e);
				}
			}, (AccountName, dto, completionSource));

			AccountApiResult response = await completionSource.Task;
			response.AccountHome = response.Success ? AccountFriendService.GetAccountHome(AccountName) : null;
			await c.Response.WriteAsJsonAsync(new
			{
				success = response.Success,
				error = response.Error,
				accountHome = response.AccountHome
			});

			taskCompletionSource.SetResult();
		}
	}

	public class DismissSocialRecommendationDto
	{
		public string accountName { get; set; }
	}
}
