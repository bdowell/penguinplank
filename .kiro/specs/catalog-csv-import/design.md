# Design Document

## Overview

This document is the design for the **Catalog CSV Import and Catalog Create Forms** spec. It realizes the approved requirements (`requirements.md`, 21 requirements, approved by the Owner) on top of the implemented Phase A code, and follows the project coding standards (`.kiro/steering/coding-standards.md`). It reuses the real Phase A seams rather than inventing parallel ones: `ICatalogWriter`, `ICatalogReader`, `ICatalogVariantStore`, `IEntityMappingStore`, `IdempotencyPipeline`, `IAuditSink`, `IConcurrentUpdateExecutor`, the `ProductExternalRef` and `VariantExternalRef` entities, `ErrorCode` with `ErrorCodeHttpMapping`, `AntiforgeryGuard`, the `OwnerOnly` policy, the `costly` rate-limit policy, and the typed `ApiRequestSender` and `CatalogEditSession` on the Blazor side.

The spec closes three gaps:

1. **CSV import (Requirements 1 to 13, 18, 21).** An Owner uploads a standard Shopify product export, reviews a stored preview (create, update, unchanged, skipped, error, with field differences and a per-Type tracking table), confirms, and applies atomically. The apply is idempotent, audited, and never touches internal-only data.
2. **Create forms (Requirements 14 to 16).** Blazor forms for Product, ProductVariant, and ProductPiece that call the existing typed client create methods.
3. **Variant name (Requirement 20).** One additive nullable `ProductVariants.Name` column carried through Application, Contracts, API, and the forms.

### Design approach in one paragraph

The import is a pipeline of **pure functions** with side effects only at the two ends. Bytes become text (`CsvDecoder`), text becomes retained records (`CsvParser`), records become candidates (`ImportCandidateMapper`), and candidates plus current catalog facts become an `ImportPlan` (`ImportPlanner`). None of these touch a database, clock, file, or HTTP type. Application use cases load the facts through narrow boundaries, call the pure functions, and persist the result (`IImportPreviewStore`). Apply recomputes the plan inside one database transaction, verifies it against what the Owner previewed (`ImportPlanVerifier`), and writes through the **existing** catalog write path so every manual-entry rule applies unchanged.

### Key design decisions

| # | Decision | Rationale |
|---|---|---|
| D1 | Pure import logic lives in a new `PenguinPlank.Domain.CatalogImport` namespace (parser, writer, HTML converter, key builder, mapper, planner, verifier). | Matches where Phase A put pure policies (`SkuPolicy`, `DimensionPolicy`). Domain has no I/O dependency, and the code uses only BCL types (`System.Net.WebUtility`, `System.Text`). |
| D2 | The preview upload is a **raw request body** (`text/csv`, bytes) with options in the query string, not multipart form data. | Allows a `Content-Length` pre-check and a bounded streaming read that stops at the limit (Requirement 1.1, 1.8), avoids `IFormFile` disk buffering, and is trivial to test. The browser sends the `InputFile` stream through `StreamContent`. |
| D3 | The preview stores **two compressed blobs** in a separate table: the retained-column records and the computed plan. Metadata (hash, counts, expiry, decisions) stays in the header row. Expiry deletes the blobs and keeps the header. | Satisfies Requirements 7.14, 7.16, and 13.9. The plan is cached for fast paging and recomputed from the stored records whenever a decision changes. |
| D4 | External keys are **namespaced**: `p:{handle}` for products and `v:{handle}\|{opt1}\|{opt2}\|{opt3}` for variants, lowercased and escaped. | `EntityMappings` has one unique index on (Platform, Account, ExternalId) shared by every owner type. Without a prefix, a product with handle `x` and a "Default Title" variant could collide. |
| D5 | Apply runs in **one explicit transaction** owned by an Application boundary (`ITransactionRunner`). The existing stores already call `SaveChanges` per operation on the shared scoped `DbContext`, so an ambient transaction makes them atomic together. | Same technique `EfWorkLeaseStore` uses, and the coding standard requires explicit transaction ownership in a use-case boundary. |
| D6 | Import **updates read the current record and resend every unchanged field.** | `UpdateVariantRequest` and `UpdateProductRequest` replace all editable fields. Sending only price and barcode would clear wholesale price, finish, dimensions, care profile, and internal notes. |
| D7 | Apply uses the existing `ICatalogWriter` for products and variants, not a bulk insert path. | Requirements 8.7 and 8.16 demand identical rules to manual entry. The cost (one uniqueness snapshot per variant create) is measured by a performance test with a documented fallback seam. |
| D8 | The CSV writer has an explicit `NeutralizeFormulas` option. Round-trip is proven with it off, and the error report is written with it on. | Requirements 2.15 (exact round trip) and 2.16 (prefix a quote, parser does not remove it) conflict for text beginning with `=`, `+`, `-`, `@`, tab, or CR. See "Reconciling Requirements 2.15 and 2.16". |
| D10 | Every mutating catalog route (`POST`, `PATCH`, `PUT`, `DELETE`: product, variant, piece, and care profile create and update) and every mutating media route (upload `POST /api/v1/media`, metadata `PATCH /api/v1/media/{id}`, and any future `PUT` or `DELETE`) call `AntiforgeryGuard.ValidateAsync` before any work. This is part of this spec and is done before the Create forms. | The Create forms and the edit forms mutate through the catalog endpoints, and the guard is the project's CSRF defense for mutating cookie-authenticated requests. The media endpoints have the same gap (upload opts out with `DisableAntiforgery()` and the metadata `PATCH` has no guard), so they are fixed together. The Blazor catalog client already sends the token. The client has no media screen, so only test helpers that call the media routes (Playwright `MediaAccessSmokeTests` and the restore acceptance test upload helper) must start sending the token. Staff and Owner behavior is otherwise unchanged. |
| D9 | `AuditChange` gains an optional, allowlisted `PermittedDetails` map. | Requirement 12.2 needs the Import_Run identifier and Requirement 20.6 needs old and new Variant_Name in the summary. The current `AuditChange` is names-only by design. See "Audit". |

### Findings in the Phase A code that shaped the design

These are facts verified in the repository. Each has a stated consequence.

| Finding | Consequence |
|---|---|
| `SkuPolicy` checks presence and uniqueness only. It has **no format rule**. | Requirements 3.14 and 4.4 mention "SkuPolicy format". The import applies `SkuPolicy.ValidateUnique` plus the 64-character column limit, and adds no new format rule so that imported and hand-typed SKUs follow the same rules. The Requirement 3.14 hint uses a separate heuristic (`ImportSkuHint`) that only chooses a message. |
| `CatalogWriter.UpdateVariantAsync` and `UpdateProductAsync` replace all fields. | Decision D6. |
| `CreateVariantUseCase` loads all SKUs and barcodes for every create. | Decision D7 and a performance test. |
| `EfEntityMappingStore.MapAsync` and the catalog stores call `SaveChanges` themselves. | Decision D5. |
| `ProductVariant` has **no publication state column**. `NewVariantRecord.PublicationState` is documented but not persisted. | Requirement 10.1 holds structurally for variants (they have nothing to publish) and by `PublicationPolicy.InitialState` for products. The import adds no publication path. |
| The catalog and media mutating endpoints (`POST`/`PATCH`) do not call `AntiforgeryGuard`; media upload explicitly calls `DisableAntiforgery()`. The Integrations and Administration endpoints do call the guard. | Import endpoints call `AntiforgeryGuard.ValidateAsync` (Requirement 13.4). The catalog and media mutating routes are fixed in this spec (decision D10), as an early task before the forms are built. |
| `AuditSaveChangesInterceptor` adds a names-only entry for every tracked change, in addition to explicit sink entries. | Import audit entries are explicit, additional, and carry the run identifier. They do not replace the interceptor trail. |
| There is no writer for `ProductExternalRef` or `VariantExternalRef`. | New narrow boundary `IExternalReferenceStore`. |

---

## Architecture

### Layered placement

```mermaid
graph TD
    Web["Web (Blazor WASM)<br/>Create forms, ImportPage, ImportApiClient"]
    Contracts["Contracts<br/>CatalogImport DTOs, Name on variant DTOs"]
    Api["Api<br/>CatalogImportEndpoints, ImportUploadReader, retention hosted service"]
    App["Application.CatalogImport<br/>use cases + boundaries"]
    Domain["Domain.CatalogImport<br/>pure parser, mapper, planner, verifier"]
    Infra["Infrastructure.CatalogImport<br/>EF stores, transaction runner, migration"]
    Existing["Existing Phase A seams<br/>ICatalogWriter, ICatalogReader, IEntityMappingStore,<br/>IdempotencyPipeline, IAuditSink"]
    DB[("SQL Server")]

    Web -->|HTTP JSON + raw CSV| Api
    Web --> Contracts
    Api --> Contracts
    Api --> App
    App --> Domain
    App --> Existing
    Infra --> App
    Infra --> Domain
    Infra --> DB
    Api -->|composition root| Infra
```

### The pure pipeline

```mermaid
graph LR
    B["bytes"] -->|CsvDecoder| T["text"]
    T -->|CsvParser + retained-column projection| R["CsvParseResult<br/>retained records, record errors"]
    R -->|ShopifyRecordReader| S["typed ShopifyRecord list"]
    S -->|ImportCandidateMapper| C["ImportCandidates<br/>products, variants, messages"]
    C -->|ImportPlanner + ImportCatalogFacts + ImportDecisions| P["ImportPlan"]
    P -->|ImportPlanVerifier| V["stale-row check at apply"]
    P -->|ImportReportBuilder + CsvWriter| E["error report CSV"]
```

Every arrow is a pure function over ordinary values. The only inputs that vary with the outside world (`ImportCatalogFacts`, `ImportDecisions`, `ImportOptions`, `CsvLimits`) are explicit parameters.

### Preview sequence

```mermaid
sequenceDiagram
    participant C as Browser (Owner)
    participant A as API endpoint
    participant U as CreateImportPreviewUseCase
    participant D as Domain pipeline (pure)
    participant F as IImportCatalogFactsReader
    participant S as IImportPreviewStore
    C->>A: POST /api/v1/catalog-imports/previews (raw CSV, Idempotency-Key, CSRF)
    A->>A: OwnerOnly, CSRF, Content-Length check, bounded read, SHA-256
    A->>U: ExecuteAsync(bytes, fileName, options, actor)
    U->>D: Decode, Parse, Map
    alt file-level rejection
        D-->>U: ImportFileError
        U-->>A: Failure(ImportFileRejected)
    else parsed
        U->>F: LoadAsync(platform, account)
        F-->>U: ImportCatalogFacts
        U->>D: ImportPlanner.Plan(candidates, facts, options, decisions)
        D-->>U: ImportPlan
        U->>S: SaveAsync(header, records blob, plan blob)
        U-->>A: preview summary
    end
    A-->>C: 201 ImportPreviewResponse (ETag)
```

### Apply sequence

```mermaid
sequenceDiagram
    participant C as Browser (Owner)
    participant A as API endpoint
    participant I as IdempotencyPipeline
    participant U as ApplyImportPreviewUseCase
    participant T as ITransactionRunner
    participant W as ICatalogWriter / IEntityMappingStore / IExternalReferenceStore
    C->>A: POST .../previews/{id}/apply (Idempotency-Key, CSRF, expected counts)
    A->>I: ExecuteAsync(key, caller, "ApplyCatalogImport", payloadHash)
    I->>U: command (once per key)
    U->>U: load preview, check expiry, pure precondition checks
    U->>T: RunAsync(work)
    T->>T: BEGIN TRANSACTION
    T->>U: work
    U->>U: claim preview (Active to Applying, row lock)
    U->>U: recompute plan, ImportPlanVerifier.Compare
    alt stale or counts differ
        U-->>T: Failure(ImportStalePreview)
    else matches
        U->>W: create/update products and variants, mappings, external refs
        U->>U: write audit entries, ImportRun row, mark Applied, delete blobs
        U-->>T: Success(run)
    end
    alt Success
        T->>T: COMMIT
    else Failure or exception
        T->>T: ROLLBACK, ChangeTracker.Clear()
        T->>U: failure audit entry saved in a new unit of work
    end
    U-->>I: CommandExecution(result, ResultRef = runId)
    I-->>A: result
    A-->>C: 200 ImportRunResponse or ProblemDetails
```

### Where each rule is decided

| Rule family | Decided in | Tested with |
|---|---|---|
| Decoding, CSV syntax, limits, retained columns | `CsvDecoder`, `CsvParser` (Domain, pure) | Unit tests, properties |
| Grouping, normalization, validation, Variant_Name, External_Key | `ImportCandidateMapper`, `ImportKeyBuilder`, `HtmlToPlainText` (Domain, pure) | Unit tests, properties |
| Matching, suggestions, differences, outcomes | `ImportPlanner` (Domain, pure) | Unit tests, properties against an in-memory catalog model |
| Stale detection, apply preconditions | `ImportPlanVerifier`, `ImportApplyPreconditions` (Domain, pure) | Properties |
| Orchestration, transactions, idempotency, audit | Application use cases with injected boundaries | Unit tests with fakes, real-SQL integration tests |
| SQL uniqueness, rowversion, rollback, retention | EF stores and configurations | Real SQL Server integration tests |
| HTTP mapping, authorization, CSRF, limits | `CatalogImportEndpoints` (thin) | API tests |

---

## Components and Interfaces

### Domain: pure import functions (`PenguinPlank.Domain.CatalogImport`)

All types are immutable records or static classes. None performs I/O, reads a clock, or touches ambient state.

```csharp
public sealed record CsvLimits(
    int MaxFileBytes, int MaxRecords, int MaxColumns, int MaxFieldLength);   // 10_485_760, 10_000, 250, 65_536 by default

public static class CsvDecoder
{
    // Removes a UTF-8 BOM, rejects UTF-16/UTF-32 BOMs, rejects invalid UTF-8 (no replacement characters).
    public static ImportFileResult<string> Decode(ReadOnlySpan<byte> bytes);
}

public sealed record CsvRecord(int RecordNumber, int LineNumber, IReadOnlyList<string?> Values);   // values aligned to retained columns only

public sealed record CsvRecordError(int RecordNumber, int LineNumber, string Code, string Description);

public sealed record CsvParseResult(
    CsvHeader Header,                              // all header names in order, plus which ones were retained
    IReadOnlyList<CsvRecord> Records,              // good records, retained columns only
    IReadOnlyList<CsvRecordError> RecordErrors,    // bad records that were skipped (2.4, 2.5)
    int EmptyRecordCount);

public static class CsvParser
{
    // retain == null keeps every column (used by the round-trip tests and the writer pairing).
    public static ImportFileResult<CsvParseResult> Parse(string text, CsvLimits limits, Func<string, bool>? retain);
}

public sealed record CsvTable(IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Records);

public static class CsvWriter
{
    public static string Format(CsvTable table, bool neutralizeFormulas);
}
```

`ImportFileResult<T>` is the module's typed result for **file-level** failures (the whole file is rejected). Its error carries a stable `ImportFileErrorCode` (`Empty`, `NoDataRecords`, `Encoding`, `TooManyRecords`, `TooManyColumns`, `FieldTooLong`, `UnclosedQuote`, `DuplicateColumn`, `MissingRequiredColumn`), the limit, the value found, and the Record_Number, Line_Number, and column where applicable. `CsvParser` stops scanning at the first file-level violation (Requirement 1.8) and returns no partial records.

```csharp
public static class ShopifyColumns
{
    // Retained_Columns by normalized header name (trimmed, case-insensitive): Handle, Title, Body (HTML), Type, Status,
    // Option1..3 Name, Option1..3 Value, Variant SKU, Variant Price, Variant Barcodes, Image Src, Published.
    public static bool IsRetained(string header);
    public static bool IsMetafield(string header);          // "Name (product.metafields.ns.key)" or "(variant.metafields...)"
}

public sealed record ShopifyRecord(
    int RecordNumber, int LineNumber,
    string? Handle, string? Title, string? BodyHtml, string? Type, string? Status,
    string?[] OptionNames, string?[] OptionValues,                   // length 3
    string? VariantSku, string? VariantPrice, string? VariantBarcodes, string? ImageSrc, string? Published);

public static class ShopifyRecordReader
{
    public static IReadOnlyList<ShopifyRecord> Read(CsvParseResult parsed);
}
```

`Cost per item` is not in `IsRetained`, so `CsvParser` never stores it (Requirement 2.11). The parser evaluates `retain` once per header column and then skips unretained cells as each record is read.

```csharp
public static class HtmlToPlainText
{
    // Requirement 4.2: drop script/style content, block boundaries to line breaks, "- " for li,
    // remove all other tags and attributes, decode entities once, NBSP to space, collapse 3+ line breaks to 2, trim.
    public static string Convert(string? html);
}

public static class ImportKeyBuilder
{
    public const int MaxLength = 200;
    public static string Normalize(string value);                             // trim, collapse nothing else, ToLowerInvariant
    public static string ProductKey(string handle);                            // "p:" + escaped
    public static string VariantKey(string handle, IReadOnlyList<string> optionValues);   // "v:" + escaped parts joined by '|'
}

public static class VariantNameBuilder
{
    public const int MaxLength = 200;
    public static string? Build(IReadOnlyList<string?> optionValues);          // null for the single "Default Title"
}

public static class TypeTrackingSuggestion
{
    public const string NoTypeLabel = "(no type)";
    public static string TypeKey(string? shopifyType);                          // trimmed, lowercased; blank -> "(no type)"
    public static TrackingMode Suggest(string? shopifyType);                    // Serialized if ends with "board" or equals "charcuterie"
}
```

`ImportKeyBuilder` escapes `\` as `\\` and `|` as `\|` inside each part before joining, so two different option tuples can never produce one key. A variant's `Default Title` value is kept as a normal part, so a key stays stable whether or not the Variant_Name is empty. A Shopify identifier column, when present, bypasses derivation: the key is `p:id:{value}` or `v:id:{value}` (Requirement 11.6).

```csharp
public sealed record ImportMessage(
    string Code, ImportSeverity Severity, int RecordNumber, int LineNumber, string? Column, string Description);

public sealed record ProductCandidate(
    string Handle, string ExternalKey, string? Title, string? Description, string? ShopifyType,
    string? Status, bool IsArchived, int FirstRecordNumber, IReadOnlyList<string> OptionNames,
    IReadOnlyList<VariantCandidate> Variants, IReadOnlyList<ImportMessage> Messages);

public sealed record VariantCandidate(
    int RecordNumber, int LineNumber, string Sku, string? Barcode, decimal? RetailPrice,
    IReadOnlyList<string> OptionValues, string? VariantName, string ExternalKey,
    IReadOnlyList<ImportMessage> Messages);                                  // Messages with Severity.Error mark the row as Error

public sealed record ImportCandidates(
    IReadOnlyList<ProductCandidate> Products,
    IReadOnlyList<RecordDisposition> Records,       // one per file record, file order: Variant | ImageOnly | Empty | ParseError | HandleError
    IReadOnlyList<string> NotImportedColumns,
    int ImageOnlyRecordCount);

public static class ImportCandidateMapper
{
    public static ImportCandidates Map(IReadOnlyList<ShopifyRecord> records, CsvParseResult parsed, ImportOptions options);
}
```

The mapper implements Requirements 3 and 4. It groups by normalized Handle even when records are not adjacent, takes product-level values from the first record, and emits messages with the stable codes in the catalog below. It never reads Cost per item (it is not in `ShopifyRecord`).

```csharp
public sealed record ImportOptions(string Platform, string Account, string UnitOfMeasure);

public sealed record ImportDecisions(
    bool IncludeArchived,
    IReadOnlyDictionary<string, TrackingMode> TypeTracking,          // key = TypeTrackingSuggestion.TypeKey
    IReadOnlySet<int> AcceptedSuggestions,                            // Record_Numbers
    IReadOnlySet<int> DeclinedSuggestions,
    IReadOnlyDictionary<int, bool> SelectionOverrides);               // Record_Number -> selected (overrides the default)

public sealed record ImportCatalogFacts(
    IReadOnlyList<ExistingProductFact> Products,
    IReadOnlyList<ExistingVariantFact> Variants,
    IReadOnlyList<ExistingMappingFact> Mappings,                      // this connection only, OwnerType Product or ProductVariant
    IReadOnlyList<ExistingExternalRefFact> ExternalRefs);             // Platform = connection platform only

public static class ImportPlanner
{
    public static ImportPlan Plan(
        ImportCandidates candidates, ImportCatalogFacts facts, ImportOptions options, ImportDecisions decisions);
}
```

`ImportPlanner` is the single place that decides outcomes. The ordered rules per file record are in "Planner rules" below. It is a pure function of its four inputs (Requirement 6.12).

```csharp
public static class ImportPlanVerifier
{
    // Rows that are selected in `previewed` and differ in outcome, diffs, or error messages in `recomputed`.
    public static IReadOnlyList<StaleRow> FindStaleRows(
        ImportPlan previewed, ImportPlan recomputed, IReadOnlySet<int> selectedRecordNumbers);
}

public static class ImportApplyPreconditions
{
    public static Result Check(ImportPlan plan, ImportDecisions decisions, ApplyExpectation expected);
    // Unconfirmed Types of selected Creates, count mismatch, nothing selected.
}

public static class ImportSelection
{
    public static IReadOnlySet<int> Resolve(ImportPlan plan, ImportDecisions decisions);   // Creates default on, Updates default off
}

public static class ImportReportBuilder
{
    public static CsvTable Build(ImportPlan plan);    // Record_Number, Line_Number, Handle, SKU, Severity, Code, Column, Description
}

public static class ImportPreviewLifetime
{
    public static DateTimeOffset ExpiresAt(DateTimeOffset createdAtUtc, TimeSpan retention);
    public static bool IsExpired(DateTimeOffset nowUtc, DateTimeOffset expiresAtUtc);   // now >= expiresAt
}

public static class VariantNamePolicy
{
    // Update semantics for Requirement 20.3, 20.4: null = unchanged, blank = clear, else trimmed.
    public static Result<string?> ResolveForUpdate(string? existing, string? requested);
    public static Result<string?> NormalizeForCreate(string? requested);
}
```

### Planner rules

For each record in file order, the planner applies the first matching rule. Product-level facts are computed once per Handle and attached to its first record.

| Order | Condition | Outcome | Message code (severity) |
|---|---|---|---|
| 1 | Record rejected by the parser (quote or field-count error) | Error | `CSV_RECORD_INVALID` (Error) |
| 2 | Record has only empty fields | Skipped | `CSV_RECORD_EMPTY` (Info) |
| 3 | Image-only record | Skipped | `IMAGE_ONLY_RECORD` (Info) |
| 4 | Handle archived on first record and `IncludeArchived` is false | Skipped | `ARCHIVED_HANDLE_SKIPPED` (Info) |
| 5 | Mapper marked the record or its Handle as Error (blank SKU, blank Title on first record, duplicate SKU, duplicate option set, price, length, description over 4,000, option value without option name) | Error | the mapper code (Error) |
| 6 | External key longer than 200 characters | Error | `EXTERNAL_KEY_TOO_LONG` (Error) |
| 7 | Mapping for the variant key exists | Match = mapped variant | none |
| 8 | No mapping; an existing variant already has a mapping to another key of this connection and the same SKU | Error | `SKU_MAPPED_TO_OTHER_KEY` (Error) |
| 9 | No mapping; SKU equals exactly one existing variant | Suggestion. Accepted: match. Declined: Skipped. Pending: Skipped | `SKU_SUGGESTION_PENDING` (Warning) or `SKU_SUGGESTION_DECLINED` (Info) |
| 10 | No mapping and no SKU match | Create | none |
| 11 | Variants of one Handle match two or more different Products, or a matched variant's Product differs from the mapped product | Error on the Handle's matched rows | `HANDLE_SPANS_PRODUCTS` (Error) |
| 12 | Matched record is archived (variant or its Product) | Skipped | `MATCHED_RECORD_ARCHIVED` (Warning) |
| 13 | Barcode equals another existing variant's barcode, or another candidate's barcode (case-sensitive text) | Error | `BARCODE_DUPLICATE` (Error) |
| 14 | An external reference with the key exists and belongs to a different record than the mapping, or exists without a mapping | Error | `EXTERNAL_REF_DIVERGES` (Error) |
| 15 | Matched, Channel_Owned_Fields differ | Update with `FieldDiff` list | `EXTERNAL_REF_MISSING` (Warning) or `EXTERNAL_REF_KEY_DIFFERS` (Warning) when applicable |
| 16 | Matched, no difference | Unchanged | same warnings as above |

Rules 11 to 14 are evaluated after matching and may overwrite the preliminary outcome from rules 7 to 10, so the planner works in two passes: **match**, then **validate and diff**. The Type_Tracking_Table is built from the Shopify_Types of rows whose outcome is Create. The default selection is every Create row; Update rows are unselected (Requirement 7.10).

Matching never reads a Title. Title feeds only the Product-name difference on an already matched product (Requirement 6.15).

### Plan model

```csharp
public enum ImportRowOutcome { Create, Update, Unchanged, Skipped, Error }
public enum ImportSeverity { Info, Warning, Error }

public sealed record FieldDiff(string Field, string? Before, string? After);       // Field: Name | Category | PublicDescription | RetailPrice | Barcode

public sealed record ImportPlanRow(
    int RecordNumber, int LineNumber, string? Handle, string? Sku,
    ImportRowOutcome Outcome, string? ShopifyType, string? VariantName,
    Guid? MatchedProductId, Guid? MatchedVariantId, SkuSuggestion? Suggestion,
    ProductDisposition ProductDisposition,             // CreateNew | UseExisting(productId) | NotApplicable
    IReadOnlyList<FieldDiff> ProductDiffs,             // only on the first record of a Handle
    IReadOnlyList<FieldDiff> VariantDiffs,
    string ProductKey, string? VariantKey,
    bool NeedsExternalRef,
    IReadOnlyList<ImportMessage> Messages);

public sealed record TypeTrackingRow(string TypeKey, string DisplayType, int VariantCount, TrackingMode Suggested);

public sealed record ImportPlan(
    IReadOnlyList<ImportPlanRow> Rows,
    IReadOnlyList<TypeTrackingRow> TypeTable,
    IReadOnlyDictionary<ImportRowOutcome, int> OutcomeCounts,
    IReadOnlyDictionary<ImportSeverity, int> SeverityCounts,
    int SkippedArchivedHandles, int SkippedArchivedRecords, int ImageOnlyRecords,
    IReadOnlyList<string> NotImportedColumns);
```

`ShopifyType` for each row feeds the Type_Tracking_Table. `ConfirmedTracking` is not part of the plan; it is an `ImportDecisions` input, so a change of decision recomputes the plan and is detected as stale at apply (Requirement 8.15).

### Message code catalog

Stable codes, used in the plan, the error report, tests, and the OpenAPI description.

| Code | Severity | Requirement |
|---|---|---|
| `CSV_RECORD_INVALID` | Error | 2.4, 2.5 |
| `CSV_RECORD_EMPTY` | Info | 2.6 |
| `IMAGE_ONLY_RECORD` | Info | 3.5 |
| `ARCHIVED_HANDLE_SKIPPED` | Info | 3.10 |
| `STATUS_UNRECOGNIZED` | Warning | 3.12 |
| `PRODUCT_VALUE_IGNORED` | Warning | 3.3 |
| `SKU_REQUIRED` | Error | 3.6 |
| `SKU_REQUIRED_HINT` (appended to the description of `SKU_REQUIRED`) | Error | 3.14 |
| `TITLE_REQUIRED` | Error | 3.7 |
| `SKU_DUPLICATE_IN_FILE` | Error | 3.8 |
| `OPTION_SET_DUPLICATE` | Error | 3.9 |
| `OPTION_NAME_MISSING` | Error | 3.16 |
| `TITLE_DUPLICATE_HANDLE_INFO` | Info | 3.15 |
| `PRICE_INVALID` | Error | 4.5, 4.6 |
| `VALUE_TOO_LONG` | Error | 4.7 |
| `DESCRIPTION_TOO_LONG` | Error | 4.8 |
| `VARIANT_NAME_TOO_LONG` | Error | 4.13 |
| `BARCODE_DUPLICATE` | Error | 4.9 |
| `EXTERNAL_KEY_TOO_LONG` | Error | 6.16 |
| `SKU_MAPPED_TO_OTHER_KEY` | Error | 6.5 |
| `SKU_SUGGESTION_PENDING` | Warning | 6.3 |
| `SKU_SUGGESTION_DECLINED` | Info | 6.3 |
| `HANDLE_SPANS_PRODUCTS` | Error | 6.8 |
| `MATCHED_RECORD_ARCHIVED` | Warning | 6.11 |
| `EXTERNAL_REF_MISSING` | Warning | 21.4 |
| `EXTERNAL_REF_KEY_DIFFERS` | Warning | 21.6 |
| `EXTERNAL_REF_DIVERGES` | Error | 21.5 |
| `ALREADY_APPLIED_FILE` | Info | 7.15 |

### Application: boundaries (`PenguinPlank.Application.CatalogImport`)

```csharp
public interface IImportPreviewStore
{
    Task<Guid> SaveAsync(NewImportPreview preview, CancellationToken ct);                       // header + both blobs, one SaveChanges
    Task<StoredImportPreview?> GetAsync(Guid previewId, CancellationToken ct);                   // header only
    Task<ImportContent?> GetContentAsync(Guid previewId, CancellationToken ct);                  // retained records blob
    Task<ImportPlan?> GetPlanAsync(Guid previewId, CancellationToken ct);                        // plan blob
    Task<Result> SaveDecisionsAsync(Guid previewId, string expectedVersion, ImportDecisions decisions,
                                    ImportPlan plan, CancellationToken ct);                      // If-Match on rowversion
    Task<bool> TryClaimForApplyAsync(Guid previewId, CancellationToken ct);                      // UPDATE ... WHERE Status = 'Active'
    Task MarkAppliedAsync(Guid previewId, Guid runId, CancellationToken ct);                     // status + delete blobs
    Task<int> PurgeExpiredAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken ct);     // delete blobs, status Expired
}

public interface IImportCatalogFactsReader
{
    Task<ImportCatalogFacts> LoadAsync(string platform, string account, CancellationToken ct);
}

public interface IExternalReferenceStore
{
    Task AddProductRefAsync(Guid productId, string platform, string externalId, CancellationToken ct);
    Task AddVariantRefAsync(Guid variantId, string platform, string externalId, CancellationToken ct);
}

public interface IImportRunStore
{
    Task AddAsync(NewImportRun run, CancellationToken ct);
    Task<ImportRunRecord?> GetAsync(Guid runId, CancellationToken ct);
    Task<ImportRunRecord?> FindByPreviewAsync(Guid previewId, CancellationToken ct);
    Task<ImportRunRecord?> FindByIdempotencyKeyAsync(string key, CancellationToken ct);
    Task<DateTimeOffset?> FindLastAppliedAsync(Guid connectionId, string fileSha256, CancellationToken ct);
}

public interface IImportConnectionReader
{
    Task<ImportConnection?> GetAsync(Guid connectionId, CancellationToken ct);   // Id, Platform, Account; null if unknown
}

public interface ITransactionRunner
{
    // Commits when the work returns success; rolls back, clears the change tracker, and rethrows on exception;
    // rolls back and returns the failure when the work returns a failed Result.
    Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken ct);
}

public interface IImportFailureAuditor
{
    Task RecordFailedApplyAsync(Guid previewId, string fileSha256, ErrorCode code, ActorContext actor, CancellationToken ct);
}
```

All boundaries are narrow, take a `CancellationToken`, and return typed results for expected failures. No `IQueryable`, `DbContext`, or EF entity crosses them. `IImportConnectionReader` is separate from `IIntegrationConnectionStore` so the import cannot call any mutation on a connection (Requirement 11.5).

### Application: use cases

| Use case | Responsibility | Collaborators (constructor-injected) |
|---|---|---|
| `CreateImportPreviewUseCase` | Decode, parse, map, load facts, plan, store the preview, audit the creation (Requirement 12.6), add the earlier-apply Info message (7.15). | `IImportConnectionReader`, `IImportCatalogFactsReader`, `IImportPreviewStore`, `IImportRunStore`, `IAuditSink`, `IIdentifierGenerator`, `TimeProvider`, `CatalogImportOptions` |
| `UpdateImportDecisionsUseCase` | Validate decisions, recompute the plan from stored content, save decisions and plan under `If-Match`. | store, facts reader, `TimeProvider` |
| `GetImportPreviewUseCase` / `ListImportPreviewRowsUseCase` | Return summary and filtered, paged rows from the stored plan. Return `ImportPreviewNotFound` after expiry. | store, `TimeProvider` |
| `BuildImportReportUseCase` | Build the error report CSV with formula neutralization. | store, `TimeProvider` |
| `ApplyImportPreviewUseCase` | Preconditions, transaction, claim, recompute, verify, execute rows, mappings, references, audit, run record. | `ITransactionRunner`, store, facts reader, `ICatalogWriter`, `ICatalogReader`, `IEntityMappingStore`, `IExternalReferenceStore`, `IImportRunStore`, `IAuditSink`, `IImportFailureAuditor`, `IIdentifierGenerator`, `TimeProvider` |
| `PurgeExpiredImportPreviewsUseCase` | Delete expired blobs and mark previews expired. | store, `TimeProvider`, `CatalogImportOptions` |

`ApplyImportPreviewUseCase` executes selected rows grouped by Handle in file order:

1. **Product.** If the first selected Create row of the Handle has `ProductDisposition = CreateNew`, call `ICatalogWriter.CreateProductAsync` with name, category, and public description, and empty internal notes. Create the Product mapping and `ProductExternalRef` with `ProductKey`. If the disposition is `UseExisting`, reuse the matched product id.
2. **Variant create.** Call `ICatalogWriter.CreateVariantAsync(CreateVariantRequest)` with `ProductId`, `Sku`, the confirmed `TrackingMode` for the row's Type, the chosen `UnitOfMeasure`, `Barcode`, `RetailPrice`, and `Name`. Leave wholesale price, case pack, finish, dimensions, care profile, and wood composition empty. Create the variant mapping and `VariantExternalRef`.
3. **Update.** Read the current record through `ICatalogReader`, build `UpdateVariantRequest` or `UpdateProductRequest` with **all current values** and the changed Channel_Owned_Fields, pass the read `ETagToken` as `ExpectedVersion`, and leave `Name` as `null` (unchanged). A concurrent edit between the read and the write produces `StaleVersion`, which rolls the apply back.
4. **Accepted SKU suggestions.** Create the Product mapping (if absent) and variant mapping with the same external reference rules. Requirement 11.2.
5. **Missing external reference** (Requirement 21.4). Create the reference without touching the mapping.

Mappings go through `IEntityMappingStore.MapAsync` so the platform, account, and external-id uniqueness stays in one place (Requirement 11.3). A `MappingConflict` or any other failed `Result` aborts the transaction.

### Existing Application changes for Variant_Name

| Type | Change |
|---|---|
| `CreateVariantRequest` | `public string? Name { get; init; }` |
| `UpdateVariantRequest` | `public string? Name { get; init; }`. `null` means unchanged. A blank string means clear. |
| `NewVariantRecord` | `public string? Name { get; init; }` |
| `CreateVariantUseCase` | Normalizes with `VariantNamePolicy.NormalizeForCreate` before building the record and rejects more than 200 characters with `ErrorCode.Validation`. |
| `CatalogWriter.UpdateVariantAsync` | Resolves with `VariantNamePolicy.ResolveForUpdate(existing, requested)`. When the name changed, records the audit with `PermittedDetails`. The `ConcurrentUpdateExecutor` already changes the rowversion on any column write, so the ETag changes (Requirement 20.5). |
| `EfCatalogVariantStore.InsertVariantAsync`, `EfCatalogReader` | Map `Name`. |
| `ProductVariantView` | `public string? Name { get; init; }` |
| Projection types (`CatalogVariantView`, `OwnerCatalogVariantView`, `CatalogVariantResponseView`, `OwnerCatalogVariantResponseView`, `CatalogVariantProjector`, `CatalogVariantResponseProjector`) | Pass `Name` through. It is role-safe, so Staff receive it. |

### Existing audit change

`AuditChange` gains an optional `IReadOnlyDictionary<string, string> PermittedDetails`. `AuditEntryFactory.BuildSummary` appends the details in sorted key order as `; Key=Value`. A static `AuditPermittedDetailKeys` allowlist (`ImportRunId`, `VariantName.Old`, `VariantName.New`) is enforced in the `AuditChange` constructor (an unknown key throws `ArgumentException`), so a caller cannot put arbitrary values into the trail. `AuditOperation` gains `ImportCreated = 3` and `ImportUpdated = 4`, which produce actions such as `ProductVariantImportCreated`. The summary column allows 2,000 characters, and the longest import summary is under 200.

### Infrastructure (`PenguinPlank.Infrastructure.CatalogImport`)

| Type | Responsibility |
|---|---|
| `EfImportPreviewStore` | Implements `IImportPreviewStore`. Blobs are gzip-compressed UTF-8 JSON with a `FormatVersion`. `TryClaimForApplyAsync` uses `ExecuteUpdateAsync` with `WHERE Status = 'Active' AND ExpiresAtUtc > @now`. |
| `EfImportCatalogFactsReader` | Loads the narrow fact projections: all variants (`Id`, `ProductId`, `Sku`, `Barcode`, `RetailPrice`, `ActiveFlag`), the products those reference (`Id`, `Name`, `Category`, `PublicDescription`, `ActiveFlag`), all `EntityMappings` for the connection's platform and account with owner type `Product` or `ProductVariant`, and the external references for the platform. The planning envelope is 5,000 variants, so a full narrow read is cheaper and simpler than parameterized `IN` lists (SQL Server caps parameters near 2,100). |
| `EfExternalReferenceStore` | Adds `ProductExternalRef` and `VariantExternalRef` rows to the tracked context. The caller owns `SaveChanges` through the transaction. |
| `EfImportRunStore` | Persists and reads `ImportRun` rows. |
| `EfImportConnectionReader` | Reads `IntegrationConnection` as a no-tracking projection of id, platform, account. |
| `EfTransactionRunner` | `Database.BeginTransactionAsync`, commit on success, rollback plus `ChangeTracker.Clear()` otherwise. Rejects nested use with `InvalidOperationException`. |
| `EfImportFailureAuditor` | Saves the failure `AuditEntry` after the transaction rolled back, in its own `SaveChanges`. |
| `ImportPreviewConfiguration`, `ImportPreviewContentConfiguration`, `ImportRunConfiguration` | EF mappings, indexes, and constraints (see Data Models). |
| `ImportPreviewRetentionHostedService` (Api project) | A `BackgroundService` that calls `PurgeExpiredImportPreviewsUseCase` every `PurgeIntervalMinutes`. Registered the same way as `IntegrationWorkerHostedService`: only when a database connection string is configured. |

### API (`PenguinPlank.Api`)

`CatalogImportEndpoints` maps a thin group under `/api/v1/catalog-imports`, with `.RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)` on the whole group. Staff receive 403 and anonymous callers receive 401 before any handler runs (Requirements 13.1 to 13.3). Every `POST` and `PUT` calls `AntiforgeryGuard.ValidateAsync` first (Requirement 13.4). Preview and apply carry `.RequireRateLimiting(RateLimitingOptions.CostlyPolicyName)` (Requirement 13.7).

| Method and route | Purpose | Success | Notable failures |
|---|---|---|---|
| `POST /previews?connectionId&unitOfMeasure&includeArchived&fileName` | Create a preview from a raw `text/csv` body. Requires `Idempotency-Key`. | 201 `ImportPreviewResponse`, `ETag`, `Location` | 400 validation or `ImportFileRejected`, 413 `UploadRejected`, 409 idempotency conflict |
| `GET /previews/{id}` | Summary, Type_Tracking_Table, decisions, expiry | 200 `ImportPreviewResponse`, `ETag` | 404 `ImportPreviewNotFound` |
| `GET /previews/{id}/rows?outcome&severity&page&pageSize` | Filtered, paged rows in file order | 200 `PagedResponse<ImportPreviewRowResponse>` | 404 |
| `PUT /previews/{id}/decisions` | Replace decisions, recompute. Requires `If-Match` and `Idempotency-Key`. | 200 `ImportPreviewResponse`, new `ETag` | 412 `StaleVersion`, 404 |
| `GET /previews/{id}/report` | Error report CSV (`text/csv`, formulas neutralized) | 200 | 404 |
| `POST /previews/{id}/apply` | Apply selected rows. Requires `Idempotency-Key`. | 200 `ImportRunResponse` | 400 counts or unconfirmed Types, 404, 409 `ImportStalePreview`, `ImportApplyRejected`, `ImportAlreadyApplied`, idempotency conflict |
| `GET /runs/{id}` | Read an Import_Run (used by the client after a lost connection) | 200 `ImportRunResponse` | 404 |

`ImportUploadReader` (API layer, no business logic) reads the body:

1. Reject when `Content-Length` is present and exceeds `MaxFileBytes`, before reading any byte (413).
2. Read `Request.Body` into a `MemoryStream` with a counting wrapper that stops at `MaxFileBytes + 1` bytes and returns the oversize failure (Requirement 1.8). It also sets `IHttpMaxRequestBodySizeFeature.MaxRequestBodySize` to `MaxFileBytes + 1` for this endpoint.
3. Compute SHA-256 over the bytes read. The hash and the options form the idempotency payload hash.

The endpoint maps `Result` to ProblemDetails through the existing `CatalogResults.Problem`, so the stable code and correlation id appear exactly as for other endpoints. `ImportApplyRejected` and `ImportStalePreview` add a ProblemDetails extension `rows` containing at most 200 `{recordNumber, lineNumber, handle, sku, code}` entries and a `rowCount` with the total.

New `ErrorCode` members (never renumbered, per the enum's rule), mapped in `ErrorCodeHttpMapping` and covered by its existing exhaustive-mapping test:

| Member | Value | HTTP | Use |
|---|---|---|---|
| `ImportFileRejected` | 13 | 400 | Whole-file rejection (limits, encoding, header). Detail names limit and value. |
| `ImportPreviewNotFound` | 14 | 404 | Unknown or expired preview (Requirements 7.11, 8.3). |
| `ImportStalePreview` | 15 | 409 | Recomputed rows differ from the preview (8.5, 8.15). |
| `ImportApplyRejected` | 16 | 409 | A selected row failed a catalog rule at apply (8.6). |
| `ImportAlreadyApplied` | 17 | 409 | Preview already applied under another key, or concurrent apply (8.11, 9.4). Carries the original run id. |

The oversize file (Requirement 1.1) reuses `ErrorCode.UploadRejected`, which already maps to 413. Unconfirmed Types, count mismatch, missing key, unknown connection, and non-Shopify connection use `ErrorCode.Validation` (400).

### Contracts (`PenguinPlank.Contracts`)

Existing contracts change only by adding optional members, so older clients keep working (Requirement 20.2).

| Contract | Change |
|---|---|
| `CreateVariantContract` | `string? Name { get; init; }` |
| `UpdateVariantContract` | `string? Name { get; init; }` (omitted or `null` means unchanged, blank means clear) |
| `VariantResponse` | `string? Name { get; init; }` |

New contracts in `PenguinPlank.Contracts.CatalogImport`: `ImportPreviewResponse` (id, fileName, fileSha256, createdAtUtc, expiresAtUtc, connectionId, unitOfMeasure, includeArchived, outcome counts, severity counts, skipped archived handle and record counts, image-only count, `TypeTrackingRowResponse[]`, `NotImportedColumns`, `stockNotImported` statement, `ETag`, `AlreadyAppliedOn`), `ImportPreviewRowResponse` (recordNumber, lineNumber, handle, sku, outcome, shopifyType, variantName, matched ids, `SkuSuggestionResponse?`, `FieldDiffResponse[]`, `ImportMessageResponse[]`, `isSelected`), `ImportDecisionsContract` (includeArchived, `TypeTrackingDecision[]`, accepted and declined suggestion record numbers, selection overrides), `ApplyImportContract` (expected create rows, expected update rows), and `ImportRunResponse` (runId, previewId, counts of products and variants created, updated, unchanged, mappings created, rows not selected, `AppliedAtUtc`). Enum-like values are stable strings, matching the existing contracts.

### Browser client (`PenguinPlank.Web`)

**Create forms (Requirements 14 to 16).**

| Page | Route | Notes |
|---|---|---|
| `ProductCreate.razor` | `/catalog/products/new` | Fields: name (required, 200), category (200), public description (4,000), internal notes (4,000). Text states the product is created in Draft and is not public. |
| `VariantCreate.razor` | `/catalog/variants/new?productId={guid}` | Product selector lists active products only. Fields: Variant_Name (200), SKU (64, required), tracking mode (required, no default), unit of measure (required), barcode (64), dimensions with unit, finish, retail price, wholesale price, case pack, care profile. Text states tracking mode cannot change after stock history exists. |
| `PieceCreate.razor` | `/catalog/pieces/new?variantId={guid}` | Variant selector lists active serialized variants only. Fields: piece code (optional), actual dimensions with unit, finish, production date, story. Text states the piece and story are created in Draft. |

Each page uses a draft class (`ProductCreateDraft`, `VariantCreateDraft`, `PieceCreateDraft`) with `Validate()` and `ToContract()`, mirroring `VariantDraft`. `Validate()` lists every problem in a `role="alert"` region and the page focuses the first invalid field before any request is sent.

A new `CatalogCreateSession<TRequest>` mirrors `CatalogEditSession` without an ETag. It holds the request and its idempotency key after `ApiErrorKind.Connectivity` or `Server`, reuses the key only when the user resubmits an identical request, and never queues a request. A server-reported `DuplicateSku` or `DuplicatePieceCode` (read from `ApiError.ErrorCode`) is shown beside the SKU or piece-code field and focuses it. A `DuplicateBarcode` or archived-product response is shown beside its field. On success the page navigates to the edit page of the created record, where the ETag is loaded.

Entry points: an "Add product" button in `ProductList`, an "Add variant" button in `VariantList` and on `ProductEdit`, an "Add piece" button in `PieceList` and on `VariantEdit` when the variant is serialized. `VariantEdit` and `VariantList` also show `Name`. `VariantDraft` gains `Name` and sends it in `UpdateVariantContract`. `VariantEdit` always sends the current value, so the edit form never silently clears the name.

**Import page (Requirement 17).**

| Component | Responsibility |
|---|---|
| `ImportPage.razor` at `/catalog/import` wrapped in the existing `OwnerOnly` component | State machine: `Idle`, `Uploading`, `Reviewing`, `Confirming`, `Applying`, `Applied`, `ApplyUnknown`, `ApplyRejected`. Staff direct navigation shows the existing "Owner access required" message. |
| `ImportUploadPanel.razor` | Connection selector (from `GET /integrations/connections`, Shopify only), unit of measure (initial "each"), archived checkbox, `InputFile` limited to 10 MiB, limits text. Blocks a larger file client-side with the limit shown and no request. |
| `ImportSummaryPanel.razor` | Counts per outcome and severity, archived and image-only counts, not-imported columns, the statement that stock is not in the file. |
| `ImportTypeTable.razor` | One row per Shopify_Type with count, suggestion, and a radio pair Serialized/Quantity. Nothing is preselected. Apply stays disabled until every row has a choice. |
| `ImportRowList.razor` | Table at wide widths, one card per row at narrow widths, with filters, selection checkboxes (Creates on, Updates off), field-difference view (before and after), Variant_Name per Create row, and accept/decline for suggestions. |
| `ImportConfirmDialog.razor` | States products and variants to create, to update, mappings to create, and that nothing is published. |
| `ImportResultPanel.razor` | Run counts and a link to `catalog/products`. |

A new `ImportApiClient` (`IImportApiClient`) wraps `ApiRequestSender`. `ApiRequestSender` gains `SendBytesAsync<TResponse>(HttpMethod, string path, byte[] body, string contentType, string? idempotencyKey, CancellationToken)` that reuses the CSRF and idempotency-key handling, plus `GetTextAsync` for the report download. The apply call generates one idempotency key per confirmed apply and keeps it in page state. After `ApiErrorKind.Connectivity` the page shows "result unknown" and retries with the **same key**, and also offers `GET /runs/{id}`-based recovery when the run id is known. It never starts a new apply on its own.

`NavigationCatalog` gets a new owner-only item `new("Import catalog", "catalog/import")` placed directly after "Products & Stock". Staff do not receive it, and the API remains the authority (Requirement 13.6).

### Configuration

`CatalogImportOptions` (section `CatalogImport`, validated at startup like `RateLimitingOptions`): `MaxFileBytes` (10,485,760), `MaxRecords` (10,000), `MaxColumns` (250), `MaxFieldLength` (65,536), `PreviewRetentionHours` (24), `PurgeIntervalMinutes` (15), `PurgeBatchSize` (50). Every value must be positive. The pure parser receives these as `CsvLimits`, never by reading configuration.

### Documentation

`docs/catalog-csv-import.md` covers Requirement 18.1, 18.2, and 18.4. The OpenAPI description for each import endpoint carries the request and response shapes, permissions, error codes, and examples (Requirement 18.3).

---

## Data Models

### Migration 1: variant name (Requirement 20.1)

Migration `AddVariantName` adds exactly one column and changes no data:

```sql
ALTER TABLE [ProductVariants] ADD [Name] nvarchar(200) NULL;
```

`ProductVariantConfiguration` adds `builder.Property(variant => variant.Name).HasMaxLength(200);`. `ProductVariant` gains `public string? Name { get; set; }`. There is no index, because `Name` is not a key (Requirement 20.8). Rollback is `DROP COLUMN`, which loses only the new names. The migration is a separate file from the import tables so the "one nullable column" statement stays literally true.

### Migration 2: import tables

Migration `AddCatalogImport` creates three tables. All are additive and have no foreign key from existing tables.

```mermaid
erDiagram
    IntegrationConnection ||--o{ ImportPreview : "uses mapping account"
    ImportPreview ||--o| ImportPreviewContent : "blobs, deleted on expiry"
    ImportPreview ||--o| ImportRun : "applied once"
    ImportRun }o--|| AppUser : "applied by"
```

**`ImportPreviews`** (header, kept after expiry)

| Column | Type | Notes |
|---|---|---|
| `Id` | `uniqueidentifier` PK | `IIdentifierGenerator` |
| `ConnectionId` | `uniqueidentifier` | FK to `IntegrationConnections` (restrict) |
| `Platform`, `Account` | `nvarchar(64)`, `nvarchar(200)` | Copied at upload so the plan is reproducible |
| `CreatedByUserId` | `uniqueidentifier` | The creating Owner |
| `FileName` | `nvarchar(255)` | Sanitized: path stripped, control characters removed |
| `FileSha256` | `char(64)` | Lowercase hex |
| `FileSizeBytes`, `RecordCount`, `ColumnCount` | `bigint`, `int`, `int` | |
| `UnitOfMeasure` | `nvarchar(32)` | Matches `ProductVariants.UnitOfMeasure` |
| `DecisionsJson` | `nvarchar(max)` | `ImportDecisions` (small: Types, record numbers) |
| `OutcomeCountsJson` | `nvarchar(1000)` | Counts kept after expiry (Requirement 7.14) |
| `Status` | `nvarchar(16)` | `Active`, `Applying`, `Applied`, `Expired` (converted from an enum) |
| `ExpiresAtUtc` | `datetimeoffset` | `CreatedAtUtc + PreviewRetentionHours` |
| `CreatedAtUtc`, `UpdatedAtUtc`, `RowVersion` | base entity convention | `VersionedEntity`, so `If-Match` works on decisions |

Indexes: `(Status, ExpiresAtUtc)` for the purge scan, `(ConnectionId, FileSha256)` for the earlier-apply lookup (Requirement 7.15). The `Applying` status is only ever visible inside the apply transaction or after a crash, and the purge treats an `Applying` row past expiry as expired.

**`ImportPreviewContents`** (bulky, deleted on expiry or apply)

| Column | Type | Notes |
|---|---|---|
| `PreviewId` | `uniqueidentifier` PK and FK | One row per preview |
| `RecordsBlob` | `varbinary(max)` | gzip JSON of `ImportContent`: retained header, not-imported column names, retained records. **No Cost per item and no other discarded column.** |
| `PlanBlob` | `varbinary(max)` | gzip JSON of `ImportPlan` |
| `FormatVersion` | `int` | Allows a later reader to reject or migrate old blobs |

The two blobs are never read by any endpoint except through the use cases above, which check ownership of the session (`OwnerOnly`) and expiry. The content is not logged and not returned to any caller except as plan rows.

**`ImportRuns`**

| Column | Type | Notes |
|---|---|---|
| `Id` | `uniqueidentifier` PK | |
| `PreviewId` | `uniqueidentifier` | FK to `ImportPreviews` |
| `ConnectionId` | `uniqueidentifier` | |
| `AppliedByUserId`, `PreviewCreatedByUserId` | `uniqueidentifier` | Both recorded (Requirement 8.12) |
| `FileName`, `FileSha256` | as above | Copy so the run outlives the preview |
| `IdempotencyKey` | `nvarchar(128)` | Unique. Lets a replay with no stored result find the run |
| `ProductsCreated`, `VariantsCreated`, `ProductsUpdated`, `VariantsUpdated`, `RowsUnchanged`, `RowsNotSelected`, `MappingsCreated`, `ExternalRefsCreated` | `int` | |
| `AppliedAtUtc` | `datetimeoffset` | `TimeProvider` |

Constraints: **unique index on `PreviewId`** (a preview has at most one successful run, enforced by the database, Requirement 8.11 and 9.6), unique index on `IdempotencyKey`. A failed apply writes no `ImportRuns` row (it rolls back); its only trace is the failure `AuditEntry`.

### Serialized shapes and invariants

- `ImportContent` and `ImportPlan` serialize with `System.Text.Json` using `JsonSerializerDefaults.Web`, enums as strings, and decimals as strings with the invariant culture, so the round trip loses nothing (tested as a property).
- `ImportDecisions` serialization is part of the idempotency payload hash for `PUT /decisions`.
- Row identity is the `RecordNumber` of the file. It is stable across recomputation because the stored content does not change.
- `FileSha256` is computed over the uploaded bytes, before any parsing, so it identifies the exact upload even though the stored content keeps only retained columns.

### Retention and cleanup

Preview expiry is enforced **twice**:

1. **On read.** Every use case calls `ImportPreviewLifetime.IsExpired(timeProvider.GetUtcNow(), preview.ExpiresAtUtc)` and returns `ImportPreviewNotFound` when true, so an expired preview is unusable the moment it expires even if the purge job has not run.
2. **By purge.** `ImportPreviewRetentionHostedService` wakes every 15 minutes (configurable) and calls `PurgeExpiredImportPreviewsUseCase`, which deletes `ImportPreviewContents` rows for previews with `ExpiresAtUtc <= now` and `Status` of `Active` or `Applying`, and sets `Status = Expired`, in batches of `PurgeBatchSize`. The header row (file name, hash, outcome counts) is kept (Requirement 7.14). The job is idempotent, so a crash or a second run changes nothing further. Successful apply also deletes the blobs in the apply transaction, so applied file data does not wait for expiry.

The hosted service takes an `IServiceScopeFactory` and creates a scope per run so the scoped `DbContext` is never captured by a singleton (coding-standards §2). It reads time through `TimeProvider`, which tests replace with `FakeTimeProvider`.

### Idempotency and replay

| Operation | `Operation` name | Payload hash input | Result reference | Replay behavior |
|---|---|---|---|---|
| Create preview | `CreateCatalogImportPreview` | file SHA-256, connection id, unit, `includeArchived`, file name | preview id | Return the stored preview (404 if it has since expired) |
| Update decisions | `UpdateCatalogImportDecisions` | preview id, `If-Match`, decisions JSON | preview id | Return the preview with its current ETag |
| Apply | `ApplyCatalogImport` | preview id, expected counts | run id | Look up the run by id and return it. If the stored result is null (reserved but not completed), look up the run by `IdempotencyKey`. If none exists, return 409 `ImportApplyRejected` with a message to retry under a new key |

A failed apply stores `ResultRef("rejected")` like other commands, so the same key replays the failure and a **new key** is required for the next attempt (Requirement 9.7). A different key on an already applied preview returns `ImportAlreadyApplied` with the original run id (Requirement 9.4).

### Audit

| Event | Entries written |
|---|---|
| Preview created | One `ImportPreview` entry: actor, timestamp, file name, hash, counts (as `PermittedDetails`: `FileName`, `FileSha256`, `Counts`) |
| Apply succeeded | One `ImportRun` entry with actor, both actors if different, file name, hash, connection id, counts per outcome. One `ProductImportCreated`, `ProductVariantImportCreated`, `ProductImportUpdated`, or `ProductVariantImportUpdated` entry per record, with `ImportRunId` in `PermittedDetails`. All saved by the same `SaveChanges` calls inside the transaction |
| Apply failed | One entry (`ImportRunFailed`) with actor, file hash, and the stable error code, saved after rollback. No entries for rolled-back records |

`PermittedDetails` allowlist adds `FileName`, `FileSha256`, `Counts`, `ErrorCode`, `ConnectionId`, `Handle`, and `Sku` to the three keys above. No product title, description, price, barcode, or cost can reach an entry (Requirement 12.5).

### Reconciling Requirements 2.15 and 2.16

Requirement 2.15 says parse(write(x)) equals x for all valid inputs. Requirement 2.16 says the writer prefixes a quote to a text field that starts with `=`, `+`, `-`, `@`, tab, or CR, and the parser must not remove it. Those two cannot both hold for such a field, so the writer takes `neutralizeFormulas` explicitly:

- With `false`, `CsvParser.Parse(CsvWriter.Format(x, false))` equals `x` for every valid table (Property 1).
- With `true`, the parse of the output equals `x` with `CsvWriter.Neutralize` applied to each text field that needs it (Property 2). The error report is the only output written with `true`, because it is the only one meant to be opened in a spreadsheet.
- Source data stored in the preview is never written through the writer, so no stored field is ever altered by neutralization.

### Filesystem and fixtures

The committed sample is a synthetic, anonymized file at `tests/Fixtures/CatalogImport/shopify-products-synthetic.csv` (Requirement 19.7, Open Question 6). Test projects include it as a linked content item copied to the output directory. It contains every shape in the requirement: a two-option product, a default single-variant product, an image-only record, a quoted multi-line HTML description with entities, a duplicate SKU, an archived product, a blank-SKU record whose Variant Barcodes cell holds a SKU-like value, two products with equal Titles, a barcode with a leading zero, non-ASCII characters, more than 100 columns including metafield columns, and a populated Cost per item column holding a unique sentinel (for example `COST-SENTINEL-7731.19`) that the leak tests search for.

---

## Correctness Properties

*A property is a characteristic or behavior that should hold true across all valid executions of a system, essentially a formal statement about what the system should do. Properties serve as the bridge between human-readable specifications and machine-verifiable correctness guarantees.*

These properties come from the acceptance-criteria prework and were consolidated to remove redundancy. Each is implemented as one CsCheck property test (the library the repository already uses) at 100 or more iterations, tagged `Feature: catalog-csv-import, Property {n}: {title}`. Properties 18, 19, and 21 run the planner against a small **in-memory catalog model** (test support code) that applies a plan with the same rules as the apply use case: creates records in Draft, writes mappings and references, and updates only Channel_Owned_Fields. UI, API wiring, SQL behavior, and transaction behavior are covered by the example and integration tests described in the Testing Strategy.

### Property 1: CSV round trip

*For any* header and set of records whose fields contain arbitrary text, including commas, double quotes, CR, LF, and non-ASCII characters, parsing the output of `CsvWriter.Format(table, neutralizeFormulas: false)` returns a header and records equal to the original, and every field containing a comma, double quote, CR, or LF is quoted in the output.

**Validates: Requirements 2.1, 2.2, 2.12, 2.14, 2.15**

### Property 2: Spreadsheet neutralization

*For any* table, parsing the output of `CsvWriter.Format(table, neutralizeFormulas: true)` returns the table in which every text field that begins with `=`, `+`, `-`, `@`, a tab, or a CR has gained exactly one leading single quote and every other field is unchanged, so the parser never removes the prefix.

**Validates: Requirements 2.16**

### Property 3: File-level limits and decoding

*For any* byte sequence and any `CsvLimits`, the decoder and parser either return text and records equal to the input (with a leading UTF-8 BOM removed), or reject the whole file with an error that names the violated limit and the value found, with no partial records. The decoder never returns a replacement character: invalid UTF-8 and UTF-16 or UTF-32 BOMs are rejected. A file with more than the allowed records, more than the allowed columns, or any field over the allowed length is rejected.

**Validates: Requirements 1.2, 1.3, 1.4, 1.6, 1.7**

### Property 4: Record-level recovery

*For any* valid CSV into which bad records (a stray quote inside an unquoted field, or a field count different from the header) are inserted at arbitrary positions, the parser returns every good record unchanged and in order, returns one record error per bad record with its Record_Number and Line_Number, and an unclosed quoted field at the end rejects the file with the Line_Number where that field started.

**Validates: Requirements 2.3, 2.4, 2.5**

### Property 5: Header classification

*For any* header list with arbitrary case and surrounding whitespace, the parser rejects the file if and only if two headers have equal full text after trimming and ignoring case, or the Handle, Title, or Variant SKU column is missing (naming each missing column). Otherwise the not-imported list equals the headers that are not Retained_Columns, in header order, and two metafield headers that share a leading name but differ in key are never treated as duplicates. Weight and dimension metafield columns are always in the not-imported list.

**Validates: Requirements 2.7, 2.8, 2.9, 2.10, 4.14**

### Property 6: Discarded columns never leak

*For any* file in which every non-retained column, including Cost per item, holds a unique sentinel value, no sentinel appears in the parse result, the candidates, the plan, the serialized stored content, the serialized plan, any Row_Message, the error report, any audit summary built from the plan, or any captured log line.

**Validates: Requirements 2.11, 5.5, 7.16**

### Property 7: Grouping of the multi-row format

*For any* set of product definitions rendered as Shopify records, moving the later records of any Handle to arbitrary later positions in the file does not change the set of product candidates or the set of variants under each; the product-level values and option names equal those of the first record of the Handle; a later record with a conflicting non-empty product-level value adds a Warning and never changes the candidate; the number of variant candidates equals the number of records with a non-empty Variant SKU; and a blank Title on the first record marks every record of that Handle as an Error.

**Validates: Requirements 3.1, 3.2, 3.3, 3.4, 3.7**

### Property 8: Duplicate detection

*For any* multiset of imported SKUs and any multiset of option-value sets within a Handle, the set of records flagged as duplicates equals exactly the records whose normalized SKU (or option set) is shared by two or more imported records, each flag names the other Record_Numbers, records of skipped archived Handles are excluded from the comparison, and no record with a unique value is flagged.

**Validates: Requirements 3.8, 3.9**

### Property 9: Field normalization

*For any* text value, trimming yields absent exactly when the value is blank; *for any* SKU or barcode value, exactly one leading apostrophe is removed and leading zeros are preserved; *for any* price string, the mapper accepts it if and only if it is a non-negative decimal with at most four decimal places, no currency symbol, and no thousands separator, and the accepted value equals the written value exactly; *for any* Title, Type, SKU, or barcode of length around its limit, the value is an Error if and only if it exceeds 200, 200, 64, or 64 characters; and a blank-SKU record whose barcode cell contains a letter and is SKU-shaped receives the hint code without the cell value appearing in the message.

**Validates: Requirements 3.13, 3.14, 4.1, 4.5, 4.6, 4.7, 4.10**

### Property 10: HTML to plain text

*For any* generated document of paragraphs, line breaks, lists, headings, entities, attributes, script, and style content, `HtmlToPlainText.Convert` equals the model-rendered expected text: block boundaries become line breaks, list items begin with `- `, script and style content is absent, no generated tag or attribute text appears, entities are decoded exactly once (so `&amp;lt;` becomes `&lt;`), non-breaking spaces become spaces, and runs of three or more line breaks collapse to two. *For any* converted text of 4,000 characters or fewer the mapper stores it verbatim, and *for any* longer text it marks every record of the Handle as an Error and stores no description.

**Validates: Requirements 4.2, 4.3, 4.8**

### Property 11: Plan accounting and message shape

*For any* candidates, facts, and decisions, the plan contains exactly one row per file record in file order, the outcome counts sum to the number of rows and equal the grouping of rows by outcome, the severity counts equal the grouping of messages by severity, every message carries a Record_Number, Line_Number, severity, stable code, and description, filtering rows by outcome or severity returns exactly the matching rows in file order, and archived Handles are Skipped when `IncludeArchived` is false and planned like any other Handle (Draft creates) when it is true.

**Validates: Requirements 3.10, 3.11, 5.1, 5.6, 7.6**

### Property 12: Error isolation

*For any* file and any record added or changed to be invalid in Handle H, the plan rows of every other Handle are identical to the plan without the change, and the other records of H that are valid keep their outcomes.

**Validates: Requirements 3.6, 5.2**

### Property 13: Matching precedence and catalog uniqueness

*For any* catalog, mappings, and candidates: a candidate whose External_Key has a mapping is matched to the mapped record regardless of SKU; an unmapped candidate whose SKU equals one existing variant's SKU (trimmed, case-insensitive) is Skipped with a suggestion unless accepted, and when accepted is matched; an unmapped candidate whose SKU equals the SKU of a variant mapped to a different key is an Error; an unmapped candidate with no SKU match is Create; no row with outcome Create has a SKU equal to an existing variant's SKU or a barcode equal to an existing or other candidate's barcode (compared as case-sensitive text); the product of a matched variant is the parent of its candidate; variants matching two or more different products are an Error; a matched archived record is Skipped with a Warning; an existing mapping is never remapped; and replacing every Title with another non-blank Title changes no matched id and no Create, Skip, or Error classification.

**Validates: Requirements 4.4, 4.9, 6.1, 6.2, 6.3, 6.4, 6.5, 6.6, 6.7, 6.8, 6.11, 6.15, 11.4**

### Property 14: Variant name derivation and update policy

*For any* option values, the derived Variant_Name equals the non-empty option values joined with ` / ` in option order, is absent when the only option value is `Default Title` (compared ignoring case), and is an Error when longer than 200 characters. *For any* existing name and requested name, `ResolveForUpdate` returns the existing name when the request is `null`, returns absent when the request is blank, returns the trimmed value otherwise, and rejects a trimmed value over 200 characters; `NormalizeForCreate` trims and treats blank as absent.

**Validates: Requirements 4.13, 20.3, 20.4, 20.9**

### Property 15: Channel-owned differences only

*For any* matched candidate and existing record, the plan's field differences name only Name, Category, PublicDescription, RetailPrice, and Barcode; a candidate value that is absent never produces a difference; the outcome is Update if and only if at least one difference exists and Unchanged otherwise; the price never appears as a wholesale price; and the update request the apply builds equals the current record in every field except the listed differences.

**Validates: Requirements 4.12, 6.9, 6.10, 8.9**

### Property 16: Type tracking table and apply preconditions

*For any* Shopify_Type string, `Suggest` returns Serialized if and only if the trimmed, lowercased value ends with `board` or equals `charcuterie`, and a blank Type maps to the label `(no type)` with Quantity. *For any* plan, the table lists exactly the distinct Type keys of rows with outcome Create with their variant counts and never carries a confirmed mode on its own. `ImportSelection.Resolve` selects Create rows and not Update rows by default and applies overrides. `ImportApplyPreconditions.Check` rejects an apply if and only if a selected Create row has a Type with no confirmed decision (naming each such Type), or the expected counts differ from the resolved selection. Recomputing with changed decisions equals planning from scratch with those decisions. A Create request built from a row uses the confirmed mode of its Type and the chosen unit of measure and nothing inferred from other columns.

**Validates: Requirements 4.11, 7.3, 7.4, 7.5, 7.9, 7.10, 8.2, 8.13, 8.14**

### Property 17: Error report

*For any* plan, `ImportReportBuilder` produces the header `Record_Number, Line_Number, Handle, SKU, Severity, Code, Column, Description` and exactly one report row per Row_Message, and no Title, description, Type, barcode, or price value from the source appears in the report except the offending value named by a `PRICE_INVALID` message; parsing the report returns the messages unchanged apart from formula neutralization.

**Validates: Requirements 5.3, 5.4**

### Property 18: Idempotent and pure planning

*For any* candidates, facts, options, and decisions, `ImportPlanner.Plan` returns equal plans when called twice with equal inputs, and applying the default-selected plan to the in-memory catalog model and planning the same file again produces a plan with no row whose outcome is Create or Update.

**Validates: Requirements 6.12, 6.13, 9.5**

### Property 19: Internal-data and publication invariant

*For any* plan and any selection, applying the selected rows to the in-memory catalog model changes only the rows selected, creates one Product per Handle that has a selected Create row and one variant per selected Create row, creates every Product with empty internal notes and Draft publication state regardless of the Status or Published column, creates no piece, stock, care, wood, media, listing, or cost record, never archives, unarchives, or deletes a record, never changes the tracking mode, unit of measure, name, wholesale price, case pack, finish, dimensions, care profile, internal notes, or publication state of an existing record, and the counts reported equal the model's deltas.

**Validates: Requirements 6.14, 8.1, 8.8, 8.10, 8.16, 10.1, 10.2, 10.3, 10.5, 10.6, 10.7, 10.8**

### Property 20: External key derivation

*For any* two (Handle, option values) tuples, the variant keys are equal if and only if the tuples are equal after trimming and lowercasing; a product key can never equal a variant key; a key derived from parts that contain `|` or `\` differs from the key of any tuple with different parts; and a candidate whose key exceeds 200 characters is an Error.

**Validates: Requirements 6.16**

### Property 21: Mapping and external-reference consistency

*For any* apply of a plan to the in-memory catalog model, every created Product and ProductVariant ends with exactly one mapping and exactly one external reference whose ExternalId equals that mapping's External_Key and whose Platform equals the connection platform, an accepted suggestion yields the same, no existing external reference is changed or deleted, and a failed apply leaves neither. *For any* mappings and references in the facts, the planner adds `EXTERNAL_REF_MISSING` when a mapping has no reference, `EXTERNAL_REF_KEY_DIFFERS` when the mapped record's reference has a different ExternalId (mapping stays authoritative), and an Error `EXTERNAL_REF_DIVERGES` when a reference with the key belongs to a different record than the mapping or exists without a mapping.

**Validates: Requirements 6.17, 11.1, 11.2, 11.7, 21.1, 21.2, 21.4, 21.5, 21.6, 21.7, 21.8**

### Property 22: Preview lifetime

*For any* creation instant and retention, `ExpiresAt` equals the creation instant plus the retention, and `IsExpired` is false for every instant before `ExpiresAt` and true for every instant at or after it, so a preview read or apply at or after expiry is treated as unknown.

**Validates: Requirements 7.14, 8.3**

### Property 23: Stale-row detection

*For any* two plans and any selected set, `ImportPlanVerifier.FindStaleRows` returns exactly the selected rows whose outcome, field differences, or error messages differ between the plans (matched by Record_Number), returns no row when the plans are equal, and treats a plan recomputed under changed decisions (confirmed tracking modes, archived inclusion) as different.

**Validates: Requirements 8.5, 8.15**

### Property 24: Apply replay

*For any* number of replays of the apply command with the same Idempotency-Key and the same payload, the catalog writer, mapping store, and run store each observe the effect exactly once and every replay returns the original run; the same key with a different payload returns the idempotency conflict and no effect.

**Validates: Requirements 9.2**

### Property 25: Audit summaries carry permitted detail only

*For any* import change and any variant-name change, the built audit summary contains the Import_Run identifier (for import entries) or the old and new Variant_Name (for a name change) and no other source-file text; an `AuditChange` built with a key outside the allowlist throws; and no summary contains a Title, description, price, barcode, or cost.

**Validates: Requirements 12.2, 12.5, 20.6**

### Property 26: Create-form validation

*For any* product, variant, or piece draft, `Validate()` returns a problem for each of: a missing or over-length name, a missing SKU, a missing tracking mode, a blank unit of measure, a negative dimension, a dimension without a unit, a negative price, and an over-length Variant_Name; returns no problem for a draft that satisfies all rules; and `ToContract()` of a valid draft trims text and treats blank optional text as absent.

**Validates: Requirements 14.2, 15.4, 16.4**

### Property 27: Create-session key reuse

*For any* sequence of submit outcomes, `CatalogCreateSession` reuses the held idempotency key if and only if the previous outcome was a connectivity or server failure and the resubmitted request equals the held request; any other submit uses a new key; a failed or unsaved session never queues a request; and the entered values are preserved after every failure.

**Validates: Requirements 14.6, 15.7, 16.6**

### Property 28: Stored content round trip

*For any* `ImportContent` and `ImportPlan`, serializing to the stored blob format and reading it back returns an equal value, including barcodes with leading zeros, decimals, and non-ASCII text.

**Validates: Requirements 7.14, 7.16**

---

## Error Handling

Error handling follows coding-standards §6 and the Phase A conventions. Expected business failures are typed `Result` values with a stable code, translated at the API boundary by `CatalogResults.Problem` through `ErrorCodeHttpMapping` into ProblemDetails with a correlation id. Unexpected failures throw. Stack traces, SQL messages, and imported cell values never reach a client or a log.

### Failure catalog

| Failure | Detected by | Code and HTTP status | Effect |
|---|---|---|---|
| File over 10,485,760 bytes | `ImportUploadReader` (`Content-Length` first, then counting read) | `UploadRejected`, 413 | Nothing stored |
| Too many records, columns, or field too long | `CsvParser` | `ImportFileRejected`, 400, detail names limit, found, and position | Nothing stored (Requirement 1.9) |
| Empty file, no data records, bad encoding, unclosed quote, duplicate or missing required column | `CsvDecoder`, `CsvParser` | `ImportFileRejected`, 400 | Nothing stored |
| Missing `Idempotency-Key`, missing `If-Match` on decisions, unknown or non-Shopify connection, blank unit | Endpoint and use case | `Validation`, 400 | Nothing stored |
| Staff caller | `OwnerOnly` policy | `Forbidden`, 403 | No work, no file stored |
| Anonymous caller | Authentication | 401 | No work |
| Missing or invalid CSRF token | `AntiforgeryGuard` | 400 ProblemDetails (existing behavior) | No work |
| Rate limit exceeded | `costly` policy | 429 | No work |
| Unknown or expired preview | Use cases via `ImportPreviewLifetime` | `ImportPreviewNotFound`, 404 | None |
| Stale decisions edit | `If-Match` on the preview row version | `StaleVersion`, 412 | Decisions unchanged |
| Count mismatch or unconfirmed Type at apply | `ImportApplyPreconditions` | `Validation`, 400, names the Types | Nothing changes |
| Recomputed rows differ | `ImportPlanVerifier` | `ImportStalePreview`, 409, `rows` extension | Transaction rolled back |
| Catalog rule fails at apply (SKU, barcode, mapping, archived, stale variant) | Existing writers and `IEntityMappingStore` | `ImportApplyRejected`, 409, `rows` extension | Transaction rolled back |
| Second apply of one preview | Claim statement and unique index on `ImportRuns.PreviewId` | `ImportAlreadyApplied`, 409, original run id | Nothing repeated |
| Same key, different payload | `IdempotencyPipeline` | `IdempotencyConflict`, 409 | Nothing repeated |
| Unexpected exception | Error-handling middleware | 500 ProblemDetails with correlation id | Transaction rolled back by `EfTransactionRunner` |

### Transaction and rollback rules

- `ApplyImportPreviewUseCase` returns failures as `Result`. `EfTransactionRunner` commits only on success. On a failed result or an exception it rolls back and calls `ChangeTracker.Clear()` so no half-applied tracked entity can be saved later in the same scope.
- The failure audit entry is saved **after** the rollback by `EfImportFailureAuditor`, through a fresh `SaveChanges`. It holds the actor, file hash, and stable code only (Requirement 12.3).
- The idempotency record is reserved before the transaction and completed after it. A failed apply stores the `rejected` reference, so a retry with the same key replays the failure and a new key is needed (Requirement 9.7).
- A crash after the reservation and before completion leaves a null result reference. The replay path finds the run by `IdempotencyKey` or returns a 409 that tells the caller to retry under a new key. It never re-executes the apply under the old key.
- A duplicate-key exception from `EfEntityMappingStore.MapAsync` is already translated to `MappingConflict`. A duplicate SKU or barcode raised by the database after the use case's snapshot check (a concurrent create) is caught at the apply boundary, translated to `ImportApplyRejected` with the failing row, and rolls back.
- Cancellation propagates through every I/O call. A cancelled apply rolls back.

### Logging

Structured events at the use-case boundary only: preview created (preview id, file hash, counts), apply succeeded (run id, counts), apply failed (preview id, code). No cell value, no file name beyond the sanitized name already stored, no cost value, and no exception logged twice. Tests capture log output with sentinel values to prove it (Requirement 13.8).

### Security notes

- **Upload.** The endpoint accepts only the declared content types `text/csv`, `application/csv`, and `application/vnd.ms-excel`, and still validates the bytes as UTF-8 CSV. The body is read once into bounded memory and never written to disk.
- **Authorization at the API.** Owner-only enforcement is a policy on the route group, not a UI check (Requirement 13.6).
- **Preview access.** Every preview use case checks that the caller is an Owner. Previews are not shared by id with Staff because Staff cannot reach the endpoints.
- **Rendering.** The Blazor pages render all imported text through normal Razor encoding. The converted description is plain text, and nothing uses `MarkupString`.
- **Report.** The CSV report is written with formula neutralization (Property 2).
- **Cost per item.** It is dropped at the parse boundary, so no later layer needs to remember to filter it (Property 6).

### Performance

The planning envelope is 5,000 variants and a file of up to 10,000 records.

- Parsing and mapping are linear in file size. The planner builds dictionaries from the facts once, so planning is linear in rows.
- `EfImportCatalogFactsReader` reads narrow projections of at most about 5,000 variants and their mappings and references. This is one query per table.
- Paging reads the stored plan blob and slices in memory. A 10,000-row plan compresses to a few megabytes, and a page request decompresses and deserializes it. If measurement shows this is too slow, the follow-up is to cache the deserialized plan per preview id in memory for the preview's lifetime, behind `IImportPreviewStore`, with no contract change.
- Apply uses `ICatalogWriter.CreateVariantAsync`, which loads the SKU and barcode snapshot for each create (Decision D7). A performance test applies 1,000 creates against real SQL Server and records the time. The fallback if this is too slow is an additional `CreateVariantUseCase` overload that accepts a pre-loaded `CatalogUniquenessSnapshot` and updates it as it creates. That overload would call the same pure `SkuPolicy` and `DimensionPolicy` functions, so manual-entry rules stay identical.

---

## Testing Strategy

Mapped to coding-standards §7. xUnit is the framework, CsCheck is the property library (already used in `UnitTests` and `IntegrationTests`), `Microsoft.Extensions.TimeProvider.Testing` supplies `FakeTimeProvider`, bUnit tests components, and Playwright covers one small flow. EF InMemory is not used for any relational claim.

### Test layers

| Layer | Project and folder | What it proves |
|---|---|---|
| Unit and property, pure Domain | `UnitTests/CatalogImport/` | Parser, writer, decoder, header rules, HTML conversion, key builder, mapper, planner, verifier, preconditions, report builder, lifetime, variant-name policy. Properties 1 to 23, 28. No database, file, clock, or network. |
| Unit, Application | `UnitTests/CatalogImport/UseCases/` | Use-case orchestration with hand-written fakes for `IImportPreviewStore`, `IImportCatalogFactsReader`, `ICatalogWriter`, `IEntityMappingStore`, `IExternalReferenceStore`, `IImportRunStore`, `ITransactionRunner`, `IIdempotencyStore`, and `FakeTimeProvider`. Property 24 and 25. Success, rejection, boundary, cancellation, and dependency-failure cases. |
| Unit, Web | `UnitTests/Web/` | Draft validation and create-session properties (26, 27), `NavigationCatalog`, `ImportApiClient` request shapes. |
| Component (bUnit) | `UnitTests/Web/` | The three Create forms and the Import page: validation list and focus, busy state, connectivity loss with key reuse, duplicate SKU and piece-code placement, Owner-only visibility, Type table gating, confirmation dialog, stale and rejected apply, result view. |
| Integration (real SQL Server, real migrations) | `IntegrationTests/CatalogImport/` | Items below. |
| API | `IntegrationTests/CatalogImport/` using the existing `WebApplicationFactory` setup | 401 anonymous, 403 Staff on every route, missing key, missing CSRF, oversize 413, rate-limit metadata, ProblemDetails shape and stable codes, OpenAPI lists the endpoints, existing catalog endpoints still accept bodies without `Name`, and every catalog and media mutating route (`POST`, `PATCH`, `PUT`, `DELETE`) rejects a request without a valid CSRF token and accepts one with a valid token (decision D10). |
| E2E (Playwright) | `BrowserTests/CatalogImportFlowTests.cs` | One import flow and one create flow (below). |

### Integration tests against real SQL Server

Each runs in an isolated, freshly migrated database using the existing `IntegrationTests` fixture. They cover Requirement 19.3:

1. Migration `AddVariantName` on a database with existing variants adds one nullable `nvarchar(200)` column and leaves every existing row unchanged (Requirement 20.1, 20.8). Migration `AddCatalogImport` creates the three tables with the stated indexes.
2. **Atomic rollback.** An apply in which the last selected row fails (for example a SKU inserted by a competing connection after the preview) leaves zero new products, variants, mappings, external references, audit entries for records, and `ImportRuns` rows, marks nothing applied, and writes one failure audit entry (Requirements 8.4, 8.6, 12.3, 12.4, 21.3).
3. **Idempotent replay.** Preview and apply retried with the same key return the original result and write one run. A second key on an applied preview returns `ImportAlreadyApplied`. A rolled-back apply can be retried under a new key (Requirements 7.13, 9.2, 9.4, 9.7).
4. **Concurrent applies** of one preview from two scopes: exactly one succeeds, the other receives `ImportAlreadyApplied`, and the unique index on `ImportRuns.PreviewId` holds (Requirements 8.11, 9.6).
5. **Concurrent creation of the same SKU** during apply and a mapping created concurrently for the same key are rejected by the unique indexes and surface as `ImportApplyRejected` (Requirement 9.6).
6. **Unchanged internal-only data.** Snapshots of products, variants, pieces, care, wood, media, listings, and external references before and after an Update apply differ only in Channel_Owned_Fields. The `IntegrationConnection` row is byte-identical (Requirements 10.4, 10.5, 11.5, 21.7).
7. **Audit in the same transaction.** Entries exist if and only if the records exist, and each record entry carries the run id (Requirements 12.1, 12.2, 12.4, 12.6).
8. **Variant ETag** changes when only the name changes, and a stale `If-Match` is refused with 412 (Requirement 20.5).
9. **Retention.** With `FakeTimeProvider` advanced past 24 hours, `PurgeExpiredImportPreviewsUseCase` deletes the blobs, keeps the header with file name, hash, and counts, and a read returns 404 (Requirement 7.14). Applied previews have no blobs after commit.
10. **Cost sentinel.** After a preview and apply of the fixture, a text search of every table and the captured logs finds no sentinel cost value (Requirement 19.8).
11. **Performance.** Preview of a 700-row file and apply of 1,000 creates are timed and logged; the test fails only past a generous bound that is recorded in `docs/performance/` (decision D7 fallback if exceeded).

### Property test configuration

- Library: CsCheck 4.9.1, already referenced by `UnitTests` and `IntegrationTests`. No property framework is written from scratch.
- Every property test runs at least 100 iterations (CsCheck default is 100, set explicitly).
- Every test carries a comment `// Feature: catalog-csv-import, Property {n}: {title}`.
- Each property in this document is one test.
- Generators live in `UnitTests/CatalogImport/Generators/`: CSV text (including quote, comma, CR, LF, and Unicode), Shopify records with sentinel cells, product definitions rendered as multi-row records, catalogs with mappings and references, and an HTML document tree with a model renderer for Property 10.
- The in-memory catalog model for Properties 18, 19, and 21 is test support only (`InMemoryImportCatalog`). It implements the documented apply rules and is itself covered by a few example tests so the properties do not rely on an untested oracle.

### Example-based and boundary tests

Property tests do not replace these:

- Size and limit boundaries: 10,485,760 and 10,485,761 bytes, 10,000 and 10,001 records, 250 and 251 columns, field lengths 65,536 and 65,537.
- Type suggestion examples: `Bread Board`, `Charcuterie`, `Tray`, blank, `  cutting board  ` (Requirement 19.9).
- HTML conversion examples with entities, lists, and attributes; description of exactly 4,000 and 4,001 characters with no truncation.
- Planner examples taken from the fixture: the Cherry keychain blank-SKU row with a SKU-like barcode, the two equal-Title products, the `hickory-wood-cheese-board` Handle with a mismatched Title, a leading-zero barcode.
- The external reference and mapping consistency rules with each combination of mapping present or absent and reference present or absent.
- Variant_Name behavior in the API and forms: create with a name, update omitting the name (unchanged), update with a blank name (cleared), a name over 200 (400).

### bUnit component tests

Using the existing bUnit 2.15.2 setup and fake `ICatalogApiClient` and `IImportApiClient`:

- Create forms: problems listed in a `role="alert"` region, first invalid field focused, no request sent; the submit button disabled and the form `aria-busy` while saving; connectivity loss keeps values and the same key and shows a retry that reuses it; a validation error keeps values; `DuplicateSku` appears beside the SKU field and focuses it; `DuplicatePieceCode` beside the piece code field; the Draft statement and the tracking-mode statement are present.
- Import page: Staff sees the access-denied message; a file over 10 MiB sends no request; the Type table has nothing selected initially and the apply action stays disabled until every Type is confirmed; Create rows start selected and Update rows start unselected; field differences show before and after; confirmation lists the counts and states nothing is published; apply is disabled while in progress; connectivity loss shows "result unknown" and retries with the same key; stale, expired, and rejected results list the affected rows and offer a new preview.

### Playwright flow

One small flow on the existing `BrowserApiFactory` host (Requirement 19.6):

1. Sign in as Owner, open Import catalog, choose the synthetic fixture, upload, confirm Type choices, review, apply, and open the product list to see the created Draft products. A second import of the same file shows no Create rows.
2. Create a product, a serialized variant under it, and a piece under that variant through the forms.

A narrow-viewport assertion on the preview row list checks the card layout and keyboard reachability of the selection checkbox (Requirement 17.5, which is not a computable property).

### CI

No new job is required. The existing `build-and-format`, `unit-tests`, `integration-tests`, and `browser-tests` jobs run the new tests because they discover the projects by name. `dotnet format --verify-no-changes` and warnings-as-errors apply to all new code, including the migration files, which are marked generated by the root `.editorconfig` as before. The fixture is a linked content item so it is present in the test output directory on Linux.

### Requirements traceability

| Requirement | Design coverage |
|---|---|
| 1 Upload limits | `ImportUploadReader`, `CsvDecoder`, `CsvParser`, `CsvLimits`; Properties 3; integration 11; API tests |
| 2 CSV parsing and report format | `CsvParser`, `CsvWriter`, `ShopifyColumns`; Properties 1, 2, 4, 5, 6 |
| 3 Grouping | `ImportCandidateMapper`; Properties 7, 8, 9, 12 |
| 4 Normalization | `HtmlToPlainText`, `VariantNameBuilder`, `ImportCandidateMapper`; Properties 9, 10, 14, 16 |
| 5 Row validation and report | `ImportMessage` catalog, `ImportReportBuilder`; Properties 6, 11, 12, 17 |
| 6 Matching and planning | `ImportPlanner`, planner rules; Properties 13, 15, 18, 20, 21 |
| 7 Preview | `CreateImportPreviewUseCase`, `UpdateImportDecisionsUseCase`, `EfImportPreviewStore`, retention; Properties 11, 16, 22, 28 |
| 8 Apply | `ApplyImportPreviewUseCase`, `ITransactionRunner`, `ImportPlanVerifier`; Properties 16, 19, 22, 23; integration 2, 4, 5 |
| 9 Idempotency | `IdempotencyPipeline`, `ImportRuns` unique indexes; Properties 18, 24; integration 3 to 5 |
| 10 Internal-only data | Update builder (D6), Draft defaults; Property 19; integration 6 |
| 11 External identifiers | `IEntityMappingStore`, `ImportKeyBuilder`; Properties 13, 20, 21 |
| 12 Audit | `PermittedDetails`, `ImportCreated` and `ImportUpdated`, `EfImportFailureAuditor`; Property 25; integration 7 |
| 13 Authorization | `OwnerOnly` group, `AntiforgeryGuard`, `costly` rate limit, bounded storage; API tests, bUnit |
| 14 to 16 Create forms | `ProductCreate`, `VariantCreate`, `PieceCreate`, drafts, `CatalogCreateSession`; Properties 26, 27; bUnit |
| 17 Import page | `ImportPage` and child components, `ImportApiClient`, navigation; bUnit, Playwright |
| 18 Documentation | `docs/catalog-csv-import.md`, OpenAPI descriptions |
| 19 Verification | This Testing Strategy |
| 20 Variant name | Migration 1, `VariantNamePolicy`, contract and view changes; Property 14, 25; integration 1, 8 |
| 21 Mapping and reference consistency | `IExternalReferenceStore`, planner rules 14 to 16; Property 21; integration 2 |

### Design decisions accepted by the Owner

These are choices the design made where the requirements and the existing code needed reconciling. The Owner reviewed all six and accepted them as written. They are decided and are reflected in the tasks.

1. **Audit values (D9). Accepted.** Requirement 20.6 stores old and new Variant_Name in the audit summary, but the Phase A audit convention is names only. The design adds an allowlisted `PermittedDetails` map (enforced in the `AuditChange` constructor) rather than relaxing the rule.
2. **Round trip versus neutralization (D8). Accepted.** Requirements 2.15 and 2.16 conflict for fields that start with `=`, `+`, `-`, `@`, tab, or CR. Neutralization is an explicit writer option and is applied only to the error report. Stored data is never neutralized.
3. **Key prefixes (D4). Accepted.** `p:` and `v:` prefixes keep product and variant keys apart in the shared unique index. The requirements describe the keys without prefixes.
4. **SKU checks. Accepted.** `SkuPolicy` has no format rule, so the import applies presence, uniqueness, and the 64-character limit, matching manual entry. No new format rule is added.
5. **Apply cost (D7). Accepted.** Each create goes through the normal catalog writer, which is exactly as strict as manual entry. The faster `CreateVariantUseCase` overload with a pre-loaded uniqueness snapshot is a documented fallback, built only if the 1,000-create timing exceeds the recorded bound.
6. **CSRF on the existing catalog endpoints (D10). Accepted and changed to in-scope.** The catalog and media mutating endpoints did not call `AntiforgeryGuard`. This spec adds the guard to them as an early task, before the Create forms that depend on the catalog endpoints are built.
