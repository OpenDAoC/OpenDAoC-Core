using JWT.Builder;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace DOL.GS.API
{
    public sealed class BlackthornJwtClaims
    {
        public BlackthornJwtClaims(string accountName, string version, int? privLevel)
        {
            AccountName = accountName;
            Version = version;
            PrivLevel = privLevel;
        }

        public string AccountName { get; }

        public string Version { get; }

        public int? PrivLevel { get; }
    }

    public static class BlackthornJwtHelper
    {
#if NET
        [ThreadStatic]
        private static JwtBuilder _decoder;
        [ThreadStatic]
        private static JWT.Algorithms.RS256Algorithm _decoderAlgorithm;
#endif

        private static JwtBuilder GetDecoder()
        {
#if NET
            // Reuse setup on this worker. Decode verifies the signature and current time; TryDecode
            // keeps only exact tokens it verified, bounded by their expiry and the current key.
            var algorithm = ApiHost.algorithm;
            if (_decoder == null || !ReferenceEquals(_decoderAlgorithm, algorithm))
            {
                _decoder = JwtBuilder.Create().WithAlgorithm(algorithm).MustVerifySignature();
                _decoderAlgorithm = algorithm;
            }
            return _decoder;
#else
            return JwtBuilder.Create().WithAlgorithm(ApiHost.algorithm).MustVerifySignature();
#endif
        }

        public static bool TryDecode(string token, out BlackthornJwtClaims claims, out string error)
        {
            claims = null;
            error = null;

            if (string.IsNullOrWhiteSpace(token))
            {
                error = "Token was not provided.";
                return false;
            }

            // The same tokens come back thousands of times a second (every autobot API call), and a
            // full RS256 verify and decode was ~7 KB of garbage each: the largest API allocation left
            // in a production gc-verbose trace. A token verified under the current key is trusted again,
            // byte for byte, until its own expiry (at most a minute); a new key forgets them all.
            object currentAlgorithm = ApiHost.algorithm;
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (currentAlgorithm != null && VerifiedTokens.TryGetValue(token, out VerifiedToken verified)
                && ReferenceEquals(verified.Algorithm, currentAlgorithm) && nowMs < verified.ValidUntilMs)
            {
                claims = new BlackthornJwtClaims(verified.AccountName, verified.Version, verified.PrivLevel);
                return true;
            }

            try
            {
                IDictionary<string, object> decodedClaims = GetDecoder()
                    .Decode<IDictionary<string, object>>(token);

                if (!TryGetStringClaim(decodedClaims, "account", out string accountName) || string.IsNullOrWhiteSpace(accountName))
                {
                    error = "Token is missing the account claim.";
                    return false;
                }

                string version = TryGetStringClaim(decodedClaims, "version", out string versionClaim)
                    ? versionClaim
                    : string.Empty;
                int? privLevel = TryGetIntClaim(decodedClaims, "privLevel", out int privLevelClaim)
                    ? privLevelClaim
                    : null;

                claims = new BlackthornJwtClaims(accountName.Trim().ToLowerInvariant(), version, privLevel);

                long validUntilMs = nowMs + VerifiedTokenMilliseconds;
                if (TryGetIntClaim(decodedClaims, "exp", out int expires))
                    validUntilMs = Math.Min(validUntilMs, expires * 1000L);
                if (currentAlgorithm != null && ReferenceEquals(currentAlgorithm, ApiHost.algorithm) && validUntilMs > nowMs)
                {
                    if (VerifiedTokens.Count >= MaxVerifiedTokens)
                        VerifiedTokens.Clear();
                    VerifiedTokens[token] = new VerifiedToken(currentAlgorithm, claims.AccountName, version, privLevel, validUntilMs);
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private const int VerifiedTokenMilliseconds = 60_000;
        private const int MaxVerifiedTokens = 100_000;
        private sealed record VerifiedToken(object Algorithm, string AccountName, string Version, int? PrivLevel, long ValidUntilMs);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, VerifiedToken> VerifiedTokens = new(StringComparer.Ordinal);

        private static bool TryGetStringClaim(IDictionary<string, object> claims, string claimName, out string value)
        {
            value = string.Empty;
            if (claims == null || !claims.TryGetValue(claimName, out object rawValue) || rawValue == null)
            {
                return false;
            }

            value = rawValue.ToString();
            return true;
        }

        private static bool TryGetIntClaim(IDictionary<string, object> claims, string claimName, out int value)
        {
            value = 0;
            if (claims == null || !claims.TryGetValue(claimName, out object rawValue) || rawValue == null)
            {
                return false;
            }

            switch (rawValue)
            {
                case int intValue:
                    value = intValue;
                    return true;
                case long longValue when longValue >= int.MinValue && longValue <= int.MaxValue:
                    value = (int)longValue;
                    return true;
                case double doubleValue when doubleValue >= int.MinValue && doubleValue <= int.MaxValue:
                    value = (int)doubleValue;
                    return true;
                default:
                    return int.TryParse(rawValue.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            }
        }
    }
}
