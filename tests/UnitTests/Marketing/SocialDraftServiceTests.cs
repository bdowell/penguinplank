using System.Reflection;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Application.Media;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace UnitTests.Marketing;

/// <summary>Unit tests for <see cref="SocialDraftService"/> with hand-written fakes and a fixed clock.</summary>
public sealed class SocialDraftServiceTests
{
    private readonly SocialPlannerHarness _h = new();

    public enum StockCase
    {
        ShopifyZero,
        LocalZero,
        Stale,
        Unknown,
        ShopifyReadThrows,
        WorkshopReadFails,
    }

    private static ActorContext Owner => SocialPlannerHarness.Owner;

    private static ActorContext Staff => SocialPlannerHarness.Staff;

    private static CancellationToken Ct => CancellationToken.None;

    [Fact]
    public async Task EveryUseCase_Staff_IsForbiddenAndTouchesNothingAsync()
    {
        Guid draftId = _h.SeedDraft().Id;
        string eTag = ETag.Encode(new byte[8]);
        var request = new CreateSocialDraftRequest(SocialSourceType.Event, Guid.NewGuid(), null, SocialTemplate.MarketAnnouncement);
        var update = new UpdateSocialDraftRequest("a", "b", null);
        SocialDraftService s = _h.Service;
        var calls = new Dictionary<string, Func<Task<ErrorCode?>>>
        {
            ["Preview"] = async () => Code(await s.PreviewAsync(request, Staff, Ct)),
            ["Create"] = async () => Code(await s.CreateAsync(request, "key", Staff, Ct)),
            ["List"] = async () => Code(await s.ListAsync(SocialDraftFilter.All, PageRequest.Default, Staff, Ct)),
            ["Get"] = async () => Code(await s.GetAsync(draftId, Staff, Ct)),
            ["GetWarnings"] = async () => Code(await s.GetWarningsAsync(draftId, Staff, Ct)),
            ["Update"] = async () => Code(await s.UpdateAsync(draftId, update, eTag, Staff, Ct)),
            ["SetChannelStatus"] = async () => Code(await s.SetChannelStatusAsync(
                draftId, SocialChannel.Facebook, SocialChannelStatus.Published, null, eTag, Staff, Ct)),
            ["Refresh"] = async () => Code(await s.RefreshAsync(draftId, eTag, Staff, Ct)),
            ["ListLibraryPhotos"] = async () => Code(await s.ListLibraryPhotosAsync(draftId, Staff, Ct)),
            ["AddLibraryPhoto"] = async () => Code(await s.AddLibraryPhotoAsync(draftId, Guid.NewGuid(), Staff, Ct)),
            ["UploadPhotos"] = async () => Code(await s.UploadPhotosAsync(draftId, [SocialPlannerHarness.Upload()], "key", Staff, Ct)),
            ["ReorderPhotos"] = async () => Code(await s.ReorderPhotosAsync(draftId, [], Staff, Ct)),
            ["RemovePhoto"] = async () => Code(await s.RemovePhotoAsync(draftId, Guid.NewGuid(), Staff, Ct)),
            ["OpenPhoto"] = async () => Code(await s.OpenPhotoAsync(draftId, Guid.NewGuid(), Staff, Ct)),
            ["OpenAllPhotos"] = async () => Code(await s.OpenAllPhotosAsync(draftId, Staff, Ct)),
        };

        foreach ((string name, Func<Task<ErrorCode?>> call) in calls)
        {
            ErrorCode? code = await call();
            Assert.True(code == ErrorCode.Forbidden, $"{name} returned {code}");
        }

        Assert.Equal(0, _h.Drafts.InsertCalls);
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
        Assert.Equal(0, _h.Drafts.CountCalls);
        Assert.Null(_h.Drafts.LastFilter);
        Assert.Equal(0, _h.Sources.ReadCalls);
        Assert.Equal(0, _h.Library.ListCalls);
        Assert.Equal(0, _h.Photos.Calls);
        Assert.Equal(0, _h.Stock.Calls);
    }

    [Fact]
    public async Task CreateAsync_EventSource_FillsCaptionsAndSnapshotFromFactsOnlyAsync()
    {
        Guid eventId = _h.AddEvent();
        var request = new CreateSocialDraftRequest(SocialSourceType.Event, eventId, null, SocialTemplate.MarketAnnouncement);

        Result<Guid> result = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.True(result.IsSuccess);
        SocialDraft stored = _h.Drafts.Drafts[result.Value];
        SocialPublicFacts facts = SocialPlannerHarness.EventFacts();
        Assert.Equal(SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, facts, SocialChannel.Facebook), stored.FacebookCaption);
        Assert.Equal(SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, facts, SocialChannel.Instagram), stored.InstagramCaption);
        Assert.NotEqual(stored.FacebookCaption, stored.InstagramCaption);
        Assert.Equal(SocialChannelStatus.Draft, stored.FacebookStatus);
        Assert.Equal(SocialChannelStatus.Draft, stored.InstagramStatus);
        Assert.Equal(new DateOnly(2026, 12, 12), stored.TargetDate);
        Assert.Equal("Holiday Market", stored.SourceLabel);
        Assert.Equal(SocialSourceType.Event, stored.SourceType);
        Assert.Equal(eventId, stored.SourceId);
        Assert.Equal(SocialPlannerHarness.Now, stored.CreatedAtUtc);
        Assert.True(SocialFactsSnapshotSerializer.TryDeserialize(stored.FactsSnapshot, out SocialPublicFacts? snapshot));
        Assert.Equal(facts, snapshot);
    }

    [Fact]
    public async Task CreateAsync_SnapshotHasOnlyAllowlistedPropertiesAsync()
    {
        (Guid productId, Guid variantId) = _h.AddProduct();
        _h.SetShopify(variantId, 5);
        _h.Inventory.Available = Result.Success(2);
        var request = new CreateSocialDraftRequest(SocialSourceType.Product, productId, variantId, SocialTemplate.ProductRestock);

        Result<Guid> result = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        string[] allowed = [.. typeof(SocialPublicFacts).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name)];
        using JsonDocument json = JsonDocument.Parse(_h.Drafts.Drafts[result.Value].FactsSnapshot);
        string[] written = [.. json.RootElement.EnumerateObject().Select(property => property.Name)];
        Assert.NotEmpty(written);
        Assert.All(written, name => Assert.Contains(name, allowed));
        Assert.Equal("Available", json.RootElement.GetProperty("Availability").GetString());
    }

    [Fact]
    public async Task CreateAsync_ReaderSuppliedAvailabilityOnANonRestockTemplate_IsDroppedAsync()
    {
        Guid productId = Guid.NewGuid();
        _h.Sources.Set(
            SocialSourceType.Product,
            productId,
            new SocialSourceInfo(SocialPlannerHarness.ProductFacts() with { Availability = AvailabilityState.Available }, "Board", null, null));
        var request = new CreateSocialDraftRequest(SocialSourceType.Product, productId, null, SocialTemplate.BehindTheScenes);

        Result<Guid> result = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain("Availability", _h.Drafts.Drafts[result.Value].FactsSnapshot, StringComparison.Ordinal);
        Assert.Equal(0, _h.Stock.Calls);
    }

    [Fact]
    public async Task CreateAsync_RestockWithFreshStock_UsesBackInStockWordingWithoutAWarningAsync()
    {
        (Guid productId, Guid variantId) = _h.AddProduct();
        _h.SetShopify(variantId, 5);
        _h.Inventory.Available = Result.Success(2);
        var request = new CreateSocialDraftRequest(SocialSourceType.Product, productId, variantId, SocialTemplate.ProductRestock);

        Result<SocialDraftPreview> preview = await _h.Service.PreviewAsync(request, Owner, Ct);
        Result<Guid> created = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.Equal(AvailabilityState.Available, preview.Value.Availability);
        Assert.Empty(preview.Value.Warnings);
        Assert.Contains("back in stock", preview.Value.FacebookCaption, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("back in stock", _h.Drafts.Drafts[created.Value].InstagramCaption, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(variantId, _h.Drafts.Drafts[created.Value].VariantId);
    }

    [Theory]
    [InlineData(StockCase.ShopifyZero)]
    [InlineData(StockCase.LocalZero)]
    [InlineData(StockCase.Stale)]
    [InlineData(StockCase.Unknown)]
    [InlineData(StockCase.ShopifyReadThrows)]
    [InlineData(StockCase.WorkshopReadFails)]
    public async Task CreateAsync_RestockWithoutSellableStock_WritesASpotlightAndWarnsAsync(StockCase stockCase)
    {
        (Guid productId, Guid variantId) = _h.AddProduct();
        ArrangeStock(variantId, stockCase);
        var request = new CreateSocialDraftRequest(SocialSourceType.Product, productId, variantId, SocialTemplate.ProductRestock);

        Result<SocialDraftPreview> preview = await _h.Service.PreviewAsync(request, Owner, Ct);
        Result<Guid> created = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.True(preview.IsSuccess);
        Assert.NotEqual(AvailabilityState.Available, preview.Value.Availability);
        SocialDraftWarning warning = Assert.Single(preview.Value.Warnings);
        Assert.Equal(SocialDraftService.SpotlightWarningCode, warning.Code);
        Assert.True(created.IsSuccess);
        SocialDraft stored = _h.Drafts.Drafts[created.Value];
        foreach (string caption in new[] { stored.FacebookCaption, stored.InstagramCaption })
        {
            Assert.Contains("Spotlight", caption, StringComparison.Ordinal);
            Assert.DoesNotContain("back in stock", caption, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("restocked", caption, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("available now", caption, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task CreateAsync_ProductRestockWithoutAVariant_IsRejectedBeforeAnyReadAsync()
    {
        (Guid productId, _) = _h.AddProduct();
        var request = new CreateSocialDraftRequest(SocialSourceType.Product, productId, null, SocialTemplate.ProductRestock);

        Result<Guid> result = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _h.Sources.ReadCalls);
        Assert.Equal(0, _h.Drafts.InsertCalls);
    }

    [Fact]
    public async Task CreateAsync_ProductRestockWithAVariantOfAnotherProduct_IsRejectedAsync()
    {
        (Guid productId, _) = _h.AddProduct();
        var request = new CreateSocialDraftRequest(SocialSourceType.Product, productId, Guid.NewGuid(), SocialTemplate.ProductRestock);

        Result<Guid> result = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _h.Drafts.InsertCalls);
        Assert.Equal(0, _h.Stock.Calls);
    }

    [Fact]
    public async Task CreateAsync_ReaderAnswersForADifferentVariant_IsRejectedAsync()
    {
        (Guid productId, Guid variantId) = _h.AddProduct();
        _h.Sources.OverrideVariantId = Guid.NewGuid();
        var request = new CreateSocialDraftRequest(SocialSourceType.Product, productId, variantId, SocialTemplate.ProductRestock);

        Result<Guid> result = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _h.Drafts.InsertCalls);
    }

    [Fact]
    public async Task CreateAsync_TemplateThatDoesNotFitTheSource_IsRejectedAsync()
    {
        Guid eventId = _h.AddEvent();
        var request = new CreateSocialDraftRequest(SocialSourceType.Event, eventId, null, SocialTemplate.BehindTheScenes);

        Result<Guid> result = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _h.Drafts.InsertCalls);
    }

    [Fact]
    public async Task CreateAsync_SourceMissing_IsNotFoundAndStoresNothingAsync()
    {
        var request = new CreateSocialDraftRequest(SocialSourceType.Event, Guid.NewGuid(), null, SocialTemplate.MarketAnnouncement);

        Result<Guid> result = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Equal(0, _h.Drafts.InsertCalls);
    }

    [Fact]
    public async Task CreateAsync_MissingKey_IsRejectedAsync()
    {
        Guid eventId = _h.AddEvent();
        var request = new CreateSocialDraftRequest(SocialSourceType.Event, eventId, null, SocialTemplate.MarketAnnouncement);

        Result<Guid> result = await _h.Service.CreateAsync(request, " ", Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _h.Drafts.InsertCalls);
    }

    [Fact]
    public async Task CreateAsync_SameKeyAndPayload_ReplaysTheFirstDraftAsync()
    {
        Guid eventId = _h.AddEvent();
        var request = new CreateSocialDraftRequest(SocialSourceType.Event, eventId, null, SocialTemplate.MarketAnnouncement);

        Result<Guid> first = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);
        Result<Guid> second = await _h.Service.CreateAsync(request, "key-1", Owner, Ct);

        Assert.Equal(first.Value, second.Value);
        Assert.Equal(1, _h.Drafts.InsertCalls);
    }

    [Fact]
    public async Task CreateAsync_SameKeyDifferentPayload_IsAnIdempotencyConflictAsync()
    {
        Guid eventId = _h.AddEvent();
        Guid otherEventId = _h.AddEvent("Other Market");
        await _h.Service.CreateAsync(
            new CreateSocialDraftRequest(SocialSourceType.Event, eventId, null, SocialTemplate.MarketAnnouncement), "key-1", Owner, Ct);

        Result<Guid> second = await _h.Service.CreateAsync(
            new CreateSocialDraftRequest(SocialSourceType.Event, otherEventId, null, SocialTemplate.MarketAnnouncement), "key-1", Owner, Ct);

        Assert.Equal(ErrorCode.IdempotencyConflict, second.Error.Code);
        Assert.Equal(1, _h.Drafts.InsertCalls);
    }

    [Fact]
    public async Task PreviewAsync_StoresNothingAndTouchesNoPhotoStoreAsync()
    {
        Guid eventId = _h.AddEvent();
        var request = new CreateSocialDraftRequest(SocialSourceType.Event, eventId, null, SocialTemplate.MarketAnnouncement);

        Result<SocialDraftPreview> preview = await _h.Service.PreviewAsync(request, Owner, Ct);

        Assert.True(preview.IsSuccess);
        Assert.Contains("Holiday Market", preview.Value.FacebookCaption, StringComparison.Ordinal);
        Assert.Null(preview.Value.Availability);
        Assert.Equal(0, _h.Drafts.InsertCalls);
        Assert.Empty(_h.Drafts.Drafts);
        Assert.Equal(0, _h.Photos.Calls);
    }

    [Fact]
    public async Task ListAsync_Owner_PassesFilterAndPagingToTheStoreAsync()
    {
        _h.SeedDraft();
        var page = new PageRequest(2, 10);

        Result<Page<SocialDraftSummary>> result = await _h.Service.ListAsync(SocialDraftFilter.NeedsAction, page, Owner, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(SocialDraftFilter.NeedsAction, _h.Drafts.LastFilter);
        Assert.Equal(page, _h.Drafts.LastPage);
    }

    [Fact]
    public async Task ListAsync_UnknownFilter_IsRejectedAsync()
    {
        Result<Page<SocialDraftSummary>> result = await _h.Service.ListAsync((SocialDraftFilter)99, PageRequest.Default, Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Null(_h.Drafts.LastFilter);
    }

    [Theory]
    [InlineData(null, SocialDraftFilter.All, true)]
    [InlineData("all", SocialDraftFilter.All, true)]
    [InlineData("Needs-Action", SocialDraftFilter.NeedsAction, true)]
    [InlineData("done", SocialDraftFilter.Done, true)]
    [InlineData("later", SocialDraftFilter.All, false)]
    public void TryParse_StatusText_MapsToTheFilter(string? text, SocialDraftFilter expected, bool recognized)
    {
        bool ok = SocialDraftFilterParser.TryParse(text, out SocialDraftFilter filter);

        Assert.Equal(recognized, ok);
        Assert.Equal(expected, filter);
    }

    [Fact]
    public async Task GetAsync_SourceFactsChanged_ReportsWarningsAndLeavesCaptionsAloneAsync()
    {
        (Guid eventId, SocialDraft draft) = SeedEventDraft();
        _h.Sources.Set(SocialSourceType.Event, eventId, new SocialSourceInfo(SocialPlannerHarness.EventFacts("Winter Market"), "Winter Market", null, null));

        Result<SocialDraftDetails> result = await _h.Service.GetAsync(draft.Id, Owner, Ct);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.SourceExists);
        Assert.Contains(result.Value.Warnings, warning => warning.Code == nameof(SocialWarningCode.EventNameChanged));
        Assert.Equal("fb text", _h.Drafts.Drafts[draft.Id].FacebookCaption);
        Assert.Equal("ig text", _h.Drafts.Drafts[draft.Id].InstagramCaption);
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
    }

    [Fact]
    public async Task GetAsync_NothingChanged_HasNoWarningsAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result<SocialDraftDetails> result = await _h.Service.GetAsync(draft.Id, Owner, Ct);

        Assert.Empty(result.Value.Warnings);
    }

    [Fact]
    public async Task GetAsync_UnknownDraft_IsNotFoundAsync()
    {
        Result<SocialDraftDetails> result = await _h.Service.GetAsync(Guid.NewGuid(), Owner, Ct);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task GetAsync_SourceDisappeared_ReportsSourceMissingWithoutFailingAsync()
    {
        (Guid eventId, SocialDraft draft) = SeedEventDraft();
        _h.Sources.Remove(SocialSourceType.Event, eventId);

        Result<SocialDraftDetails> result = await _h.Service.GetAsync(draft.Id, Owner, Ct);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.SourceExists);
        Assert.Equal(nameof(SocialWarningCode.SourceMissing), Assert.Single(result.Value.Warnings).Code);
    }

    [Fact]
    public async Task GetWarningsAsync_SourceDisappeared_ReportsSourceMissingAsync()
    {
        (Guid eventId, SocialDraft draft) = SeedEventDraft();
        _h.Sources.Remove(SocialSourceType.Event, eventId);

        Result<IReadOnlyList<SocialDraftWarning>> result = await _h.Service.GetWarningsAsync(draft.Id, Owner, Ct);

        Assert.Equal(nameof(SocialWarningCode.SourceMissing), Assert.Single(result.Value).Code);
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
    }

    [Fact]
    public async Task GetAsync_RestockDraftMadeWithoutStock_KeepsShowingTheSpotlightWarningAsync()
    {
        (Guid productId, Guid variantId) = _h.AddProduct();
        _h.SetShopify(variantId, 0);
        _h.Inventory.Available = Result.Success(3);
        Result<Guid> created = await _h.Service.CreateAsync(
            new CreateSocialDraftRequest(SocialSourceType.Product, productId, variantId, SocialTemplate.ProductRestock), "key-1", Owner, Ct);

        Result<SocialDraftDetails> result = await _h.Service.GetAsync(created.Value, Owner, Ct);

        Assert.Equal(SocialDraftService.SpotlightWarningCode, Assert.Single(result.Value.Warnings).Code);
    }

    [Fact]
    public async Task GetAsync_StockBecomesAvailableAfterASpotlightDraft_WarnsOfTheAvailabilityChangeAsync()
    {
        (Guid productId, Guid variantId) = _h.AddProduct();
        _h.SetShopify(variantId, 0);
        _h.Inventory.Available = Result.Success(3);
        Result<Guid> created = await _h.Service.CreateAsync(
            new CreateSocialDraftRequest(SocialSourceType.Product, productId, variantId, SocialTemplate.ProductRestock), "key-1", Owner, Ct);
        _h.SetShopify(variantId, 4);
        string captionBefore = _h.Drafts.Drafts[created.Value].FacebookCaption;

        Result<SocialDraftDetails> result = await _h.Service.GetAsync(created.Value, Owner, Ct);

        Assert.Contains(result.Value.Warnings, warning => warning.Code == nameof(SocialWarningCode.AvailabilityChanged));
        Assert.Equal(captionBefore, _h.Drafts.Drafts[created.Value].FacebookCaption);
    }

    [Fact]
    public async Task UpdateAsync_ChangesOnlyCaptionsAndTargetDateAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);
        SocialDraft before = FakeSocialDraftStore.Copy(_h.Drafts.Drafts[draft.Id]);

        Result<string> result = await _h.Service.UpdateAsync(
            draft.Id, new UpdateSocialDraftRequest("new fb", "new ig", new DateOnly(2027, 1, 2)), ETag.Encode(before.RowVersion), Owner, Ct);

        Assert.True(result.IsSuccess);
        SocialDraft after = _h.Drafts.Drafts[draft.Id];
        Assert.Equal("new fb", after.FacebookCaption);
        Assert.Equal("new ig", after.InstagramCaption);
        Assert.Equal(new DateOnly(2027, 1, 2), after.TargetDate);
        AssertNonContentFieldsUnchanged(before, after, includeStatus: true, includeSnapshot: true, includeTargetDate: false);
        Assert.Equal(ETag.Encode(after.RowVersion), result.Value);
        Assert.Single(_h.Drafts.Photos[draft.Id]);
    }

    [Fact]
    public async Task UpdateAsync_StaleVersion_IsRejectedAndChangesNothingAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        string oldTag = ETag.Encode(_h.Drafts.Drafts[draft.Id].RowVersion);
        await _h.Service.UpdateAsync(draft.Id, new UpdateSocialDraftRequest("first", "first", null), oldTag, Owner, Ct);

        Result<string> stale = await _h.Service.UpdateAsync(
            draft.Id, new UpdateSocialDraftRequest("second", "second", null), oldTag, Owner, Ct);

        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
        Assert.Equal("first", _h.Drafts.Drafts[draft.Id].FacebookCaption);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    public async Task UpdateAsync_MissingOrMalformedVersion_IsStaleWithoutAWriteAsync(string? eTag)
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result<string> result = await _h.Service.UpdateAsync(draft.Id, new UpdateSocialDraftRequest("a", "b", null), eTag, Owner, Ct);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
    }

    [Fact]
    public async Task UpdateAsync_OverlongCaption_IsRejectedAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        string tag = ETag.Encode(_h.Drafts.Drafts[draft.Id].RowVersion);
        string tooLong = new('x', SocialDraftService.MaxCaptionLength + 1);

        Result<string> result = await _h.Service.UpdateAsync(draft.Id, new UpdateSocialDraftRequest(tooLong, "b", null), tag, Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
    }

    [Fact]
    public async Task SetChannelStatusAsync_Facebook_LeavesInstagramCaptionsAndPhotosUnchangedAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        _h.Drafts.Drafts[draft.Id].FacebookStatus = SocialChannelStatus.Draft;
        _h.Drafts.Drafts[draft.Id].FacebookPostUrl = null;
        _h.Drafts.SeedPhoto(draft.Id, null, "u1");
        SocialDraft before = FakeSocialDraftStore.Copy(_h.Drafts.Drafts[draft.Id]);

        Result<string> result = await _h.Service.SetChannelStatusAsync(
            draft.Id,
            SocialChannel.Facebook,
            SocialChannelStatus.Published,
            " https://www.facebook.com/page/posts/9 ",
            ETag.Encode(before.RowVersion),
            Owner,
            Ct);

        Assert.True(result.IsSuccess);
        SocialDraft after = _h.Drafts.Drafts[draft.Id];
        Assert.Equal(SocialChannelStatus.Published, after.FacebookStatus);
        Assert.Equal("https://www.facebook.com/page/posts/9", after.FacebookPostUrl);
        Assert.Equal(SocialPlannerHarness.Now, after.FacebookStatusChangedAtUtc);
        Assert.Equal(before.InstagramStatus, after.InstagramStatus);
        Assert.Equal(before.InstagramPostUrl, after.InstagramPostUrl);
        Assert.Equal(before.InstagramStatusChangedAtUtc, after.InstagramStatusChangedAtUtc);
        Assert.Equal(before.FacebookCaption, after.FacebookCaption);
        Assert.Equal(before.InstagramCaption, after.InstagramCaption);
        Assert.Equal(before.TargetDate, after.TargetDate);
        Assert.Equal(before.FactsSnapshot, after.FactsSnapshot);
        Assert.Single(_h.Drafts.Photos[draft.Id]);
    }

    [Fact]
    public async Task SetChannelStatusAsync_BackToDraft_ClearsThatChannelsUrlOnlyAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result<string> result = await _h.Service.SetChannelStatusAsync(
            draft.Id,
            SocialChannel.Instagram,
            SocialChannelStatus.Draft,
            "https://instagram.com/p/ignored",
            ETag.Encode(_h.Drafts.Drafts[draft.Id].RowVersion),
            Owner,
            Ct);

        Assert.True(result.IsSuccess);
        SocialDraft after = _h.Drafts.Drafts[draft.Id];
        Assert.Equal(SocialChannelStatus.Draft, after.InstagramStatus);
        Assert.Null(after.InstagramPostUrl);
        Assert.Equal(SocialChannelStatus.Scheduled, after.FacebookStatus);
        Assert.Equal("https://facebook.com/p/1", after.FacebookPostUrl);
    }

    [Theory]
    [InlineData("http://facebook.com/p/1")]
    [InlineData("not a url")]
    [InlineData("javascript:alert(1)")]
    public async Task SetChannelStatusAsync_InvalidPostUrl_IsRejectedWithoutAWriteAsync(string url)
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result<string> result = await _h.Service.SetChannelStatusAsync(
            draft.Id,
            SocialChannel.Facebook,
            SocialChannelStatus.Published,
            url,
            ETag.Encode(_h.Drafts.Drafts[draft.Id].RowVersion),
            Owner,
            Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
    }

    [Fact]
    public async Task SetChannelStatusAsync_StaleVersion_IsRejectedAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result<string> result = await _h.Service.SetChannelStatusAsync(
            draft.Id, SocialChannel.Facebook, SocialChannelStatus.Published, null, ETag.Encode(new byte[8]), Owner, Ct);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Equal(SocialChannelStatus.Scheduled, _h.Drafts.Drafts[draft.Id].FacebookStatus);
    }

    [Fact]
    public async Task RefreshAsync_ReplacesBothCaptionsAndTheSnapshotFromCurrentFactsAsync()
    {
        (Guid eventId, SocialDraft draft) = SeedEventDraft();
        _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);
        SocialPublicFacts changed = SocialPlannerHarness.EventFacts("Winter Market");
        _h.Sources.Set(SocialSourceType.Event, eventId, new SocialSourceInfo(changed, "Winter Market", null, null));
        SocialDraft before = FakeSocialDraftStore.Copy(_h.Drafts.Drafts[draft.Id]);

        Result<string> result = await _h.Service.RefreshAsync(draft.Id, ETag.Encode(before.RowVersion), Owner, Ct);

        Assert.True(result.IsSuccess);
        SocialDraft after = _h.Drafts.Drafts[draft.Id];
        Assert.Equal(SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, changed, SocialChannel.Facebook), after.FacebookCaption);
        Assert.Equal(SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, changed, SocialChannel.Instagram), after.InstagramCaption);
        Assert.True(SocialFactsSnapshotSerializer.TryDeserialize(after.FactsSnapshot, out SocialPublicFacts? snapshot));
        Assert.Equal(changed, snapshot);
        AssertNonContentFieldsUnchanged(before, after, includeStatus: true, includeSnapshot: false);
        Assert.Single(_h.Drafts.Photos[draft.Id]);

        Result<SocialDraftDetails> reopened = await _h.Service.GetAsync(draft.Id, Owner, Ct);
        Assert.Empty(reopened.Value.Warnings);
    }

    [Fact]
    public async Task RefreshAsync_StaleVersion_ChangesNothingAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result<string> result = await _h.Service.RefreshAsync(draft.Id, ETag.Encode(new byte[8]), Owner, Ct);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Equal("fb text", _h.Drafts.Drafts[draft.Id].FacebookCaption);
    }

    [Fact]
    public async Task RefreshAsync_SourceDisappeared_IsNotFoundAndKeepsTheCaptionsAsync()
    {
        (Guid eventId, SocialDraft draft) = SeedEventDraft();
        _h.Sources.Remove(SocialSourceType.Event, eventId);

        Result<string> result = await _h.Service.RefreshAsync(draft.Id, ETag.Encode(_h.Drafts.Drafts[draft.Id].RowVersion), Owner, Ct);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Equal("fb text", _h.Drafts.Drafts[draft.Id].FacebookCaption);
    }

    [Fact]
    public async Task AddLibraryPhotoAsync_EligiblePhoto_AddsAReferenceAtTheEndWithoutTouchingTheDraftRowAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);
        Guid assetId = Guid.NewGuid();
        _h.Library.Eligible.Add(new SocialLibraryPhoto(assetId, "Booth", "image/png", 99, "sum"));
        byte[] versionBefore = _h.Drafts.Drafts[draft.Id].RowVersion;

        Result<Guid> result = await _h.Service.AddLibraryPhotoAsync(draft.Id, assetId, Owner, Ct);

        Assert.True(result.IsSuccess);
        SocialDraftPhoto added = _h.Drafts.OrderedPhotos(draft.Id)[1];
        Assert.Equal(result.Value, added.Id);
        Assert.Equal(assetId, added.MediaAssetId);
        Assert.Null(added.StorageKey);
        Assert.Equal("image/png", added.MimeType);
        Assert.Equal(1, added.SortOrder);
        Assert.Equal(versionBefore, _h.Drafts.Drafts[draft.Id].RowVersion);
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
    }

    [Fact]
    public async Task AddLibraryPhotoAsync_PhotoNotEligibleForTheDraft_IsRejectedAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result<Guid> result = await _h.Service.AddLibraryPhotoAsync(draft.Id, Guid.NewGuid(), Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(_h.Drafts.Photos[draft.Id]);
    }

    [Fact]
    public async Task AddLibraryPhotoAsync_DraftAlreadyHasTenPhotos_IsRejectedAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        for (int index = 0; index < SocialPhotoOrderPolicy.MaxPhotos; index++)
        {
            _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);
        }

        Guid assetId = Guid.NewGuid();
        _h.Library.Eligible.Add(new SocialLibraryPhoto(assetId, null, "image/jpeg", 1, "sum"));

        Result<Guid> result = await _h.Service.AddLibraryPhotoAsync(draft.Id, assetId, Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Contains("at most 10", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(SocialPhotoOrderPolicy.MaxPhotos, _h.Drafts.Photos[draft.Id].Count);
    }

    [Fact]
    public async Task UploadPhotosAsync_ValidFile_StoresItPrivatelyAndAddsARowAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        byte[] versionBefore = _h.Drafts.Drafts[draft.Id].RowVersion;

        Result<IReadOnlyList<Guid>> result = await _h.Service.UploadPhotosAsync(
            draft.Id, [SocialPlannerHarness.Upload("image/webp")], "up-1", Owner, Ct);

        Assert.True(result.IsSuccess);
        SocialDraftPhoto row = Assert.Single(_h.Drafts.Photos[draft.Id]);
        Assert.Equal(Assert.Single(result.Value), row.Id);
        Assert.Equal("key-1", row.StorageKey);
        Assert.Null(row.MediaAssetId);
        Assert.Equal("image/webp", row.MimeType);
        Assert.Equal(0, row.SortOrder);
        Assert.Equal(versionBefore, _h.Drafts.Drafts[draft.Id].RowVersion);
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
    }

    [Fact]
    public async Task UploadPhotosAsync_SameKeyAgain_ReplaysWithoutASecondFileAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result<IReadOnlyList<Guid>> first = await _h.Service.UploadPhotosAsync(
            draft.Id, [SocialPlannerHarness.Upload()], "up-1", Owner, Ct);
        Result<IReadOnlyList<Guid>> second = await _h.Service.UploadPhotosAsync(
            draft.Id, [SocialPlannerHarness.Upload()], "up-1", Owner, Ct);

        Assert.Equal(first.Value, second.Value);
        Assert.Single(_h.Photos.Saved);
        Assert.Single(_h.Drafts.Photos[draft.Id]);
    }

    [Fact]
    public async Task UploadPhotosAsync_StoreRejectsTheFile_AddsNoRowAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        _h.Photos.SaveFailure = Result.Failure<StoredMedia>(ErrorCode.UploadRejected, "Not an image.");

        Result<IReadOnlyList<Guid>> result = await _h.Service.UploadPhotosAsync(
            draft.Id, [SocialPlannerHarness.Upload()], "up-1", Owner, Ct);

        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
        Assert.Empty(_h.Drafts.Photos[draft.Id]);
        Assert.Empty(_h.Photos.Saved);
    }

    [Fact]
    public async Task UploadPhotosAsync_RowInsertFails_DeletesTheStoredFileAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        _h.Drafts.AddPhotoFailure = Result.Failure(ErrorCode.Validation, "A draft can hold at most 10 photos.");

        Result<IReadOnlyList<Guid>> result = await _h.Service.UploadPhotosAsync(
            draft.Id, [SocialPlannerHarness.Upload()], "up-1", Owner, Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(_h.Photos.Saved, _h.Photos.Deleted);
        Assert.Empty(_h.Drafts.Photos[draft.Id]);
    }

    [Fact]
    public async Task UploadPhotosAsync_MoreThanTenFiles_IsRejectedBeforeAnythingIsStoredAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        MediaUpload[] uploads = [.. Enumerable.Range(0, SocialPhotoOrderPolicy.MaxPhotos + 1).Select(_ => SocialPlannerHarness.Upload())];

        Result<IReadOnlyList<Guid>> result = await _h.Service.UploadPhotosAsync(draft.Id, uploads, "up-1", Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _h.Photos.Calls);
    }

    [Fact]
    public async Task UploadPhotosAsync_WouldExceedTheLimitWithExistingPhotos_IsRejectedBeforeAnythingIsStoredAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        for (int index = 0; index < 9; index++)
        {
            _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);
        }

        Result<IReadOnlyList<Guid>> result = await _h.Service.UploadPhotosAsync(
            draft.Id, [SocialPlannerHarness.Upload(), SocialPlannerHarness.Upload()], "up-1", Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _h.Photos.Calls);
        Assert.Equal(9, _h.Drafts.Photos[draft.Id].Count);
    }

    [Fact]
    public async Task ReorderPhotosAsync_Permutation_SetsTheOrderWithoutTouchingTheDraftRowAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        SocialDraftPhoto a = _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);
        SocialDraftPhoto b = _h.Drafts.SeedPhoto(draft.Id, null, "u1");
        SocialDraftPhoto c = _h.Drafts.SeedPhoto(draft.Id, null, "u2");

        Result result = await _h.Service.ReorderPhotosAsync(draft.Id, [c.Id, a.Id, b.Id], Owner, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal([c.Id, a.Id, b.Id], _h.Drafts.OrderedPhotos(draft.Id).Select(photo => photo.Id));
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
    }

    [Fact]
    public async Task ReorderPhotosAsync_NotAPermutation_FailsAndKeepsTheOrderAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        SocialDraftPhoto a = _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);
        SocialDraftPhoto b = _h.Drafts.SeedPhoto(draft.Id, null, "u1");

        Result missing = await _h.Service.ReorderPhotosAsync(draft.Id, [b.Id], Owner, Ct);
        Result foreign = await _h.Service.ReorderPhotosAsync(draft.Id, [b.Id, Guid.NewGuid()], Owner, Ct);
        Result duplicate = await _h.Service.ReorderPhotosAsync(draft.Id, [b.Id, b.Id], Owner, Ct);

        // There is no Conflict error code yet, so the policy's Validation failure is returned (see the task report).
        Assert.Equal(ErrorCode.Validation, missing.Error.Code);
        Assert.Equal(ErrorCode.Validation, foreign.Error.Code);
        Assert.Equal(ErrorCode.Validation, duplicate.Error.Code);
        Assert.Equal([a.Id, b.Id], _h.Drafts.OrderedPhotos(draft.Id).Select(photo => photo.Id));
    }

    [Fact]
    public async Task RemovePhotoAsync_Upload_DeletesItsFileAndClosesTheGapAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        SocialDraftPhoto first = _h.Drafts.SeedPhoto(draft.Id, null, "u1");
        SocialDraftPhoto second = _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);

        Result result = await _h.Service.RemovePhotoAsync(draft.Id, first.Id, Owner, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(["u1"], _h.Photos.Deleted);
        SocialDraftPhoto remaining = Assert.Single(_h.Drafts.Photos[draft.Id]);
        Assert.Equal(second.Id, remaining.Id);
        Assert.Equal(0, remaining.SortOrder);
        Assert.Equal(0, _h.Drafts.DraftRowWrites);
    }

    [Fact]
    public async Task RemovePhotoAsync_LibraryPhoto_DeletesNoFileAndNoMediaAssetAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        SocialDraftPhoto library = _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);

        Result result = await _h.Service.RemovePhotoAsync(draft.Id, library.Id, Owner, Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(_h.Drafts.Photos[draft.Id]);
        Assert.Empty(_h.Photos.Deleted);
        Assert.Equal(0, _h.Photos.Calls);
        Assert.Empty(_h.Library.Opened);
    }

    [Fact]
    public async Task RemovePhotoAsync_PhotoNotOnTheDraft_IsNotFoundAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result result = await _h.Service.RemovePhotoAsync(draft.Id, Guid.NewGuid(), Owner, Ct);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task OpenPhotoAsync_ReturnsTheBytesWithAnOrderedFileNameAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);
        SocialDraftPhoto upload = _h.Drafts.SeedPhoto(draft.Id, null, "u1", "image/png");

        Result<SocialPhotoFile> result = await _h.Service.OpenPhotoAsync(draft.Id, upload.Id, Owner, Ct);

        Assert.True(result.IsSuccess);
        using SocialPhotoFile file = result.Value;
        Assert.Equal("02-holiday-market.png", file.FileName);
        Assert.Equal(2, file.Position);
        Assert.Equal(["u1"], _h.Photos.Opened);
        Assert.DoesNotContain("IMG_0001", file.FileName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAllPhotosAsync_ReturnsEveryPhotoInSortOrderWithOrderedNamesAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        SocialDraftPhoto library = _h.Drafts.SeedPhoto(draft.Id, Guid.NewGuid(), null);
        SocialDraftPhoto upload = _h.Drafts.SeedPhoto(draft.Id, null, "u1", "image/png");
        library.SortOrder = 1;
        upload.SortOrder = 0;

        Result<IReadOnlyList<SocialPhotoFile>> result = await _h.Service.OpenAllPhotosAsync(draft.Id, Owner, Ct);

        Assert.True(result.IsSuccess);
        try
        {
            Assert.Equal(["01-holiday-market.png", "02-holiday-market.jpg"], result.Value.Select(file => file.FileName));
            Assert.Equal(library.MediaAssetId, Assert.Single(_h.Library.Opened));
        }
        finally
        {
            foreach (SocialPhotoFile file in result.Value)
            {
                file.Dispose();
            }
        }
    }

    [Fact]
    public async Task OpenAllPhotosAsync_NoPhotos_IsRejectedAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();

        Result<IReadOnlyList<SocialPhotoFile>> result = await _h.Service.OpenAllPhotosAsync(draft.Id, Owner, Ct);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task ListLibraryPhotosAsync_ReturnsTheReadersEligiblePhotosAsync()
    {
        (_, SocialDraft draft) = SeedEventDraft();
        _h.Library.Eligible.Add(new SocialLibraryPhoto(Guid.NewGuid(), "Booth", "image/jpeg", 5, "sum"));

        Result<IReadOnlyList<SocialLibraryPhoto>> result = await _h.Service.ListLibraryPhotosAsync(draft.Id, Owner, Ct);

        Assert.Single(result.Value);
    }

    private static ErrorCode? Code(Result result) => result.IsFailure ? result.Error.Code : null;

    private static ErrorCode? Code<T>(Result<T> result) => result.IsFailure ? result.Error.Code : null;

    private static void AssertNonContentFieldsUnchanged(SocialDraft before, SocialDraft after, bool includeStatus, bool includeSnapshot, bool includeTargetDate = true)
    {
        Assert.Equal(before.SourceType, after.SourceType);
        Assert.Equal(before.SourceId, after.SourceId);
        Assert.Equal(before.VariantId, after.VariantId);
        Assert.Equal(before.Template, after.Template);
        Assert.Equal(before.SourceLabel, after.SourceLabel);
        if (includeTargetDate)
        {
            Assert.Equal(before.TargetDate, after.TargetDate);
        }

        if (includeStatus)
        {
            Assert.Equal(before.FacebookStatus, after.FacebookStatus);
            Assert.Equal(before.InstagramStatus, after.InstagramStatus);
            Assert.Equal(before.FacebookPostUrl, after.FacebookPostUrl);
            Assert.Equal(before.InstagramPostUrl, after.InstagramPostUrl);
            Assert.Equal(before.FacebookStatusChangedAtUtc, after.FacebookStatusChangedAtUtc);
            Assert.Equal(before.InstagramStatusChangedAtUtc, after.InstagramStatusChangedAtUtc);
        }

        if (includeSnapshot)
        {
            Assert.Equal(before.FactsSnapshot, after.FactsSnapshot);
        }
    }

    private (Guid EventId, SocialDraft Draft) SeedEventDraft()
    {
        Guid eventId = _h.AddEvent();
        SocialDraft draft = _h.SeedDraft(SocialSourceType.Event, SocialTemplate.MarketAnnouncement, eventId);
        return (eventId, draft);
    }

    private void ArrangeStock(Guid variantId, StockCase stockCase)
    {
        _h.Inventory.Available = Result.Success(3);
        switch (stockCase)
        {
            case StockCase.ShopifyZero:
                _h.SetShopify(variantId, 0);
                break;
            case StockCase.LocalZero:
                _h.SetShopify(variantId, 5);
                _h.Inventory.Available = Result.Success(0);
                break;
            case StockCase.Stale:
                _h.SetShopify(variantId, 5, age: TimeSpan.FromHours(48));
                break;
            case StockCase.Unknown:
                _h.Stock.Item = new VariantFulfillmentStock(variantId, null, StockUnknownReason.VariantNotLinked, null);
                break;
            case StockCase.ShopifyReadThrows:
                _h.Stock.Failure = new InvalidOperationException("Shopify is down.");
                break;
            case StockCase.WorkshopReadFails:
                _h.SetShopify(variantId, 5);
                _h.Inventory.Available = Result.Failure<int>(ErrorCode.NotFound, "No balance.");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(stockCase));
        }
    }
}
