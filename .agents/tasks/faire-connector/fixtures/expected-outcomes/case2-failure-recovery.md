# Case 2: Multi-Page Sync Failure and Recovery

## Scenario
1. Initial sync: Page 1 succeeds (2 orders), page 2 fails (HTTP 500 or timeout)
2. Verify failure state: error logged, snapshot preserved
3. Clean retry: Single-page response with 3 orders
4. Verify no duplicates

## Expected Behavior: Transactional vs Incremental Sync

### Implementation Decision Required

**Option A: Transactional (All-or-Nothing)**
- Sync wraps all pages in a single database transaction
- If page 2 fails, page 1 orders are rolled back
- Database state unchanged after partial failure
- Clean retry inserts all 3 orders

**Option B: Incremental (Commit Per Page)**
- Each page commits independently
- If page 2 fails, page 1 orders remain in database
- Clean retry upserts orders (2 existing, 1 new)
- Duplicate prevention by OrderNumber + Source

**Recommended:** Option A (Transactional) for consistency  
**Document:** Which option is implemented in Faire sync code

## Expected State After Partial Failure

### FaireOrderSyncState Table

```sql
SELECT 
    LastSuccessfulSyncUtc,
    LastAttemptUtc,
    LastErrorMessage,
    LastErrorAtUtc
FROM FaireOrderSyncStates
WHERE Id = @syncStateId;
```

**Expected Result:**
| LastSuccessfulSyncUtc | LastAttemptUtc | LastErrorMessage | LastErrorAtUtc |
|----------------------|----------------|------------------|----------------|
| {previous-success} | {failure-time} | Failed to fetch page 2: Internal Server Error | {failure-time} |

**Key Assertions:**
- ✓ LastSuccessfulSyncUtc unchanged (last fully successful sync timestamp)
- ✓ LastAttemptUtc updated to failure time
- ✓ LastErrorMessage contains descriptive error (no API keys or sensitive data)
- ✓ LastErrorAtUtc set to failure timestamp

### FaireOrders Table (If Transactional)

```sql
SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber IN ('ORDER-001', 'ORDER-002');
-- Expected: 0 (rollback occurred)
```

### FaireOrders Table (If Incremental)

```sql
SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber IN ('ORDER-001', 'ORDER-002');
-- Expected: 2 (page 1 committed before page 2 failed)
```

### Application Logs

**Expected Log Entries:**
```
[Information] Faire order sync started
[Information] Fetched page 1: 2 orders
[Warning] Failed to fetch page 2: HttpRequestException - 500 Internal Server Error
[Error] Faire order sync failed: Failed to fetch page 2: Internal Server Error
```

**Sensitive Data NOT Logged:**
- ✗ API key values
- ✗ Full HTTP request/response bodies (may contain PII)
- ✓ Order counts, page numbers, error codes (OK)

## Expected State After Clean Retry

### FaireOrderSyncState Table

```sql
SELECT 
    LastSuccessfulSyncUtc,
    LastAttemptUtc,
    LastErrorMessage,
    LastErrorAtUtc
FROM FaireOrderSyncStates
WHERE Id = @syncStateId;
```

**Expected Result:**
| LastSuccessfulSyncUtc | LastAttemptUtc | LastErrorMessage | LastErrorAtUtc |
|----------------------|----------------|------------------|----------------|
| {retry-success-time} | {retry-success-time} | NULL or {preserved} | {failure-time} |

**Key Assertions:**
- ✓ LastSuccessfulSyncUtc updated to retry completion time
- ✓ LastAttemptUtc updated to retry completion time
- ✓ LastErrorMessage either cleared (NULL) or preserved for history
- ✓ LastErrorAtUtc unchanged (preserves last error time for history)

### FaireOrders Table

```sql
SELECT OrderNumber, COUNT(*) AS Count
FROM FaireOrders
WHERE OrderNumber IN ('ORDER-001', 'ORDER-002', 'ORDER-003')
GROUP BY OrderNumber
ORDER BY OrderNumber;
```

**Expected Result:**
| OrderNumber | Count |
|-------------|-------|
| ORDER-001 | 1 |
| ORDER-002 | 1 |
| ORDER-003 | 1 |

**Key Assertions:**
- ✓ All 3 orders present
- ✓ No duplicates (each OrderNumber appears once)
- ✓ ORDER-003 inserted (from retry)
- ✓ ORDER-001 and ORDER-002 either inserted (transactional) or upserted (incremental)

### Orders Screen

**Expected:**
- **Total open Faire orders:** 3
- **Order numbers visible:** ORDER-001, ORDER-002, ORDER-003
- **Sync status indicator:** "Last synced: 1 minute ago" or similar
- **No error banner** (failure cleared after successful retry)

### Application Logs (Retry)

**Expected Log Entries:**
```
[Information] Faire order sync started
[Information] Fetched page 1: 3 orders
[Information] Faire order sync completed: 3 orders processed, 3 new, 0 updated
[Information] Sync state updated: last successful sync at {timestamp}
```

## Verification SQL Queries

### 1. No Duplicates Check
```sql
SELECT OrderNumber, COUNT(*) AS DuplicateCount
FROM FaireOrders
WHERE OrderNumber IN ('ORDER-001', 'ORDER-002', 'ORDER-003')
GROUP BY OrderNumber
HAVING COUNT(*) > 1;
-- Expected: 0 rows
```

### 2. All Orders Present Check
```sql
SELECT COUNT(DISTINCT OrderNumber) AS UniqueOrderCount
FROM FaireOrders
WHERE OrderNumber IN ('ORDER-001', 'ORDER-002', 'ORDER-003');
-- Expected: 3
```

### 3. Failure Logged Check
```sql
SELECT 
    LastErrorMessage,
    LastErrorAtUtc
FROM FaireOrderSyncStates
WHERE LastErrorMessage IS NOT NULL;
-- Expected: 1 row with failure details
```

### 4. Retry Success Check
```sql
SELECT 
    LastSuccessfulSyncUtc,
    LastAttemptUtc
FROM FaireOrderSyncStates
WHERE LastSuccessfulSyncUtc >= @retryStartTime;
-- Expected: 1 row (sync succeeded after retry)
```

## Test Implementation Notes

1. **Page 1 Success:** Inject fake HTTP handler returning `order-page1-success.json` for first request
2. **Page 2 Failure:** Throw `HttpRequestException` with 500 status or `TaskCanceledException` for timeout
3. **Verify Failure State:** Query FaireOrderSyncStates, assert LastErrorMessage not null
4. **Clean Retry:** Inject fake HTTP handler returning `order-retry-complete.json` (single page, 3 orders)
5. **Verify No Duplicates:** Query FaireOrders, assert each OrderNumber appears once

### Fake HTTP Handler Example

```csharp
public class FakeFaireHttpHandler : HttpMessageHandler
{
    private int _requestCount = 0;
    
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, 
        CancellationToken cancellationToken)
    {
        _requestCount++;
        
        if (_requestCount == 1)
        {
            // Page 1: success
            return Task.FromResult(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(File.ReadAllText("order-page1-success.json"))
            });
        }
        
        if (_requestCount == 2)
        {
            // Page 2: fail
            throw new HttpRequestException("500 Internal Server Error");
        }
        
        // Clean retry: success
        return Task.FromResult(new HttpResponseMessage
        {
            StatusCode = HttpStatusCode.OK,
            Content = new StringContent(File.ReadAllText("order-retry-complete.json"))
        });
    }
}
```

## Success Criteria

✓ Partial failure logged with descriptive error message  
✓ No sensitive data (API keys, PII) in error logs  
✓ Last successful sync timestamp unchanged after failure  
✓ Database state consistent (either rolled back or partial commit, no corruption)  
✓ Clean retry succeeds without duplicates  
✓ All 3 orders present after retry  
✓ Sync status updated to successful after retry  
✓ Application remains operational after failure (no crash, no stuck state)
