namespace TongQue.Core;

public static class SecurityQuestions
{
    public const string MatrixQuestion = "矩阵乘法的指数 ω 的下界是多少？（填分数，如 a/b）";
    public const string MatrixAnswer = "9/4";

    public static readonly string[] Presets =
    {
        MatrixQuestion,
        "我小学的名字是？",
        "我最喜欢的城市是？",
        "我母亲的生日是几月几日？（如 0312）",
        "我人生中第一部手机是什么品牌？",
    };

    public static bool IsFixedAnswer(int presetIndex) => presetIndex == 0;

    /// <summary>把用户输入规范化成存储/比较用的规范形式；预设 1 同时接受 2.25。</summary>
    public static string Canonicalize(int presetIndex, string answer)
    {
        if (presetIndex != 0)
            return AnswerNormalizer.Normalize(answer);

        var normalized = AnswerNormalizer.NormalizeFixedAnswer(answer);
        return normalized is "9/4" or "2.25" ? MatrixAnswer : normalized;
    }
}
