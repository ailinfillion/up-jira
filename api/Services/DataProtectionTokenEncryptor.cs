using Microsoft.AspNetCore.DataProtection;

namespace UpJira.Api.Services;

public class DataProtectionTokenEncryptor : ITokenEncryptor
{
    private const string Purpose = "UpJira.JiraOAuthTokens.v1";
    private readonly IDataProtector _protector;

    public DataProtectionTokenEncryptor(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector(Purpose);
    }

    public string Encrypt(string plaintext) => _protector.Protect(plaintext);
    public string Decrypt(string ciphertext) => _protector.Unprotect(ciphertext);
}
