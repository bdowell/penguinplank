using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using PenguinPlank.Api.Endpoints;
using PenguinPlank.Domain.Common;

namespace UnitTests.CatalogImport;

/// <summary>
/// Behavior of <see cref="ImportUploadReader"/> (task 12.3, requirements 1.1, 1.8, 1.9).
/// </summary>
public class ImportUploadReaderTests
{
    private const int Limit = 100;

    [Theory]
    [InlineData("text/csv")]
    [InlineData("TEXT/CSV; charset=utf-8")]
    [InlineData("application/csv")]
    [InlineData("application/vnd.ms-excel")]
    public async Task ReadAsync_AcceptedContentType_ReturnsBytesAndHashAsync(string contentType)
    {
        byte[] body = Encoding.UTF8.GetBytes("Handle,Title\na,b\n");
        DefaultHttpContext context = CreateContext(body, contentType, declaredLength: body.Length);

        Result<ImportUpload> result = await ImportUploadReader.ReadAsync(context.Request, Limit, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(body, result.Value.Content.ToArray());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(body)), result.Value.Sha256);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("application/json")]
    [InlineData("text/plain")]
    public async Task ReadAsync_UnsupportedContentType_RejectsUploadAsync(string? contentType)
    {
        DefaultHttpContext context = CreateContext([1, 2, 3], contentType, declaredLength: 3);

        Result<ImportUpload> result = await ImportUploadReader.ReadAsync(context.Request, Limit, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
    }

    [Fact]
    public async Task ReadAsync_DeclaredLengthOverLimit_RejectsWithoutReadingBodyAsync()
    {
        var body = new ThrowingStream();
        DefaultHttpContext context = CreateContext(body, "text/csv", declaredLength: Limit + 1);

        Result<ImportUpload> result = await ImportUploadReader.ReadAsync(context.Request, Limit, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
    }

    [Fact]
    public async Task ReadAsync_UndeclaredLengthOverLimit_RejectsAfterBoundedReadAsync()
    {
        var body = new CountingStream(new byte[Limit * 50]);
        DefaultHttpContext context = CreateContext(body, "text/csv", declaredLength: null);

        Result<ImportUpload> result = await ImportUploadReader.ReadAsync(context.Request, Limit, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
        Assert.Equal(Limit + 1, body.BytesRead);
    }

    [Fact]
    public async Task ReadAsync_BodyExactlyAtLimit_AcceptsAsync()
    {
        byte[] body = new byte[Limit];
        DefaultHttpContext context = CreateContext(body, "text/csv", declaredLength: null);

        Result<ImportUpload> result = await ImportUploadReader.ReadAsync(context.Request, Limit, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(Limit, result.Value.Content.Length);
    }

    [Fact]
    public async Task ReadAsync_EmptyBody_ReturnsEmptyContentAsync()
    {
        DefaultHttpContext context = CreateContext([], "text/csv", declaredLength: 0);

        Result<ImportUpload> result = await ImportUploadReader.ReadAsync(context.Request, Limit, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value.Content.Length);
    }

    [Fact]
    public async Task ReadAsync_ServerBodyLimitFeature_IsSetToLimitPlusOneAsync()
    {
        var feature = new FakeMaxRequestBodySizeFeature();
        DefaultHttpContext context = CreateContext([1], "text/csv", declaredLength: 1);
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(feature);

        await ImportUploadReader.ReadAsync(context.Request, Limit, CancellationToken.None);

        Assert.Equal(Limit + 1L, feature.MaxRequestBodySize);
    }

    [Fact]
    public async Task ReadAsync_ServerRaisesPayloadTooLarge_RejectsUploadAsync()
    {
        var body = new ThrowingStream(new BadHttpRequestException("too large", StatusCodes.Status413PayloadTooLarge));
        DefaultHttpContext context = CreateContext(body, "text/csv", declaredLength: null);

        Result<ImportUpload> result = await ImportUploadReader.ReadAsync(context.Request, Limit, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
    }

    [Fact]
    public async Task ReadAsync_Canceled_ThrowsAsync()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        DefaultHttpContext context = CreateContext(new byte[10], "text/csv", declaredLength: null);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ImportUploadReader.ReadAsync(context.Request, Limit, cts.Token));
    }

    private static DefaultHttpContext CreateContext(byte[] body, string? contentType, long? declaredLength)
    {
        return CreateContext(new CountingStream(body), contentType, declaredLength);
    }

    private static DefaultHttpContext CreateContext(Stream body, string? contentType, long? declaredLength)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = body;
        context.Request.ContentType = contentType;
        context.Request.ContentLength = declaredLength;
        return context;
    }

    private sealed class FakeMaxRequestBodySizeFeature : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;

        public long? MaxRequestBodySize { get; set; }
    }

    private sealed class CountingStream : MemoryStream
    {
        public CountingStream(byte[] buffer)
            : base(buffer)
        {
        }

        public long BytesRead { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await base.ReadAsync(buffer, cancellationToken);
            BytesRead += read;
            return read;
        }
    }

    private sealed class ThrowingStream : Stream
    {
        private readonly Exception _exception;

        public ThrowingStream(Exception? exception = null)
        {
            _exception = exception ?? new InvalidOperationException("The body must not be read.");
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw _exception;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => throw _exception;

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
