using HireMe.Extensions;

namespace HireMe.Objects;

public class Token
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateTime ValidUntil { get; set; }
    public string Authority { get; set; } = string.Empty;
    public string Signature { get; set; } = string.Empty;

    public static Token? FromBase64(string? base64)
    {
        var json = base64.FromBase64();
        return string.IsNullOrEmpty(json) ? null : json.ToObject<Token>();
    }

    public string ToBase64()
    {
        var json = this.ToJson();
        return json.ToBase64()!;
    }

    public string ToSignableJson(string userTokenValidationId = "")
    {
        var json = this.ToJson();
        var jsonObject = json.ToObject<Dictionary<string, object?>>();
        if (jsonObject is null)
            throw new InvalidOperationException("Failed to convert token to JSON object.");

        jsonObject.Remove(nameof(Signature));

        if (!string.IsNullOrEmpty(userTokenValidationId))
            jsonObject["UserTokenValidationId"] = userTokenValidationId;

        return jsonObject.ToJson();
    }
}