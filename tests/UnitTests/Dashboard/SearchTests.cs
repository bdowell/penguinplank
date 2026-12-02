using PenguinPlank.Api.Endpoints;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Dashboard;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Dashboard;

namespace UnitTests.Dashboard;

/// <summary>Unit tests for the search term policy, use case, and response mapping (requirements 13.6 to 13.8).</summary>
public sealed class SearchTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Normalize_BlankTerm_IsRejected(string? raw)
    {
        Result<string> result = SearchTermPolicy.Normalize(raw);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Normalize_TermOverMaximumLength_IsRejected()
    {
        Result<string> result = SearchTermPolicy.Normalize(new string('a', SearchTermPolicy.MaximumTermLength + 1));

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void Normalize_PaddedTerm_IsTrimmed()
    {
        Result<string> result = SearchTermPolicy.Normalize("  walnut  ");

        Assert.Equal("walnut", result.Value);
    }

    [Theory]
    [InlineData("100%", "100\\%")]
    [InlineData("a_b", "a\\_b")]
    [InlineData("[x]", "\\[x]")]
    [InlineData("a\\b", "a\\\\b")]
    [InlineData("plain", "plain")]
    public void EscapeLike_Metacharacters_AreEscaped(string term, string expected)
    {
        Assert.Equal(expected, SearchTermPolicy.EscapeLike(term));
    }

    [Fact]
    public void ToContainsPattern_WrapsEscapedTermInWildcards()
    {
        Assert.Equal("%50\\%%", SearchTermPolicy.ToContainsPattern("50%"));
    }

    [Fact]
    public async Task SearchAsync_ValidTerm_PassesTrimmedTermAndNormalizedPageAsync()
    {
        var reader = new FakeSearchReader();
        var useCase = new SearchUseCase(reader);

        Result<Page<SearchResultView>> result = await useCase.SearchAsync(" tray ", new PageRequest(0, 5000), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("tray", reader.Term);
        Assert.Equal(PageRequest.MaximumPageSize, reader.Page!.PageSize);
        Assert.Equal(PageRequest.MinimumPageNumber, reader.Page.PageNumber);
    }

    [Fact]
    public async Task SearchAsync_NoPageSize_UsesDefaultOf50Async()
    {
        var reader = new FakeSearchReader();
        var useCase = new SearchUseCase(reader);

        await useCase.SearchAsync("tray", new PageRequest(1), CancellationToken.None);

        Assert.Equal(PageRequest.DefaultPageSize, reader.Page!.PageSize);
        Assert.Equal(50, reader.Page.PageSize);
    }

    [Fact]
    public async Task SearchAsync_BlankTerm_FailsWithoutReadingAsync()
    {
        var reader = new FakeSearchReader();
        var useCase = new SearchUseCase(reader);

        Result<Page<SearchResultView>> result = await useCase.SearchAsync(" ", PageRequest.Default, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Null(reader.Term);
    }

    [Fact]
    public async Task SearchAsync_ReaderFails_PropagatesExceptionAsync()
    {
        var useCase = new SearchUseCase(new FakeSearchReader { Failure = new InvalidOperationException("down") });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => useCase.SearchAsync("tray", PageRequest.Default, CancellationToken.None));
    }

    [Fact]
    public void ToResponse_MapsHitsWithLinksAndPagingContext()
    {
        Guid eventId = Guid.NewGuid();
        Guid pieceId = Guid.NewGuid();
        Page<SearchResultView> page = Page.Create(
            [
                new SearchResultView { Kind = SearchResultKind.Piece, Id = pieceId, Title = "P-1", Subtitle = "SKU-1" },
                new SearchResultView { Kind = SearchResultKind.Event, Id = eventId, Title = "Pier market", Subtitle = "Pier 39" },
            ],
            totalCount: 120,
            pageNumber: 2,
            pageSize: 2);

        PagedResponse<SearchResultResponse> response = SearchEndpoints.ToResponse(page);

        Assert.Equal((120L, 2, 2), (response.TotalCount, response.PageNumber, response.PageSize));
        Assert.Equal($"/api/v1/pieces/{pieceId}", response.Items[0].Link);
        Assert.Equal("Event", response.Items[1].Kind);
        Assert.Equal($"/api/v1/events/{eventId}", response.Items[1].Link);
    }

    private sealed class FakeSearchReader : ISearchReader
    {
        public string? Term { get; private set; }

        public PageRequest? Page { get; private set; }

        public Exception? Failure { get; init; }

        public Task<Page<SearchResultView>> SearchAsync(string term, PageRequest page, CancellationToken cancellationToken)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Term = term;
            Page = page;
            return Task.FromResult(PenguinPlank.Application.Common.Page.Empty<SearchResultView>(page));
        }
    }
}
