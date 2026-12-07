using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Data.Entities;
using HireMe.Data.Repositories;
using HireMe.Objects;
using HireMe.Services.RequestData;

namespace HireMe.Services.UserManager;

/// <summary>
/// Provides operations for managing the authenticated user's own account, including updating credentials.
/// </summary>
[Service]
[Autowire]
public partial class SelfUserManagerService
{
    private readonly IUserManagerService _userManagerService;
    private readonly IRequestDataService _requestDataService;
    private readonly IRepository<User> _userRepository;

    public SelfUserManagerService(IUserManagerService userManagerService, IRequestDataService requestDataService, IRepository<User> userRepository)
    {
        _userManagerService = userManagerService;
        _requestDataService = requestDataService;
        _userRepository = userRepository;
    }

    /// <summary>
    /// Updates the authenticated user's credentials, including username, email, and optionally password.
    /// </summary>
    /// <param name="username">The new username to set.</param>
    /// <param name="email">The new email to set.</param>
    /// <param name="password">The current password for verification.</param>
    /// <param name="newPassword">The new password to set; if null or empty, the password remains unchanged.</param>
    /// <returns>A tuple indicating success, a result message, and a new token if applicable.</returns>
    public async ValueTask<(bool Success, string ResultMessage, Token? NewToken)> SelfUpdateUser(string username, string email, string password, string? newPassword=null)
    {
        var output = (false, "", default(Token?));

        var user = await _userManagerService.GetUserByToken(_requestDataService.ValidatedToken!);

        if(user is null)
        {
            output.Item2 = "User not found.";
            return output;
        }

        var areUsernameAndEmailUnique = await _userRepository.Any(u => u.Id != user.Id && (u.Username == username || u.Email == email));

        if (areUsernameAndEmailUnique)
        {
            output.Item2 = "Username or email is already in use.";
            return output;
        }

        var isPasswordCorrect = _userManagerService.VerifyPassword(password, user.Username, user.Password);

        if (!isPasswordCorrect)
        {
            output.Item2 = "Current password is incorrect.";
            return output;
        }

        var isNewPasswordValid = string.IsNullOrEmpty(newPassword) || _userManagerService.ValidateRegister(username, email, newPassword);

        if (!isNewPasswordValid)
        {
            output.Item2 =
                "Credentials were not valid. Ensure that the username, email, and new password meet the required criteria.";
            return output;
        }

        await _userManagerService.UpdateUserCredentials(user.Id, username, email, string.IsNullOrEmpty(newPassword) ? password : newPassword);

        output = (true, "User credentials updated successfully.", null);

        if(string.IsNullOrEmpty(newPassword))
            return output;

        //Security measure: Invalidate all existing tokens for the user after a password change to prevent unauthorized access.
        await _userManagerService.InvalidateUserTokens(user.Id);

        var wasExtendedPeriod = _requestDataService.IsTokenValidForMoreThanDefaultValidity;

        var newToken = await _userManagerService.Login(email, newPassword, wasExtendedPeriod);
        output.Item3 = newToken;

        return output;
    }
}