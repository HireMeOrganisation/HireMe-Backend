using Newtonsoft.Json;

namespace HireMe.Extensions;

public static class ObjectExtensions
{
    /// <summary>
    /// Converts an object to its JSON string representation.
    /// </summary>
    /// <param name="obj">The object to convert.</param>
    /// <returns>A JSON string representation of the object.</returns>
    public static string ToJson(this object obj)
    {
        return JsonConvert.SerializeObject(obj);
    }
}