using System.Security.Cryptography;

namespace TongQue.Core;

/// <summary>PBKDF2-HMAC-SHA256，200,000 次迭代，16 字节盐，32 字节输出。</summary>
public static class PinHasher
{
    public const int DefaultIterations = 200_000;
    public const int SaltSize = 16;
    public const int HashSize = 32;

    public static PinRecord Create(string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        return new PinRecord
        {
            Salt = Convert.ToBase64String(salt),
            Hash = Convert.ToBase64String(Derive(secret, salt, DefaultIterations)),
            Iterations = DefaultIterations,
        };
    }

    public static bool Verify(PinRecord? record, string secret)
    {
        if (record is null || string.IsNullOrEmpty(record.Salt) || string.IsNullOrEmpty(record.Hash))
            return false;

        try
        {
            var salt = Convert.FromBase64String(record.Salt);
            var expected = Convert.FromBase64String(record.Hash);
            var iterations = record.Iterations > 0 ? record.Iterations : DefaultIterations;
            var actual = Derive(secret, salt, iterations);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derive(string secret, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(secret, salt, iterations, HashAlgorithmName.SHA256, HashSize);
}
