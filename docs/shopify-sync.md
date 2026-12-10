# Shopify sync and inventory updates

An Owner can pull products, variants, and available stock by location straight from Shopify's GraphQL Admin API. The sync reads from Shopify; it has no webhooks and does not run on a schedule. Order Planning also offers a separate, explicit Shopify inventory update.

## Updating available inventory

On Order Planning, choose **Update Shopify quantity** for a matched item, select a Shopify store and a stocked location, and enter the new absolute available quantity. The app reads the current Shopify quantity and refuses the update if it has changed since review; reload and review it again. The plan itself does not reserve or deduct stock.

After Shopify confirms the update, the app reads the affected location again and records any local difference as a stock correction. If that refresh fails or the update cannot be confirmed, the current plan treats stock as unknown until **Refresh inventory** succeeds. This warning is not persisted across a page reload, so refresh inventory after reopening the page. Check Shopify before retrying an unconfirmed update. The existing last-successful-sync timestamp tracks full catalog syncs, not these individual updates.

Updates require an enabled, unpaused connection, a quantity-tracked variant previously linked by Shopify sync, and the `write_inventory` Shopify permission. Inventory writes use at least API version `2026-04`; reads retain the connection's configured version. Locations at which the item is not already stocked cannot be updated here.

## How it works

1. **Sync.** On the catalog import page choose a Shopify connection and select **Sync from Shopify** (`POST /api/v1/shopify-sync/connections/{connectionId}`).
2. **Review and apply.** The fetched catalog is turned into the same CSV the upload flow reads and becomes a normal import preview. Review it, set tracking modes, and apply it with the existing steps. Nothing is created or changed in the catalog until you apply.
3. **Sync again.** Variants already in the catalog are linked to their Shopify variant and inventory item IDs, and their stock is set to Shopify's available quantity per Shopify location. Variants still waiting for the import are reported as "awaiting import" and get their link and stock on the next sync.

Repeat syncs update the same records: links are unique per connection on the Shopify variant ID, the local variant, and the inventory item ID.

## Stock rules

- Shopify is the source of truth for stock. Differences are recorded as stock corrections with the reason "Shopify sync".
- Each Shopify location gets a local location of type `Shopify` unless an Owner has already mapped that Shopify location ID to a local location.
- All stock is held at the workshop. In **Settings**, the Owner chooses the Shopify location that holds it ("Workshop's Shopify location"). The sync then writes that location's Shopify count to the Workshop and ignores other Shopify locations for stock (for example a local-delivery location); their counts are kept only so Order Planning can warn about units Shopify lists elsewhere. Choosing the location empties and deactivates the separate locations earlier syncs created, through recorded stock corrections, so run a sync afterwards. Until a location is chosen, Order Planning shows stock as unknown. Quantity-tracked variants must still be linked to Shopify to show verified stock.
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
    "ClientCredentials": { "<credentialReference>": { "ClientId": "<app client ID>", "ClientSecret": "<app client secret>" } },
    "AccessTokens": { "<credentialReference>": "<Admin API access token>" }
  }
}
```

For a Dev Dashboard app, set `ClientCredentials`: the server requests an access token from the store with the client credentials grant, reuses it until five minutes before it expires (Shopify tokens last 24 hours), and requests a new one after Shopify refuses it (for example after new scopes are approved). A reference with client credentials ignores `AccessTokens`; use `AccessTokens` only for a fixed token, such as one from an admin-created custom app. Set these through user secrets or environment variables (`Shopify__ClientCredentials__<credentialReference>__ClientId`, `Shopify__ClientCredentials__<credentialReference>__ClientSecret`, `Shopify__AccessTokens__<credentialReference>`), never in source. Sync needs the `read_products`, `read_inventory`, and `read_locations` scopes; inventory updates additionally need `write_inventory`; Order Planning reads linked Shopify orders with `read_orders` (add `read_all_orders` for orders older than 60 days). The connection account must be a `*.myshopify.com` store.

An Owner can register a connection on the **Integrations** page. Registration does not attach a credential or establish a connection; an administrator must associate the credential reference with the connection through the server-side credential store. The page does not accept or display tokens.

## Limits

- A handle or option rename in Shopify is seen as a new variant by the import flow.
- One sync runs per connection at a time (per app instance).
- Apart from the explicit inventory update above, Shopify writes, webhooks, and scheduled sync are out of scope.
