using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Data.Dtos;
using HireMe.Objects;
using HireMe.Services.TokenManager;
using HireMe.Services.UserManager;

namespace HireMe.Services.RequestData;

/// <summary>
/// Exposes request-scoped authentication and authorization data derived from the current HTTP context.
/// </summary>
/// <remarks>
/// This service reads the bearer token from the incoming request and resolves the associated user,
/// authentication state, token validity, and operator status.
/// </remarks>
[Service]
[Autowire]
public partial class RequestDataService
{
    public const string HangfireAuthCookieName = "hireme_hangfire_token";

    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IUserManagerService _userManagerService;
    private readonly ITokenManagerService _tokenManagerService;

    /// <summary>
    /// Gets the token parsed from the current request's Authorization header, if present.
    /// </summary>
    public Token? RequestedToken => GetToken();

    /// <summary>
    /// Gets the requested token only when it is valid; otherwise <see langword="null"/>.
    /// </summary>
    public Token? ValidatedToken => IsTokenValid ? RequestedToken : null;

    /// <summary>
    /// Gets the user represented by the requested token, regardless of whether the token is valid.
    /// </summary>
    public UserDto? RequestedUser => GetUser();

    /// <summary>
    /// Gets the authenticated user when authentication succeeds; otherwise <see langword="null"/>.
    /// </summary>
    public UserDto? ValidatedUser => IsAuthenticated ? RequestedUser : null;

    /// <summary>
    /// Gets a value indicating whether the requested token is present and successfully validated.
    /// </summary>
    public bool IsTokenValid => CheckTokenValidity();

    /// <summary>
    /// Gets a value indicating whether the current request is authenticated.
    /// </summary>
    public bool IsAuthenticated => ValidatedToken is not null;

    /// <summary>
    /// Gets a value indicating whether the authenticated user has operator privileges.
    /// </summary>
    public bool IsOp => ValidatedUser?.IsOp ?? false;

    /// <summary>
    /// Gets a value indicating whether the authenticated user's token is valid for more than the default validity period.
    /// </summary>
    public bool IsTokenValidForMoreThanDefaultValidity => CheckTokenValidityForMoreThanDefaultValidity();

    public RequestDataService(IHttpContextAccessor httpContextAccessor,
        IUserManagerService userManagerService,
        ITokenManagerService tokenManagerService)
    {
        _httpContextAccessor = httpContextAccessor;
        _userManagerService = userManagerService;
        _tokenManagerService = tokenManagerService;
    }

    /// <summary>
    /// Extracts and decodes the bearer token from the Authorization header.
    /// </summary>
    /// <returns>The decoded <see cref="Token"/> if parsing succeeds; otherwise <see langword="null"/>.</returns>
    private Token? GetToken()
    {
        var context = _httpContextAccessor.HttpContext;
        if (context is null)
            return null;

        var tokenString = context.Request.Headers.Authorization.FirstOrDefault()?
            .Split(" ") //get rid of the Bearer prefix
            .LastOrDefault();

        if (string.IsNullOrWhiteSpace(tokenString) &&
            context.Request.Path.StartsWithSegments("/hangfire", StringComparison.OrdinalIgnoreCase))
        {
            context.Request.Cookies.TryGetValue(HangfireAuthCookieName, out tokenString);
        }

        return Token.FromBase64(tokenString);
    }

    /// <summary>
    /// Resolves the user associated with the requested token.
    /// </summary>
    /// <returns>The matching <see cref="UserDto"/> if a token is present and user exists; otherwise <see langword="null"/>.</returns>
    private UserDto? GetUser()
    {
        return RequestedToken is null
            ? null
            : _userManagerService.GetUserByToken(RequestedToken).GetAwaiter().GetResult()?.ToDto();
    }

    /// <summary>
    /// Validates the requested token against the user/token authentication workflow.
    /// </summary>
    /// <returns><see langword="true"/> when the token is present and authentic; otherwise <see langword="false"/>.</returns>
    private bool CheckTokenValidity()
    {
        return RequestedToken is not null &&
               _userManagerService.AuthenticateUserToken(RequestedToken).GetAwaiter().GetResult() is not null;
    }

    /// <summary>
    /// Determines whether the requested token is valid for more than the default validity period.
    /// </summary>
    /// <returns><see langword="true"/> if the token's remaining validity exceeds the configured extended period threshold; otherwise, <see langword="false"/>.</returns>
    private bool CheckTokenValidityForMoreThanDefaultValidity()
    {
        return ValidatedToken is not null &&
               _tokenManagerService.IsTokenValidForMoreThanDefaultValidity(ValidatedToken).GetAwaiter().GetResult();
    }
}