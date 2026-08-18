namespace UpJira.Api.Options;

public class JwtOptions
{
    public const string SectionName = "Jwt";

    public required string SigningKey { get; set; }
    public string Issuer { get; set; } = "upjira-api";
    public string Audience { get; set; } = "upjira-web";
    public int ExpiryMinutes { get; set; } = 60 * 12;
}
