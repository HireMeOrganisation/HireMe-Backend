// ReSharper disable RedundantNameQualifier

using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Objects;
using HireMe.Services.Crypto;

namespace HireMe.Services.TokenManager;

/// <summary>
/// Provides token issuance and validation services for authenticated users.
/// </summary>
/// <remarks>
/// Tokens are signed cryptographically and validated against expiration, authority,
/// and signature integrity. A per-user token validation identifier is included in
/// the signable payload to support token invalidation/rotation flows.
/// </remarks>
[Service]
[Autowire]
public partial class TokenManagerService
{
    private const string FallbackAuthority = "Hire Me API";
    private const int FallbackValidityInSeconds = 60 * 5;

    private readonly IConfiguration _configuration;
    private readonly ICryptoService _cryptoService;

    public TokenManagerService(IConfiguration configuration, ICryptoService cryptoService)
    {
        _configuration = configuration;
        _cryptoService = cryptoService;
    }

    /// <summary>
    /// Generates a signed token for a user.
    /// </summary>
    /// <param name="userId">Identifier of the user the token is issued for.</param>
    /// <param name="userTokenValidationId">
    /// Per-user validation identifier included in the signable payload; changing this value invalidates prior tokens.
    /// </param>
    /// <param name="validityDuration">
    /// Optional token lifetime. If <see langword="null"/>, lifetime is read from <c>DefaultTokenValidityInSeconds</c>
    /// configuration, with fallback to <see cref="FallbackValidityInSeconds"/>.
    /// </param>
    /// <returns>A newly generated and signed <see cref="Token"/>.</returns>
    public async ValueTask<Token> GenerateToken(Guid userId, Guid userTokenValidationId, TimeSpan? validityDuration = null)
    {
        if (validityDuration is null)
        {
            var defaultValidityInSeconds = _configuration.GetValue<int>("DefaultTokenValidityInSeconds");
            validityDuration = TimeSpan.FromSeconds(defaultValidityInSeconds < 1
                ? FallbackValidityInSeconds
                : defaultValidityInSeconds);
        }

        var authority = _configuration.GetValue<string>("Authority") ?? FallbackAuthority;

        var token = new Token
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ValidUntil = DateTime.UtcNow.Add(validityDuration.Value),
            Authority = authority
        };
        var tokenJson = token.ToSignableJson(userTokenValidationId.ToString());

        var signature = await _cryptoService.Sign(tokenJson);
        token.Signature = signature;

        return token;
    }

    /// <summary>
    /// Validates a token's presence, expiration, authority, and cryptographic signature.
    /// </summary>
    /// <param name="token">Token to validate.</param>
    /// <param name="userTokenValidationId">
    /// Current per-user validation identifier used to reconstruct the expected signable payload.
    /// </param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    /// <item><description><c>Success</c>: <see langword="true"/> when token validation passes.</description></item>
    /// <item><description><c>ErrorMessage</c>: failure reason when validation fails; empty string on success.</description></item>
    /// </list>
    /// </returns>
    public async ValueTask<(bool Success, string ErrorMessage)> ValidateToken(Token? token, Guid userTokenValidationId)
    {
        if (token is null)
            return (false, "Token is null");

        if (DateTime.UtcNow > token.ValidUntil)
            return (false, "Token expired");

        var authority = _configuration.GetValue<string>("Authority") ?? FallbackAuthority;

        if (!string.Equals(token.Authority, authority, StringComparison.Ordinal))
            return (false, "Invalid authority");

        var tokenJson = token.ToSignableJson(userTokenValidationId.ToString());
        var isSignatureValid = await _cryptoService.Verify(tokenJson, token.Signature);

        return isSignatureValid
            ? (true, string.Empty)
            : (false, "Invalid signature");
    }

    /// <summary>
    /// Determines whether a token is valid for an extended period based on the configured threshold.
    /// </summary>
    /// <param name="token">The token to evaluate.</param>
    /// <returns>
    /// <see langword="true"/> if the token's remaining validity exceeds the configured extended period threshold; otherwise, <see langword="false"/>.
    /// </returns>
    public async ValueTask<bool> IsTokenValidForMoreThanDefaultValidity(Token token)
    {
        var defaultValidityInSeconds = _configuration.GetValue<int>("DefaultTokenValidityInSeconds");
        var defaultValidity = TimeSpan.FromSeconds(defaultValidityInSeconds < 1
            ? FallbackValidityInSeconds
            : defaultValidityInSeconds);

        var tokenValidity = token.ValidUntil - DateTime.UtcNow;

        return tokenValidity > defaultValidity;
    }
}