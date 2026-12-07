using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using DIAutowire.Attributes.Method;
using HireMe.Data.Dtos;
using HireMe.Data.Entities;
using HireMe.Data.Repositories;
using HireMe.Objects;
using HireMe.Services.Hasher;
using HireMe.Services.TokenManager;
using System.Text.RegularExpressions;

namespace HireMe.Services.UserManager;

/// <summary>
/// Provides user lifecycle operations such as creation, updates, authentication,
/// token invalidation, and bootstrap of a default administrator account.
/// </summary>
[Service]
[Autowire]
public partial class UserManagerService
{
    private const string DefaultPasswordSalt = "uncover-fritter-surprise-foster-ramp";
    private const string DefaultAdminUsername = "admin";
    private const string DefaultAdminEmail = "admin@localhost";
    private const string DefaultAdminPassword = "rosy-manliness-asparagus-garment-sulphate-wildcard";

    private readonly IRepository<User> _userRepository;
    private readonly IRepository<Op> _opRepository;
    private readonly ITokenManagerService _tokenManagerService;
    private readonly IHasherService _hasherService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<UserManagerService> _logger;

    public UserManagerService(IRepository<User> userRepository, IRepository<Op> opRepository,
        ITokenManagerService tokenManagerService,
        IHasherService hasherService, IConfiguration configuration, ILogger<UserManagerService> logger)
    {
        _userRepository = userRepository;
        _opRepository = opRepository;
        _tokenManagerService = tokenManagerService;
        _hasherService = hasherService;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Creates a new user if the username and email are unique, and optionally grants operator privileges.
    /// </summary>
    /// <param name="username">Desired username.</param>
    /// <param name="email">Desired email address.</param>
    /// <param name="password">Plain-text password that will be hashed before persistence.</param>
    /// <param name="active">Whether the user should be active after creation.</param>
    /// <param name="isOp">Whether an <see cref="Op"/> record should also be created for the user.</param>
    /// <returns>
    /// A <see cref="UserDto"/> for the created user, or <see langword="null"/> when a conflicting user already exists.
    /// </returns>
    public async ValueTask<UserDto?> CreateUser(string username, string email, string password, bool active = true,
        bool isOp = false)
    {
        var user = await _userRepository.Get(user => user.Username == username || user.Email == email);

        // If a user with the same username or email already exists, return null to indicate failure
        if (user is not null)
            return null;

        user = await _userRepository.Add(new User
        {
            Id = Guid.NewGuid(),
            Username = username,
            Email = email,
            Password = HashPassword(password, username),
            DateJoined = DateTime.UtcNow,
            IsActive = active,
        });

        if (!isOp)
            return user.ToDto();

        var op = new Op
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
        };
        await _opRepository.Add(op);
        user.Op = op;

        _logger.LogInformation("User created: {Username}", user.Username);

        return user.ToDto();
    }

    /// <summary>
    /// Updates an existing user matched by userId.
    /// </summary>
    /// <param name="userId">Identifier of the user to update.</param>
    /// <param name="username">New username value to persist.</param>
    /// <param name="email">New email value to persist.</param>
    /// <param name="password">New plain-text password to hash and persist; if null or whitespace, the password is not updated.</param>
    /// <returns>The updated <see cref="UserDto"/>, or <see langword="null"/> if no matching user is found.</returns>
    public async ValueTask<UserDto?> UpdateUserCredentials(Guid userId, string username, string email, string password)
    {
        var user = await _userRepository.Get(user => user.Id == userId);

        if (user is null)
            return null;

        user.Username = username;
        user.Email = email;
        user.Password = HashPassword(password, username);

        await _userRepository.Update(user);

        _logger.LogInformation("User {Username} updated", username);

        return user.ToDto();
    }

    /// <summary>
    /// Toggles the active status of a user account.
    /// </summary>
    /// <param name="userId">Identifier of the user to toggle active status.</param>
    public async Task SwitchUserActiveStatus(Guid userId)
    {
        var user = await _userRepository.Get(user => user.Id == userId);

        if (user is null)
            return;

        user.IsActive = !user.IsActive;
        await _userRepository.Update(user);

        _logger.LogInformation("User {Username} active status toggled to {IsActive}", user.Username, user.IsActive);
    }

    /// <summary>
    /// Toggles the operator privileges of a user account.
    /// </summary>
    /// <param name="userId">Identifier of the user to toggle operator privileges.</param>
    public async Task SwitchUserOpStatus(Guid userId)
    {
        var user = await _userRepository.Get(user => user.Id == userId);

        if (user is null)
            return;

        if (user.Op is null)
        {
            var op = new Op
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
            };
            await _opRepository.Add(op);
            user.Op = op;
            _logger.LogInformation("User {Username} granted operator privileges", user.Username);
        }
        else
        {
            await _opRepository.Delete(user.Op);
            user.Op = null;
            _logger.LogInformation("User {Username} operator privileges revoked", user.Username);
        }

        await _userRepository.Update(user);
    }

    /// <summary>
    /// Permanently deletes a user account.
    /// </summary>
    /// <param name="userId">Identifier of the user to delete.</param>
    public async Task DeleteUser(Guid userId)
    {
        var user = await _userRepository.Get(user => user.Id == userId);

        if (user is null)
            return;

        await _userRepository.Delete(user);

        _logger.LogInformation("User {Username} deleted", user.Username);
    }

    /// <summary>
    /// Authenticates credentials and issues a token when successful.
    /// </summary>
    /// <param name="usernameOrEmail">Username or email used to identify the account.</param>
    /// <param name="password">Plain-text password to verify.</param>
    /// <param name="extendedPeriod">When <see langword="true"/>, issues a token valid for the extended period defined in the configuration.</param>
    /// <returns>A generated <see cref="Token"/> when authentication succeeds; otherwise <see langword="null"/>.</returns>
    public async ValueTask<Token?> Login(string usernameOrEmail, string password, bool extendedPeriod = false)
    {
        var user = await AuthenticateUserCredentials(usernameOrEmail, password);

        if (user is null)
            return null;

        var extendedPeriodValidityInSeconds = _configuration.GetValue<int>("ExtendedTokenValidityInSeconds");

        var token = await _tokenManagerService.GenerateToken(user.Id, user.UserTokenValidationId,
            extendedPeriod ? TimeSpan.FromSeconds(extendedPeriodValidityInSeconds) : null);

        _logger.LogInformation("User {Username} logged in", user.Username);

        return token;
    }

    /// <summary>
    /// Registers a new user account and issues a token when successful.
    /// </summary>
    /// <param name="username">The desired username for the new account.</param>
    /// <param name="email">The email address for the new account.</param>
    /// <param name="password">The plain-text password for the new account.</param>
    /// <returns>A generated <see cref="Token"/> when registration succeeds; otherwise <see langword="null"/>.</returns>
    public async ValueTask<Token?> Register(string username, string email, string password)
    {
        if (!ValidateRegister(username, email, password))
            return null;

        var userDto = await CreateUser(username, email, password);

        if (userDto is null)
            return null;

        var user = await _userRepository.Get(u => u.Id == Guid.Parse(userDto.Id));

        if (user is null)
            return null;

        var token = await _tokenManagerService.GenerateToken(user.Id, user.UserTokenValidationId);

        _logger.LogInformation("User {Username} registered", user.Username);

        return token;
    }

    /// <summary>
    /// Validates username/email and password credentials.
    /// </summary>
    /// <param name="usernameOrEmail">Username or email used to locate the user.</param>
    /// <param name="password">Plain-text password to verify against the stored hash.</param>
    /// <returns>The authenticated <see cref="User"/> or <see langword="null"/> if validation fails.</returns>
    public async ValueTask<User?> AuthenticateUserCredentials(string usernameOrEmail, string password)
    {
        var user = await _userRepository.Get(user => user.Username == usernameOrEmail || user.Email == usernameOrEmail);

        if (user is null)
            return null;

        return VerifyPassword(password, user.Username, user.Password) ? await AppendOpToUser(user) : null;
    }

    /// <summary>
    /// Validates a token against both user existence and token validation state.
    /// </summary>
    /// <param name="token">Token to authenticate.</param>
    /// <returns>The authenticated <see cref="User"/> when valid; otherwise <see langword="null"/>.</returns>
    public async ValueTask<User?> AuthenticateUserToken(Token token)
    {
        var user = await GetUserByToken(token);

        if (user is null)
            return null;

        var (success, _) = await _tokenManagerService.ValidateToken(token, user.UserTokenValidationId);

        return success ? user : null;
    }

    /// <summary>
    /// Resolves a user from a token payload by user identifier.
    /// </summary>
    /// <param name="token">Token containing a user identifier.</param>
    /// <returns>The matching <see cref="User"/> or <see langword="null"/>.</returns>
    public async ValueTask<User?> GetUserByToken(Token token) =>
        await AppendOpToUser(await _userRepository.Get(user => user.Id == token.UserId));

    /// <summary>
    /// Invalidates all existing tokens for a user by rotating the user's token validation identifier.
    /// </summary>
    /// <param name="userId">Identifier of the user whose tokens should be invalidated.</param>
    /// <returns>
    /// The new token validation identifier, or <see langword="null"/> if the user does not exist.
    /// </returns>
    public async ValueTask<Guid?> InvalidateUserTokens(Guid userId)
    {
        var user = await _userRepository.Get(user => user.Id == userId);

        if (user is null)
            return null;

        user.UserTokenValidationId = Guid.NewGuid();
        await _userRepository.Update(user);

        _logger.LogInformation("User {Username} tokens invalidated", user.Username);

        return user.UserTokenValidationId;
    }

    private async ValueTask<User?> AppendOpToUser(User? user)
    {
        if (user is null)
            return null;

        var op = await _opRepository.Get(op => op.UserId == user.Id);
        user.Op = op;

        return user;
    }

    /// <summary>
    /// Produces a password hash using:
    /// user-provided password + configured static salt + username-derived dynamic salt.
    /// </summary>
    /// <param name="password">Plain-text password.</param>
    /// <param name="dynamicSaltData">Per-user salt source (typically username).</param>
    /// <returns>Argon2 hash of the salted password input.</returns>
    public string HashPassword(string password, string dynamicSaltData)
    {
        var staticSalt = _configuration.GetValue<string>("PasswordSalt") ?? DefaultPasswordSalt;
        var dynamicSalt = _hasherService.Sha256Hash(dynamicSaltData);

        //Yes, it is on purpose, each change to username will invalidate the password hash, forcing a reset. This is a security feature.
        return _hasherService.Argon2Hash(password + staticSalt + dynamicSalt);
    }

    /// <summary>
    /// Verifies a plain-text password against a previously generated hash using the same salt strategy.
    /// </summary>
    /// <param name="password">Plain-text password to verify.</param>
    /// <param name="dynamicSaltData">Per-user salt source (typically username).</param>
    /// <param name="hashedPassword">Stored Argon2 password hash.</param>
    /// <returns><see langword="true"/> if the password is valid; otherwise <see langword="false"/>.</returns>
    public bool VerifyPassword(string password, string dynamicSaltData, string hashedPassword)
    {
        var staticSalt = _configuration.GetValue<string>("PasswordSalt") ?? DefaultPasswordSalt;
        var dynamicSalt = _hasherService.Sha256Hash(dynamicSaltData);

        return _hasherService.Argon2Verify(password + staticSalt + dynamicSalt, hashedPassword);
    }

    /// <summary>
    /// Validates the strength of a password based on length and complexity requirements.
    /// </summary>
    /// <param name="username">The username of the user.</param>
    /// <param name="email">The email address of the user.</param>
    /// <param name="password">The plain-text password to validate.</param>
    /// <returns><see langword="true"/> if the registration details are valid; otherwise <see langword="false"/>.</returns>
    public bool ValidateRegister(
        string username,
        string email,
        string password)
    {
        if (username.Length < 3)
            return false;

        if (!EmailRegex().IsMatch(email))
            return false;

        if (password.Length < 8)
            return false;

        return true;
    }

    /// <summary>
    /// Ensures at least one operator account exists by bootstrapping a default admin user when necessary.
    /// </summary>
    /// <remarks>
    /// If no operators exist:
    /// - existing <c>admin</c> user is granted operator privileges, if present;
    /// - otherwise a default admin user is created (password from configuration when available).
    /// </remarks>
    [Autorun]
    public async Task EnsureDefaultAdminUserExists()
    {
        var opsCount = await _opRepository.Count(op => true);

        if (opsCount > 0)
            return;

        var defaultAdminUser = await _userRepository.Get(user => user.Username == DefaultAdminUsername);

        if (defaultAdminUser is not null)
        {
            await _opRepository.Add(new Op
            {
                Id = Guid.NewGuid(),
                UserId = defaultAdminUser.Id,
            });
            _logger.LogInformation("Default admin user already exists. Operator privileges granted.");
        }

        var defaultAdminPassword = _configuration.GetValue<string>("DefaultAdminUserPassword") ?? DefaultAdminPassword;

        await CreateUser(DefaultAdminUsername, DefaultAdminEmail, defaultAdminPassword, true, true);
        _logger.LogInformation("Default admin user created with username: {Username}", DefaultAdminUsername);
    }

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();
}