# Requirements Document

## Introduction

This document defines the requirements for the Catalog CSV Import and Catalog Create Forms spec for the Penguin Plank private business application. It is a small spec that runs after Phase A (foundation and shared catalog) and before Phase B (workshop, stock and market operations).

Shopify is the source of truth for Penguin Plank's products. Phase A delivered the catalog domain, the `/api/v1` catalog endpoints, the typed API client methods, the idempotency pipeline, ETag concurrency, audit, Owner/Staff authorization, the external entity mapping store, and the Blazor shell with list and edit pages. Three gaps remain:

1. The Browser_Client cannot create a Product, ProductVariant, or ProductPiece. The API POST endpoints and typed client methods exist, but no Blazor page calls them.
2. No import exists, so the catalog must be typed in by hand even though it already lives in Shopify.
3. A ProductVariant has no human-readable name, so variants of one product (for example "Walnut / Small" and "Maple / Large") can be told apart only by SKU.

This spec closes all three gaps:

- **CSV catalog import (R12 subset, Section 10 import policy).** An Owner uploads a standard Shopify product export CSV, reviews a preview of what would be created, updated, or skipped with per-row errors, and explicitly confirms an apply. The apply is atomic, idempotent, and audited. It never overwrites internal-only data. SKU matches are suggestions, Shopify identifiers are preserved as external mappings, and new items are created in Draft and are never published.
- **Create forms (R01, A5 subset).** Blazor forms for Product, ProductVariant, and ProductPiece in the existing catalog views, following the existing stale-edit, idempotency, and validation patterns, plus an Import page. The forms are available to both Staff and Owner.
- **Variant name.** An additive, optional, human-readable Name on ProductVariant, carried through the Contracts DTOs and the variant list, create, and edit forms, and filled by the import from the Shopify option values.

The requirements were refined against a real Shopify export (about 105 columns, several hundred records, roughly 70 products). That export has no Variant Inventory Qty column and no numeric Shopify product or variant identifier column. The Handle is therefore the only external key for products, and Handle plus option values is the only external key for variants. Stock quantities cannot be imported from this file; stock is entered later through Phase B receipts.

This spec implements the CSV fallback path named in R12 and Section 10 of the master specification. It does not implement the live Shopify connector (Phase E1). The import is designed so that the later connector reuses the same mappings and preview/diff logic.

### Scope exclusions (no requirements are written for these)

- Live Shopify API access, OAuth, webhooks, polling, and any connector enablement (Phase E1). The Shopify IntegrationConnection used by the import stays disabled.
- Orders, refunds, and sales import (Phase E).
- Stock, opening-stock, and inventory-quantity import (Phase B and C). Inventory columns in the CSV are ignored. The real export has no quantity column.
- Dimension import. Dimensions exist in the export only as metafield text such as "11.0in" and are listed as "not imported".
- Weight import. Variant Grams and Variant Weight Unit are not imported.
- Product and variant publication. Every new record is created in Draft.
- Outbound publishing or any write back to Shopify (Phase F).
- Image download or media import, wholesale contact import, and cost or costing import.
- Customer-facing features.
- Formats other than the standard Shopify product export CSV.

### Defaults and limits

The numeric limits and retention period below were chosen to fit the planning envelope of 5,000 variants and are confirmed by the Owner. They are stated as requirements so that they are testable.

| Item | Value |
|---|---|
| Maximum file size | 10 MiB (10,485,760 bytes) |
| Maximum data records | 10,000 (excluding the header record) |
| Maximum columns | 250 (the real export has about 105 because Shopify adds one column per product metafield) |
| Maximum field length | 65,536 characters |
| Preview retention | 24 hours from creation |
| Unit of measure for new variants | "each", chosen at upload |
| Tracking mode for new variants | Chosen per Shopify Type in the Type_Tracking_Table; suggestion Serialized when the Type ends with "Board" or equals "Charcuterie" (case-insensitive), otherwise Quantity |
| Archived Shopify products | Skipped by default; the Owner may include them (Owner decision) |
| Product public description maximum length | 4,000 characters (existing Phase A Product.PublicDescription column) |
| Variant name maximum length | 200 characters |

Existing Phase A maximum lengths used by this spec: Product name 200, Product category 200, Product public description 4,000, ProductVariant SKU 64, ProductVariant barcode 64, external reference ExternalId 200, external reference Platform 64. The Phase A Product name has no uniqueness constraint.

## Glossary

- **System**: The Penguin Plank application as a whole (API, application/domain services, infrastructure, and Blazor WebAssembly client), unless a more specific component is named.
- **API**: The ASP.NET Core HTTPS JSON service exposing business endpoints under `/api/v1`.
- **Browser_Client**: The Blazor WebAssembly responsive web client.
- **Owner**: A staff account role with access to all business modules, imports, and configuration.
- **Staff**: A staff account role with catalog access but no access to imports, financial information, or user administration.
- **Actor**: The authenticated Owner or Staff user responsible for a business mutation.
- **Shopify_Export_File**: A CSV file produced by the Shopify admin "Export products" function, with one header record followed by data records.
- **CSV_Parser**: The component that decodes bytes into text, then parses RFC 4180 style CSV text into a header and records.
- **CSV_Writer**: The component that formats header and records back into RFC 4180 CSV text. It is the pretty printer paired with the CSV_Parser.
- **Import_Mapper**: The component that groups parsed records by Handle and converts them into normalized product and variant candidates.
- **Import_Planner**: The pure component that compares candidates with the current catalog and existing mappings and produces an Import_Plan.
- **Import_Plan**: The ordered set of planned row outcomes for one Shopify_Export_File, with per-field differences and messages.
- **Import_Preview**: A stored Import_Plan, the file content it was computed from, its content hash, its options, and its expiry, identified by a preview identifier.
- **Import_Run**: One apply of an Import_Preview, recorded with its outcome and counts.
- **Record_Number**: The 1-based position of a data record in the file, excluding the header record.
- **Line_Number**: The 1-based physical line in the file on which a record starts. A record with quoted line breaks spans several lines.
- **Handle**: The Shopify product handle column, which groups all variant records of one product.
- **Row_Outcome**: The planned result for one candidate: Create, Update, Unchanged, Skipped, or Error.
- **Row_Message**: A diagnostic with a stable code, a severity of Error, Warning, or Info, the Record_Number, the Line_Number, the column name, and a human-readable description.
- **Channel_Owned_Field**: A catalog field the import may overwrite on an existing record because Shopify is the source of truth for it: Product name, Product category, Product public description, ProductVariant retail price, and ProductVariant barcode.
- **Internal_Only_Data**: Catalog data the import must never create (beyond the creation defaults stated in Requirement 10), change, or clear on an existing record: internal notes, publication state of existing records, active/archived status, tracking mode of existing variants, unit of measure of existing variants, Variant_Name of existing variants, wholesale price, case pack, finish, dimensions, care profile and care versions, wood composition, all ProductPiece records, costing, production data, media, and channel listings.
- **Shopify_Connection**: An IntegrationConnection whose platform is Shopify. The import uses its account as the mapping account. The import never enables, pauses, or otherwise changes the connection.
- **Entity_Mapping_Store**: The existing IEntityMappingStore boundary that preserves platform, account, and external identifiers under a unique association to an internal record.
- **SKU_Suggestion**: A suggested match between a candidate variant and an existing ProductVariant whose SKU is equal after trimming and case-insensitive comparison. A SKU_Suggestion is never an authoritative mapping until the Owner accepts it.
- **External_Key**: The deterministic identifier derived from the file for a product or variant and stored as the external identifier in an entity mapping and in the matching external reference record (see Import Mapping Decisions). It is at most 200 characters.
- **Idempotency_Key**: A caller-supplied key for a mutating command, persisted with caller, operation, and payload hash.
- **ETag / Row_Version**: The optimistic-concurrency token of a mutable aggregate, exposed as an HTTP ETag and required through `If-Match` for edits.
- **ProblemDetails**: The structured error response carrying a stable business error code and a correlation identifier.
- **Create_Form**: A Browser_Client form that creates a Product, ProductVariant, or ProductPiece through the typed API client.
- **Import_Page**: The Browser_Client page that hosts upload, preview, confirmation, and result for the import.
- **Variant_Name**: The new optional human-readable name of a ProductVariant, at most 200 characters.
- **Shopify_Type**: The trimmed value of the Shopify "Type" column of a product, compared case-insensitively. A product with a blank Type belongs to the Shopify_Type "(no type)".
- **Type_Tracking_Table**: The table in the Import_Preview that lists each distinct Shopify_Type found in the rows that would be imported, the number of variants under it, a suggested tracking mode, and the tracking mode the Owner confirmed (Serialized or Quantity).
- **Retained_Columns**: The columns the import reads: Handle, Title, Body (HTML), Type, Status, Option1 Name to Option3 Name, Option1 Value to Option3 Value, Variant SKU, Variant Price, Variant Barcodes, and the image columns needed to recognize image-only records. All other columns, including Cost per item, are discarded at parse time.
- **Image_Only_Record**: A record that has a Handle, a blank Title, a blank Variant SKU, blank option values, a blank Variant Price, blank Variant Barcodes, and a value in Image Src.
- **Product_External_Ref**: The existing ProductExternalRef record (Platform, ExternalId) owned by a Product.
- **Variant_External_Ref**: The existing VariantExternalRef record (Platform, ExternalId) owned by a ProductVariant.
- **Archived_Inclusion_Option**: The Owner's per-preview choice "include archived Shopify products".

## Import Mapping Decisions

These decisions define how the standard Shopify export maps onto the catalog. Requirements 3 to 6 make them testable.

### Multi-row-per-product format

A Shopify export represents one product as several consecutive records that share a Handle. The first record of a Handle carries the product-level columns (Title, Body (HTML), Type, Status, and others), the option names (Option1 Name to Option3 Name), and the first variant. Each later record carries one more variant with option values only; option names and product-level columns are blank. Records that carry only image columns add images and have no variant. Some products have two options (for example Wood Type and Size). A single-variant product has Option1 Name "Title" and Option1 Value "Default Title".

| Shopify structure | Penguin Plank target |
|---|---|
| One Handle (all records sharing it) | One Product |
| One record with a Variant SKU | One ProductVariant under that Product |
| Option values of a variant record, joined with " / " in option order | The Variant_Name (for example "Walnut / Small") |
| Option1 Value "Default Title" under Option1 Name "Title" | An empty Variant_Name |
| Option names | Read only from the first record of a Handle. Used for validation and shown in the preview. Not stored. |
| An Image_Only_Record | Recognized, skipped, counted, with an Info Row_Message |

Product Titles are not unique in the real file (for example two "Chaos Cutting Board" products and two "Wood Drink Coasters" products), and a Handle can disagree with its Title (for example the handle "hickory-wood-cheese-board" with the Title "Maple Picnic Cheese Board"). The Handle is the key. The import never matches or de-duplicates on Title. The Phase A Product name has no uniqueness constraint, so products with equal names are created as separate Products.

### External identifiers

The real export carries no numeric Shopify product or variant identifiers. The import therefore derives External_Keys from the file and stores them with the Shopify_Connection's platform and account:

- The Product External_Key is derived from the Handle (trimmed, compared case-insensitively).
- The ProductVariant External_Key is derived from the Handle plus the ordered Option1 to Option3 values (trimmed, compared case-insensitively). A variant whose option value is renamed in Shopify therefore derives a new key, and the SKU_Suggestion path (Requirement 6) is the way to relink it.
- WHERE the file contains a Shopify product identifier column or a variant identifier column, THE identifier value is used as the External_Key and takes precedence over the derived key.

Mappings use the existing Entity_Mapping_Store with owner types "Product" and "ProductVariant". The import also writes the Product_External_Ref and Variant_External_Ref records with the same External_Key in the same transaction (Requirement 21). The Entity_Mapping_Store is authoritative when the two diverge.

### Column handling

| Shopify column | Handling |
|---|---|
| Handle | Required. Grouping key and Product External_Key source. |
| Title | Required column. Required on the first record of a Handle. Maps to Product name. Never used for matching. |
| Body (HTML) | Maps to Product public description after conversion to plain text (Requirement 4). |
| Type | Maps to Product category and selects the row in the Type_Tracking_Table. |
| Variant SKU | Required column. Required on every variant record. Maps to ProductVariant SKU. A blank value is a row error. |
| Variant Price | Maps to ProductVariant retail price. |
| Variant Barcodes (plural) | Maps to ProductVariant barcode. Treated as text. A single leading apostrophe is removed. A blank or quoted-empty cell is absent. |
| Status | Values seen: active, archived, draft, unlisted. "archived" skips the Handle unless the Archived_Inclusion_Option is chosen. Every created Product is Draft regardless of Status. |
| Published | Not imported. Reported as Info. Never publishes. |
| Option1 Name, Option1 Value, Option2 Name, Option2 Value, Option3 Name, Option3 Value | Option names come from the first record of a Handle only. Values build the Variant_Name and the variant External_Key. |
| Cost per item | Never read, stored, logged, or echoed, including in the preview and error reports. Costing is Owner-only and belongs to Phase C. |
| Variant Inventory Tracker, Variant Inventory Policy | Ignored. The real export has no Variant Inventory Qty column. Stock import belongs to Phase B and C. |
| Variant Grams, Variant Weight Unit | Not imported. |
| Dimension metafield columns such as "Length (product.metafields.custom.length)", Thickness, and Width | Not imported. |
| Variant Compare At Price, Variant Fulfillment Service, Variant Requires Shipping, Variant Taxable, Variant Tax Code, Variant Image, Variant Packed Length, Width, Height, and Dimension Unit, Option1 Linked To to Option3 Linked To, Vendor, Tags, Product Category, Gift Card, SEO Title, SEO Description, Image Src, Image Position, Image Alt Text, the Google Shopping columns, other metafield columns, and any other column | Not imported and listed by name in the preview as "not imported". |

Header names are matched after trimming and ignoring case. A header of the form "Name (product.metafields.namespace.key)" or "Name (variant.metafields.namespace.key)" is a metafield column. Its full header text identifies it, so two metafield columns with the same leading name but different keys are not duplicates. The ordinary header "Body (HTML)" is not a metafield column.

## Requirements

### Requirement 1: Upload acceptance and limits

**User Story:** As an Owner, I want the System to accept only a bounded, well-formed CSV upload, so that a wrong or oversized file fails early with a clear reason.

#### Acceptance Criteria

1. WHEN an Owner submits a file for preview, THE API SHALL reject the request with a ProblemDetails response carrying the stable error code for an oversize file and HTTP status 413 IF the file exceeds 10,485,760 bytes.
2. IF the file contains more than 10,000 data records, THEN THE CSV_Parser SHALL reject the whole file with an error identifying the limit and the record count found, and THE System SHALL create no Import_Preview.
3. IF the header record contains more than 250 columns, THEN THE CSV_Parser SHALL reject the whole file with an error identifying the limit and the column count found.
4. IF any field exceeds 65,536 characters, THEN THE CSV_Parser SHALL reject the whole file with an error identifying the Record_Number, Line_Number, and column of the first oversized field.
5. IF the file is empty or contains no data record after the header, THEN THE System SHALL reject the file with a validation error stating that no data records were found.
6. WHEN the file starts with a UTF-8 byte order mark, THE CSV_Parser SHALL remove the byte order mark before parsing the header.
7. THE CSV_Parser SHALL decode the file as UTF-8, and IF the bytes are not valid UTF-8 or begin with a UTF-16 or UTF-32 byte order mark, THEN THE CSV_Parser SHALL reject the file with an error naming the supported encoding and SHALL NOT substitute replacement characters.
8. THE System SHALL read the file only into bounded memory and SHALL stop reading once a limit in this requirement is exceeded.
9. WHEN a file is rejected under this requirement, THE System SHALL leave the catalog, mappings, and stored previews unchanged.

### Requirement 2: CSV parsing, quoting, and error report format

**User Story:** As an Owner, I want the CSV to be read exactly as Shopify wrote it, including quotes and line breaks inside descriptions, so that product text arrives intact.

#### Acceptance Criteria

1. THE CSV_Parser SHALL treat a comma as the field delimiter and a CRLF or a LF as the record delimiter.
2. WHEN a field begins with a double quote, THE CSV_Parser SHALL read the field up to the closing double quote, treat a doubled double quote inside it as one literal double quote, and preserve commas and line breaks inside it.
3. IF a quoted field is not closed before the end of the file, THEN THE CSV_Parser SHALL reject the file with an error identifying the Line_Number on which the unclosed field started.
4. IF a double quote appears inside an unquoted field, or a character other than a delimiter follows the closing quote of a quoted field, THEN THE CSV_Parser SHALL reject the affected record with an error identifying its Record_Number and Line_Number, and SHALL continue parsing later records.
5. WHEN a data record has a different number of fields than the header, THE CSV_Parser SHALL reject that record with an error stating the expected and actual counts, and SHALL continue parsing later records.
6. THE CSV_Parser SHALL ignore a final empty line after the last record delimiter and SHALL treat a record that contains only empty fields in the middle of the file as an Info Row_Message and a skipped record.
7. WHEN the header is read, THE CSV_Parser SHALL match column names after trimming and ignoring case, and IF two header columns have the same full header text, THEN THE CSV_Parser SHALL reject the file with an error naming the duplicate column.
8. IF the header lacks the Handle column, the Title column, or the Variant SKU column, THEN THE System SHALL reject the file with an error naming each missing required column.
9. WHEN a header has the form "Name (product.metafields.namespace.key)" or "Name (variant.metafields.namespace.key)", THE CSV_Parser SHALL treat it as a metafield column identified by its full header text.
10. THE System SHALL list every header that is not a Retained_Column in the preview as "not imported", in header order.
11. THE CSV_Parser SHALL discard the cell values of every column that is not a Retained_Column as each record is read, so that the Cost per item values are never held in the Import_Plan, the stored preview content, a Row_Message, a report, or a log.
12. THE CSV_Parser SHALL accept embedded line breaks, doubled double quotes, and non-ASCII characters (for example U+2033, "é", and curly quotes) inside quoted fields, and SHALL return them unchanged.
13. WHEN a cell is a quoted empty string, THE CSV_Parser SHALL return an empty value that the Import_Mapper treats as absent.
14. THE CSV_Writer SHALL format a header and records into CSV text that quotes every field containing a comma, a double quote, a CR, or a LF.
15. FOR ALL valid headers and record sets, parsing the output of the CSV_Writer SHALL produce a header and records equal to the original (round-trip property).
16. WHEN the CSV_Writer formats a text field that begins with `=`, `+`, `-`, `@`, a tab, or a CR, THE CSV_Writer SHALL neutralize it for spreadsheet applications by prefixing a single quote, and the CSV_Parser SHALL NOT remove that prefix.

### Requirement 3: Grouping of the multi-row Shopify format

**User Story:** As an Owner, I want variant records that share a Handle to become one product with several variants, so that the catalog matches how the products are organized in Shopify.

#### Acceptance Criteria

1. THE Import_Mapper SHALL group all data records that share a Handle, compared after trimming and ignoring case, into one product candidate, even WHEN those records are not adjacent in the file.
2. THE Import_Mapper SHALL read the product-level values (Title, Body (HTML), Type, Status) and the option names (Option1 Name to Option3 Name) from the first record of the Handle in file order, and SHALL ignore product-level values and option names on later records of the same Handle.
3. WHEN a later record of a Handle carries a non-empty Title, Type, Body (HTML), Status, or option name that differs from the value in use, THE Import_Mapper SHALL add a Warning Row_Message to that record stating that the value was ignored.
4. WHEN a record carries a non-empty Variant SKU, THE Import_Mapper SHALL create one variant candidate from it under the product candidate of its Handle, and the first record of a Handle SHALL be both the source of the product-level values and the first variant candidate.
5. WHEN a record is an Image_Only_Record, THE Import_Mapper SHALL skip the record, add an Info Row_Message stating that it is an image-only record, and include it in the image-only record count of the preview.
6. IF a record has a blank Variant SKU and is not an Image_Only_Record, THEN THE Import_Mapper SHALL mark that record as an Error stating that a SKU is required, SHALL NOT import the variant, SHALL NOT guess a SKU from any other column, and SHALL leave the other records of the Handle unaffected.
7. IF the first record of a Handle has a blank Title, THEN THE Import_Mapper SHALL mark every record of that Handle as an Error stating that a Title is required on the first record.
8. IF two or more imported records in the file have equal Variant SKUs after trimming and ignoring case, THEN THE Import_Mapper SHALL mark every one of those records as an Error naming the duplicate SKU and the other Record_Numbers that share it, and records of skipped archived Handles SHALL NOT take part in this comparison.
9. IF two or more records of one Handle have equal option value sets compared after trimming and ignoring case, THEN THE Import_Mapper SHALL mark those records as an Error stating that the variants cannot be told apart.
10. WHEN a Handle has a Status of "archived" on its first record and the Archived_Inclusion_Option is not chosen, THE Import_Mapper SHALL mark every record of that Handle as Skipped with an Info Row_Message stating that archived products are not imported, and THE Import_Preview SHALL show the count of skipped archived Handles and records.
11. WHEN a Handle has a Status of "archived" on its first record and the Archived_Inclusion_Option is chosen, THE Import_Mapper SHALL treat the Handle like any other Handle, and every Product created from it SHALL be created in Draft.
12. WHEN the Status of the first record of a Handle is blank or is not one of active, archived, draft, or unlisted, THE Import_Mapper SHALL add a Warning Row_Message and SHALL treat the Handle as not archived.
13. WHEN a leading apostrophe precedes a Variant SKU or Variant Barcodes value, THE Import_Mapper SHALL remove that single leading apostrophe before using the value, because Shopify exports add it to numeric-looking values.
14. IF a record has a blank Variant SKU and its Variant Barcodes cell holds a value that contains a letter and satisfies the SkuPolicy format, THEN THE Import_Mapper SHALL add a hint to the Row_Message stating that the Variant Barcodes column appears to hold a SKU, and the hint SHALL NOT repeat the cell value.
15. WHEN two product candidates have equal Titles and different Handles, THE Import_Mapper SHALL keep them as separate product candidates and add an Info Row_Message to the first record of each stating the other Handle.
16. WHEN a record has an option value in an option position whose option name on the first record of the Handle is blank, THE Import_Mapper SHALL mark that record as an Error stating that the option value has no option name.

### Requirement 4: Field normalization and validation

**User Story:** As an Owner, I want each imported value checked against the same rules the catalog uses for manual entry, so that an import cannot create records I could not create by hand.

#### Acceptance Criteria

1. THE Import_Mapper SHALL trim leading and trailing whitespace from every imported text value and SHALL treat a value that is empty after trimming as absent.
2. THE Import_Mapper SHALL convert a Body (HTML) value to plain text by discarding script and style content, converting each p, div, h1 to h6, br, hr, ul, and ol element boundary to a line break, prefixing each li item with "- ", removing every remaining tag with all of its attributes (including data-* attributes), decoding character entities once, replacing non-breaking spaces with spaces, collapsing three or more consecutive line breaks to two, and trimming the result.
3. THE Import_Mapper SHALL store no raw HTML, SHALL NOT parse decoded entity text a second time, and SHALL return text that the Browser_Client renders as encoded text, so that no markup or script from the file can be stored or rendered as markup.
4. THE Import_Mapper SHALL validate each candidate SKU with the existing SkuPolicy rules for presence and format and SHALL validate uniqueness against the current catalog during planning.
5. WHEN a Variant Price value is present, THE Import_Mapper SHALL parse it as a non-negative decimal with at most four decimal places using the invariant culture, accepting no currency symbol and no thousands separator.
6. IF a Variant Price value cannot be parsed under criterion 5, THEN THE Import_Mapper SHALL mark that record as an Error naming the column and the offending value.
7. IF a Title or Type value exceeds 200 characters, a Variant SKU value exceeds 64 characters, or a Variant Barcodes value exceeds 64 characters, THEN THE Import_Mapper SHALL mark that record as an Error naming the column and the maximum length.
8. IF a converted Body (HTML) value exceeds 4,000 characters, THEN THE Import_Mapper SHALL mark every record of that Handle as an Error naming the column, the converted length, and the 4,000-character maximum, and SHALL NOT truncate the value.
9. IF a Variant Barcodes value is present on a record and equals the barcode of an existing ProductVariant other than the matched variant, or equals the barcode of another imported candidate in the file, THEN THE Import_Planner SHALL mark that record as an Error naming the duplicate barcode, comparing barcodes as case-sensitive text.
10. THE Import_Mapper SHALL treat every Variant Barcodes value as text, SHALL preserve leading zeros (for example "04991072"), and SHALL NOT convert it to a number.
11. THE Import_Mapper SHALL give every new variant candidate the unit of measure that the Owner chose for the preview and the tracking mode that the Owner confirmed in the Type_Tracking_Table for the candidate's Shopify_Type, and SHALL NOT infer either value from any other column.
12. WHEN a candidate has a Variant Price, THE Import_Mapper SHALL carry it only as the retail price and SHALL NOT populate the wholesale price.
13. THE Import_Mapper SHALL derive the Variant_Name of a variant candidate by joining its non-empty option values with " / " in option order, SHALL derive an empty Variant_Name WHEN the only option value is "Default Title" (compared ignoring case), and SHALL mark the record as an Error IF the Variant_Name exceeds 200 characters.
14. THE Import_Mapper SHALL NOT import Variant Grams, Variant Weight Unit, or any dimension metafield column.

### Requirement 5: Row-level validation and error report

**User Story:** As an Owner, I want to see exactly which rows have problems and why, so that I can fix the file or Shopify data and try again.

#### Acceptance Criteria

1. THE System SHALL attach every Row_Message to a Record_Number, a Line_Number, a column name where applicable, a severity, a stable message code, and a description.
2. THE System SHALL report a row-level problem on that row alone and SHALL continue planning the remaining rows.
3. WHEN the Import_Plan contains at least one Row_Message, THE API SHALL provide the messages as a downloadable CSV error report produced by the CSV_Writer with the columns Record_Number, Line_Number, Handle, SKU, Severity, Code, Column, and Description.
4. THE System SHALL include the Handle and SKU of the affected record in each report row and SHALL NOT include any other cell value from the source file, except that a Row_Message about an invalid Variant Price MAY name the offending value.
5. THE System SHALL never include the Cost per item value in any Row_Message, report, log, or response.
6. WHEN the Import_Preview is returned, THE API SHALL include the count of rows per Row_Outcome and the count of messages per severity.
7. WHEN an Import_Preview contains zero rows with the outcome Create or Update, THE System SHALL return it and SHALL state that apply would change nothing.

### Requirement 6: Matching and difference planning

**User Story:** As an Owner, I want the import to recognize products I already have, link them safely, and show what would change, so that I confirm real differences and never create duplicates.

#### Acceptance Criteria

1. WHEN a candidate's External_Key already has a mapping in the Entity_Mapping_Store for the Shopify_Connection's platform and account, THE Import_Planner SHALL treat the mapped internal record as the match, and SHALL NOT use SKU matching for that candidate.
2. WHEN a variant candidate has no mapping and its SKU equals the SKU of exactly one existing ProductVariant after trimming and ignoring case, THE Import_Planner SHALL record a SKU_Suggestion with the matched variant, and SHALL NOT create a mapping or change any record for it by default.
3. WHEN a SKU_Suggestion exists for a candidate and the Owner has not accepted it, THE Import_Planner SHALL give that candidate the outcome Skipped with a Warning Row_Message stating that the SKU already exists and awaits an accept or decline decision.
4. WHEN the Owner accepts a SKU_Suggestion before apply, THE System SHALL create the entity mapping for that variant and its product at apply and SHALL treat the candidate as a match for the Update and Unchanged comparison.
5. IF a variant candidate's SKU equals the SKU of an existing variant that already has a mapping to a different External_Key of the same Shopify_Connection, THEN THE Import_Planner SHALL mark the candidate as an Error stating the conflicting mapping.
6. WHEN a candidate has no mapping and no SKU match, THE Import_Planner SHALL give it the outcome Create.
7. WHEN a variant candidate is matched to an existing ProductVariant, THE Import_Planner SHALL parent-match the candidate's product to that variant's Product.
8. IF the variants of one product candidate match variants of two or more different existing Products, THEN THE Import_Planner SHALL mark the affected records as an Error stating that the Handle spans several existing products.
9. WHEN a candidate is matched, THE Import_Planner SHALL compare only the Channel_Owned_Fields and SHALL give the candidate the outcome Update with the before and after value of each differing field, or the outcome Unchanged IF no Channel_Owned_Field differs.
10. WHEN a candidate carries an absent value for a Channel_Owned_Field, THE Import_Planner SHALL treat that field as not supplied and SHALL NOT clear the existing value.
11. WHEN a matched existing record is archived, THE Import_Planner SHALL give its candidate the outcome Skipped with a Warning Row_Message stating that the record is archived.
12. THE Import_Planner SHALL be a pure function of the candidates, the existing catalog facts, the existing mappings, the Owner's options, and the Owner's suggestion decisions, and SHALL perform no I/O.
13. FOR ALL Import_Plans, applying the plan to a catalog and then planning the same file again SHALL produce a plan in which no row has the outcome Create or Update (idempotent planning property).
14. FOR ALL Import_Plans, THE Import_Planner SHALL emit no planned change to any Internal_Only_Data field (internal-data invariant).
15. THE Import_Planner SHALL NOT use a Title, a product name, or a Handle-to-Title similarity to match, link, or de-duplicate any candidate.
16. WHEN a candidate's External_Key is longer than 200 characters, THE Import_Planner SHALL mark the candidate as an Error stating that the key exceeds the external identifier limit.
17. WHEN an existing mapping and an existing Product_External_Ref or Variant_External_Ref for the same External_Key disagree about the internal record, THE Import_Planner SHALL follow Requirement 21.

### Requirement 7: Preview creation and review

**User Story:** As an Owner, I want a stored preview I can review and page through before anything changes, so that I stay in control of the apply.

#### Acceptance Criteria

1. WHEN an Owner submits a file with a Shopify_Connection identifier, a unit of measure for new variants, the Archived_Inclusion_Option value, and an Idempotency_Key, THE API SHALL parse and plan the file and store an Import_Preview, and SHALL NOT change the catalog or mappings.
2. THE API SHALL return the preview identifier, the file name, the SHA-256 hash of the uploaded bytes, the creation and expiry timestamps, the counts per Row_Outcome, the counts per message severity, the count of skipped archived Handles and records, and the count of Image_Only_Records.
3. THE API SHALL return the Type_Tracking_Table containing each distinct Shopify_Type among the rows that would be imported, the number of variants under it, the suggested tracking mode, and the confirmed tracking mode, which is empty until the Owner confirms it.
4. THE API SHALL suggest Serialized for a Shopify_Type that ends with "Board" or equals "Charcuterie", compared ignoring case, and SHALL suggest Quantity for every other Shopify_Type including "(no type)".
5. THE API SHALL accept the Owner's tracking mode decision for each Shopify_Type, SHALL NOT treat a suggestion as a confirmation, and SHALL recompute the preview without a new upload WHEN the decisions or the Archived_Inclusion_Option change.
6. THE API SHALL return the preview rows in file order, filterable by Row_Outcome and severity, and paged with the standard page size default of 50, a maximum of 200, and a total count.
7. THE API SHALL include for each preview row the Record_Number, Line_Number, Handle, SKU, Row_Outcome, the matched internal record where one exists, the SKU_Suggestion where one exists, the Shopify_Type, the derived Variant_Name, the field differences, and the Row_Messages.
8. THE API SHALL list the names of all columns that are not imported and SHALL state that stock quantities cannot be imported from this file.
9. THE API SHALL accept the Owner's accept or decline decision for each SKU_Suggestion and for each Update row, and SHALL recompute the affected Row_Outcomes and counts from the stored content without a new upload.
10. THE System SHALL select Create rows by default and SHALL leave Update rows unselected by default until the Owner selects them.
11. WHEN an Owner requests a preview that does not exist or has expired, THE API SHALL return a ProblemDetails response with HTTP status 404 and the stable error code for an unknown or expired preview.
12. IF the Shopify_Connection identifier does not exist or its platform is not Shopify, THEN THE API SHALL reject the request with a validation error.
13. WHEN the same Idempotency_Key and the same payload hash are submitted again, THE API SHALL return the original preview without creating another one.
14. IF a stored Import_Preview has passed its expiry, THEN THE System SHALL delete the stored content and plan, and SHALL retain only a record with the file name, file hash, and outcome counts.
15. WHEN a file whose hash was already applied for the same Shopify_Connection is previewed, THE API SHALL add an Info message stating the date of the earlier apply.
16. THE System SHALL store as preview content only the Retained_Columns of the parsed records, and SHALL NOT store the Cost per item column or any other discarded column.

### Requirement 8: Owner-confirmed apply

**User Story:** As an Owner, I want to confirm the apply explicitly and have it either fully succeed or change nothing, so that I never have to repair a half-imported catalog.

#### Acceptance Criteria

1. WHEN an Owner submits an apply for a preview identifier with the expected counts of selected Creates and Updates and an Idempotency_Key, THE API SHALL apply only the selected rows.
2. IF the expected counts in the apply request differ from the counts of the selected rows in the stored preview, THEN THE API SHALL reject the apply with a validation error and change nothing.
3. IF the preview has passed its expiry, THEN THE API SHALL reject the apply with the stable error code for an unknown or expired preview and change nothing.
4. THE System SHALL apply all selected rows in one database transaction, so that either every selected Create, Update, and mapping is stored, or none is.
5. WHEN apply begins, THE System SHALL recompute the plan for the selected rows against the current catalog, and IF a selected row would now have a different Row_Outcome or different field differences than previewed, THEN THE System SHALL reject the whole apply with the stable error code for a stale preview, change nothing, and return the rows that differ.
6. IF any selected row fails a catalog rule at apply, including a SKU, barcode, or mapping uniqueness violation caused by a concurrent change, THEN THE System SHALL roll back the transaction and return the failing rows without applying any selected row.
7. THE System SHALL apply each Create and Update through the existing catalog write rules, so that SKU uniqueness, barcode uniqueness, price and dimension validity, and archived-record guards are enforced identically to manual entry.
8. WHEN a selected row is a Create, THE System SHALL create the Product (once per Handle) and the ProductVariant under it, and SHALL create the entity mapping and the external reference record for each (Requirement 21).
9. WHEN a selected row is an Update, THE System SHALL change only the differing Channel_Owned_Fields shown in the preview.
10. WHEN apply succeeds, THE API SHALL return the Import_Run identifier, the counts of products and variants created, updated, and unchanged, the mappings created, and the rows not selected.
11. WHILE a preview is being applied, THE System SHALL reject a second apply of the same preview with a conflict response, using database uniqueness so that two concurrent applies cannot both proceed.
12. THE API SHALL accept an apply only from an Owner, and WHEN a different Owner than the creator of the preview applies it, THE System SHALL record both Actors in the Import_Run audit entry.
13. IF any Shopify_Type in the Type_Tracking_Table of the selected Create rows has no confirmed tracking mode, THEN THE API SHALL reject the apply with a validation error naming each unconfirmed Shopify_Type and change nothing.
14. WHEN a selected row is a Create, THE System SHALL create each ProductVariant with the Variant_Name derived from the file, the confirmed tracking mode of its Shopify_Type, and the unit of measure chosen for the preview, and SHALL create no ProductPiece and no stock or inventory record.
15. WHEN apply begins, THE System SHALL include the confirmed tracking modes and the Archived_Inclusion_Option in the recomputed plan, so that a changed decision is detected as a stale preview.
16. THE System SHALL create each variant through the existing catalog write path, so that TrackingModeChangePolicy and the other variant rules apply as for manual creation, and THE System SHALL NOT change the tracking mode of any existing variant.

### Requirement 9: Idempotency and duplicate prevention

**User Story:** As an Owner, I want a retried or repeated import to produce one result, so that a double click, a retry after a lost connection, or re-uploading the same file never duplicates my catalog.

#### Acceptance Criteria

1. THE API SHALL require an Idempotency_Key on every import preview and apply request, and SHALL reject a request without one with a validation error.
2. WHEN an apply is retried with the same Idempotency_Key and the same payload, THE API SHALL return the original Import_Run result and SHALL NOT repeat any effect.
3. IF an apply reuses an Idempotency_Key with a different payload, THEN THE API SHALL reject it with the stable idempotency conflict error and change nothing.
4. WHEN an apply is submitted for a preview that already has a successful Import_Run under a different Idempotency_Key, THE API SHALL return a conflict that references the original Import_Run and SHALL NOT repeat any effect.
5. WHEN the same file is uploaded and applied again after a successful apply, THE System SHALL produce a plan with no Create rows, because every product and variant already has a mapping.
6. THE System SHALL enforce uniqueness of SKU, barcode, and the Shopify_Connection platform, account, and External_Key through database constraints, so that no sequence of concurrent requests can create a duplicate.
7. IF an apply fails and rolls back, THEN THE System SHALL allow the same preview to be applied again with a new Idempotency_Key.

### Requirement 10: Protection of internal-only data and publication state

**User Story:** As an Owner, I want the import to touch only what Shopify owns, so that costing, production, care, and piece data I maintain internally is never overwritten.

#### Acceptance Criteria

1. THE System SHALL set the publication state of every Product and ProductVariant created by an import to Draft.
2. THE System SHALL NOT change the publication state of any existing record during an import.
3. THE System SHALL NOT use the Published or Status column to publish a record, and a "Published" value of true or a Status of "active" SHALL leave the created record in Draft.
4. THE System SHALL NOT create, change, or delete any ProductPiece, care profile, care version, wood composition, media asset, channel listing, cost, production, or inventory record during an import.
5. THE System SHALL NOT change the internal notes, active status, tracking mode, unit of measure, Variant_Name, wholesale price, case pack, finish, dimensions, or care profile of an existing Product or ProductVariant during an import.
6. THE System SHALL leave the internal notes of every Product created by an import empty.
7. THE System SHALL NOT archive, unarchive, or delete any record during an import.
8. FOR ALL previewed and applied imports, every field of every existing record outside the Channel_Owned_Fields SHALL be identical before and after the apply (internal-data invariant).

### Requirement 11: Preservation of Shopify external identifiers

**User Story:** As an Owner, I want the Shopify identity of each imported item kept, so that the later live connector can recognize these records instead of creating duplicates.

#### Acceptance Criteria

1. WHEN a Create row is applied, THE System SHALL record an entity mapping for the Product and one for each ProductVariant, using the Shopify_Connection's platform and account and the candidate's External_Key.
2. WHEN an accepted SKU_Suggestion is applied, THE System SHALL record the entity mapping for the matched Product and ProductVariant under the same rules as criterion 1.
3. THE System SHALL create mappings only through the Entity_Mapping_Store, so that the unique association of platform, account, and external identifier is enforced.
4. IF an External_Key already maps to a different internal record, THEN THE Import_Planner SHALL treat the existing mapping as authoritative and SHALL NOT remap it.
5. THE System SHALL leave the Shopify_Connection disabled, with its sync direction, health, scopes, and credential reference unchanged.
6. WHERE the file contains a Shopify product or variant identifier column, THE System SHALL store that identifier as the External_Key. The real export has no such column, so the Handle-based keys apply.
7. WHEN a mapping is created, THE System SHALL create the matching Product_External_Ref or Variant_External_Ref as required by Requirement 21.

### Requirement 12: Audit

**User Story:** As an Owner, I want every import recorded with who ran it and what it did, so that I can trace any catalog change back to a specific file.

#### Acceptance Criteria

1. WHEN an apply succeeds, THE System SHALL record one AuditEntry for the Import_Run with the Actor, timestamp, file name, file SHA-256 hash, Shopify_Connection identifier, and counts per Row_Outcome.
2. WHEN a Product or ProductVariant is created or changed by an apply, THE System SHALL record an AuditEntry for that record with the Actor and a permitted change summary that includes the Import_Run identifier.
3. WHEN an apply fails and rolls back, THE System SHALL record an AuditEntry for the failed attempt with the Actor, file hash, and the stable error code, and SHALL record no AuditEntry for any record that was rolled back.
4. THE System SHALL write audit entries in the same transaction as the changes they describe, so that an audit entry exists if and only if its change was stored.
5. THE System SHALL NOT include source-file text values beyond the file name, file hash, Handle, and SKU in any AuditEntry.
6. WHEN a preview is created, THE System SHALL record an AuditEntry with the Actor, file name, file hash, and counts.

### Requirement 13: Authorization and request security

**User Story:** As an Owner, I want imports restricted to Owners and protected like every other mutation, so that Staff and forged requests cannot change the catalog in bulk.

#### Acceptance Criteria

1. THE API SHALL place every import endpoint, including preview, preview rows, decisions, error report, and apply, under the Owner-only authorization policy.
2. WHEN a Staff user calls any import endpoint, THE API SHALL return HTTP status 403 with a ProblemDetails response and SHALL perform no work and store no file.
3. WHEN an unauthenticated caller calls any import endpoint, THE API SHALL return HTTP status 401.
4. WHEN a mutating import request is received without a valid CSRF token, THE API SHALL reject it.
5. WHERE the authenticated user is Staff, THE Browser_Client SHALL hide the Import_Page navigation entry and SHALL show an access-denied message on direct navigation to the Import_Page route.
6. THE System SHALL NOT make the access control of the API depend on the visibility of any Browser_Client control.
7. THE System SHALL apply the existing rate limiting policy for costly operations to the preview and apply endpoints.
8. THE System SHALL store the preview content outside logs and SHALL NOT write any imported cell value to structured logs, and THE System SHALL NOT write the Cost per item value to any store, log, response, or report.
9. THE System SHALL store the file content of a preview through an application boundary so that it is not served to any caller other than the Owner who created it.

### Requirement 14: Product create form

**User Story:** As an Owner or Staff user, I want to create a product from the catalog view, so that I can add a product without calling the API by hand.

#### Acceptance Criteria

1. THE Browser_Client SHALL provide an "Add product" action in the product list that opens a Create_Form for Product.
2. THE Create_Form for Product SHALL offer fields for name, category, public description, and internal notes, with the same maximum lengths and the same required-field rules as the existing product edit form.
3. WHEN the user submits the form with a missing or invalid value, THE Browser_Client SHALL list each problem in an alert region, focus the first invalid field, and send no request.
4. WHEN the form is valid and submitted, THE Browser_Client SHALL call the typed API client create method with an Idempotency_Key generated for that form submission.
5. WHILE a submission is in progress, THE Browser_Client SHALL disable the submit action and mark the form as busy.
6. IF a submission fails because connectivity was lost, THEN THE Browser_Client SHALL show an unsaved state, keep the entered values, keep the same Idempotency_Key, and offer a retry that reuses the key, and SHALL NOT queue the submission for later.
7. IF the API rejects a submission with a validation error, THEN THE Browser_Client SHALL show the error detail and keep the entered values.
8. WHEN the API creates the product, THE Browser_Client SHALL show the new product's edit page, where it carries the ETag for later edits.
9. THE Browser_Client SHALL state on the form that a new product is created in Draft and is not public.
10. THE Browser_Client SHALL offer the Create_Forms for Product, ProductVariant, and ProductPiece to both Staff and Owner, and THE API SHALL apply the existing catalog create authorization to them without change.

### Requirement 15: Variant create form

**User Story:** As an Owner or Staff user, I want to create a variant under a product, so that I can add a sellable SKU from the catalog view.

#### Acceptance Criteria

1. THE Browser_Client SHALL provide an "Add variant" action in the variant list, and on the product edit page, that opens a Create_Form for ProductVariant with the product preselected WHEN opened from a product.
2. THE Create_Form for ProductVariant SHALL offer fields for product, Variant_Name, SKU, tracking mode, unit of measure, barcode, dimensions with unit, finish, retail price, wholesale price, case pack, and care profile, with the same rules as the CreateVariantContract and the existing variant edit form.
3. THE Create_Form for ProductVariant SHALL list only active, non-archived products in the product selector.
4. WHEN the user submits the form with a missing or invalid value, including a missing SKU, a missing tracking mode, a blank unit of measure, a negative dimension, a dimension without a unit, or a negative price, THE Browser_Client SHALL list each problem in an alert region, focus the first invalid field, and send no request.
5. IF the API rejects a submission with the duplicate SKU error, THEN THE Browser_Client SHALL show the error beside the SKU field, keep all entered values, and focus the SKU field.
6. IF the API rejects a submission because the product was archived or the barcode is a duplicate, THEN THE Browser_Client SHALL show the error detail beside the affected field and keep all entered values.
7. THE Create_Form for ProductVariant SHALL apply criteria 4 to 8 of Requirement 14 with the variant create method of the typed API client.
8. THE Browser_Client SHALL tell the user that tracking mode cannot be changed after stock history exists.

### Requirement 16: Piece create form

**User Story:** As an Owner or Staff user, I want to record an individual piece under a serialized variant, so that one-of-a-kind items can be recorded from the catalog view.

#### Acceptance Criteria

1. THE Browser_Client SHALL provide an "Add piece" action in the piece list, and on the variant edit page for a serialized variant, that opens a Create_Form for ProductPiece with the variant preselected WHEN opened from a variant.
2. THE Create_Form for ProductPiece SHALL list only active, non-archived variants whose tracking mode is serialized in the variant selector.
3. THE Create_Form for ProductPiece SHALL offer fields for variant, optional piece code, actual dimensions with unit, finish, production date, and story, with the same rules as the CreatePieceContract.
4. WHEN the user submits the form with a missing or invalid value, THE Browser_Client SHALL list each problem in an alert region, focus the first invalid field, and send no request.
5. IF the API rejects a submission with the duplicate piece code error, THEN THE Browser_Client SHALL show the error beside the piece code field, keep all entered values, and focus the piece code field.
6. THE Create_Form for ProductPiece SHALL apply criteria 4 to 8 of Requirement 14 with the piece create method of the typed API client.
7. THE Browser_Client SHALL state on the form that a new piece and its story are created in Draft and are not public.

### Requirement 17: Import page

**User Story:** As an Owner, I want one page that walks me through upload, preview, confirmation, and result, so that I can import safely without using the API directly.

#### Acceptance Criteria

1. THE Browser_Client SHALL provide an Import_Page in the Products and Stock navigation group that is visible to an Owner only.
2. THE Import_Page SHALL let the Owner choose a Shopify_Connection, a unit of measure for new variants with the initial value "each", the Archived_Inclusion_Option, and a CSV file, and SHALL show the file size limit, the record limit, the column limit, and the supported encoding before upload.
3. WHEN the Owner chooses a file larger than 10,485,760 bytes, THE Import_Page SHALL show the size limit and send no request.
4. WHEN a preview is returned, THE Import_Page SHALL show the counts per Row_Outcome, the counts per severity, the not-imported column names, and a paged table of rows with a filter for Row_Outcome and severity.
5. THE Import_Page SHALL show at narrow widths a card per row instead of a wide table, with preserved keyboard access and accessible labels.
6. THE Import_Page SHALL show each field difference of an Update row as the existing value and the new value, and each SKU_Suggestion with accept and decline actions.
7. THE Import_Page SHALL let the Owner select or deselect each Create and Update row, with Create rows selected and Update rows deselected by default.
8. THE Import_Page SHALL offer the error report as a download.
9. WHEN the Owner chooses to apply, THE Import_Page SHALL show a confirmation that states the number of products and variants to be created, the number to be updated, the number of mappings to be created, and that nothing is published, and SHALL send the apply request only after the Owner confirms.
10. WHILE an apply request is in progress, THE Import_Page SHALL disable the apply action.
11. IF the apply request fails because connectivity was lost, THEN THE Import_Page SHALL show that the result is unknown, retry with the same Idempotency_Key, and SHALL NOT start a new apply.
12. IF the apply is rejected as stale, expired, or with failing rows, THEN THE Import_Page SHALL show the reason, list the affected rows, and offer to create a new preview.
13. WHEN an apply succeeds, THE Import_Page SHALL show the Import_Run result with counts and a link to the product list.
14. THE Import_Page SHALL show the Variant_Name that each Create row would receive.
15. THE Import_Page SHALL show the Type_Tracking_Table with each Shopify_Type, its variant count, its suggested tracking mode, and a Serialized or Quantity choice that the Owner must confirm for every row before the apply action is enabled, and SHALL NOT preselect a confirmation from the suggestion.
16. THE Import_Page SHALL show the count of skipped archived Handles, the count of Image_Only_Records, and a statement that stock quantities are not in the file and are entered later.

### Requirement 18: Import documentation

**User Story:** As an Owner, I want a short import guide, so that I know how to export from Shopify and what the import will and will not do.

#### Acceptance Criteria

1. THE System SHALL provide a guide at `docs/catalog-csv-import.md` that states how to produce the Shopify export, the limits, the supported encoding, the column mapping table, how multi-record products map to Product and ProductVariant, how External_Keys are derived, which data is never overwritten, and how to read the error report.
2. THE System SHALL document in the guide that the import does not import stock, images, costs, weights, dimensions, or orders and does not publish anything.
3. THE System SHALL document in the OpenAPI description the import endpoints, request and response shapes, permissions, error codes, and examples.
4. THE System SHALL document in the guide the Handle-based keys, the per-Type tracking table, the archived-product default, the HTML-to-text conversion, the blank-SKU row error, and the 250-column limit.

### Requirement 19: Verification

**User Story:** As a developer, I want the import and forms verified at the right test layers, so that the rules above are demonstrably enforced.

#### Acceptance Criteria

1. THE System SHALL include unit tests and property-based tests for the CSV_Parser, CSV_Writer, Import_Mapper, and Import_Planner using pure inputs and no database.
2. THE System SHALL include a property-based test for the CSV round-trip property, one for the idempotent planning property, and one for the internal-data invariant, each run for at least 100 iterations.
3. THE System SHALL include integration tests against real SQL Server using the actual migrations for atomic rollback on a failing row, idempotent replay of preview and apply, concurrent applies of one preview, concurrent creation of the same SKU, mapping uniqueness, audit entries written in the same transaction, and unchanged internal-only data.
4. THE System SHALL include API tests showing that Staff receive 403, unauthenticated callers receive 401, and a request without an Idempotency_Key or CSRF token is rejected.
5. THE System SHALL include bUnit component tests for the three Create_Forms and the Import_Page covering validation, busy state, connectivity loss with key reuse, duplicate SKU and duplicate piece code display, and Owner-only visibility.
6. THE System SHALL include a small Playwright flow in which an Owner uploads a sample Shopify_Export_File, reviews the preview, applies it, and finds the created Draft products in the catalog list, and in which an Owner creates a product, a variant, and a piece through the Create_Forms.
7. THE System SHALL include a committed sample Shopify_Export_File containing a two-option product, a default single-variant product, an image-only record, a quoted multi-line description with HTML and entities, a duplicate SKU, an archived product, a blank-SKU record whose Variant Barcodes cell holds a SKU-like value, two products with equal Titles, a barcode with a leading zero, non-ASCII characters, more than 100 columns including metafield columns, and a populated Cost per item column. The fixture is a synthetic, anonymized file, and the real export is not committed.
8. THE System SHALL include tests showing that the Cost per item value never appears in the stored preview content, any Row_Message, the error report, any AuditEntry, or any log output.
9. THE System SHALL include tests for the Type_Tracking_Table suggestion rule (including "Bread Board", "Charcuterie", "Tray", and a blank Type), the HTML-to-text conversion (including entities, lists, and attributes), the Variant_Name derivation, the 4,000-character description limit without truncation, the Variant_Name API and form behavior, and the external reference and mapping consistency rules.
10. THE System SHALL run formatting, build with warnings as errors, and these tests in the existing CI workflow.

### Requirement 20: Variant name

**User Story:** As an Owner or Staff user, I want each variant to carry an optional readable name such as "Walnut / Small", so that I can tell the variants of a product apart without reading SKUs.

#### Acceptance Criteria

1. THE System SHALL add an optional Variant_Name to ProductVariant through an additive EF Core migration that adds one nullable column of at most 200 characters and changes no existing data.
2. THE Contracts SHALL add an optional Name field to the create-variant request, the update-variant request, and the variant response without changing any existing field, so that clients built before the change continue to work.
3. WHEN an update-variant request omits the Name field, THE API SHALL leave the existing Variant_Name unchanged.
4. WHEN a create or update request supplies a Name, THE API SHALL trim it, store an empty result as absent, and IF the trimmed Name exceeds 200 characters, THEN THE API SHALL reject the request with a validation error naming the limit.
5. THE API SHALL change the variant ETag when the Variant_Name changes, and SHALL reject an update that carries a stale `If-Match` value under the existing concurrency rules.
6. WHEN a Variant_Name is created or changed, THE System SHALL record the change in the variant AuditEntry with the old and new value in the permitted change summary.
7. THE Browser_Client SHALL show the Variant_Name in the variant list, the Create_Form for ProductVariant, and the variant edit form, with a maximum length of 200 characters and the same validation display as the other text fields.
8. THE Variant_Name SHALL NOT be a uniqueness key, a matching key, or a SKU substitute.
9. FOR ALL imported variant candidates, the Variant_Name SHALL equal the non-empty option values joined with " / " in option order, or SHALL be absent WHEN the only option value is "Default Title" (derivation property).

### Requirement 21: Consistency of mappings and external references

**User Story:** As an Owner, I want the integration mapping and the product external references to agree, so that the later Shopify connector and the catalog screens never disagree about which Shopify item a record is.

#### Acceptance Criteria

1. WHEN an apply creates an Entity_Mapping_Store mapping for a Product or ProductVariant, THE System SHALL create the Product_External_Ref or Variant_External_Ref for the same internal record in the same database transaction, with the Platform equal to the Shopify_Connection platform name and the ExternalId equal to the External_Key.
2. THE System SHALL use the same External_Key value for the mapping and the external reference of one record.
3. IF the transaction rolls back, THEN THE System SHALL leave neither the mapping nor the external reference stored.
4. WHEN a mapping exists for an External_Key and the matching external reference is missing, THE Import_Planner SHALL add a Warning Row_Message stating that the external reference is missing, and the apply of a selected row for that record SHALL create the missing external reference in the same transaction.
5. IF an external reference with the same Platform and ExternalId already belongs to a different internal record than the mapping, THEN THE Import_Planner SHALL mark the candidate as an Error stating the divergence, and THE System SHALL NOT change either record.
6. WHEN a mapping and an external reference of one record carry different ExternalId values for the Shopify platform, THE Import_Planner SHALL treat the mapping as authoritative, add a Warning Row_Message stating the divergence, and SHALL NOT delete or rewrite the existing external reference.
7. THE System SHALL NOT delete or modify any existing Product_External_Ref or Variant_External_Ref during an import.
8. FOR ALL applied imports, every Product and ProductVariant created by the import SHALL have exactly one mapping and exactly one external reference with the same External_Key (consistency invariant).
