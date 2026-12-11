# Implementation Plan: Catalog CSV Import and Catalog Create Forms

## Overview

This plan implements the approved requirements and design in `.kiro/specs/catalog-csv-import/` on top of the finished Phase A code. The implementation language is C# (.NET 10, ASP.NET Core, EF Core, Blazor WebAssembly, SQL Server), as in Phase A. All six review points in the design are accepted. In particular, the missing `AntiforgeryGuard` on the existing catalog and media mutating endpoints is fixed here as an early task (design decision D10), before the Create forms that depend on the catalog endpoints. The three Create forms and the import backend are independent work streams: the forms depend only on the CSRF fix (task 2) and the Variant_Name slice (task 4), and only the Import page and its navigation depend on the import API.

The sequence is:

1. Additive migrations (`AddVariantName`, then `AddCatalogImport`) and the CSRF fix on the existing catalog and media endpoints.
2. The Variant_Name vertical slice (policy, audit `PermittedDetails`, Application, Contracts, API mapper).
3. Pure Domain logic: CSV decoder, parser, writer, Shopify record reader, HTML conversion, key builder, candidate mapper, planner, selection, preconditions, verifier, report builder, lifetime.
4. Application boundaries, error codes, and use cases (preview, decisions, read, report, apply, purge).
5. Infrastructure stores, transaction runner, failure auditor.
6. API contracts, upload reader, endpoints, composition, retention service, OpenAPI.
7. Blazor: the three Create forms (drafts, create session, forms, entry points, Variant_Name in list and edit), which run in parallel with steps 3 to 6, and the import-dependent part (typed import client, Import page, navigation), which waits for the import API.
8. Integration (real SQL Server), bUnit, and Playwright tests; documentation; final checkpoint.

Conventions used below:

- The owner made the property tests, test-writing tasks, and test checkpoints optional (marked with `*`) to prioritise working functionality over test coverage. Implementation tasks remain required.
- Property test sub-tasks sit directly after the code they test, reference the design's **Property {n}**, and validate the listed requirement clauses. Each property is one CsCheck test (CsCheck 4.9.1, already referenced) running at least 100 iterations, with the comment `// Feature: catalog-csv-import, Property {n}: {title}`.
- Follow `.kiro/steering/coding-standards.md`: constructor injection, `TimeProvider`, explicit actor context, `Result` for expected failures, `CancellationToken` through I/O, naming conventions, and Method_Scenario_ExpectedBehavior test names. Pure logic lives in `PenguinPlank.Domain.CatalogImport`. Use cases live in `PenguinPlank.Application.CatalogImport`. EF code lives in `PenguinPlank.Infrastructure.CatalogImport`.
- Checkpoints run `dotnet format PenguinPlank.sln --verify-no-changes`, `dotnet build PenguinPlank.sln --configuration Release -warnaserror`, and the relevant test projects, the same gates as `.github/workflows/ci.yml`.
- Do not execute the Phase B or later work. Do not add a live Shopify connector, stock import, image import, publication, or any write to the Shopify connection.

## Tasks

- [x] 1. Add the additive database migrations
  - [x] 1.1 Add the nullable `ProductVariants.Name` column and migration `AddVariantName`
    - Add `public string? Name { get; set; }` to `ProductVariant` and `builder.Property(variant => variant.Name).HasMaxLength(200);` to `ProductVariantConfiguration`. Add no index.
    - Generate migration `AddVariantName` containing exactly one `ADD [Name] nvarchar(200) NULL` and no data change. Keep it separate from the import-table migration.
    - _Requirements: 20.1, 20.8_
  - [x] 1.2 Add the import entities, EF configurations, and migration `AddCatalogImport`
    - Create entities and configurations for `ImportPreview` (versioned header: connection, platform, account, creator, sanitized file name, `FileSha256 char(64)`, sizes, unit of measure, `DecisionsJson`, `OutcomeCountsJson`, `Status`, `ExpiresAtUtc`), `ImportPreviewContent` (`RecordsBlob`, `PlanBlob`, `FormatVersion`), and `ImportRun` (counts, both actors, `IdempotencyKey`, `AppliedAtUtc`).
    - Add indexes `(Status, ExpiresAtUtc)` and `(ConnectionId, FileSha256)` on previews, a unique index on `ImportRuns.PreviewId`, and a unique index on `ImportRuns.IdempotencyKey`. Use a restrict foreign key to `IntegrationConnections`. Add no foreign key from any existing table.
    - Generate migration `AddCatalogImport` after `AddVariantName` so the model snapshot stays linear.
    - _Requirements: 7.14, 7.16, 8.11, 9.6, 13.9_

- [x] 2. Fix CSRF protection on the existing catalog and media endpoints (decision D10)
  - [x] 2.1 Call `AntiforgeryGuard.ValidateAsync` first in every mutating catalog route
    - In `src/PenguinPlank.Api/Endpoints/CatalogEndpoints.cs`, add the guard before any other work in every `MapPost`, `MapPatch`, `MapPut`, and `MapDelete` handler: products, variants, pieces, care profile versions, and any other mutating route in the file. Follow the pattern used in `IntegrationEndpoints.cs` and `AdministrationEndpoints.cs`.
    - Change no authorization, route, idempotency, ETag, or response behavior. Confirm that the Blazor `ApiRequestSender` already attaches the token to these calls and fix it if it does not.
    - _Requirements: 13.4, 14.10_
  - [x] 2.2 Write API tests for the CSRF guard on the catalog endpoints
    - For each mutating catalog route, assert that a request without a valid CSRF token is rejected with the existing 400 ProblemDetails and changes nothing, and that a request with a valid token still succeeds for Owner and Staff.
    - Add the tests to the existing API test classes under `tests/IntegrationTests`, using the existing `WebApplicationFactory` setup.
    - _Requirements: 13.4, 14.10, 19.4_
  - [x] 2.3 Call `AntiforgeryGuard.ValidateAsync` first in every mutating media route
    - In `src/PenguinPlank.Api/Endpoints/MediaEndpoints.cs`, the upload `POST /api/v1/media` currently opts out with `.DisableAntiforgery()` and the metadata `PATCH /api/v1/media/{id}` has no guard. Call the guard before any other work in both, and in any `PUT` or `DELETE` media route present in the file (none exists today; any added later must also call it). Inject `IAntiforgery` as the catalog handlers do.
    - For the multipart upload, read the file from `httpContext.Request.Form.Files` after the guard passes instead of binding `IFormFile` as a handler parameter, so a request without a valid token is rejected before the file is bound or handed to `UploadMediaUseCase`. Keep `.DisableAntiforgery()` only so the framework middleware does not validate a second time.
    - Change no authorization (`StaffOrOwner`, so anonymous callers still receive 401 before the CSRF check), rate limiting, validation, storage, or response behavior.
    - _Requirements: 13.4, 14.10_
  - [x] 2.4 Write API tests for the CSRF guard on the media endpoints
    - In a new class under `tests/IntegrationTests` (for example `Media/MediaCsrfTests.cs`) using `AcceptanceApiFactory`, whose throwaway `FileStore:RootPath` already exists: for the upload and the metadata `PATCH`, and for any `PUT` or `DELETE` media route, assert that a request without a valid CSRF token is rejected with the existing 400 ProblemDetails and changes nothing (no `MediaAsset` row, no file written under the store root, metadata unchanged), and that a request with a valid token (fetched from `GET /api/v1/auth/csrf` after sign-in and sent in `X-CSRF-TOKEN`) is accepted (201 for upload, 200 for the `PATCH`) for both Owner and Staff.
    - Assert an anonymous mutating media request still returns 401 and that media `GET` routes need no token.
    - _Requirements: 13.4, 14.10, 19.4_
  - [x] 2.5 Update the client code and test helpers that call mutating media routes so they send the token
    - The Blazor client (`src/PenguinPlank.Web`) has no media screen or media client, so no production client change is expected. Search `src/PenguinPlank.Web` again to confirm. If any media upload code exists, send the token through `ApiRequestSender`.
    - `tests/IntegrationTests/Acceptance/RestoreToFreshEnvironmentAcceptanceTests.cs`: the upload helper that posts the multipart form to `/api/v1/media` must fetch a token with `AcceptanceApiSession.FetchCsrfTokenAsync` after sign-in and add the `X-CSRF-TOKEN` header.
    - `tests/BrowserTests/MediaAccessSmokeTests.cs`: `UploadPngAsync` must fetch a token from `GET {BaseUrl}/api/v1/auth/csrf` through the same `IAPIRequestContext` (it shares the signed-in cookie jar) and pass it in the request `Headers`. The anonymous upload in the denial test keeps sending no token and must still return 401. Update the class remarks accordingly.
    - Search `tests/` for any other mutating `/api/v1/media` call and update it the same way. The performance harness (`CatalogWorkload`) already sends the token and does not call media routes.
    - _Requirements: 13.4, 19.4_

- [ ]* 3. Checkpoint - migrations and CSRF fix verified
  - Prerequisites: tasks 1.1, 1.2, and 2.1 to 2.5 are complete.
  - Run `dotnet format PenguinPlank.sln --verify-no-changes`, `dotnet build PenguinPlank.sln --configuration Release -warnaserror`, and the UnitTests and IntegrationTests projects. Ensure all tests pass, ask the user if questions arise.

- [x] 4. Implement Variant_Name through Domain, Application, Contracts, and API
  - [x] 4.1 Implement `VariantNamePolicy` in Domain
    - Add `ResolveForUpdate(existing, requested)` (null means unchanged, blank means clear, otherwise trimmed, and more than 200 characters is a validation failure) and `NormalizeForCreate(requested)` (trim, blank is absent, more than 200 characters is a validation failure). Return `Result` values with the existing validation error code.
    - _Requirements: 20.3, 20.4, 20.9_
  - [x] 4.2 Write property test for the variant name update policy
    - **Property 14: Variant name derivation and update policy** (the `ResolveForUpdate` and `NormalizeForCreate` part; the derivation part is added in task 6.2)
    - **Validates: Requirements 20.3, 20.4, 20.9**
  - [x] 4.3 Add allowlisted `PermittedDetails` and import operations to the audit model
    - Add an optional `IReadOnlyDictionary<string, string> PermittedDetails` to `AuditChange`, a static `AuditPermittedDetailKeys` allowlist (`ImportRunId`, `VariantName.Old`, `VariantName.New`, `FileName`, `FileSha256`, `Counts`, `ErrorCode`, `ConnectionId`, `Handle`, `Sku`) enforced in the constructor with `ArgumentException` for an unknown key, and `AuditOperation.ImportCreated = 3` and `ImportUpdated = 4`.
    - Update `AuditEntryFactory.BuildSummary` to append details in sorted key order as `; Key=Value`, and to produce actions such as `ProductVariantImportCreated`. Keep every existing audit summary unchanged.
    - _Requirements: 12.2, 12.5, 20.6_
  - [x] 4.4 Write property test for audit summaries
    - **Property 25: Audit summaries carry permitted detail only**
    - **Validates: Requirements 12.2, 12.5, 20.6**
  - [x] 4.5 Carry `Name` through the Application layer and the EF catalog stores
    - Add `Name` to `CreateVariantRequest`, `UpdateVariantRequest`, `NewVariantRecord`, `ProductVariantView`, and the projection types (`CatalogVariantView`, `OwnerCatalogVariantView`, `CatalogVariantResponseView`, `OwnerCatalogVariantResponseView`, `CatalogVariantProjector`, `CatalogVariantResponseProjector`). Staff receive `Name`.
    - In `CreateVariantUseCase`, normalize with `VariantNamePolicy.NormalizeForCreate`. In `CatalogWriter.UpdateVariantAsync`, resolve with `VariantNamePolicy.ResolveForUpdate` and record old and new name through `PermittedDetails` when the name changed. Map `Name` in `EfCatalogVariantStore.InsertVariantAsync` and `EfCatalogReader`.
    - _Requirements: 20.2, 20.3, 20.4, 20.5, 20.6, 20.7_
  - [x] 4.6 Add `Name` to the Contracts and the API contract mapper
    - Add `string? Name { get; init; }` to `CreateVariantContract`, `UpdateVariantContract` (omitted or null means unchanged, blank means clear), and `VariantResponse`. Update `CatalogContractMapper` in both directions. Keep every existing contract member and behavior so older clients keep working.
    - _Requirements: 20.2, 20.3, 20.7_
  - [x] 4.7 Write unit and API tests for Variant_Name behavior
    - Cover create with a name, create with a name over 200 characters (400), update omitting the name (unchanged), update with a blank name (cleared), update changing only the name (ETag changes and a stale `If-Match` returns 412), Staff visibility of the name, and a request body without `Name` still accepted.
    - _Requirements: 20.2, 20.3, 20.4, 20.5, 20.7, 20.9_

- [x] 5. Implement the CSV decoder, parser, writer, and Shopify record reader in Domain
  - [x] 5.1 Implement `CsvLimits`, `ImportFileResult<T>`, `ImportFileErrorCode`, and `CsvDecoder`
    - Defaults 10,485,760 bytes, 10,000 records, 250 columns, 65,536 field length. `CsvDecoder.Decode` removes a UTF-8 BOM, rejects UTF-16 and UTF-32 BOMs and invalid UTF-8 with an error naming the supported encoding, and never returns a replacement character.
    - File errors carry the stable code, the limit, the value found, and the Record_Number, Line_Number, and column where applicable.
    - _Requirements: 1.5, 1.6, 1.7_
  - [x] 5.2 Implement `ShopifyColumns` and `CsvParser`
    - `ShopifyColumns.IsRetained` and `IsMetafield` per the column table (Handle, Title, Body (HTML), Type, Status, Option1 to 3 Name and Value, Variant SKU, Variant Price, Variant Barcodes, Image Src, Published). Header names match after trimming and ignoring case. `Body (HTML)` is not a metafield.
    - `CsvParser.Parse(text, limits, retain)`: comma delimiter, CRLF or LF records, quoted fields with doubled quotes and embedded line breaks, a final empty line ignored, empty-record counting, quoted-empty cells returned as empty, stop at the first file-level violation with no partial records (unclosed quote with start Line_Number, more than 10,000 records, more than 250 columns, field over 65,536, duplicate header, missing Handle, Title, or Variant SKU column). Record-level errors (stray quote, field-count mismatch) skip that record with Record_Number and Line_Number and continue.
    - Evaluate `retain` once per header column and drop unretained cells as each record is read, so Cost per item is never held. List non-retained headers in header order.
    - _Requirements: 1.2, 1.3, 1.4, 1.8, 2.1, 2.2, 2.3, 2.4, 2.5, 2.6, 2.7, 2.8, 2.9, 2.10, 2.11, 2.12, 2.13_
  - [x] 5.3 Implement `CsvWriter` with the explicit `neutralizeFormulas` option
    - `Format(CsvTable, bool neutralizeFormulas)` quotes any field with a comma, double quote, CR, or LF. When the option is true, prefix a single quote to text beginning with `=`, `+`, `-`, `@`, tab, or CR. The parser never removes that prefix.
    - _Requirements: 2.14, 2.15, 2.16_
  - [x] 5.4 Implement `ShopifyRecord` and `ShopifyRecordReader`
    - Project retained cells into typed `ShopifyRecord` values (option names and values as 3-element arrays) preserving Record_Number and Line_Number. Do not expose any non-retained column.
    - _Requirements: 2.11, 2.13_
  - [x] 5.5 Write property test for the CSV round trip
    - **Property 1: CSV round trip**
    - **Validates: Requirements 2.1, 2.2, 2.12, 2.14, 2.15**
  - [x] 5.6 Write property test for spreadsheet neutralization
    - **Property 2: Spreadsheet neutralization**
    - **Validates: Requirements 2.16**
  - [x] 5.7 Write property test for file-level limits and decoding
    - **Property 3: File-level limits and decoding**
    - **Validates: Requirements 1.2, 1.3, 1.4, 1.6, 1.7**
  - [x] 5.8 Write property test for record-level recovery
    - **Property 4: Record-level recovery**
    - **Validates: Requirements 2.3, 2.4, 2.5**
  - [x] 5.9 Write property test for header classification
    - **Property 5: Header classification**
    - **Validates: Requirements 2.7, 2.8, 2.9, 2.10, 4.14**
  - [x] 5.10 Create the synthetic fixture and example tests for the parser
    - Create `tests/Fixtures/CatalogImport/shopify-products-synthetic.csv` with every shape listed in the design (two-option product, default single-variant product, image-only record, quoted multi-line HTML with entities, duplicate SKU, archived product, blank-SKU record with a SKU-like barcode, two products with equal Titles, a Handle that disagrees with its Title, leading-zero barcode, non-ASCII text, more than 100 columns including metafield columns, and a populated Cost per item column holding the sentinel `COST-SENTINEL-7731.19`). Use only invented data.
    - Include it as a linked content item copied to the output directory in `UnitTests` and `IntegrationTests`, and `BrowserTests` where used.
    - Add boundary example tests: 10,485,760 and 10,485,761 bytes, 10,000 and 10,001 records, 250 and 251 columns, field lengths 65,536 and 65,537, empty file, header-only file, BOM, invalid UTF-8, UTF-16 BOM.
    - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 1.7, 19.7_

- [x] 6. Implement HTML conversion, keys, and candidate mapping in Domain
  - [x] 6.1 Implement `HtmlToPlainText`
    - Discard script and style content, convert p, div, h1 to h6, br, hr, ul, and ol boundaries to line breaks, prefix li with `- `, remove all other tags and attributes (including `data-*`), decode entities once with `System.Net.WebUtility`, replace non-breaking spaces with spaces, collapse three or more line breaks to two, and trim. Never produce markup and never decode twice.
    - _Requirements: 4.2, 4.3_
  - [x] 6.2 Implement `ImportKeyBuilder`, `VariantNameBuilder`, and `TypeTrackingSuggestion`
    - Keys: `p:{handle}` and `v:{handle}|{opt1}|{opt2}|{opt3}`, trimmed, lowercased, with `\` and `|` escaped inside each part. A Shopify identifier column, when present, gives `p:id:{value}` or `v:id:{value}`. Maximum length 200.
    - `VariantNameBuilder.Build` joins non-empty option values with ` / ` in option order and returns null for the single `Default Title` (ignoring case).
    - `TypeTrackingSuggestion`: `TypeKey` (trim, lowercase, blank becomes `(no type)`) and `Suggest` (Serialized when the key ends with `board` or equals `charcuterie`, otherwise Quantity).
    - _Requirements: 4.13, 6.16, 7.4, 11.6_
  - [x] 6.3 Implement the candidate models, message catalog, and `ImportCandidateMapper`
    - Define `ImportSeverity`, `ImportMessage`, `ProductCandidate`, `VariantCandidate`, `ImportCandidates`, `RecordDisposition`, `ImportOptions`, and the stable message codes from the design catalog.
    - Map: group by trimmed, case-insensitive Handle even when non-adjacent; take product-level values and option names from the first record and warn on conflicting later values; image-only records skipped with Info; blank SKU is a row Error (no guessing, with the SKU-in-barcode hint that does not repeat the cell); blank first Title marks every record of the Handle; duplicate SKUs and duplicate option sets flagged with the other Record_Numbers (archived Handles excluded); archived handling and unrecognized status warning; leading apostrophe removal on SKU and barcode; leading zeros kept; price parsing (non-negative, at most four decimals, invariant culture, no symbol or separator); length limits (Title and Type 200, SKU and barcode 64, converted description 4,000 with no truncation, Variant_Name 200); equal-Title Info messages; option value with no option name; Retail price only, never wholesale.
    - Never read or carry a non-retained column.
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5, 3.6, 3.7, 3.8, 3.9, 3.10, 3.11, 3.12, 3.13, 3.14, 3.15, 3.16, 4.1, 4.4, 4.5, 4.6, 4.7, 4.8, 4.10, 4.12, 4.13, 4.14_
  - [x] 6.4 Write property test for grouping of the multi-row format
    - **Property 7: Grouping of the multi-row format**
    - **Validates: Requirements 3.1, 3.2, 3.3, 3.4, 3.7**
  - [x] 6.5 Write property test for duplicate detection
    - **Property 8: Duplicate detection**
    - **Validates: Requirements 3.8, 3.9**
  - [x] 6.6 Write property test for field normalization
    - **Property 9: Field normalization**
    - **Validates: Requirements 3.13, 3.14, 4.1, 4.5, 4.6, 4.7, 4.10**
  - [x] 6.7 Write property test for HTML to plain text
    - **Property 10: HTML to plain text**
    - **Validates: Requirements 4.2, 4.3, 4.8**
  - [x] 6.8 Write property test for external key derivation and add the Variant_Name derivation test
    - **Property 20: External key derivation**
    - **Validates: Requirements 6.16**
    - Also add the derivation half of Property 14 (joined option values, absent for `Default Title`, Error over 200 characters), validating Requirements 4.13 and 20.9.
    - Add example tests for the type suggestion cases `Bread Board`, `Charcuterie`, `Tray`, blank, and `  cutting board  `, and mapper examples from the fixture (blank-SKU Cherry keychain row, equal-Title products, mismatched Handle and Title, leading-zero barcode).
    - _Requirements: 4.13, 6.16, 7.4, 19.9, 20.9_

- [x] 7. Implement the planner, plan model, and apply-side pure policies in Domain
  - [x] 7.1 Define the plan model, catalog facts, and decisions
    - Add `ImportRowOutcome`, `FieldDiff`, `ImportPlanRow`, `ProductDisposition`, `SkuSuggestion`, `TypeTrackingRow`, `ImportPlan`, `ImportDecisions`, `ImportCatalogFacts`, `ExistingProductFact`, `ExistingVariantFact`, `ExistingMappingFact`, `ExistingExternalRefFact`, `StaleRow`, and `ApplyExpectation` as immutable records.
    - _Requirements: 5.1, 5.6, 7.3, 7.7_
  - [x] 7.2 Implement `ImportPlanner.Plan`
    - Implement the ordered planner rules from the design in two passes (match, then validate and diff): parser errors, empty records, image-only, archived skip, mapper errors, key length, mapped match, SKU mapped to another key, SKU suggestion pending, accepted, or declined, create, Handle spanning products, archived matched record, duplicate barcode, external reference divergence, Update with `FieldDiff` list limited to Name, Category, PublicDescription, RetailPrice, and Barcode, and Unchanged. Add `EXTERNAL_REF_MISSING` and `EXTERNAL_REF_KEY_DIFFERS` warnings.
    - Never match on Title. Treat absent candidate values as not supplied. Build the Type_Tracking_Table from rows with outcome Create, add the earlier-apply Info message input, skipped-archived and image-only counts, outcome and severity counts, and the not-imported column list. The planner performs no I/O and reads no clock.
    - _Requirements: 4.9, 5.1, 5.2, 5.7, 6.1, 6.2, 6.3, 6.4, 6.5, 6.6, 6.7, 6.8, 6.9, 6.10, 6.11, 6.12, 6.14, 6.15, 6.16, 6.17, 7.3, 7.4, 11.4, 21.4, 21.5, 21.6_
  - [x] 7.3 Implement `ImportSelection`, `ImportApplyPreconditions`, `ImportPlanVerifier`, and `ImportPreviewLifetime`
    - `ImportSelection.Resolve` selects Create rows and not Update rows by default and applies overrides. `ImportApplyPreconditions.Check` rejects unconfirmed Shopify_Types of selected Creates (naming each), count mismatches, and an empty selection. `ImportPlanVerifier.FindStaleRows` compares outcome, field differences, and error messages for selected rows by Record_Number. `ImportPreviewLifetime.ExpiresAt` and `IsExpired` (expired when now is at or after expiry).
    - _Requirements: 7.10, 8.2, 8.3, 8.5, 8.13, 8.15_
  - [x] 7.4 Implement `ImportReportBuilder`
    - Produce a `CsvTable` with the header `Record_Number, Line_Number, Handle, SKU, Severity, Code, Column, Description` and one row per message. Include only Handle and SKU from the source, plus the offending value named by a `PRICE_INVALID` message. The caller writes it with `neutralizeFormulas: true`.
    - _Requirements: 5.3, 5.4, 5.5_
  - [x] 7.5 Implement the test-support `InMemoryImportCatalog` and its example tests
    - Under `tests/UnitTests/CatalogImport/Support/`, model a catalog that applies a plan with the apply use case's rules: Draft creates, one Product per Handle, mappings and external references with the same key, Channel_Owned_Field-only updates, no other record created or changed. Add example tests so the properties do not rely on an untested oracle. Add CsCheck generators under `tests/UnitTests/CatalogImport/Generators/` for CSV text, Shopify records with sentinel cells, multi-row product definitions, catalogs with mappings and references, and HTML trees with a model renderer.
    - _Requirements: 19.1, 19.2_
  - [x] 7.6 Write property test for plan accounting and message shape
    - **Property 11: Plan accounting and message shape**
    - **Validates: Requirements 3.10, 3.11, 5.1, 5.6, 7.6**
  - [ ]* 7.7 Write property test for error isolation
    - **Property 12: Error isolation**
    - **Validates: Requirements 3.6, 5.2**
  - [ ]* 7.8 Write property test for matching precedence and catalog uniqueness
    - **Property 13: Matching precedence and catalog uniqueness**
    - **Validates: Requirements 4.4, 4.9, 6.1, 6.2, 6.3, 6.4, 6.5, 6.6, 6.7, 6.8, 6.11, 6.15, 11.4**
  - [ ]* 7.9 Write property test for channel-owned differences only
    - **Property 15: Channel-owned differences only**
    - **Validates: Requirements 4.12, 6.9, 6.10, 8.9**
  - [ ]* 7.10 Write property test for the type tracking table and apply preconditions
    - **Property 16: Type tracking table and apply preconditions**
    - **Validates: Requirements 4.11, 7.3, 7.4, 7.5, 7.9, 7.10, 8.2, 8.13, 8.14**
  - [ ]* 7.11 Write property test for the error report
    - **Property 17: Error report**
    - **Validates: Requirements 5.3, 5.4**
  - [ ]* 7.12 Write property test for idempotent and pure planning
    - **Property 18: Idempotent and pure planning**
    - **Validates: Requirements 6.12, 6.13, 9.5**
  - [ ]* 7.13 Write property test for the internal-data and publication invariant
    - **Property 19: Internal-data and publication invariant**
    - **Validates: Requirements 6.14, 8.1, 8.8, 8.10, 8.16, 10.1, 10.2, 10.3, 10.5, 10.6, 10.7, 10.8**
  - [ ]* 7.14 Write property test for mapping and external-reference consistency
    - **Property 21: Mapping and external-reference consistency**
    - **Validates: Requirements 6.17, 11.1, 11.2, 11.7, 21.1, 21.2, 21.4, 21.5, 21.6, 21.7, 21.8**
  - [ ]* 7.15 Write property test for preview lifetime
    - **Property 22: Preview lifetime**
    - **Validates: Requirements 7.14, 8.3**
  - [ ]* 7.16 Write property test for stale-row detection
    - **Property 23: Stale-row detection**
    - **Validates: Requirements 8.5, 8.15**
  - [ ]* 7.17 Write property test that discarded columns never leak
    - **Property 6: Discarded columns never leak**
    - Cover the parse result, candidates, plan, serialized content and plan, messages, the report, audit summaries built from the plan, and captured log lines (the log and stored-table checks are repeated against real services in task 16.7).
    - **Validates: Requirements 2.11, 5.5, 7.16**

- [x]* 8. Checkpoint - Domain import logic verified
  - Prerequisites: all of tasks 1 to 7 are complete. Create-form tasks in task 14 run in parallel and are not prerequisites, but if any are already done their tests are part of this run.
  - Run `dotnet format PenguinPlank.sln --verify-no-changes`, `dotnet build PenguinPlank.sln --configuration Release -warnaserror`, and the UnitTests project. Ensure all tests pass, ask the user if questions arise.

- [x] 9. Implement the Application boundaries, error codes, and use cases
  - [x] 9.1 Add the import error codes and `CatalogImportOptions`
    - Add `ErrorCode` members `ImportFileRejected = 13`, `ImportPreviewNotFound = 14`, `ImportStalePreview = 15`, `ImportApplyRejected = 16`, `ImportAlreadyApplied = 17` (never renumber existing members) and map them in `ErrorCodeHttpMapping` (400, 404, 409, 409, 409). Update the existing exhaustive-mapping test.
    - Add `CatalogImportOptions` (`MaxFileBytes`, `MaxRecords`, `MaxColumns`, `MaxFieldLength`, `PreviewRetentionHours`, `PurgeIntervalMinutes`, `PurgeBatchSize`) with validation that every value is positive, and a mapper to `CsvLimits`.
    - _Requirements: 1.1, 7.11, 8.3, 8.5, 8.6, 9.4, 13.7_
  - [x] 9.2 Define the Application boundaries and record types
    - Add `IImportPreviewStore`, `IImportCatalogFactsReader`, `IExternalReferenceStore`, `IImportRunStore`, `IImportConnectionReader`, `ITransactionRunner`, and `IImportFailureAuditor`, plus `NewImportPreview`, `StoredImportPreview`, `ImportContent`, `NewImportRun`, `ImportRunRecord`, and `ImportConnection`. All take a `CancellationToken`, return typed results for expected failures, and expose no `IQueryable`, `DbContext`, or EF entity.
    - _Requirements: 7.1, 8.4, 8.11, 9.6, 11.3, 13.9, 21.1_
  - [x] 9.3 Implement `CreateImportPreviewUseCase`
    - Validate the connection (exists and platform is Shopify), unit of measure, and idempotency key. Decode, parse, map, load facts, plan, store the preview with both blobs, add the earlier-apply Info message from `FindLastAppliedAsync`, and write the preview-created audit entry with `PermittedDetails` (`FileName`, `FileSha256`, `Counts`). Return `ImportFileRejected` for file-level failures without storing anything.
    - Run under the `CreateCatalogImportPreview` idempotency operation, hashing the file SHA-256, connection, unit, archived option, and file name.
    - _Requirements: 1.5, 7.1, 7.2, 7.12, 7.13, 7.15, 9.1, 12.6_
  - [x] 9.4 Implement the decisions, read, row-listing, and report use cases
    - `UpdateImportDecisionsUseCase` validates decisions, recomputes the plan from stored content, and saves under `If-Match` (idempotency operation `UpdateCatalogImportDecisions`). `GetImportPreviewUseCase` and `ListImportPreviewRowsUseCase` return the summary and filtered, paged rows (default page size 50, maximum 200, with total count) and treat an expired preview as `ImportPreviewNotFound`. `BuildImportReportUseCase` builds the report with `neutralizeFormulas: true`.
    - _Requirements: 5.3, 5.6, 5.7, 7.5, 7.6, 7.7, 7.8, 7.9, 7.11_
  - [x] 9.5 Implement `ApplyImportPreviewUseCase`
    - Preconditions through `ImportApplyPreconditions`, then `ITransactionRunner.RunAsync`: claim the preview (Active to Applying), recompute the plan from stored content with confirmed decisions, compare through `ImportPlanVerifier` (stale means `ImportStalePreview` with the differing rows), then process selected rows grouped by Handle in file order.
    - Create each Product once per Handle through `ICatalogWriter.CreateProductAsync` with empty internal notes, and each variant through `ICatalogWriter.CreateVariantAsync` with the confirmed tracking mode, chosen unit, barcode, retail price, and Name. Create mappings through `IEntityMappingStore.MapAsync` and references through `IExternalReferenceStore`. For updates, read the current record, resend every current value plus the changed Channel_Owned_Fields with the read `ETagToken` and `Name` null. Handle accepted suggestions and missing references. Never change tracking mode, publication state, or any internal-only field.
    - Write one `ImportRun` audit entry, per-record `ImportCreated` and `ImportUpdated` entries with `ImportRunId`, the `ImportRun` row, mark the preview applied and delete its blobs, all inside the transaction. Map failed catalog results and database uniqueness violations to `ImportApplyRejected` with the failing rows. On failure, save the `ImportRunFailed` audit through `IImportFailureAuditor` after rollback. A second apply returns `ImportAlreadyApplied` with the original run id. Run under the `ApplyCatalogImport` idempotency operation, recording both actors when they differ.
    - _Requirements: 8.1, 8.2, 8.3, 8.4, 8.5, 8.6, 8.7, 8.8, 8.9, 8.10, 8.11, 8.12, 8.13, 8.14, 8.15, 8.16, 9.2, 9.3, 9.4, 9.7, 10.1, 10.2, 10.4, 10.5, 10.6, 10.7, 11.1, 11.2, 11.3, 11.5, 12.1, 12.2, 12.3, 12.4, 21.1, 21.2, 21.3_
  - [x] 9.6 Implement `PurgeExpiredImportPreviewsUseCase`
    - Call `IImportPreviewStore.PurgeExpiredAsync(now, batchSize)` using `TimeProvider` and `CatalogImportOptions`. The operation is idempotent. Keep the header, file name, hash, and outcome counts.
    - _Requirements: 7.14_
  - [ ]* 9.7 Write property test for apply replay
    - **Property 24: Apply replay**
    - **Validates: Requirements 9.2**
  - [ ]* 9.8 Write unit tests for the use cases with hand-written fakes
    - Use fakes for the stores, writer, mapping store, `ITransactionRunner`, idempotency store, and `FakeTimeProvider`. Cover success, file rejection, unknown connection, non-Shopify connection, missing key, expired preview, unconfirmed Types, count mismatch, stale preview, catalog rule failure with rollback result, duplicate apply, cancellation, failed dependency, failure-audit-after-rollback, and the update builder sending every unchanged field.
    - _Requirements: 8.2, 8.3, 8.5, 8.6, 8.13, 9.1, 9.3, 9.7, 12.3, 19.1_

- [x] 10. Implement the Infrastructure stores and transaction support
  - [x] 10.1 Implement `EfImportPreviewStore` and the stored blob format
    - Gzip-compressed UTF-8 JSON (`JsonSerializerDefaults.Web`, enums as strings, decimals as invariant strings) with `FormatVersion`. Implement save, get, content and plan reads, decisions save under row version, `TryClaimForApplyAsync` using `ExecuteUpdateAsync ... WHERE Status = 'Active' AND ExpiresAtUtc > @now`, `MarkAppliedAsync` (status and blob deletion), and batched `PurgeExpiredAsync` that also expires `Applying` rows past expiry.
    - _Requirements: 7.14, 7.16, 8.11, 13.9_
  - [ ]* 10.2 Write property test for the stored content round trip
    - **Property 28: Stored content round trip**
    - **Validates: Requirements 7.14, 7.16**
  - [x] 10.3 Implement the facts reader and the remaining EF stores
    - `EfImportCatalogFactsReader` (narrow no-tracking projections of variants, products, mappings for the connection's platform and account with owner types Product and ProductVariant, and external references for the platform), `EfExternalReferenceStore` (adds `ProductExternalRef` and `VariantExternalRef` to the tracked context, caller owns `SaveChanges`), `EfImportRunStore`, and `EfImportConnectionReader` (read-only projection with no mutation path to the connection).
    - _Requirements: 6.1, 8.12, 9.6, 11.3, 11.5, 21.1, 21.7_
  - [x] 10.4 Implement `EfTransactionRunner` and `EfImportFailureAuditor`
    - `EfTransactionRunner`: begin a transaction, commit on a successful `Result`, roll back and call `ChangeTracker.Clear()` on a failed `Result` or exception (rethrowing with the stack preserved), and reject nested use with `InvalidOperationException`. `EfImportFailureAuditor` saves the failure `AuditEntry` (actor, file hash, stable error code only) in its own `SaveChanges` after rollback.
    - _Requirements: 8.4, 12.3, 12.4_

- [ ]* 11. Checkpoint - Application and Infrastructure verified
  - Prerequisites: all of tasks 1 to 10 are complete. Create-form tasks in task 14 are not prerequisites, but if any are already done their tests are part of this run.
  - Run `dotnet format PenguinPlank.sln --verify-no-changes`, `dotnet build PenguinPlank.sln --configuration Release -warnaserror`, and the UnitTests project, plus the IntegrationTests project against the real SQL Server fixture. Ensure all tests pass, ask the user if questions arise.

- [x] 12. Implement the API layer
  - [x] 12.1 Add the import Contracts
    - Under `PenguinPlank.Contracts.CatalogImport` add `ImportPreviewResponse` (with the stock-not-imported statement and `AlreadyAppliedOn`), `ImportPreviewRowResponse`, `TypeTrackingRowResponse`, `SkuSuggestionResponse`, `FieldDiffResponse`, `ImportMessageResponse`, `ImportDecisionsContract`, `TypeTrackingDecision`, `ApplyImportContract`, and `ImportRunResponse`. Use stable string values for enum-like members. No persistence entity and no dependency on server code.
    - _Requirements: 5.6, 7.2, 7.3, 7.7, 7.8, 8.10_
  - [x] 12.2 Wire the composition root for the import module
    - Add an `AddCatalogImport` service extension registering the use cases, the Infrastructure stores, `ITransactionRunner`, validated `CatalogImportOptions` (section `CatalogImport`, validated at startup like `RateLimitingOptions`), and mappers. Use correct lifetimes: no singleton captures the scoped `DbContext`. Call it from the existing composition extensions. Add `CatalogImport` defaults to `appsettings.json` and the production template.
    - _Requirements: 1.8, 13.1_
  - [x] 12.3 Implement `ImportUploadReader`
    - Reject a `Content-Length` over `MaxFileBytes` with `UploadRejected` (413) before reading. Read `Request.Body` into a bounded `MemoryStream` that stops at `MaxFileBytes + 1`. Set `IHttpMaxRequestBodySizeFeature.MaxRequestBodySize` for the endpoint. Accept only `text/csv`, `application/csv`, and `application/vnd.ms-excel` content types. Compute SHA-256 over the bytes read. Never write the body to disk.
    - _Requirements: 1.1, 1.8, 1.9_
  - [x] 12.4 Implement `CatalogImportEndpoints` and the contract mapper
    - Map the route group `/api/v1/catalog-imports` with `RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)`: `POST /previews`, `GET /previews/{id}`, `GET /previews/{id}/rows`, `PUT /previews/{id}/decisions` (requires `If-Match` and `Idempotency-Key`), `GET /previews/{id}/report` (`text/csv`), `POST /previews/{id}/apply`, and `GET /runs/{id}`. Every `POST` and `PUT` calls `AntiforgeryGuard.ValidateAsync` first. Preview and apply use the `costly` rate-limit policy. Map `Result` failures through `CatalogResults.Problem`, and add the `rows` (at most 200) and `rowCount` ProblemDetails extensions for `ImportStalePreview` and `ImportApplyRejected`. Return `ETag` and `Location` as specified.
    - _Requirements: 5.3, 5.6, 7.1, 7.5, 7.6, 7.11, 8.1, 8.10, 9.1, 13.1, 13.2, 13.3, 13.4, 13.6, 13.7_
  - [x] 12.5 Implement `ImportPreviewRetentionHostedService`
    - A `BackgroundService` that creates a scope per run through `IServiceScopeFactory` and calls `PurgeExpiredImportPreviewsUseCase` every `PurgeIntervalMinutes`, reading time through `TimeProvider`. Register it only when a database connection string is configured, the same way as `IntegrationWorkerHostedService`. Log structured events without any cell value.
    - _Requirements: 7.14, 13.8_
  - [x] 12.6 Add OpenAPI descriptions for the import endpoints
    - Describe each endpoint with request and response shapes, Owner-only permission, the stable error codes, and examples, using the same description mechanism as the existing endpoints.
    - _Requirements: 18.3_
  - [ ]* 12.7 Write API tests for the import endpoints
    - Using the existing `WebApplicationFactory` setup, assert for every route: 401 anonymous and 403 Staff with no file stored; a missing `Idempotency-Key` returns 400; a missing or invalid CSRF token is rejected on every `POST` and `PUT`; an oversize body returns 413 with `UploadRejected` before the body is read; a missing `If-Match` on decisions returns 400 and a stale one 412; ProblemDetails shape and stable codes; costly rate-limit metadata on preview and apply; the OpenAPI document lists the endpoints; and existing catalog endpoints still accept bodies without `Name`.
    - _Requirements: 1.1, 9.1, 13.1, 13.2, 13.3, 13.4, 13.7, 18.3, 19.4_

- [ ]* 13. Checkpoint - API verified
  - Prerequisites: all of tasks 1 to 12 are complete. Create-form tasks in task 14 are not prerequisites, but if any are already done their tests are part of this run.
  - Run `dotnet format PenguinPlank.sln --verify-no-changes`, `dotnet build PenguinPlank.sln --configuration Release -warnaserror`, and the UnitTests and IntegrationTests projects. Ensure all tests pass, ask the user if questions arise.

- [x] 14. Implement the Blazor client: Create forms, Variant_Name display, and the Import page
  - Dependency split: tasks 14.2 to 14.9 (Create forms, drafts, create session, entry points, Variant_Name display) depend only on task 2.1 (catalog CSRF guard) and the Variant_Name slice (tasks 4.1, 4.3, 4.5, 4.6) and run in parallel with the import backend (tasks 5 to 12). They use the existing `ICatalogApiClient` create methods, which need no addition. Tasks 14.1 and 14.10 to 14.12 depend on the import API.
  - [x] 14.1 Extend `ApiRequestSender` and add `IImportApiClient` and `ImportApiClient`
    - Add `SendBytesAsync<TResponse>(HttpMethod, path, byte[] body, contentType, idempotencyKey, ct)` reusing the existing CSRF and idempotency-key handling, and `GetTextAsync` for the report download. `ImportApiClient` wraps the import endpoints with typed methods for preview, get, rows, decisions, report, apply, and run lookup.
    - Depends on the import endpoints (task 12.4) and contracts (12.1).
    - _Requirements: 7.1, 8.1, 9.1, 17.8_
  - [x] 14.2 Implement `ProductCreateDraft`, `VariantCreateDraft`, and `PieceCreateDraft`
    - Depends on the `Name` member of `CreateVariantContract` (task 4.6) only.
    - Mirror `VariantDraft`: `Validate()` returns every problem (missing or over-length name, missing SKU, missing tracking mode, blank unit, negative dimension, dimension without unit, negative price, Variant_Name over 200) and `ToContract()` trims text and treats blank optional text as absent. Reuse the existing maximum lengths and required-field rules.
    - _Requirements: 14.2, 15.2, 15.4, 16.3, 16.4_
  - [x] 14.3 Write property test for create-form validation
    - **Property 26: Create-form validation**
    - **Validates: Requirements 14.2, 15.4, 16.4**
  - [x] 14.4 Implement `CatalogCreateSession<TRequest>`
    - Has no dependency on the import work.
    - Mirror `CatalogEditSession` without an ETag. Hold the request and idempotency key after a connectivity or server failure, reuse the key only when the identical request is resubmitted, use a new key otherwise, never queue a request, and keep the entered values after every failure.
    - _Requirements: 14.4, 14.6, 15.7, 16.6_
  - [x] 14.5 Write property test for create-session key reuse
    - **Property 27: Create-session key reuse**
    - **Validates: Requirements 14.6, 15.7, 16.6**
  - [x] 14.6 Implement `ProductCreate.razor` at `/catalog/products/new`
    - Depends on tasks 2.1, 14.2, and 14.4 only.
    - Fields: name, category, public description, internal notes. List problems in a `role="alert"` region and focus the first invalid field before any request. Disable submit and set `aria-busy` while saving. Show the unsaved state with retry on connectivity loss, keep values on a validation error, state that the product is created in Draft and is not public, and navigate to the product edit page on success. Available to Staff and Owner.
    - _Requirements: 14.2, 14.3, 14.4, 14.5, 14.6, 14.7, 14.8, 14.9, 14.10_
  - [x] 14.7 Implement `VariantCreate.razor` at `/catalog/variants/new?productId={guid}`
    - Depends on tasks 2.1, 4.6, 14.2, and 14.4 only.
    - Fields: product (active, non-archived products only, preselected from the query), Variant_Name, SKU, tracking mode (required, no default), unit of measure, barcode, dimensions with unit, finish, retail price, wholesale price, case pack, care profile. Show `DuplicateSku` beside the SKU field and focus it, show duplicate-barcode and archived-product errors beside the field, keep values, and state that tracking mode cannot change after stock history exists. Apply the same submit, busy, and retry behavior as the product form.
    - _Requirements: 15.1, 15.2, 15.3, 15.4, 15.5, 15.6, 15.7, 15.8, 14.10_
  - [x] 14.8 Implement `PieceCreate.razor` at `/catalog/pieces/new?variantId={guid}`
    - Depends on tasks 2.1, 14.2, and 14.4 only.
    - Fields: variant (active, non-archived, serialized variants only, preselected from the query), optional piece code, actual dimensions with unit, finish, production date, story. Show `DuplicatePieceCode` beside the piece code field and focus it. State that the piece and its story are created in Draft and are not public. Apply the same submit, busy, and retry behavior.
    - _Requirements: 16.1, 16.2, 16.3, 16.4, 16.5, 16.6, 16.7, 14.10_
  - [x] 14.9 Add create entry points and show Variant_Name in the existing pages
    - Add "Add product" to `ProductList`, "Add variant" to `VariantList` and `ProductEdit`, and "Add piece" to `PieceList` and to `VariantEdit` for a serialized variant. Show `Name` in `VariantList` and `VariantEdit`. Add `Name` to `VariantDraft` and send the current value in `UpdateVariantContract`, so the edit form never silently clears the name.
    - _Requirements: 14.1, 15.1, 16.1, 20.7_
  - [x] 14.10 Add the Owner-only navigation item and its unit test
    - Depends on the Import page (14.12) and therefore on the import API.
    - Add `new("Import catalog", "catalog/import")` to `NavigationCatalog`, owner-only, directly after "Products & Stock". Staff do not receive it. Add a unit test for both roles.
    - _Requirements: 13.5, 17.1_
  - [x] 14.11 Implement the Import page child components
    - Depends on the import client (14.1).
    - `ImportUploadPanel` (Shopify connection selector, unit of measure initially "each", archived checkbox, `InputFile` limited to 10,485,760 bytes with the limits and UTF-8 encoding shown and no request for a larger file), `ImportSummaryPanel` (counts per outcome and severity, archived and image-only counts, not-imported columns, the statement that stock is not in the file), `ImportTypeTable` (nothing preselected, apply disabled until every row has a choice), `ImportRowList` (table at wide widths, one card per row at narrow widths, filters, selection checkboxes with Creates on and Updates off, before and after differences, Variant_Name per Create row, suggestion accept and decline, keyboard access and accessible labels, all text rendered encoded), `ImportConfirmDialog`, and `ImportResultPanel` (counts and a link to the product list).
    - _Requirements: 17.2, 17.3, 17.4, 17.5, 17.6, 17.7, 17.8, 17.9, 17.13, 17.14, 17.15, 17.16_
  - [x] 14.12 Implement `ImportPage.razor` at `/catalog/import`
    - Depends on the import client (14.1) and the child components (14.11).
    - Wrap in the existing `OwnerOnly` component so Staff direct navigation shows the access-denied message. Implement the state machine `Idle`, `Uploading`, `Reviewing`, `Confirming`, `Applying`, `Applied`, `ApplyUnknown`, `ApplyRejected`. Generate one idempotency key per confirmed apply and keep it in page state. Disable apply while in progress. After connectivity loss show "result unknown" and retry with the same key (and offer run-id lookup), never starting a new apply. Show stale, expired, and rejected results with the affected rows and an offer to create a new preview.
    - _Requirements: 13.5, 17.9, 17.10, 17.11, 17.12, 17.13_

- [x]* 15. Checkpoint - Blazor client builds and unit tests pass
  - Prerequisites: all of tasks 1 to 14 are complete, which includes the Create forms (14.2 to 14.9) and the import-dependent client work (14.1, 14.10 to 14.12), and therefore the whole import API (task 12).
  - Run `dotnet format PenguinPlank.sln --verify-no-changes`, `dotnet build PenguinPlank.sln --configuration Release -warnaserror`, and the UnitTests project. Ensure all tests pass, ask the user if questions arise.

- [x] 16. Add integration, component, and browser tests
  - [x] 16.1 Write bUnit tests for the three Create forms
    - With fake `ICatalogApiClient`: problems listed in a `role="alert"` region and first invalid field focused with no request sent; submit disabled and `aria-busy` while saving; connectivity loss keeps values and the same key and offers a retry; validation errors keep values; `DuplicateSku` and `DuplicatePieceCode` appear beside their fields and focus them; the Draft and tracking-mode statements; selectors list only eligible products and variants; the forms are available to Staff and Owner.
    - _Requirements: 14.3, 14.5, 14.6, 14.7, 14.9, 14.10, 15.3, 15.5, 15.8, 16.2, 16.5, 16.7, 19.5_
  - [ ]* 16.2 Write bUnit tests for the Import page
    - With a fake `IImportApiClient`: Staff sees the access-denied message; a file over 10 MiB sends no request; the Type table has nothing selected and apply stays disabled until every Type is confirmed; Create rows start selected and Update rows start unselected; differences show before and after; the confirmation lists counts and states nothing is published; apply is disabled in progress; connectivity loss shows "result unknown" and retries with the same key; stale, expired, and rejected results list rows and offer a new preview; the result view shows counts and the product list link.
    - _Requirements: 13.5, 17.3, 17.6, 17.7, 17.9, 17.10, 17.11, 17.12, 17.13, 17.15, 19.5_
  - [ ]* 16.3 Write integration tests for the migrations
    - Against an isolated, freshly migrated real SQL Server database: `AddVariantName` on a database with existing variants adds one nullable `nvarchar(200)` column and leaves every existing row unchanged, and `AddCatalogImport` creates the three tables with the specified indexes and constraints.
    - _Requirements: 19.3, 20.1, 20.8_
  - [ ]* 16.4 Write integration tests for atomic rollback, idempotent replay, and concurrency
    - Atomic rollback when the last selected row fails (a SKU inserted by a competing connection after the preview) leaves zero new products, variants, mappings, references, record audit entries, and `ImportRuns` rows, and writes one failure audit entry. Preview and apply replay with the same key returns the original result and writes one run. A second key on an applied preview returns `ImportAlreadyApplied`. A rolled-back apply succeeds under a new key. Two concurrent applies of one preview leave exactly one success. Concurrent creation of the same SKU and a concurrent mapping for the same key are rejected by the unique indexes and surface as `ImportApplyRejected`.
    - _Requirements: 7.13, 8.4, 8.6, 8.11, 9.2, 9.4, 9.6, 9.7, 12.3, 19.3_
  - [ ]* 16.5 Write integration tests for internal-only data, audit, and ETag behavior
    - Snapshot products, variants, pieces, care, wood, media, listings, and external references before and after an Update apply and assert that only Channel_Owned_Fields differ and the `IntegrationConnection` row is byte-identical. Assert audit entries exist if and only if their records exist, and each record entry carries the run id. Assert the variant ETag changes when only the name changes and a stale `If-Match` is refused with 412. Re-previewing the same file after apply shows no Create rows.
    - _Requirements: 9.5, 10.4, 10.5, 11.5, 12.1, 12.2, 12.4, 12.6, 20.5, 21.7, 19.3_
  - [ ]* 16.6 Write integration tests for mapping and external-reference consistency
    - For each combination of mapping present or absent and reference present or absent, assert the planner messages and that apply creates exactly one mapping and one reference per created record with equal key and platform, never changes or deletes an existing reference, and rolls back both together on failure.
    - _Requirements: 6.17, 11.1, 11.2, 11.7, 21.1, 21.2, 21.3, 21.4, 21.5, 21.6, 21.7, 21.8_
  - [ ]* 16.7 Write integration tests for retention and the cost sentinel
    - With `FakeTimeProvider` advanced past 24 hours, `PurgeExpiredImportPreviewsUseCase` deletes the blobs, keeps the header with file name, hash, and counts, and a read returns 404. Applied previews have no blobs after commit. After a preview and apply of the fixture, a text search of every table and the captured logs finds no `COST-SENTINEL-7731.19` and no imported cell value in logs.
    - _Requirements: 7.14, 7.16, 13.8, 19.3, 19.8_
  - [ ]* 16.8 Write the performance tests and record the bounds
    - Time a preview of a 700-row file and an apply of 1,000 creates against real SQL Server. Fail only past a generous bound, and record the measured times and the bound in `docs/performance/catalog-import-performance.md`. If the apply bound is exceeded, implement the documented fallback in this task: an additional `CreateVariantUseCase` overload that accepts a pre-loaded `CatalogUniquenessSnapshot`, updates it as it creates, and calls the same pure `SkuPolicy` and `DimensionPolicy` functions, then use it from `ApplyImportPreviewUseCase`. Otherwise leave the normal writer path in place.
    - _Requirements: 8.7, 8.16, 19.3_
  - [ ]* 16.9 Write the Playwright browser flows
    - On the existing `BrowserApiFactory` host: sign in as Owner, open Import catalog, upload the synthetic fixture, confirm Type choices, review, apply, and open the product list to see the created Draft products; a second import of the same file shows no Create rows. Create a product, a serialized variant under it, and a piece under that variant through the forms. Add a narrow-viewport check that the row list shows cards and the selection checkbox is reachable by keyboard.
    - _Requirements: 8.1, 9.5, 17.5, 19.6_

- [x] 17. Write the import documentation
  - [x] 17.1 Write `docs/catalog-csv-import.md`
    - Cover how to produce the Shopify export, the limits (10 MiB, 10,000 records, 250 columns, 65,536-character fields), UTF-8 encoding, the column mapping table, how multi-record products map to Product and ProductVariant, how Handle-based keys and the `p:` and `v:` prefixes are derived, the per-Type tracking table, the archived-product default, the HTML-to-text conversion, the blank-SKU row error, which data is never overwritten, how to read the error report, and that the import does not import stock, images, costs, weights, dimensions, or orders and publishes nothing. Link it from `docs/runbook-deployment-backup-restore.md` where imports are relevant.
    - _Requirements: 18.1, 18.2, 18.4_

- [x] 18. Final checkpoint - Catalog CSV import and Create forms complete
  - Prerequisites: all required (non-optional) tasks 1 to 17 are complete. Optional `*` tasks need not have been done.
  - Run `dotnet format PenguinPlank.sln --verify-no-changes` and `dotnet build PenguinPlank.sln --configuration Release -warnaserror`, both of which must pass, and run whatever tests exist in the UnitTests, IntegrationTests (real SQL Server), and BrowserTests projects. Ensure all existing tests pass, ask the user if questions arise. The optional tests do not have to have been written.

## Notes

- Implementation tasks are required. Property tests, test-writing tasks, and test checkpoints that are not yet done are marked optional with `*` by owner decision, so they do not block the API and Blazor work.
- Each task references specific requirement clauses for traceability, and each property task names the design property it implements.
- Property tests validate universal properties. Unit, integration, bUnit, and Playwright tests validate examples, edge cases, SQL behavior, and UI behavior.
- Checkpoints run the same format, build (warnings as errors), and test gates as CI.
- The catalog CSRF fix (task 2.1) lands before any Create form (tasks 14.6 to 14.8) so the forms never ship against unguarded endpoints. The media fix (tasks 2.3 to 2.5) is independent of the forms.
- The Create forms (14.2 to 14.9) and their tests (14.3, 14.5, 16.1) depend only on task 2.1 and the Variant_Name slice, so they run in parallel with the import backend. Only 14.1 and 14.10 to 14.12 and their tests (16.2, 16.9) wait for the import API.
- Checkpoints are not in the dependency graph. Each lists its prerequisites in its own task text and runs after all of them.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1", "2.1", "2.3", "4.1", "4.3", "5.1", "6.1"] },
    { "id": 1, "tasks": ["1.2", "2.2", "2.4", "2.5", "4.2", "4.4", "4.5", "5.2", "5.3", "6.2", "14.4"] },
    { "id": 2, "tasks": ["4.6", "5.4", "5.5", "5.6", "5.7", "5.8", "5.9", "5.10", "6.8", "14.5"] },
    { "id": 3, "tasks": ["4.7", "6.3", "14.2"] },
    { "id": 4, "tasks": ["6.4", "6.5", "6.6", "6.7", "7.1", "14.3", "14.6", "14.7", "14.8"] },
    { "id": 5, "tasks": ["7.2", "7.3", "7.4", "7.5", "9.1", "9.2", "12.1", "14.9"] },
    { "id": 6, "tasks": ["7.6", "7.7", "7.8", "7.9", "7.10", "7.11", "7.12", "7.13", "7.14", "7.15", "7.16", "7.17", "9.3", "9.4", "9.5", "9.6", "10.1", "10.3", "10.4", "12.3", "16.1"] },
    { "id": 7, "tasks": ["9.7", "9.8", "10.2", "12.2"] },
    { "id": 8, "tasks": ["12.4", "12.5"] },
    { "id": 9, "tasks": ["12.6", "12.7", "14.1"] },
    { "id": 10, "tasks": ["14.11", "16.3", "16.4", "16.5", "16.6", "16.7", "16.8"] },
    { "id": 11, "tasks": ["14.12"] },
    { "id": 12, "tasks": ["14.10", "16.2"] },
    { "id": 13, "tasks": ["16.9", "17.1"] }
  ]
}
```
