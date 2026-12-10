using System.Text;

namespace TongQue.Core;

/// <summary>密保答案规范化：全角转半角 → 去首尾空白 → 连续空白折叠 → 英文小写。</summary>
public static class AnswerNormalizer
{
    public static string Normalize(string input)
    {
        if (string.IsNullOrEmpty(input))
            return "";

        return Collapse(ToHalfWidth(input).Trim()).ToLowerInvariant();
    }

    /// <summary>预设 1（9/4）比较前额外去掉所有空格。</summary>
    public static string NormalizeFixedAnswer(string input) => Normalize(input).Replace(" ", "");

    public static string ToHalfWidth(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var c in input)
        {
            if (c == '\u3000')
                sb.Append(' ');
            else if (c >= '\uFF01' && c <= '\uFF5E')
                sb.Append((char)(c - 0xFEE0));
            else
                sb.Append(c);
        }

        return sb.ToString();
    }

    private static string Collapse(string input)
    {
        var sb = new StringBuilder(input.Length);
        var lastWasSpace = false;
        foreach (var c in input)
        {
            var isSpace = char.IsWhiteSpace(c);
            if (isSpace)
            {
                if (!lastWasSpace)
                    sb.Append(' ');
            }
            else
            {
                sb.Append(c);
            }

            lastWasSpace = isSpace;
        }

        return sb.ToString();
    }
}
