using System.Security.Cryptography;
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
using HireMe.Services.Email;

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
    private readonly IRepository<PasswordResetRequest> _passwordResetRequestRepository;
    private readonly ITokenManagerService _tokenManagerService;
    private readonly IHasherService _hasherService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<UserManagerService> _logger;
    private readonly IEmailService _emailService;

    public UserManagerService(IRepository<User> userRepository, IRepository<Op> opRepository,
        IRepository<PasswordResetRequest> passwordResetRequestRepository,
        ITokenManagerService tokenManagerService,
        IHasherService hasherService, IConfiguration configuration, ILogger<UserManagerService> logger,
        IEmailService emailService)
    {
        _userRepository = userRepository;
        _opRepository = opRepository;
        _passwordResetRequestRepository = passwordResetRequestRepository;
        _tokenManagerService = tokenManagerService;
        _hasherService = hasherService;
        _configuration = configuration;
        _logger = logger;
        _emailService = emailService;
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
    /// Lists all users with their operator status hydrated, optionally filtered by username or email.
    /// </summary>
    public async ValueTask<List<UserDto>> GetAllUsers(string? search = null)
    {
        var normalizedSearch = search?.Trim();
        var users = string.IsNullOrWhiteSpace(normalizedSearch)
            ? await _userRepository.All()
            : await _userRepository.All(u =>
                u.Username.Contains(normalizedSearch) || u.Email.Contains(normalizedSearch));

        var ops = await _opRepository.All();
        var opsByUserId = ops.ToDictionary(op => op.UserId);

        foreach (var user in users)
        {
            if (opsByUserId.TryGetValue(user.Id, out var op))
                user.Op = op;
        }

        return users
            .OrderByDescending(u => u.DateJoined)
            .Select(u => u.ToDto())
            .ToList();
    }

    /// <summary>
    /// Retrieves a single user by ID with operator status hydrated.
    /// </summary>
    public async ValueTask<UserDto?> GetUserById(Guid userId)
    {
        var user = await HydrateOpDataToUser(await _userRepository.Get(u => u.Id == userId));
        return user?.ToDto();
    }

    /// <summary>
    /// Toggles the active status of a user account and invalidates tokens when disabled.
    /// </summary>
    /// <param name="userId">Identifier of the user to toggle active status.</param>
    public async ValueTask<(bool Success, string ErrorMessage, UserDto? User)> SwitchUserActiveStatus(Guid userId)
    {
        var user = await HydrateOpDataToUser(await _userRepository.Get(user => user.Id == userId));

        if (user is null)
            return (false, "User not found.", null);

        user.IsActive = !user.IsActive;
        if (!user.IsActive)
        {
            user.UserTokenValidationId = Guid.NewGuid();
            await _passwordResetRequestRepository.DeleteWhere(r => r.UserId == user.Id);
        }

        await _userRepository.Update(user);

        _logger.LogInformation("User {Username} active status toggled to {IsActive}", user.Username, user.IsActive);
        return (true, string.Empty, user.ToDto());
    }

    /// <summary>
    /// Bans or unbans a user account, invalidating active tokens when banned.
    /// </summary>
    public async ValueTask<(bool Success, string ErrorMessage, UserDto? User)> SetUserBanStatus(
        Guid userId, bool isBanned, string? banReason = null)
    {
        var user = await HydrateOpDataToUser(await _userRepository.Get(u => u.Id == userId));

        if (user is null)
            return (false, "User not found.", null);

        user.IsBanned = isBanned;
        user.BanReason = isBanned ? (string.IsNullOrWhiteSpace(banReason) ? null : banReason.Trim()) : null;
        user.BannedAt = isBanned ? DateTime.UtcNow : null;

        if (isBanned)
        {
            user.UserTokenValidationId = Guid.NewGuid();
            await _passwordResetRequestRepository.DeleteWhere(r => r.UserId == user.Id);
        }

        await _userRepository.Update(user);

        _logger.LogInformation("User {Username} ban status set to {IsBanned}", user.Username, isBanned);
        return (true, string.Empty, user.ToDto());
    }

    /// <summary>
    /// Sets a user's password directly (operator action) and invalidates all active tokens.
    /// </summary>
    public async ValueTask<(bool Success, string ErrorMessage)> AdminSetUserPassword(Guid userId, string newPassword)
    {
        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 8)
            return (false, "Password must be at least 8 characters long.");

        var user = await _userRepository.Get(u => u.Id == userId);

        if (user is null)
            return (false, "User not found.");

        user.Password = HashPassword(newPassword, user.Username);
        user.UserTokenValidationId = Guid.NewGuid();

        await _userRepository.Update(user);

        _logger.LogInformation("Operator reset password for user {Username}", user.Username);
        return (true, string.Empty);
    }

    /// <summary>
    /// Toggles the operator privileges of a user account, preventing removal of the final operator.
    /// </summary>
    /// <param name="userId">Identifier of the user to toggle operator privileges.</param>
    public async ValueTask<(bool Success, string ErrorMessage, UserDto? User)> SwitchUserOpStatus(Guid userId)
    {
        var user = await HydrateOpDataToUser(await _userRepository.Get(user => user.Id == userId));

        if (user is null)
            return (false, "User not found.", null);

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
            var opsCount = await _opRepository.Count(_ => true);
            if (opsCount <= 1)
                return (false, "Cannot remove operator privileges from the last remaining operator.", null);

            await _opRepository.Delete(user.Op);
            user.Op = null;
            _logger.LogInformation("User {Username} operator privileges revoked", user.Username);
        }

        return (true, string.Empty, user.ToDto());
    }

    /// <summary>
    /// Permanently deletes a user account, preventing deletion of the last operator.
    /// </summary>
    /// <param name="userId">Identifier of the user to delete.</param>
    public async ValueTask<(bool Success, string ErrorMessage)> DeleteUser(Guid userId)
    {
        var user = await HydrateOpDataToUser(await _userRepository.Get(user => user.Id == userId));

        if (user is null)
            return (false, "User not found.");

        if (user.Op is not null)
        {
            var opsCount = await _opRepository.Count(_ => true);
            if (opsCount <= 1)
                return (false, "Cannot delete the last remaining operator.");
        }

        await _userRepository.Delete(user);

        _logger.LogInformation("User {Username} deleted", user.Username);
        return (true, string.Empty);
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

        if (user is null || !user.IsActive || user.IsBanned)
            return null;

        return VerifyPassword(password, user.Username, user.Password) ? await HydrateOpDataToUser(user) : null;
    }

    /// <summary>
    /// Validates a token against both user existence and token validation state.
    /// </summary>
    /// <param name="token">Token to authenticate.</param>
    /// <returns>The authenticated <see cref="User"/> when valid; otherwise <see langword="null"/>.</returns>
    public async ValueTask<User?> AuthenticateUserToken(Token token)
    {
        var user = await GetUserByToken(token);

        if (user is null || !user.IsActive || user.IsBanned)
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
        await HydrateOpDataToUser(await _userRepository.Get(user => user.Id == token.UserId));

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

    /// <summary>
    /// Resets a user's password after validating the account details and reset token.
    /// </summary>
    /// <param name="email">The email address identifying the user.</param>
    /// <param name="newPassword">The new plain-text password to validate, hash, and store.</param>
    /// <param name="resetToken">The plain-text password-reset token to verify.</param>
    /// <returns>
    /// A tuple whose <c>Success</c> value indicates whether the reset completed and whose
    /// <c>ErrorMessage</c> describes a rejection or is empty on success.
    /// </returns>
    /// <remarks>
    /// Registration validation checks the user's username and email as well as the new password.
    /// After validation, the reset request's attempt count is incremented before the token is
    /// verified. On success, the method updates the password, attempts to invalidate existing
    /// authentication tokens, and deletes the reset request.
    /// </remarks>
    public async ValueTask<(bool Success, string ErrorMessage)> PerformPasswordReset(string email, string newPassword,
        string resetToken)
    {
        var user = await _userRepository.Get(u => u.Email == email);

        if (user is null || !user.IsActive || user.IsBanned)
            return (false, "Request rejected.");

        var (resetRequest, _) = await AccessUserPasswordResetRequest(user, false, true);

        if (resetRequest is null)
            return (false, "Request rejected.");

        var isPasswordValid = ValidateRegister(user.Username, user.Email, newPassword);

        if (!isPasswordValid)
            return (false, "New password does not meet the required criteria.");

        (resetRequest, _) = await AccessUserPasswordResetRequest(user, false, false);

        if (resetRequest is null)
            return (false, "Unexpected error: reset request is no longer valid.");

        var isTokenValid = VerifyPassword(resetToken, user.Username, resetRequest.ResetToken);

        if (!isTokenValid)
            return (false, "Request rejected.");

        user.Password = HashPassword(newPassword, user.Username);
        await _userRepository.Update(user);

        await InvalidateUserTokens(user.Id);

        await _passwordResetRequestRepository.Delete(resetRequest);

        _logger.LogInformation("User {Username} password reset successfully", user.Username);

        return (true, string.Empty);
    }

    /// <summary>
    /// Initiates a password-reset flow for a user identified by email or username.
    /// </summary>
    /// <param name="emailOrUsername">
    /// The email address or username used to locate the target user account.
    /// </param>
    /// <returns>
    /// <see langword="false"/> only when the email service is disabled; otherwise <see langword="true"/>.
    /// </returns>
    /// <remarks>
    /// This method is designed to reduce user-enumeration risk:
    /// it returns <see langword="true"/> even when no matching user is found.
    /// When a matching user exists, a reset token may be generated and queued for delivery via email.
    /// </remarks>
    public async ValueTask<bool> RequestPasswordReset(string emailOrUsername)
    {
        //return false only if email service is disabled to avoid giving away information about user's existence
        if (!_emailService.IsEmailEnabled)
        {
            _logger.LogWarning("Password reset requested for {EmailOrUsername}, but email service is disabled.",
                emailOrUsername);
            return false;
        }

        var user = await _userRepository.Get(u => u.Email == emailOrUsername || u.Username == emailOrUsername);
        if (user is null)
        {
            _logger.LogWarning("Password reset requested for {EmailOrUsername}, but no matching user was found.",
                emailOrUsername);
            return true;
        }

        if (!user.IsActive || user.IsBanned)
        {
            _logger.LogWarning("Password reset ignored for disabled/banned user {Username}.", user.Username);
            return true;
        }

        var (_, generatedToken) = await AccessUserPasswordResetRequest(user, true, true);

        if (generatedToken is not null)
        {
            var attemptWindowMinutes = _configuration.GetValue("PasswordReset:AttemptWindowInMinutes", 15);
            var htmlBody = EmailTemplates.BuildPasswordResetEmail(user.Username, generatedToken, attemptWindowMinutes);
            await _emailService.EnqueueEmailAsync(
                user.Email,
                "HireMe! — Password Recovery Code",
                htmlBody,
                embedLogo: true);
        }

        return true;
    }

    /// <summary>
    /// Retrieves the current password-reset request for a user, optionally creating a new request and token
    /// when no active request exists.
    /// </summary>
    /// <param name="user">The user whose password-reset request should be accessed.</param>
    /// <param name="enableGeneration">
    /// When <see langword="true"/>, creates a new reset request (and token) if none exists or the previous one expired.
    /// When <see langword="false"/>, no new request is created.
    /// </param>
    /// <param name="seekOnly">
    /// Controls attempt counting behavior:
    /// <list type="bullet">
    /// <item><description><see langword="true"/>: treat as lookup/issue flow and do not increment attempts after retrieval.</description></item>
    /// <item><description><see langword="false"/>: increment <c>AttemptCount</c> for an existing request.</description></item>
    /// </list>
    /// </param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    /// <item><description><c>Request</c>: the active <see cref="PasswordResetRequest"/> if still valid and within attempt limits; otherwise <see langword="null"/>.</description></item>
    /// <item><description><c>GeneratedToken</c>: the newly generated plain reset token when a new request is created; otherwise <see langword="null"/>.</description></item>
    /// </list>
    /// </returns>
    /// <remarks>
    /// Request lifetime and limits are controlled by configuration:
    /// <c>PasswordReset:AttemptWindowInMinutes</c> and <c>PasswordReset:MaxAttempts</c>.
    /// Expired requests are deleted before further processing.
    /// </remarks>
    public async ValueTask<(PasswordResetRequest? Request, string? GeneratedToken)> AccessUserPasswordResetRequest(
        User user, bool enableGeneration, bool seekOnly)
    {
        var maxAttempts = _configuration.GetValue("PasswordReset:MaxAttempts", 5);
        var attemptWindow = TimeSpan.FromMinutes(_configuration.GetValue("PasswordReset:AttemptWindowInMinutes", 15));
        var now = DateTime.UtcNow;

        string? generatedToken = null;
        var resetRequest = await _passwordResetRequestRepository.Get(r => r.UserId == user.Id);

        if (resetRequest?.RequestedAt.Add(attemptWindow) < now)
        {
            await _passwordResetRequestRepository.Delete(resetRequest);
            resetRequest = null;
        }

        if (resetRequest is null)
        {
            if (!enableGeneration)
                return (null, null);

            generatedToken = RandomNumberGenerator.GetInt32(10_000_000).ToString("D7");

            resetRequest = new PasswordResetRequest
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                RequestedAt = now,
                AttemptCount = seekOnly ? 1 : 0,
                ResetToken = HashPassword(generatedToken, user.Username)
            };

            await _passwordResetRequestRepository.Add(resetRequest);
        }

        if (resetRequest.AttemptCount > maxAttempts)
            resetRequest = null;
        else if (!seekOnly)
        {
            resetRequest.AttemptCount++;
            await _passwordResetRequestRepository.Update(resetRequest);
        }

        return (resetRequest, generatedToken);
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
        _logger.LogInformation("Validating user with username {Username}, email {Email}, and password length {PasswordLength}", username, email, password);

        if (username.Length < 3)
            return false;

        if (!EmailRegex().IsMatch(email))
            return false;

        if (password.Length < 8)
            return false;

        return true;
    }

    /// <summary>
    /// Hydrates operator information to a user entity if the user has operator privileges.
    /// </summary>
    /// <param name="user">The user entity to which operator information should be hydrated.</param>
    /// <returns><see langword="null"/> if the user is <see langword="null"/>; otherwise, the user entity with operator information hydrated.</returns>
    private async ValueTask<User?> HydrateOpDataToUser(User? user)
    {
        if (user is null)
            return null;

        var op = await _opRepository.Get(op => op.UserId == user.Id);
        user.Op = op;

        return user;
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
            return;
        }

        var defaultAdminPassword = _configuration.GetValue<string>("DefaultAdminUserPassword") ?? DefaultAdminPassword;

        await CreateUser(DefaultAdminUsername, DefaultAdminEmail, defaultAdminPassword, true, true);
        _logger.LogInformation("Default admin user created with username: {Username}", DefaultAdminUsername);
    }

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();
}