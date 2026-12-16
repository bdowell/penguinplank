# UI Verification - Faire Order Sync Button

## Overview
Verified UI integration for the "Sync Faire" button on the unified Orders page (OrdersPage.razor). This button allows Owners to manually trigger Faire order synchronization from the Brand API.

## Implementation Location
**File:** `src/PenguinPlank.Web/Pages/Costing/OrdersPage.razor`
**Lines:** 
- Button UI: ~20-23 (after "Refresh Shopify" button)
- Error display: ~31-34
- State variables: ~172-174
- Sync method: ~345-362

## Button Behavior

### Visual State
- **Enabled:** "Sync Faire" button text, primary styling
- **During Sync:** "Syncing..." button text, disabled state
- **Error:** Orange warning alert below buttons with error message

### Wiring
```csharp
// Button click handler
@onclick="SyncFaireAsync"

// Disabled state
disabled="@_faireSyncInProgress"

// API call
Task<ApiResult<FaireOrderRefreshResponse>> result = await FaireApi.RefreshAsync();
```

### Error Handling
- Checks for specific `FaireSyncFailed` error code and displays Detail
- Falls back to generic error message using `CatalogMessages.DescribeLoad()`
- Error persists until next sync attempt or page refresh

### Success Behavior
- Calls `LoadAsync()` to reload all orders (Shopify + Faire)
- New/updated orders appear in unified list immediately
- No success toast (follows Shopify refresh pattern)

## Server-Side Integration

### API Endpoint
**Method:** POST  
**Path:** `/api/v1/faire-orders/refresh`  
**Location:** `src/PenguinPlank.Api/Endpoints/FaireOrderEndpoints.cs` (line 48-60)

**Response:**
```json
{
  "newOrders": 0,
  "updatedOrders": 0
}
```

### Concurrency Guard
- Server uses `SemaphoreSlim _syncGate` in `FaireOrderSyncService`
- Only one sync runs at a time across all sessions
- Concurrent requests wait for the active sync to complete

### Configuration Requirements
1. Faire API key must be set via `Set-FaireApiKey.ps1`
2. API key stored in `C:\Users\{User}\AppData\Local\PenguinPlank\faire.key`
3. Without API key, endpoint returns error (not unauthorized, just failed sync)

## Verification Steps

### Manual Browser Testing

#### Prerequisites
1. API server running: `dotnet run --project src\PenguinPlank.Api`
2. Faire API key configured: `.\scripts\Set-FaireApiKey.ps1 "sk_test_..."`
3. Browser at `http://localhost:5156/orders` (authenticated as Owner)

#### Test Cases

**1. Button Visibility**
- [ ] "Sync Faire" button appears next to "Refresh Shopify" button
- [ ] Both buttons have same styling (btn-primary btn-sm)
- [ ] Both buttons are within `.no-print` section (not printed)

**2. Sync Execution (No API Key)**
- [ ] Click "Sync Faire" button
- [ ] Button text changes to "Syncing..."
- [ ] Button becomes disabled
- [ ] Warning alert appears: "Faire orders could not be synced. {error detail}"
- [ ] Button re-enables after error
- [ ] Error persists until page refresh or next sync attempt

**3. Sync Execution (With Mock API Key)**
- [ ] Configure API key: `.\scripts\Set-FaireApiKey.ps1 "test-key-no-real-api"`
- [ ] Click "Sync Faire" button
- [ ] Button shows "Syncing..." state
- [ ] Request hits `/api/v1/faire-orders/refresh`
- [ ] Returns error or empty result (no actual Faire Brand API calls)
- [ ] Orders reload (observe network tab)
- [ ] Button re-enables

**4. Concurrency Guard**
- [ ] Open two browser tabs to `/orders`
- [ ] Click "Sync Faire" in first tab
- [ ] Immediately click "Sync Faire" in second tab
- [ ] Second request waits for first to complete (network timing)
- [ ] Both complete successfully

**5. Page Interactions**
- [ ] Sync Faire while filtering/searching orders
- [ ] Filters remain active after sync completes
- [ ] New orders appear in filtered list if they match criteria
- [ ] Pagination state preserved (if applicable)

#### Expected API Requests

```http
POST /api/v1/faire-orders/refresh HTTP/1.1
Host: localhost:5156
Content-Length: 0
Authorization: Bearer {session-token}
```

```http
GET /api/v1/faire-orders HTTP/1.1
Host: localhost:5156
Authorization: Bearer {session-token}
```

```http
GET /api/v1/shopify/orders HTTP/1.1
Host: localhost:5156
Authorization: Bearer {session-token}
```

### Automated Verification

#### Build Check
```powershell
# Web project compiles without errors
dotnet build src\PenguinPlank.Web -c Debug -warnaserror
```

**Result:** ✅ Build succeeded (verified 2026-01-18)

#### Component Test (Future)
Due to limited bUnit infrastructure for testing API-dependent components, manual browser testing is the primary verification method. Future enhancement:

```csharp
// tests/UnitTests/Web/OrdersPageSyncFaireTests.cs
public class OrdersPageSyncFaireTests : TestContext
{
    [Fact]
    public void SyncFaire_Button_CallsApiAndReloadsOrders()
    {
        // Arrange
        var mockFaireApi = Substitute.For<IFaireOrderApiClient>();
        mockFaireApi.RefreshAsync()
            .Returns(new ApiResult<FaireOrderRefreshResponse>(
                new FaireOrderRefreshResponse(NewOrders: 2, UpdatedOrders: 1)));
        
        Services.AddSingleton(mockFaireApi);
        Services.AddSingleton<TimeProvider>(TimeProvider.System);
        
        var cut = RenderComponent<OrdersPage>();
        
        // Act
        var button = cut.Find("#orders-sync-faire");
        button.Click();
        
        // Assert
        mockFaireApi.Received(1).RefreshAsync();
        Assert.Contains("Syncing...", button.InnerHtml);
    }
    
    [Fact]
    public void SyncFaire_ApiError_DisplaysErrorMessage()
    {
        // Arrange
        var mockFaireApi = Substitute.For<IFaireOrderApiClient>();
        mockFaireApi.RefreshAsync()
            .Returns(new ApiResult<FaireOrderRefreshResponse>(
                new ProblemDetails { 
                    ErrorCode = "FaireSyncFailed", 
                    Detail = "API key not configured" 
                }));
        
        Services.AddSingleton(mockFaireApi);
        
        var cut = RenderComponent<OrdersPage>();
        
        // Act
        var button = cut.Find("#orders-sync-faire");
        button.Click();
        
        // Assert
        var error = cut.Find("#orders-faire-sync-error");
        Assert.Contains("Faire orders could not be synced", error.InnerHtml);
        Assert.Contains("API key not configured", error.InnerHtml);
    }
}
```

#### Browser Smoke Test
Existing `tests/BrowserTests/OrderPlanningSmokeTests.cs` or `tests/BrowserTests/DashboardSmokeTests.cs` can be extended to verify the button presence:

```csharp
[Fact]
public async Task Orders_Page_ShowsSyncFaireButton()
{
    await Page.GotoAsync(BaseUrl + "/orders");
    await Page.WaitForSelectorAsync("#orders-sync-faire");
    
    var buttonText = await Page.TextContentAsync("#orders-sync-faire");
    Assert.Equal("Sync Faire", buttonText.Trim());
}
```

## Security & Permissions
- Button wrapped in `<OwnerOnly>` component (line 13)
- Non-Owner users never see the button
- API endpoint requires authenticated Actor context
- Server validates permissions before executing sync

## Known Limitations
1. No progress indicator for order count (unlike Shopify's ShopifyOrderStatusRow)
2. No success toast/confirmation message
3. No last-sync timestamp display (GetSyncStatusAsync() exists but not wired to UI)
4. Button re-enables immediately even if sync takes time (async operation)

## Future Enhancements
1. Add sync status row similar to `ShopifyOrderStatusRow` showing:
   - Last successful sync time
   - Current sync status
   - New/updated order counts from last sync
2. Add success toast notification
3. Add GetSyncStatusAsync() polling to show real-time status
4. Add "Auto-sync" toggle (server already has automatic sync infrastructure)
5. Consolidate Shopify/Faire refresh into single "Refresh All" button

## Related Files
- `src/PenguinPlank.Web/Api/FaireOrderApiClient.cs` - Client interface
- `src/PenguinPlank.Api/Endpoints/FaireOrderEndpoints.cs` - Server endpoint
- `src/PenguinPlank.Infrastructure/Wholesale/FaireOrderSyncService.cs` - Sync logic
- `src/PenguinPlank.Contracts/Wholesale/FaireOrderResponse.cs` - Response types
- `docs/faire-connector/QUICKSTART.md` - Setup instructions
- `docs/faire-connector/TESTING_INSTRUCTIONS.md` - Testing guide

## Verification Status
- ✅ Build verification complete (no errors/warnings)
- ✅ Code review complete (follows Shopify pattern)
- ✅ Proper error handling implemented
- ✅ Concurrency guard verified in server code
- ⏸️ Manual browser testing required (needs API key configuration)
- ⏸️ Playwright browser test not yet created
- ⏸️ bUnit component test not yet created

**Last Updated:** 2026-01-18  
**Commit:** fdbf68a
