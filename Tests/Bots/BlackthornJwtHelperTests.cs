using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using DOL.GS.API;
using JWT.Algorithms;
using JWT.Builder;

namespace Blackthorn.Bots.Tests;

[Collection("bot-server")]
public sealed class BlackthornJwtHelperTests
{
    private sealed class KeyPair : IDisposable
    {
        private readonly RSA _private = RSA.Create(2048);
        private readonly RSA _public = RSA.Create();
        internal RS256Algorithm Algorithm { get; }
        internal KeyPair()
        {
            _public.ImportParameters(_private.ExportParameters(false));
            Algorithm = new RS256Algorithm(_public, _private);
        }
        public void Dispose() { _public.Dispose(); _private.Dispose(); }
    }

    private sealed class ApiKeyScope : IDisposable
    {
        private readonly RS256Algorithm _previous = ApiHost.algorithm;
        private readonly KeyPair _key = new();
        internal RS256Algorithm Algorithm => _key.Algorithm;
        internal ApiKeyScope() => ApiHost.algorithm = Algorithm;
        public void Dispose() { ApiHost.algorithm = _previous; _key.Dispose(); }
    }

    private static Dictionary<string, object> Payload(string account = " PlayerAccount ") => new()
    {
        ["account"] = account, ["version"] = "1.0", ["privLevel"] = 2,
        ["exp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600
    };
    private static string Sign(Dictionary<string, object> payload, RS256Algorithm algorithm) =>
        JwtBuilder.Create().WithAlgorithm(algorithm).Encode(payload);
    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static BlackthornJwtClaims Accept(string token)
    {
        Assert.True(BlackthornJwtHelper.TryDecode(token, out var claims, out string error), error);
        Assert.NotNull(claims);
        Assert.Null(error);
        return claims;
    }
    private static void Reject(string token)
    {
        Assert.False(BlackthornJwtHelper.TryDecode(token, out var claims, out string error));
        Assert.Null(claims);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void ValidClaimsKeepNormalizationAndIndependentResults()
    {
        using var scope = new ApiKeyScope();
        string token = Sign(Payload(), scope.Algorithm);
        var first = Accept(token);
        var second = Accept(token);
        Assert.Equal("playeraccount", first.AccountName);
        Assert.Equal("1.0", first.Version);
        Assert.Equal(2, first.PrivLevel);
        Assert.NotSame(first, second);
        var other = Accept(Sign(Payload(" OtherAccount "), scope.Algorithm));
        Assert.Equal("otheraccount", other.AccountName);
        Assert.Equal("playeraccount", first.AccountName);
    }

    [Fact]
    public void OptionalClaimsStillDefaultWithoutInheritingPriorValues()
    {
        using var scope = new ApiKeyScope();
        Accept(Sign(Payload(), scope.Algorithm));
        var payload = Payload();
        payload.Remove("version");
        payload.Remove("privLevel");
        var claims = Accept(Sign(payload, scope.Algorithm));
        Assert.Equal(string.Empty, claims.Version);
        Assert.Null(claims.PrivLevel);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("not-a-token")]
    [InlineData("a.b.c")]
    [InlineData("..")]
    public void MalformedTokensDoNotReusePreviouslyAcceptedClaims(string invalid)
    {
        using var scope = new ApiKeyScope();
        string good = Sign(Payload(), scope.Algorithm);
        Accept(good);
        Reject(invalid);
        Assert.Equal("playeraccount", Accept(good).AccountName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingOrBlankAccountRemainsInvalidAfterValidToken(string account)
    {
        using var scope = new ApiKeyScope();
        Accept(Sign(Payload(), scope.Algorithm));
        Reject(Sign(Payload(account), scope.Algorithm));
        var missing = Payload();
        missing.Remove("account");
        Reject(Sign(missing, scope.Algorithm));
    }

    [Theory]
    [InlineData("exp", -3600)]
    [InlineData("nbf", 3600)]
    public void TemporalConstraintsAreStillValidatedAfterWarmup(string field, int offset)
    {
        using var scope = new ApiKeyScope();
        Accept(Sign(Payload(), scope.Algorithm));
        var payload = Payload();
        payload[field] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + offset;
        Reject(Sign(payload, scope.Algorithm));
    }

    [Fact]
    public void IssuedAtClaimKeepsExistingLibraryValidationPolicy()
    {
        using var scope = new ApiKeyScope();
        Accept(Sign(Payload(), scope.Algorithm));
        var payload = Payload();
        payload["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600;
        Accept(Sign(payload, scope.Algorithm));
    }

    [Fact]
    public void SignatureIsCheckedAgainAfterSuccessfulDecode()
    {
        using var scope = new ApiKeyScope();
        string good = Sign(Payload(), scope.Algorithm);
        Accept(good);
        string[] parts = good.Split('.');
        parts[1] = Base64(JsonSerializer.Serialize(Payload("DifferentAccount")));
        Reject(string.Join('.', parts));
        using var wrongKey = new KeyPair();
        Reject(Sign(Payload(), wrongKey.Algorithm));
        Assert.Equal("playeraccount", Accept(good).AccountName);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("HS256")]
    [InlineData("RS512")]
    public void WarmDecoderStillRejectsTamperedAlgorithmHeaders(string algorithm)
    {
        using var scope = new ApiKeyScope();
        string good = Sign(Payload(), scope.Algorithm);
        Accept(good);
        string[] parts = good.Split('.');
        parts[0] = Base64(JsonSerializer.Serialize(new { alg = algorithm, typ = "JWT" }));
        Reject(string.Join('.', parts));
        Accept(good);
    }

    [Fact]
    public void CurrentKeyIsUsedWhenAlgorithmObjectChanges()
    {
        using var scope = new ApiKeyScope();
        using var replacement = new KeyPair();
        string original = Sign(Payload(), scope.Algorithm);
        string changed = Sign(Payload("replacement"), replacement.Algorithm);
        Accept(original);
        ApiHost.algorithm = replacement.Algorithm;
        Reject(original);
        Assert.Equal("replacement", Accept(changed).AccountName);
        ApiHost.algorithm = scope.Algorithm;
        Reject(changed);
        Accept(original);
    }

    [Fact]
    public void RepeatedTokenIsNotDecodedAgainButStillGetsFreshClaims()
    {
        using var scope = new ApiKeyScope();
        string token = Sign(Payload(), scope.Algorithm);
        var first = Accept(token);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            Accept(token);
        // A full RS256 verify and decode is several KB; a remembered token is only its claims object.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - allocated, 0, 100 * 256);
        var again = Accept(token);
        Assert.NotSame(first, again);
        Assert.Equal(first.AccountName, again.AccountName);
        Assert.Equal(first.Version, again.Version);
        Assert.Equal(first.PrivLevel, again.PrivLevel);
    }

    [Fact]
    public void RemovingKeyDoesNotFallBackToCachedKey()
    {
        using var scope = new ApiKeyScope();
        string good = Sign(Payload(), scope.Algorithm);
        Accept(good);
        ApiHost.algorithm = null;
        Reject(good);
        ApiHost.algorithm = scope.Algorithm;
        Accept(good);
    }

    [Fact]
    public void PreviouslyAcceptedTokenExpiresOnSameWorkerThread()
    {
        using var scope = new ApiKeyScope();
        var payload = Payload();
        long expires = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 2;
        payload["exp"] = expires;
        string token = Sign(payload, scope.Algorithm);
        Accept(token);
        int worker = Environment.CurrentManagedThreadId;
        while (DateTimeOffset.UtcNow.ToUnixTimeSeconds() <= expires) Thread.Sleep(20);
        Assert.Equal(worker, Environment.CurrentManagedThreadId);
        Reject(token);
    }

    [Fact]
    public void ConcurrentWorkersKeepClaimsAndFailureRecoveryIndependent()
    {
        using var scope = new ApiKeyScope();
        string first = Sign(Payload("first"), scope.Algorithm);
        string second = Sign(Payload("second"), scope.Algorithm);
        var failures = new ConcurrentQueue<Exception>();
        var workers = new Thread[8];
        using var start = new ManualResetEventSlim();
        for (int i = 0; i < workers.Length; i++)
        {
            int worker = i;
            workers[i] = new Thread(() =>
            {
                try
                {
                    start.Wait();
                    for (int j = 0; j < 40; j++)
                    {
                        bool useFirst = (worker + j) % 2 == 0;
                        Assert.Equal(useFirst ? "first" : "second", Accept(useFirst ? first : second).AccountName);
                        Reject("not-a-token");
                    }
                }
                catch (Exception ex) { failures.Enqueue(ex); }
            }) { IsBackground = true };
            workers[i].Start();
        }
        start.Set();
        foreach (Thread worker in workers) Assert.True(worker.Join(TimeSpan.FromSeconds(20)));
        Assert.Empty(failures);
    }
}
