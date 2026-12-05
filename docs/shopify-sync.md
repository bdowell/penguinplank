# Shopify sync (read-only)

An Owner can pull products, variants, and available stock by location straight from Shopify's GraphQL Admin API. The sync only reads from Shopify. It never writes to Shopify, has no webhooks, and does not run on a schedule.

## How it works

1. **Sync.** On the catalog import page choose a Shopify connection and select **Sync from Shopify** (`POST /api/v1/shopify-sync/connections/{connectionId}`).
2. **Review and apply.** The fetched catalog is turned into the same CSV the upload flow reads and becomes a normal import preview. Review it, set tracking modes, and apply it with the existing steps. Nothing is created or changed in the catalog until you apply.
3. **Sync again.** Variants already in the catalog are linked to their Shopify variant and inventory item IDs, and their stock is set to Shopify's available quantity per Shopify location. Variants still waiting for the import are reported as "awaiting import" and get their link and stock on the next sync.

Repeat syncs update the same records: links are unique per connection on the Shopify variant ID, the local variant, and the inventory item ID.

## Stock rules

- Shopify is the source of truth for stock. Differences are recorded as stock corrections with the reason "Shopify sync".
- Each Shopify location gets a local location of type `Shopify` unless an Owner has already mapped that Shopify location ID to a local location.
- For Faire order planning, the Owner must explicitly select active fulfillment locations in **Settings**. Newly synced and other locations are not selected automatically. With no active selection, stock is unknown; only selected locations contribute to the plan. Quantity-tracked variants must still be linked to Shopify to show verified stock.
- A balance at a Shopify location that Shopify no longer reports is set to zero.
- Serialized variants are skipped.
- Event allocations stay local and are never sent to Shopify.

## Last successful sync

`GET /api/v1/shopify-sync/connections/{connectionId}` returns the last time a sync finished with no failures. It is shown on the import page. A sync with any failed stock update does not advance it.

## Configuration

Credentials stay on the server. The connection's credential reference names a token in server configuration:

```json
{
  "Shopify": {
    "DefaultApiVersion": "2025-01",
    "MaxThrottleRetries": 3,
    "RequestTimeoutSeconds": 60,
    "AccessTokens": { "<credentialReference>": "<Admin API access token>" }
  }
}
```

Set tokens through user secrets or environment variables (`Shopify__AccessTokens__<credentialReference>`), never in source. The app needs the `read_products`, `read_inventory`, and `read_locations` scopes. The connection account must be a `*.myshopify.com` store.

An Owner can register a connection on the **Integrations** page. Registration does not attach a credential or establish a connection; an administrator must associate the credential reference with the connection through the server-side credential store. The page does not accept or display tokens.

## Limits

- A handle or option rename in Shopify is seen as a new variant by the import flow.
- One sync runs per connection at a time (per app instance).
- Shopify writes, webhooks, and scheduled sync are out of scope.
