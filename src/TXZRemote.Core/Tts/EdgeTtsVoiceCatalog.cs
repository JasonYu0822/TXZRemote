namespace TXZRemote.Core.Tts;

public static class EdgeTtsVoiceCatalog
{
    public const string DefaultVoiceId = "zh-CN-XiaoxiaoNeural";

    private static readonly EdgeTtsVoice[] Voices =
    [
        new(
            Id: "zh-CN-XiaoxiaoNeural",
            Name: "晓晓",
            Gender: "女",
            Style: "温暖自然"),
        new(
            Id: "zh-CN-XiaoyiNeural",
            Name: "晓伊",
            Gender: "女",
            Style: "活泼"),
        new(
            Id: "zh-CN-YunxiNeural",
            Name: "云希",
            Gender: "男",
            Style: "阳光"),
        new(
            Id: "zh-CN-YunjianNeural",
            Name: "云健",
            Gender: "男",
            Style: "沉稳"),
        new(
            Id: "zh-CN-YunyangNeural",
            Name: "云扬",
            Gender: "男",
            Style: "新闻"),
        new(
            Id: "zh-CN-YunxiaNeural",
            Name: "云夏",
            Gender: "男",
            Style: "少年"),
        new(
            Id: "zh-CN-liaoning-XiaobeiNeural",
            Name: "晓北",
            Gender: "女",
            Style: "东北话"),
        new(
            Id: "zh-CN-shaanxi-XiaoniNeural",
            Name: "晓妮",
            Gender: "女",
            Style: "陕西话")
    ];

    public static IReadOnlyList<EdgeTtsVoice> ChineseVoices { get; } =
        Array.AsReadOnly(Voices);

    public static EdgeTtsVoice EdgeVoice(string? id)
    {
        var matched = string.IsNullOrEmpty(id)
            ? null
            : Voices.FirstOrDefault(
                voice => voice.Id.Equals(id, StringComparison.Ordinal));
        return matched ??
               Voices.FirstOrDefault(
                   voice => voice.Id.Equals(
                       DefaultVoiceId,
                       StringComparison.Ordinal)) ??
               Voices[0];
    }

    public static string DisplayName(EdgeTtsVoice voice)
    {
        return $"{voice.Name}（{voice.Gender}，{voice.Style}）";
    }
}
