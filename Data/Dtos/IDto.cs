namespace HireMe.Data.Dtos;

public interface IDto<out TDtoEntity>
{
    /// <summary>
    /// Converts the implementing entity to its corresponding Data Transfer Object (DTO) representation.
    /// </summary>
    /// <returns>The DTO representation of the entity.</returns>
    public TDtoEntity ToDto();
}