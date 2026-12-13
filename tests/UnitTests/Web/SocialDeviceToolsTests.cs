using Bunit;
using PenguinPlank.Web.Marketing;

namespace PenguinPlank.UnitTests.Web;

public sealed class SocialDeviceToolsTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task FakeCopyTextAsync_ClipboardAvailable_RecordsTheTextAndReturnsTrueAsync()
    {
        var tools = new FakeSocialDeviceTools();

        bool copied = await tools.CopyTextAsync("Hello");

        Assert.True(copied);
        Assert.Equal(["Hello"], tools.CopiedTexts);
    }

    [Fact]
    public async Task FakeCopyTextAsync_ClipboardUnavailable_ReturnsFalseButStillRecordsTheAttemptAsync()
    {
        var tools = new FakeSocialDeviceTools { ClipboardAvailable = false };

        bool copied = await tools.CopyTextAsync("Hello");

        Assert.False(copied);
        Assert.Equal(["Hello"], tools.CopiedTexts);
    }

    [Fact]
    public async Task FakeSaveBytesAsync_RecordsTheFileAndHonorsAFailureAsync()
    {
        var tools = new FakeSocialDeviceTools();
        await tools.SaveBytesAsync("a.jpg", [1, 2], "image/jpeg");
        tools.SaveFailure = new InvalidOperationException("blocked");

        await Assert.ThrowsAsync<InvalidOperationException>(() => tools.SaveBytesAsync("b.jpg", [3], "image/jpeg"));

        Assert.Equal(["a.jpg", "b.jpg"], tools.SavedFiles.Select(file => file.FileName));
        Assert.Equal([1, 2], tools.SavedFiles[0].Bytes);
    }

    [Fact]
    public async Task CopyTextAsync_ScriptReportsSuccess_ReturnsTrueAsync()
    {
        _context.JSInterop.Setup<bool>("penguinPlankFiles.copyText", "caption").SetResult(true);
        var tools = new JsSocialDeviceTools(_context.JSInterop.JSRuntime);

        Assert.True(await tools.CopyTextAsync("caption"));
    }

    [Fact]
    public async Task CopyTextAsync_ScriptReportsFailure_ReturnsFalseAsync()
    {
        _context.JSInterop.Setup<bool>("penguinPlankFiles.copyText", "caption").SetResult(false);
        var tools = new JsSocialDeviceTools(_context.JSInterop.JSRuntime);

        Assert.False(await tools.CopyTextAsync("caption"));
    }

    [Fact]
    public async Task CopyTextAsync_ScriptThrows_ReturnsFalseAsync()
    {
        _context.JSInterop.Setup<bool>("penguinPlankFiles.copyText", "caption").SetException(new Microsoft.JSInterop.JSException("denied"));
        var tools = new JsSocialDeviceTools(_context.JSInterop.JSRuntime);

        Assert.False(await tools.CopyTextAsync("caption"));
    }

    [Fact]
    public async Task SaveBytesAsync_CallsTheScriptWithTheNameBytesAndTypeAsync()
    {
        _context.JSInterop.SetupVoid("penguinPlankFiles.saveBytes", _ => true).SetVoidResult();
        var tools = new JsSocialDeviceTools(_context.JSInterop.JSRuntime);

        await tools.SaveBytesAsync("01-booth.jpg", [1, 2, 3], "image/jpeg");

        var invocation = Assert.Single(_context.JSInterop.Invocations);
        Assert.Equal("penguinPlankFiles.saveBytes", invocation.Identifier);
        Assert.Equal("01-booth.jpg", invocation.Arguments[0]);
        Assert.Equal(new byte[] { 1, 2, 3 }, invocation.Arguments[1]);
        Assert.Equal("image/jpeg", invocation.Arguments[2]);
    }
}
