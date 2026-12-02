# Penguin Plank: importing your catalog from Shopify (CSV)

This guide is for the Owner. It explains how to bring your Shopify products into Penguin Plank with a CSV file, what the import does with each column, and how to read the messages it gives you.
It describes how the import behaves today (spec: `.kiro/specs/catalog-csv-import`, requirement 18).

## 1. What the import does and does not do

Shopify is the source of truth for your products. The import reads a standard Shopify product export, shows you a **preview** of what it would create or change, and changes nothing until you confirm.

| The import does | The import does not |
|---|---|
| Create Products and ProductVariants that are not in Penguin Plank yet | Import **stock** or inventory quantities (the export has none; you enter stock later) |
| Update the Shopify-owned fields of items it already knows (name, category, description, retail price, barcode) | Import **images** or media |
| Remember each item's Shopify identity so a later import finds it again | Import **costs** ("Cost per item" is thrown away as the file is read) |
| Apply everything in one step: all of it succeeds or none of it | Import **weights** or **dimensions** |
| Record who ran it and which file it came from | Import **orders**, refunds, or sales |
| | **Publish** anything. Every new product and variant is created in Draft. |
| | Change anything in Shopify. The connection stays disabled. |

Only the Owner can use the import. Staff do not see the menu entry, and the server refuses their requests.

## 2. Before you start: the Shopify connection

The import needs a **Shopify connection** record. It tells Penguin Plank which shop the file comes from and keeps the Shopify identity of each imported item. It is only a record: it holds no password or key, and it stays disabled. Nothing is sent to or read from Shopify.

**Where it is created.** Sign in as Owner, open **Integrations**, and add a connection with platform `Shopify` and your shop account. For CSV imports you can use `none` for scopes, `csv` for the API version, `catalog-csv-import` for capabilities, and `None` for the sync direction. The page lists existing connections. You can also use the API call below.

Run this in PowerShell on any computer that can reach the site. Replace the `<...>` values. Use your real site address instead of `https://localhost:7086` (that one is for a local development copy).

```powershell
$base = 'https://localhost:7086'
$pw   = Read-Host 'Owner password'

# 1. Get a security token and sign in (one web session for all calls).
$csrf = Invoke-RestMethod "$base/api/v1/auth/csrf" -SessionVariable pp
Invoke-RestMethod "$base/api/v1/auth/login" -Method Post -WebSession $pp -ContentType 'application/json' `
    -Headers @{ 'X-CSRF-TOKEN' = $csrf.requestToken } `
    -Body (@{ email = '<OWNER_EMAIL>'; password = $pw } | ConvertTo-Json)

# 2. Get a fresh token for the signed-in session, then create the connection.
$csrf = Invoke-RestMethod "$base/api/v1/auth/csrf" -WebSession $pp
$body = @{
    platform            = 'Shopify'
    account             = '<your-shop>.myshopify.com'
    scopes              = 'none'
    apiVersion          = 'csv'
    enabledCapabilities = 'catalog-csv-import'
    syncDirection       = 'None'
} | ConvertTo-Json
Invoke-RestMethod "$base/api/v1/integrations/connections" -Method Post -WebSession $pp -ContentType 'application/json' `
    -Headers @{ 'X-CSRF-TOKEN' = $csrf.requestToken; 'Idempotency-Key' = [guid]::NewGuid().ToString() } `
    -Body $body
```

Notes:

- `platform` must be `Shopify`. The import page lists only Shopify connections.
- `account` is the name shown in the connection list on the import page. It is also part of the key that links imported items to Shopify. **Pick it once and keep it.** A second connection with a different account name does not see the links made under the first.
- `scopes`, `apiVersion`, and `enabledCapabilities` must be present, but the import does not use them.
- This sequence was written from the code. It has not been run against a live site.

Without a connection, the import page shows a warning and the upload form stays disabled.

## 3. Exporting from Shopify

1. In the Shopify admin, open **Products**.
2. Choose **Export**.
3. Choose **All products** (or the products you want).
4. Choose the **plain CSV file** format, not a spreadsheet-specific one.
5. Export. Shopify emails a download link. Save the `.csv` file.

Menu names in Shopify change from time to time, so the labels may differ slightly. The file must be Shopify's own product export. Other layouts are not supported.

**Do not open the file in Excel and save it again.** Excel can change the encoding, drop the leading zeros of barcodes, and rewrite long numbers. If you must edit it, save as **CSV UTF-8**. Better, fix the data in Shopify and export again.

The real export has about 105 columns and one row per variant. A product with three variants takes three rows (more if it has extra image rows).

## 4. File limits and encoding

The page shows these limits before you upload, and the server enforces them.

| Limit | Value | Notes |
|---|---|---|
| File size | 10 MiB (10,485,760 bytes) | The page refuses a larger file without sending it. |
| Data records | 10,000 | Counts every row after the header, including image-only rows. It is rows, not products. |
| Columns | 250 | Shopify adds one column per product metafield. The real export has about 105. |
| Field length | 65,536 characters | Per cell. |
| Encoding | **UTF-8** | A leading byte order mark is accepted and removed. UTF-16, UTF-32, and invalid UTF-8 are rejected. Odd characters are never replaced silently. |

If any limit is exceeded the **whole file** is rejected, nothing is stored, and the page says why. The server-side limits can be changed in settings (section 11), but the page itself always checks against 10 MiB.

A file is also rejected when it is empty, has a header but no data rows, repeats a column name, has a quote that is never closed, or lacks the required columns **Handle**, **Title**, and **Variant SKU**. Column names are matched ignoring case and surrounding spaces.

## 5. How to import

1. Sign in as the Owner. In the menu, choose **Import catalog** (it sits right after "Products & Stock"). The page is titled "Import products from Shopify" and shows four steps: Upload, Review, Confirm, Result.
2. **Upload.**
   - Choose the Shopify connection. If there is only one, it is chosen for you.
   - Set the **unit of measure for new variants**. It starts as `each` and may be up to 32 characters. It applies to new variants only.
   - Tick **Include archived products** only if you want them. They are skipped by default (section 6.7).
   - Choose the CSV file and press **Upload and preview**. Nothing in the catalog changes yet.
3. **Review.**
   - Read the **Preview summary**: rows by outcome, messages by severity, skipped archived products, image-only rows, the list of columns that are not imported, and when the preview expires.
   - Press **Download error report** if there are messages you want to study (section 9).
   - In **Confirm tracking for each Shopify type**, choose Serialized or Quantity for every type (section 6.8). You cannot apply until every type has a choice.
   - In **Rows in the file**, filter by outcome or severity, and tick or untick rows. **Create** rows start ticked. **Update** rows start unticked. Unchanged, Skipped, and Error rows cannot be ticked.
   - For a **suggested match** (a SKU that already exists), press Accept or Decline (section 6.9).
   - Each choice is saved to the server at once and the preview is recalculated. If the preview changed in another window, the page reloads it and asks you to repeat your change.
4. **Confirm.** Press **Review and apply**. A box states how many products and variants will be created and updated, how many Shopify links will be made, and that nothing is published. Cancel is selected by default. Press **Apply import** to go on.
5. **Result.** The page shows what was created, updated, and left unchanged, the links created, and the rows you did not select. **View products** opens the product list. **Import another file** starts over.

The apply button stays off and says why when a type has no choice, nothing is ticked, or an apply is already running.

## 6. How the file becomes products and variants

### 6.1 Products and variants

A Shopify export lists one product as several rows that share a **Handle**.

| In the Shopify file | In Penguin Plank |
|---|---|
| All rows with the same Handle (compared ignoring case and spaces, even if not next to each other) | One **Product** |
| The first row of a Handle | Supplies the product-level values (Title, Body (HTML), Type, Status) and the option names |
| Each row that has a Variant SKU | One **ProductVariant** under that Product |
| Option values of a variant row, joined with ` / ` | The variant **name**, for example `Walnut / Small` |
| Option 1 "Title" = "Default Title" (a product with one variant) | No variant name |
| A row with only an image (Handle, no Title, no SKU, no options, no price, no barcode, an Image Src) | Skipped, with an Info message, and counted as "image-only" |
| A blank row in the middle of the file | Skipped, with an Info message |

If a later row of a Handle repeats Title, Type, Body, Status, or an option name with a different value, the later value is ignored and a Warning says so.

**Titles are not used for matching.** Two products with the same Title but different Handles stay separate (an Info message on each names the other Handle). A Handle that does not match its Title is fine. The Handle is the key.

### 6.2 Column mapping

| Shopify column | Goes to | Rule |
|---|---|---|
| Handle | Product link key | Required. Groups the rows. |
| Title | Product name | Required on the first row of a Handle. Up to 200 characters. |
| Body (HTML) | Product public description | Converted to plain text (section 6.6). Up to 4,000 characters after conversion. |
| Type | Product category | Up to 200 characters. Also picks the row in the tracking table. |
| Status | Used to skip archived products | Values: active, archived, draft, unlisted. Blank or other values give a Warning and count as not archived. Never publishes. |
| Option1 Name to Option3 Name | Checked only | Read from the first row of a Handle. Not stored. |
| Option1 Value to Option3 Value | Variant name and variant link key | An option value with no option name is an error on that row. |
| Variant SKU | Variant SKU | Required on every variant row. Up to 64 characters. One leading apostrophe is removed. |
| Variant Price | Variant retail price | Digits with an optional decimal point and at most four decimals, such as `24.00`. No currency symbol or thousands separator. The wholesale price is never set. |
| Variant Barcodes | Variant barcode | Read as text, so leading zeros are kept. One leading apostrophe is removed. Blank means none. Up to 64 characters. |
| Image Src | Not imported | Read only to recognize image-only rows. The image itself is never downloaded. It is not in the "not imported" list. |
| Published | Not imported | Read but never used. It does not publish and produces no message. It is not in the "not imported" list either. |
| Cost per item | **Never read** | Discarded as the file is read. It never reaches the preview, the stored file, the report, or the logs. |
| Every other column | Not imported | Listed by name in the preview under "Columns that are not imported". This includes Variant Grams, weight unit, inventory columns, compare-at price, vendor, tags, SEO, Google Shopping, and all metafield columns such as length, width, and thickness. |

### 6.3 Link keys: how Handle-based keys work

The real export has no Shopify ID numbers, so Penguin Plank builds its own key from the file and stores it as the item's Shopify identity.

| Item | Key | Example |
|---|---|---|
| Product | `p:` + Handle | `p:walnut-cutting-board` |
| Variant | `v:` + Handle + `\|` + option 1 + `\|` + option 2 + `\|` + option 3 | `v:walnut-cutting-board\|walnut\|small\|` |
| Variant with one default option | same, with the option value `Default Title` | `v:walnut-cutting-board\|default title\|\|` |

Every part is trimmed and lowercased. The `p:` and `v:` prefixes keep product keys and variant keys apart. A key may be at most 200 characters, otherwise the row is an error (`EXTERNAL_KEY_TOO_LONG`).

When a key is already linked, the import goes straight to that item. The SKU is not used for matching in that case.

**Renaming in Shopify breaks the link.** If you change a Handle or an option value in Shopify after importing, the key changes. The old variant still holds its old key, so the new row cannot match it by SKU either and is marked as an error (`SKU_MAPPED_TO_OTHER_KEY`). There is no screen to relink it. Avoid renaming imported products and options, or make that change by hand in Penguin Plank.

### 6.4 Matching, updates, and creates

For each variant row the import decides one outcome:

| Outcome | Meaning |
|---|---|
| **Create** | New item. Nothing in the catalog matches its key or SKU. |
| **Update** | The item is known and a Shopify-owned field differs. The row shows existing value and new value. |
| **Unchanged** | The item is known and nothing differs. |
| **Skipped** | Left out on purpose (archived product, image-only row, empty row, pending or declined SKU suggestion, archived catalog record). |
| **Error** | Cannot be imported. Fix the cause and upload again. |

If a Handle is already linked and Shopify has a new variant, that variant is created under the existing product.

### 6.5 What an update may change

An update only touches these fields, and only when the file has a value for them. A blank cell never clears an existing value.

| Record | Fields |
|---|---|
| Product (shown on the first row of the Handle) | Name, category, public description |
| Variant | Retail price, barcode |

Because product fields are shown on the first row of a Handle, tick that row to apply them.

### 6.6 Description: HTML to plain text

Shopify descriptions are HTML. The import stores plain text only:

- Script and style content is thrown away.
- The ends of paragraphs, divs, headings, line breaks, rules, and lists become line breaks.
- Each list item gets `- ` in front.
- All other tags and their attributes are removed.
- Character codes such as `&amp;` are decoded once. Non-breaking spaces become spaces.
- Three or more line breaks in a row become two. The result is trimmed.

If the text is longer than 4,000 characters, every row of that Handle is an error (`DESCRIPTION_TOO_LONG`). It is never cut short. The app displays all text as plain text, so no markup from the file is ever shown as markup.

### 6.7 Archived products

Rows of a product with Status `archived` are **skipped by default** (`ARCHIVED_HANDLE_SKIPPED`, Info). The summary shows how many archived products and rows were skipped. Tick **Include archived products** at upload to treat them like any other product. Either way, a product created from an archived Shopify product is a Draft. Changing the checkbox recalculates the preview.

### 6.8 The tracking table (per Shopify type)

New variants need a tracking mode: **Serialized** (each piece is tracked) or **Quantity** (a count is tracked). The file does not say which, so you decide per Shopify Type.

- The table lists each Type that has at least one Create row, how many variants it would create, and a suggestion.
- The suggestion is **Serialized** when the Type ends with "board" or is "Charcuterie" (ignoring case). Everything else, including a blank Type shown as "(no type)", is **Quantity**.
- The suggestion is a hint only. Nothing is chosen for you, and you cannot apply until every type has a choice.
- Your choice applies to every new variant of that Type. It is saved with the preview, and you can change it until you apply.
- The import never changes the tracking mode of a variant that already exists.

Choose carefully. The catalog does not allow changing a variant's tracking mode once stock history exists.

### 6.9 SKU suggestions

If a row has no link but its SKU equals the SKU of exactly one variant already in Penguin Plank (trimmed, ignoring case), the row is **Skipped** with a Warning (`SKU_SUGGESTION_PENDING`) and shows a **suggested match**.

- **Accept:** the item is treated as the same one. At apply, the Shopify link is created, and the row becomes an Update or Unchanged row.
- **Decline:** the row stays skipped (`SKU_SUGGESTION_DECLINED`). Nothing is created.

Accepting only links the item. Field changes are applied only if you also tick the Update row. An apply needs at least one ticked Create or Update row, so accepting a suggestion alone, with nothing else to apply, cannot be applied.

### 6.10 The blank-SKU row error

A row with no Variant SKU is an **Error** (`SKU_REQUIRED`). That variant is not imported, the import never guesses a SKU from another column, and the other rows of the product are not affected. If the Variant Barcodes cell looks like a SKU (it holds letters), a second message (`SKU_REQUIRED_HINT`) suggests it may be in the wrong column. The hint does not repeat the value. Fix it in Shopify and export again.

## 7. What the import never overwrites

For items that already exist, the import does not change:

- internal notes
- publication state (Draft or published) and the active or archived status
- tracking mode, unit of measure, and variant name
- wholesale price, case pack, finish, dimensions, and care profile
- any piece records, costs, production data, media, or channel listings

It never archives, unarchives, or deletes anything, and it creates no pieces and no stock. New products get empty internal notes.

## 8. Safety of the apply

- The apply runs in **one database transaction**. If any selected row fails, everything is rolled back.
- Before changing anything, the server recalculates the plan against the current catalog. If a selected row would now come out differently (someone edited the catalog, or another import ran), the apply is refused as **stale** and nothing changes.
- The counts in the confirmation box are checked against the server's own count.
- A preview can be applied once. Pressing apply twice, or from two windows, does not repeat the work.
- Each apply is audited: who ran it, the file name and SHA-256 hash, the connection, and the counts. Each created or changed record gets its own audit entry. A failed apply is audited too.
- Uploading the same file again after a successful apply gives a preview with no Create rows, because every item is now linked. The preview also says when that file was applied before (`ALREADY_APPLIED_FILE`).

## 9. Reading the error report

Messages show in three places: under each row in the preview, as counts by severity in the summary, and in the file you get from **Download error report**. The file is named after your upload, for example `products_export_1-errors.csv`.

| Report column | Meaning |
|---|---|
| Record_Number | The data row's position, counting the first row after the header as 1. |
| Line_Number | The line in the file where the row starts. It differs from the record number when a description spans several lines. |
| Handle | The product's Handle. |
| SKU | The variant's SKU, if the row has one. |
| Severity | `Error`, `Warning`, or `Info`. |
| Code | A stable code (tables below). |
| Column | The Shopify column concerned, if any. |
| Description | What is wrong, in words. |

The report includes Info and Warning messages as well as errors, so it is not empty just because the import is fine. Open it in Excel or any spreadsheet. A value that starts with `=`, `+`, `-`, or `@` gets a leading `'` so a spreadsheet does not treat it as a formula. The report contains the Handle, SKU, and message text only. The one source value it may quote is an invalid Variant Price. Excel's row numbers can drift from Line_Number when descriptions contain line breaks, so find a problem by **Handle and SKU** in Shopify.

**What each severity means**

| Severity | Effect |
|---|---|
| Error | That row is not imported. The rest of the file can still be applied. |
| Warning | The row is handled, but look at the message. |
| Info | For your information. |

You can apply while Error rows exist. They are simply left out. Fix them in Shopify and import the file again; the rows already imported will show as Unchanged.

### Message codes

| Code | Severity | What it means and what to do |
|---|---|---|
| `CSV_RECORD_INVALID` | Error | The row could not be read: a stray quote, text after a closing quote, or the wrong number of fields. The description says which. Fix it in Shopify and export again. |
| `CSV_RECORD_EMPTY` | Info | Every cell in the row is empty. Skipped. |
| `IMAGE_ONLY_RECORD` | Info | Row carries only an image. Skipped. |
| `ARCHIVED_HANDLE_SKIPPED` | Info | The product is archived and archived products are not included. |
| `STATUS_UNRECOGNIZED` | Warning | Status is blank or not active, archived, draft, or unlisted. Treated as not archived. |
| `PRODUCT_VALUE_IGNORED` | Warning | A later row repeats Title, Type, Body, Status, or an option name with a different value. The first row's value is used. |
| `HANDLE_REQUIRED` | Error | The row has no Handle, so it cannot be grouped. |
| `SKU_REQUIRED` | Error | No Variant SKU (section 6.10). |
| `SKU_REQUIRED_HINT` | Error | The Variant Barcodes cell looks like a SKU. Shown together with `SKU_REQUIRED`. |
| `TITLE_REQUIRED` | Error | The first row of the Handle has no Title. Every row of that Handle is an error. |
| `SKU_DUPLICATE_IN_FILE` | Error | Two or more imported rows share a SKU. Names the other record numbers. All of them are errors. |
| `OPTION_SET_DUPLICATE` | Error | Two variants of one product have the same option values, so they cannot be told apart. |
| `OPTION_NAME_MISSING` | Error | An option value has no option name on the product's first row. |
| `TITLE_DUPLICATE_HANDLE_INFO` | Info | Another product has the same Title. They are kept separate. |
| `PRICE_INVALID` | Error | Variant Price is not a plain non-negative number with at most four decimals. The message quotes the value. |
| `VALUE_TOO_LONG` | Error | Title or Type over 200, SKU over 64, or barcode over 64 characters. |
| `DESCRIPTION_TOO_LONG` | Error | Description over 4,000 characters after conversion. |
| `VARIANT_NAME_TOO_LONG` | Error | The option values joined together exceed 200 characters. |
| `BARCODE_DUPLICATE` | Error | The barcode is used by another variant in the catalog or by another row in the file. The message does not repeat the barcode. |
| `EXTERNAL_KEY_TOO_LONG` | Error | The Handle-based key exceeds 200 characters (section 6.3). |
| `SKU_MAPPED_TO_OTHER_KEY` | Error | The SKU belongs to a variant already linked to a different Shopify key, usually after a rename (section 6.3). |
| `SKU_SUGGESTION_PENDING` | Warning | The SKU already exists. Accept or decline the match. |
| `SKU_SUGGESTION_DECLINED` | Info | You declined the match. |
| `HANDLE_SPANS_PRODUCTS` | Error | Variants of one Handle match variants of two or more different existing products. |
| `MATCHED_RECORD_ARCHIVED` | Warning | The matching product or variant is archived in Penguin Plank. Skipped. |
| `EXTERNAL_REF_MISSING` | Warning | A linked item has no external reference record. It is created at apply. |
| `EXTERNAL_REF_KEY_DIFFERS` | Warning | The item's existing reference carries a different key. The link wins and the reference is left alone. |
| `EXTERNAL_REF_DIVERGES` | Error | The link and an existing reference point to different records, or the linked record no longer exists. Needs a developer to look at it. |
| `ALREADY_APPLIED_FILE` | Info | This exact file was applied before. Shown on the first row. |

### Whole-file rejections

These stop the whole file. The page shows "The file could not be used", with nothing stored and nothing imported.

| Reason | Message starts with |
|---|---|
| Not UTF-8 | "The file contains bytes that are not valid UTF-8", or "The file starts with a UTF-16 / UTF-32 byte order mark" |
| Empty | "The file is empty." |
| No data rows | "No data records were found after the header." |
| Too many rows | "The file has more than 10,000 data records." |
| Too many columns | "The header has N columns, which is more than the limit of 250." |
| A cell is too long | Names the record, line, and column. |
| Quote never closed | Names the line where the open quote started. |
| Repeated column | "The header names the column ... more than once." |
| Missing column | "The header lacks the required column(s): ..." |
| File over 10 MiB | "The file is larger than the 10485760 byte limit." |

## 10. When something goes wrong

| What you see | What it means | What to do |
|---|---|---|
| **The file could not be used** | Whole-file rejection (above). | Fix the file and upload again. |
| **The preview has expired** | Previews are kept for a limited time (section 11). The stored file was deleted. Nothing was applied. | Upload the file again. |
| **The catalog changed after this preview** | Something changed the affected rows since the preview. The failing rows are listed. Nothing was applied. | Press **Create a new preview**, review, and apply again. |
| **The import was rolled back** | A selected row failed when applied, for example a SKU or barcode was added by someone at the same moment. The failing row is named (the first 20 are listed). Nothing changed. | Fix the cause, then create a new preview. |
| **This preview was already applied** | An apply of this preview already succeeded. | The page loads the earlier run. Use **Show the earlier run** if it does not. |
| **The result is unknown** | The connection dropped during the apply, so it is not known whether it finished. | Press **Retry the apply**. The retry sends the same request and key, so it cannot apply twice. Or look up the run by its id. |
| **Validation message on apply** | A count changed, a type has no choice, or nothing is ticked. | Go back to review and fix it. |

After an expired, stale, rolled-back, or already-applied preview the page offers **Create a new preview**, because that preview can no longer be used. After a plain validation message it also offers **Back to review**, so you can fix the choice and try again.

## 11. Settings

These are set by whoever runs the server, in the `CatalogImport` section of `appsettings.Production.json` (template: `deploy/config/appsettings.Production.template.json`) or as environment variables such as `CatalogImport__PreviewRetentionHours`. Restart the API after a change. Every value must be positive, or the API refuses to start.

| Setting | Default | Meaning |
|---|---|---|
| `MaxFileBytes` | 10485760 | Largest file the server accepts. |
| `MaxRecords` | 10000 | Largest number of data rows. |
| `MaxColumns` | 250 | Largest number of header columns. |
| `MaxFieldLength` | 65536 | Longest cell, in characters. |
| `PreviewRetentionHours` | **24** | How long a preview lasts after upload. The summary shows the exact expiry time. |
| `PurgeIntervalMinutes` | 15 | How often expired previews are cleaned up. |
| `PurgeBatchSize` | 50 | Expired previews cleaned per pass. |

An expired preview cannot be viewed, changed, or applied. Cleanup deletes the stored file and plan and keeps only the file name, hash, and counts.

The uploaded file is held in the database for the retention period, so it is also in the nightly backup (see `docs/runbook-deployment-backup-restore.md`). It contains your products and prices but never "Cost per item".

## 12. Things that can catch you out

- **No Integrations screen yet.** You must create the Shopify connection with the API call in section 2.
- **Renamed Handles and options break the link** (section 6.3), and there is no relink screen.
- **Update rows start unticked.** If you want price or description changes, tick them.
- **Accepting a SKU suggestion links but does not change fields** unless you also tick the Update row, and it cannot be applied on its own.
- **Tracking mode is hard to undo** once stock exists for a variant. Confirm the type table with care.
- **Stock is not in the file.** Imported variants have no stock until you enter it.
- **The report lists Info and Warning too.** Look at the Severity column first.
- **Re-saving in Excel** can break the encoding and barcodes (section 3).
- **A preview lasts 24 hours by default.** Review and apply in one sitting.
