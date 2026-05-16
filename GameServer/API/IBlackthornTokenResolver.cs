using DOL.GS;

namespace DOL.GS.API
{
    public interface IBlackthornTokenResolver
    {
        string GetAccountToken(string accountName);
        BTPlayer GetPlayerFromToken(string token);
        bool TryGetCurrentTokenClaims(string token, out BlackthornJwtClaims claims);
    }
}
