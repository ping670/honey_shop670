using pcheli_diplomenproekt.Services;

namespace pcheli_diplomenproekt.Tests;

public class ChatFileStoreTests
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
    private static readonly byte[] WebM = { 0x1A, 0x45, 0xDF, 0xA3, 0, 0, 0, 0, 0, 0, 0, 0 };
    private static readonly byte[] Html = "<html><script>"u8.ToArray();

    [Fact]
    public void Images_AreRecognisedByContent_NotByName()
    {
        Assert.Equal(ChatFileStore.Image, ChatFileStore.Detect(Png, "x.txt", "text/plain")!.Value.Kind);
        Assert.Null(ChatFileStore.Detect(Html, "photo.png", "image/png"));
    }

    [Fact]
    public void WebM_IsAcceptedOnlyAsAudio()
    {
        Assert.Equal(ChatFileStore.Audio, ChatFileStore.Detect(WebM, "voice.webm", "audio/webm;codecs=opus")!.Value.Kind);
        Assert.Null(ChatFileStore.Detect(WebM, "clip.webm", "video/webm"));
    }

    [Theory]
    [InlineData("page.html")]
    [InlineData("drawing.svg")]
    [InlineData("setup.exe")]
    public void DangerousFiles_AreRejected(string name) => Assert.Null(ChatFileStore.Detect(Html, name, "text/html"));

    [Fact]
    public void Documents_AreServedAsDownloads()
    {
        var type = ChatFileStore.Detect(Html, "list.CSV", "text/csv")!.Value;

        Assert.Equal(ChatFileStore.Document, type.Kind);
        Assert.Equal("application/octet-stream", type.ContentType);
    }
}
