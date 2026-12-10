using System.Security.Cryptography;
using System.Text;

namespace TongQue.Core;

/// <summary>8 位 Crockford Base32 恢复码。</summary>
public static class RecoveryCode
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    public const int Length = 8;

    public static string Generate()
    {
        var chars = new char[Length];
        for (var i = 0; i < Length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];

        return new string(chars);
    }

    /// <summary>大写化、去掉分隔符、把 O/I/L 归一到 0/1。</summary>
    public static string Normalize(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var raw in input.Trim().ToUpperInvariant())
        {
            var c = raw switch
            {
                'O' => '0',
                'I' => '1',
                'L' => '1',
                _ => raw,
            };

            if (c is '-' or ' ' or '_')
                continue;

            sb.Append(c);
        }

        return sb.ToString();
    }
}
