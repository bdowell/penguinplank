# Production attachments (CNC design files and SOPs)

Owners attach CNC design files and standard operating procedures (SOPs) to products and workflow stages. Workers see them in the Workshop production details panel for each batch.

## Where files apply

| Attachment | Managed on | Applies to |
| --- | --- | --- |
| Shared stage CNC design | Workflow screen ("Shared stage files", type CNC design) | Every product made with the workflow, at that stage, unless the product or variant has its own CNC files for the stage |
| CNC design for a product and stage | Product screen | Every batch of the product made with a workflow that has the stage, unless the variant has its own CNC files for the stage |
| CNC design for one variant and stage | Product screen (choose the variant) | That variant's batches, at that stage |
| Product SOP | Product screen (stage "Whole product") | Every batch of the product, shown throughout production |
| Product stage SOP | Product screen (choose the stage) | The product's batches, at that stage |
| Shared stage SOP | Workflow screen ("Shared stage files", type SOP) | Every product made with the workflow, at that stage |

A product or stage can have several attachments, each with its own title, such as "Body cutout", "Top cutout" or "Glue-up instructions". CNC design files are optional: a workflow, product or stage without them works as before.

### Which CNC design files a batch gets

For each stage, a batch gets one set of CNC design files, the most specific that exists:

1. The variant's files for the stage.
2. Otherwise, the product's files for the stage.
3. Otherwise, the workflow's shared files for the stage.

The sets are not mixed: a product with its own "Body cutout" at CNC cutout does not also get the workflow's shared "Top cutout" there. Archived files do not count, so archiving every override falls back to the next set. The Workshop details label each design file's source: "Variant override", "Product file" or "Shared workflow file". SOPs are not affected: every SOP that applies is shown, as before.

Attachments point to workflow stages by their stable id, so renaming or reordering a stage keeps its files. Removing a stage retires it; its files stay readable for batches that have them.

## Formats and limits

- **CNC designs:** `.c2d` (Carbide Create), `.svg`, `.dxf`, `.dwg`, `.eps`, `.ai`, `.pdf`, `.crv`, `.crv3d`. Machine toolpaths (`.nc`, `.gcode`, `.tap`, `.ngc`) are not accepted.
- **SOPs:** `.pdf`, `.docx`, `.txt`, `.md`, `.png`, `.jpg`, `.jpeg`.
- **Content checks:** the server checks each file's first bytes against its extension and rejects programs and web pages. Vectric `.crv`/`.crv3d` files have no published signature, so they are only checked for program or web page content.
- **Size limit:** 25 MB per file by default. Set `ProductionAttachments:MaxBytes` (in bytes, up to 1 GB) to change it. Kestrel's default request limit of about 30 MB is raised for these uploads automatically when the limit is higher.
- **Viewing:** PDF, PNG, JPEG, `.txt` and `.md` open in the browser. Text and Markdown are shown as plain text. Everything else, including SVG, is a download. Responses carry `X-Content-Type-Options: nosniff`, and text and images shown in place also get a sandboxing content security policy.

## Storage

Files are stored in the `attachments` folder under `FileStore:RootPath`, which must be outside the web root, with random names. The database holds the metadata. Back up that folder with the media folder. Files are served only through `GET /api/v1/production-attachments/versions/{versionId}/content`, which requires a signed-in staff member or owner.

## Versions and batches

- Replacing a file adds a new version. Earlier versions are never changed or deleted.
- A new batch is given the current version of every current attachment that applies to its product, variant and workflow.
- Replacing a file does not change existing batches. The Workshop details show "Newer vN uploaded", and an owner can choose **Update this batch to vN**. Each assignment is kept with who made it and when, and earlier assignments are kept as history.
- For batches made before attachments existed, or before a file was added, the Workshop details say no version is assigned, and an owner can choose **Assign current files to this batch**.
- Archiving an attachment stops it being given to new batches. Batches that already use it can still open it.
- When a batch keeps a file that new batches no longer get (it was archived, or a product or variant override was added later), the Workshop details say "Kept for this batch; new batches no longer get it". **Assign current files to this batch** adds the files that now apply without removing the ones it has.
- Only open batches can have their attachments changed.

## Access

Staff and owners can list, view and download attachments. Only owners can upload, replace, rename, archive and assign versions to batches.

## Database

Migration `AddProductionAttachments` adds the `ProductionAttachments`, `ProductionAttachmentVersions` and `BatchAttachmentAssignments` tables. It changes no existing table. Apply it with `deploy/Apply-Migrations.ps1` after a backup. Shared stage CNC designs use the same tables and need no further migration.
