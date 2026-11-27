using TXZRemote.Core.Tts;
using Xunit;

namespace TXZRemote.Core.Tests.Tts;

public sealed class EdgeTtsVoiceCatalogTests
{
    [Fact]
    public void ContainsEightChineseVoicesInOriginalOrderAndDefault()
    {
        Assert.Equal(8, EdgeTtsVoiceCatalog.ChineseVoices.Count);
        Assert.Equal(
            new[]
            {
                EdgeTtsVoiceCatalog.DefaultVoiceId,
                "zh-CN-XiaoyiNeural",
                "zh-CN-YunxiNeural",
                "zh-CN-YunjianNeural",
                "zh-CN-YunyangNeural",
                "zh-CN-YunxiaNeural",
                "zh-CN-liaoning-XiaobeiNeural",
                "zh-CN-shaanxi-XiaoniNeural"
            },
            EdgeTtsVoiceCatalog.ChineseVoices.Select(voice => voice.Id));
        Assert.Equal(
            EdgeTtsVoiceCatalog.DefaultVoiceId,
            EdgeTtsVoiceCatalog.EdgeVoice(null).Id);
        Assert.Equal(
            EdgeTtsVoiceCatalog.DefaultVoiceId,
            EdgeTtsVoiceCatalog.EdgeVoice("missing").Id);
        Assert.Equal(
            "云希",
            EdgeTtsVoiceCatalog.EdgeVoice("zh-CN-YunxiNeural").Name);
        Assert.Equal(
            "晓晓（女，温暖自然）",
            EdgeTtsVoiceCatalog.DisplayName(
                EdgeTtsVoiceCatalog.EdgeVoice(
                    EdgeTtsVoiceCatalog.DefaultVoiceId)));
    }
}
