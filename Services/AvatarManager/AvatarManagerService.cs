using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Data.Entities;
using HireMe.Data.Repositories;

namespace HireMe.Services.AvatarManager;

/// <summary>
/// Manages user avatar storage and retrieval operations.
/// </summary>
[Service]
[Autowire]
public partial class AvatarManagerService
{
    /// <summary>
    /// Repository used to access <see cref="Avatar"/> entities.
    /// </summary>
    private readonly IRepository<Avatar> _avatarRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="AvatarManagerService"/> class.
    /// </summary>
    /// <param name="avatarRepository">Repository for avatar persistence operations.</param>
    public AvatarManagerService(IRepository<Avatar> avatarRepository)
    {
        _avatarRepository = avatarRepository;
    }

    /// <summary>
    /// Gets the avatar image bytes for a specific user.
    /// </summary>
    /// <param name="userId">The identifier of the user whose avatar should be retrieved.</param>
    /// <returns>
    /// A byte array containing the avatar image data, or <see langword="null"/>
    /// if the user has no avatar.
    /// </returns>
    public async Task<byte[]?> GetUserAvatar(Guid userId)
    {
        return (await _avatarRepository.Get(a => a.UserId == userId))?.ImageData;
    }

    /// <summary>
    /// Creates or updates a user's avatar image.
    /// </summary>
    /// <param name="userId">The identifier of the user whose avatar is being set.</param>
    /// <param name="imageData">Raw image bytes to store as the avatar.</param>
    /// <remarks>
    /// If no avatar exists for the user, a new <see cref="Avatar"/> record is created.
    /// Otherwise, the existing avatar record is updated.
    /// </remarks>
    public async Task SetUserAvatar(Guid userId, byte[] imageData)
    {
        var avatar = await _avatarRepository.Get(a => a.UserId == userId);

        if (avatar is null)
        {
            avatar = new Avatar
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ImageData = imageData
            };
            await _avatarRepository.Add(avatar);
        }
        else
        {
            avatar.ImageData = imageData;
            await _avatarRepository.Update(avatar);
        }
    }

    /// <summary>
    /// Deletes the avatar associated with a specific user.
    /// </summary>
    /// <param name="userId">The identifier of the user whose avatar should be removed.</param>
    public async Task DeleteUserAvatar(Guid userId)
    {
        await _avatarRepository.DeleteWhere(a => a.UserId == userId);
    }
}