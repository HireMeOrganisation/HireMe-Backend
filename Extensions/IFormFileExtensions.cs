// ReSharper disable InconsistentNaming

namespace HireMe.Extensions;

public static class IFormFileExtensions
{
    public static async Task<byte[]> ToByteArray(this IFormFile file)
    {
        using var memoryStream = new MemoryStream();
        await file.CopyToAsync(memoryStream);
        return memoryStream.ToArray();
    }
}