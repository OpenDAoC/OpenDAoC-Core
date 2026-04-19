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
        public static bool TryDecode(string token, out BlackthornJwtClaims claims, out string error)
        {
            claims = null;
            error = null;

            if (string.IsNullOrWhiteSpace(token))
            {
                error = "Token was not provided.";
                return false;
            }

            try
            {
                IDictionary<string, object> decodedClaims = JwtBuilder.Create()
                    .WithAlgorithm(ApiHost.algorithm)
                    .MustVerifySignature()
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
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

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