using System.Security.Cryptography;

namespace AccountingApi.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256 password hashing. No extra NuGet dependency needed --
/// Rfc2898DeriveBytes.Pbkdf2 is built into .NET 6.
/// Salt is 16 bytes (fits Users.PasswordSalt VARBINARY(128) with room to spare).
/// Hash is 32 bytes (fits Users.PasswordHash VARBINARY(256) with room to spare).
/// </summary>
public static class PasswordHasher
{
    private const int SaltSizeBytes = 16;
    private const int HashSizeBytes = 32;
    private const int Iterations = 210_000; // OWASP-recommended floor for PBKDF2-SHA256 as of 2023
    private static readonly HashAlgorithmName Algorithm = HashAlgorithmName.SHA256;

    public static (byte[] Hash, byte[] Salt) HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, Algorithm, HashSizeBytes);
        return (hash, salt);
    }

    public static bool VerifyPassword(string password, byte[] expectedHash, byte[] salt)
    {
        var computed = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, Algorithm, HashSizeBytes);
        return CryptographicOperations.FixedTimeEquals(computed, expectedHash);
    }
}
