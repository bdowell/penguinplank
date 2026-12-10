# Production attachments (CNC design files and SOPs)

Owners attach CNC design files and standard operating procedures (SOPs) to products and workflow stages. Workers see them in the Workshop production details panel for each batch.

## Where files apply

| Attachment | Managed on | Applies to |
| --- | --- | --- |
| CNC design for a product and stage | Product screen | Every batch of the product made with a workflow that has the stage |
| CNC design for one variant and stage | Product screen (choose the variant) | That variant's batches. It replaces the product's design with the same title at that stage. |
| Product SOP | Product screen (stage "Whole product") | Every batch of the product, shown throughout production |
| Product stage SOP | Product screen (choose the stage) | The product's batches, at that stage |
| Shared stage SOP | Workflow screen | Every product made with the workflow, at that stage |

A product or stage can have several attachments, each with its own title, such as "Body cutout", "Top cutout" or "Glue-up instructions". Variant overrides match product designs by title, ignoring case and surrounding spaces.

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
- Only open batches can have their attachments changed.

## Access

Staff and owners can list, view and download attachments. Only owners can upload, replace, rename, archive and assign versions to batches.

## Database

Migration `AddProductionAttachments` adds the `ProductionAttachments`, `ProductionAttachmentVersions` and `BatchAttachmentAssignments` tables. It changes no existing table. Apply it with `deploy/Apply-Migrations.ps1` after a backup.
