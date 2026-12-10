# Shopify orders in Order Planning

Open Shopify orders are read into a local snapshot and planned with Faire and Etsy orders. Nothing is written to Shopify.

## Refresh Shopify

The **Refresh Shopify** button on Order Planning:

1. Runs the existing inventory sync for every Shopify connection (available, committed and on-hand counts).
2. Reads every open Shopify order (`status:open`), every line page and every open fulfillment order page (`POST /api/v1/fulfillment/shopify-orders/refresh`).
3. Reads the current state of each order that was open in the snapshot but is no longer returned.

The snapshot is replaced only when every step of the order read succeeds, in one transaction. Otherwise the last successful snapshot stays, the failure is recorded, and the page shows the snapshot as stale with the error.

Repeated refreshes update orders and lines in place (unique on connection + Shopify order id, and order + line item id). Manual planning ship-by dates, manual product matches and duplicate decisions are kept. Rows are never deleted: an order that leaves the open set keeps its rows with `Closure` Fulfilled, Cancelled or Closed, so batches made for it keep their order.

## What is planned

- Only unfulfilled units on fulfillment orders assigned to the workshop's Shopify location (Settings) are planned. Units assigned to another location are shown, not planned. An order with no workshop units is not planned.
- If fulfillment orders cannot be read (the app lacks `read_merchant_managed_fulfillment_orders`), every unfulfilled unit is assumed to be the workshop's, the order is marked "Location not verified", and a note says so.
- Deadline: the earliest Shopify `fulfillBy` of the workshop's open fulfillment orders; else the owner's planning ship-by date. The order date is never used. Orders with neither are listed under **Needs deadline**, oldest first, and plan after every dated order.
- A Shopify order linked to a Faire order (the Faire order's Shopify order reference matches its name, number or id) is not planned separately; its reserved units are credited to the Faire order. Etsy orders are never linked.
- A Shopify order whose name matches an imported, unlinked Faire order number is held out of the plan until the owner links it (**Same order: link to Faire ...**) or marks it **Separate**. One whose tags or sales channel mention Faire, without a matching Faire order, is planned and flagged.
- Pending payment (PENDING, AUTHORIZED, PARTIALLY_PAID, EXPIRED), fulfillment holds, other locations, unverified locations, unmatched lines and production affected by cancellations or reduced quantities are listed under **Shopify orders to review**.
- Lines match catalog products through the Shopify variant links from the catalog sync. The owner can choose a product for any line; that choice overrides the link and survives refreshes.

## Allocation rules

Shopify reports reserved ("committed") units per location and product, not per order.

1. **Reserved units on hand** for a product = `max(0, min(committed, on_hand - max(0, available)))`, using the workshop counts from the last inventory sync. Unknown when any count is unknown.
2. Every open Shopify order with workshop units is assumed to hold a reservation for its unfulfilled units. This includes orders not planned here (held duplicates, orders linked to Faire orders).
3. Reserved units on hand go to those orders by deadline (undated last), then order date, then name. Explanations are shown when Shopify reserves more than is on hand, when orders need more than is reserved, or when units are reserved for orders not read here (for example draft orders).
4. In the plan, a Shopify order (or a Faire order linked to one) first uses the reserved units credited to it (**Reserved in Shopify**), then draws from Shopify's available count like every other order (**Pull from available stock**), earliest ship-by first. Faire and Etsy orders draw only from available. Available leaves reserved units out, so no physical unit is counted twice, and Pull never exceeds Shopify's available count.

## Shipping

Shopify orders show Shopify's fulfillment and payment status and have no local "Mark shipped". Fulfill them in Shopify; they leave the plan after the next Refresh Shopify.

## Shopify app permissions

- `read_orders` to read orders. Without `read_all_orders`, Shopify returns only orders from the last 60 days.
- `read_merchant_managed_fulfillment_orders` for locations, deadlines and holds.
