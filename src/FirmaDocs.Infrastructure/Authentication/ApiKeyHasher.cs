using System.Security.Cryptography;
using System.Text;

namespace FirmaDocs.Infrastructure.Authentication;

/// <summary>
/// Hashes API keys with SHA-256. The same code hashes the demo keys in the seed and validates every request (ADR 0012).
/// A fast hash is enough for a 256-bit random key; slow hashes are meant for passwords (ADR 0007).
/// </summary>
public static class ApiKeyHasher
{
    public static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
