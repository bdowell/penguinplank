# Design: Plank HQ Unified Orders Experience

## Overview

This design consolidates the Orders functionality into a single, cohesive interface with two modes: **All Orders** (list/management view) and **Order Processing** (production planning view). This replaces the current standalone Order Planning page with a unified, tab-based experience under a single "Orders" navigation item.

## Design Goals

1. **Unified navigation** - Single "Orders" menu item instead of separate entries
2. **Context switching** - Easy toggle between order management and production planning
3. **Status visibility** - Quick metrics showing order health across all channels
4. **Consistent design** - Extends Stage 1 design system (teal accents, white cards, channel icons)
5. **Preserve functionality** - All existing features remain accessible
6. **Improved scannability** - Better table design with channel icons and status pills

## Architecture

### Route Structure

```
/orders                    → All Orders (default tab)
/orders?tab=processing     → Order Processing tab
/orders/{orderId}          → Single order detail (opens in Order Processing context)
```

**Navigation:**
- Current: Dashboard, Order Planning (separate), Products, Workshop...
- New: Dashboard, **Orders** (unified), Products, Workshop...

### Page Components

```
OrdersPage.razor
├── Tab Navigation (All Orders | Order Processing)
├── AllOrdersView.razor (tab=default)
│   ├── Status Metrics (4 cards)
│   ├── Alert Banner (Shopify sync issues)
│   ├── Search & Filters
│   └── Orders Table
└── OrderProcessingView.razor (tab=processing)
    ├── Action Buttons (Import, Paste Willaphant)
    ├── Metrics (3 cards: Ready to pull, Need to make, Lumber estimate)
    ├── Product Worklist Table
    └── Open Orders Table
```

## All Orders View (Tab 1)

### Header

```
+----------------------------------------------------------------+
| Plank HQ                                                        |
| All Orders                      [Refresh] [Sync Faire] [Sync W]|
+----------------------------------------------------------------+
| [All Orders] [Order Processing]  ← Tab navigation              |
+----------------------------------------------------------------+
```

**Elements:**
- Page title: "All Orders" (h1, 2.25rem, `--pp-gray-900`)
- Action buttons: "Refresh Shopify", "Sync Faire", "Sync Willaphant" (teal, top right)
- Tab navigation: Pill-style toggle between views

### Alert Banner

**When present (Shopify sync failures, stale data):**
```
+----------------------------------------------------------------+
| ⚠ The last Shopify order read (12/17/2026 5:14 AM) failed...  | [Stale] |
+----------------------------------------------------------------+
```

**Style:**
- Background: `--pp-warning-bg` (light amber)
- Border: `--pp-warning-border`
- Icon: Warning triangle (amber)
- Badge: "Stale" (amber pill on right)
- Dismissible: No (always shows current sync status)

### Status Metrics (4 cards)

**Card Layout:**
```
+----------------+  +----------------+  +----------------+  +----------------+
| 📦 Open orders |  | ⚠ Need attention|  | 📅 Overdue    |  | 📅 Due today  |
|      12        |  |       3         |  |      1        |  |      0        |
+----------------+  +----------------+  +----------------+  +----------------+
```

**Metrics:**
1. **Open orders** - Total count of unfulfilled orders
2. **Need attention** - Orders needing match, review, or action
3. **Overdue** - Orders past ship-by date
4. **Due today** - Orders shipping today

**Style:**
- Grid: 4 columns on desktop, 2 on tablet, 1 on mobile
- Each card: White background, `--pp-gray-200` border, `--pp-radius-lg`
- Icon: 24px, `--pp-gray-600`
- Number: 2.5rem font, `--pp-gray-900`, bold
- Label: 14px, `--pp-gray-600`

**Interaction:**
- Clickable: Yes
- On click: Filter table to show relevant subset
- Hover: Border → `--pp-teal-primary`, slight shadow

### Search & Filters

```
+----------------------------------------------------------------+
| Search                           Marketplace        Sort by     |
| [Recipient, order number...]     [All ▼]           [Ship-by ▼] |
+----------------------------------------------------------------+
```

**Elements:**
- Search input: Full-width on mobile, 50% on desktop
  - Placeholder: "Recipient, order number, product or SKU"
  - Icon: Search (left side)
  - Clear button (when text present)
- Marketplace filter: Dropdown
  - Options: All, Shopify, Etsy, Faire, Willaphant
- Sort dropdown: 
  - Options: Ship-by date (soonest), Ship-by date (latest), Ordered date, Status

**Style:**
- Container: `display: flex`, `gap: 1rem`, wraps on mobile
- Inputs: `--pp-gray-200` border, `--pp-radius-md`, focus → `--pp-teal-primary` border

### Orders Table

**Columns:**
1. **Marketplace** (icon + text, 120px)
2. **Order** (order number, 100px)
3. **Recipient** (name, flex)
4. **Ordered** (date, 120px)
5. **Ship by** (date, 120px)
6. **Status** (pill, 140px)
7. **Items** (count, 80px, right-align)
8. **Products** (match status, 100px)
9. **Action** (button, 180px)

**Row Example:**
```
| 🟢 Shopify | #1042 | Maple Co.    | Jan 22, 2026 | Jan 29, 2026 | [Ready]          | 12 | [Matched]  | [Open in Order Processing] |
| ⬛ Faire    | #F-208| Ridge Home   | Jan 22, 2026 | Jan 29, 2026 | [In production]  |  8 | [Accepted] | [Open in Order Processing] |
| 🟠 Etsy     | #1043 | Lakeside     | Jan 23, 2026 | Jan 30, 2026 | [Needs review]   |  5 | [Matched]  | [Open in Order Processing] |
```

**Marketplace Column:**
- Channel icon: 20px × 20px (official logos: shopify.svg, etsy.jpeg, faire.png, willaphant.png)
- Text: Channel name (Shopify, Faire, Etsy, Willaphant)
- Style: `display: flex`, `align-items: center`, `gap: 0.5rem`

**Status Column (Pills):**
- Ready: Green background, white text
- In production: Teal background, white text
- Needs review: Amber background, dark text
- Overdue: Red background, white text
- Waiting: Gray background, dark text
- Closed: Gray background, gray text
- Draft: Light gray background, gray text

**Products Column:**
- Matched: Green pill
- Accepted: Green pill
- Needs review: Amber pill
- Draft: Gray pill

**Action Column:**
- Button: "Open in Order Processing" (teal, medium)
- On click: Navigate to `/orders?tab=processing&order={orderId}`

**Table Style:**
- Container: White panel, `--pp-radius-lg`, `1px solid --pp-gray-200`
- Header: `--pp-gray-50` background, 13px uppercase text, `--pp-gray-700`
- Rows: `0.875rem` padding, `--pp-gray-200` bottom border
- Hover: `--pp-gray-50` background
- Responsive: Horizontal scroll on mobile (preserve all columns)

## Order Processing View (Tab 2)

### Header

```
+----------------------------------------------------------------+
| Plank HQ                                                        |
| Order Processing               [Import packing slip] [Paste...] |
+----------------------------------------------------------------+
| [All Orders] [Order Processing]  ← Tab navigation              |
+----------------------------------------------------------------+
```

**Elements:**
- Page title: "Order Processing" (h1, 2.25rem, `--pp-gray-900`)
- Action buttons: "Import packing slip", "Paste Willaphant email" (teal, top right)
- Tab navigation: Same as All Orders

### Production Metrics (3 cards)

**Card Layout:**
```
+------------------------+  +------------------------+  +---------------------------+
| 📦 Ready to pull       |  | 🔨 Need to make        |  | 🪵 Estimated lumber...    |
| 0 units                |  | 2 units                |  | Unknown                   |
| from available...      |  | of 18 units ordered    |  | Buy quantity unknown...   |
+------------------------+  +------------------------+  +---------------------------+
```

**Metrics:**
1. **Ready to pull** - Units available from finished stock
   - Detail: "from available finished stock"
2. **Need to make** - Units requiring production
   - Detail: "of X units ordered"
3. **Estimated lumber purchase** - Calculated lumber needs
   - Detail: "Buy quantity unknown until on-hand lumber is entered"

**Style:**
- Grid: 3 columns on desktop, 1 on mobile
- Icon: 24px, `--pp-gray-600`
- Number: 2rem font, `--pp-gray-900`, bold
- Label: 14px, `--pp-gray-600`
- Detail: 13px, `--pp-gray-500`, italic

**Interaction:**
- Not clickable (informational only)

### Product Worklist Table

**Section Header:**
```
Product worklist
```

**Columns:**
1. **Product** (name + variant, flex)
2. **Ordered** (quantity, 100px, right-align)
3. **Pull from stock** (quantity, 120px, right-align)
4. **Reserved in Shopify** (quantity, 150px, right-align)
5. **Need to make** (quantity, 120px, right-align)
6. **Ship by** (earliest date, 120px)

**Row Example:**
```
| Cherry Serving Spoon          | 10 | 0 | — | +10 | 12/8/2026   |
| Standard                      |    |   |   |     |             |
| Walnut Cutting Board 12×18    |  5 | 0 | — |  +5 | 12/8/2026   |
| Standard                      |    |   |   |     |             |
```

**Product Column:**
- Name: 15px, `--pp-gray-900`, bold
- Variant: 13px, `--pp-gray-600`, below name
- Two-line display

**Numeric Columns:**
- Font: 14px, right-aligned, tabular numbers
- Zero values: `--pp-gray-400`
- Positive "need to make": Amber text (e.g., `+10`)
- Em dash (—): When not applicable

**Table Style:**
- Same as All Orders table
- Sorted by: Ship by date (earliest first), then product name

### Open Orders Table

**Section Header:**
```
Open orders                                              [Create batches]
```

**Elements:**
- Header: "Open orders" (h3, 1.125rem)
- Action button: "Create batches" (teal, top right)

**Columns:**
1. **Order** (order number, 120px)
2. **Channel** (icon, 100px)
3. **Units** (quantity, 80px, right-align)
4. **Status** (pill, 140px)
5. **Ship by** (date, 120px)

**Row Example:**
```
| #12345 | Willaphant | 16 units | [Ready]          | Ships 12/8/2026   |
| #19267 | Willaphant |  1 unit  | [In production]  | Ships 12/23/2026  |
| #42860 | Etsy       |  1 unit  | [Waiting]        | Ships 12/23/2026  |
| #57109 | Shopify    |  4 units | [Overdue]        | Ships 12/20/2026  |
| #57155 | Faire      |  8 units | [Draft]          | Ships —           |
| #56502 | Shopify    |  2 units | [Closed]         | Ships 12/15/2026  |
```

**Channel Column:**
- Icon only: 20px × 20px marketplace logo
- Tooltip on hover: Full channel name

**Status Pills:**
- Same as All Orders table
- Ready: Green
- In production: Teal
- Waiting: Gray
- Overdue: Red
- Draft: Light gray
- Closed: Gray

**Interaction:**
- Row click: Expand to show order details (optional enhancement)
- Create batches button: Opens batch creation modal

**Table Style:**
- Same styling as Product Worklist
- Compact rows (0.75rem padding)

## Shared Components

### Tab Navigation

```razor
<div class="tab-navigation">
    <a href="/orders" class="tab-link @(IsAllOrdersActive ? "active" : "")">All Orders</a>
    <a href="/orders?tab=processing" class="tab-link @(IsProcessingActive ? "active" : "")">Order Processing</a>
</div>
```

**Style:**
- Container: `display: flex`, `gap: 0.5rem`, `margin-bottom: 1.5rem`
- Link: `padding: 0.75rem 1.5rem`, `--pp-radius-full`, `--pp-gray-700` text
- Inactive: `background: transparent`, hover → `--pp-gray-100`
- Active: `background: --pp-teal-primary`, `color: white`, bold

### StatusPill Component

**Reuse existing component:**
```razor
<StatusPill Color="@GetStatusColor(order.Status)" Text="@order.Status" />
```

**Status → Color mapping:**
- Ready → `success` (green)
- In production → `info` (teal)
- Needs review → `warning` (amber)
- Overdue → `danger` (red)
- Waiting → `secondary` (gray)
- Draft → `light` (light gray)
- Closed → `secondary` (gray)

### Channel Icon Rendering

**Reuse existing GetChannelIcon method:**
```csharp
private static (string? IconPath, bool IsInline) GetChannelIcon(string channel)
{
    string lower = channel.ToLowerInvariant();
    if (lower.Contains("shopify")) return ("icons/shopify.svg", false);
    if (lower.Contains("etsy")) return ("icons/etsy.jpeg", false);
    if (lower.Contains("faire")) return ("icons/faire.png", false);
    if (lower.Contains("willaphant")) return ("icons/willaphant.png", false);
    if (lower.Contains("stock")) return ("icons/stock.svg", false);
    if (lower.Contains("event")) return ("icons/event.svg", false);
    return ("M5 10h14v11H5zM3 10l2-7h14l2 7M9 21V14h6v7", true);
}
```

## Data Flow

### All Orders View

**On page load:**
1. Fetch all open orders: `GET /api/orders`
2. Calculate metrics (open, attention, overdue, due today)
3. Render table with default sort (ship-by date, soonest first)

**On filter change:**
1. Apply client-side filter (marketplace, search text)
2. Recalculate visible metrics
3. Update table rows

**On metric card click:**
1. Apply corresponding filter
2. Update table and URL query param

### Order Processing View

**On page load:**
1. Fetch order plan: `GET /api/orders/plan` (existing endpoint)
2. Calculate production metrics
3. Render product worklist and open orders

**On order ID in URL:**
1. Same as above
2. Scroll to and highlight specific order
3. Optionally expand order details

**On Import/Paste:**
1. Open existing import panels (preserve current functionality)
2. After import: Refresh view data

## Technical Implementation

### New Files

```
src/PenguinPlank.Web/Pages/Orders/
├── OrdersPage.razor              (main container, tab routing)
├── OrdersPage.razor.css          (tab navigation, shared styles)
├── AllOrdersView.razor           (list view)
├── AllOrdersView.razor.css       (table, metrics, filters)
├── OrderProcessingView.razor     (production planning)
├── OrderProcessingView.razor.css (worklist, orders tables)
├── Components/
│   ├── OrdersTable.razor         (reusable table for All Orders)
│   ├── ProductWorklistTable.razor
│   └── OpenOrdersTable.razor
└── Models/
    ├── OrdersViewModel.cs
    └── OrderProcessingViewModel.cs
```

### Modified Files

```
src/PenguinPlank.Web/Layout/NavMenu.razor
- Remove: Order Planning link
- Add: Orders link (points to /orders)

src/PenguinPlank.Web/Pages/Costing/OrderPlanning.razor
- Redirect to /orders?tab=processing (preserve old URL)
- Or: Delete after migration
```

### API Endpoints

**Existing (reuse):**
- `GET /api/faire/orders` - Faire orders
- `GET /api/shopify/orders` - Shopify orders  
- `GET /api/willaphant/orders` - Willaphant orders
- `GET /api/costing/plan` - Production plan

**New (if needed):**
- `GET /api/orders` - Unified orders across all channels
  - Query params: `channel`, `status`, `search`, `sort`
  - Returns: List of orders with computed status

**Response shape:**
```csharp
public class UnifiedOrderResponse
{
    public Guid Id { get; set; }
    public string OrderNumber { get; set; }
    public OrderChannel Channel { get; set; }
    public string? RecipientName { get; set; }
    public DateOnly OrderedDate { get; set; }
    public DateOnly? ShipByDate { get; set; }
    public OrderStatus Status { get; set; }  // Ready, InProduction, NeedsReview, etc.
    public int ItemCount { get; set; }
    public ProductMatchStatus ProductStatus { get; set; }  // Matched, Accepted, Draft
    public bool IsOverdue { get; set; }
    public bool IsDueToday { get; set; }
}
```

### CSS Variables (from theme.css)

**Reuse existing:**
- `--pp-teal-primary: #0F766E`
- `--pp-teal-dark: #115E59`
- `--pp-gray-50 through --pp-gray-900`
- `--pp-radius-md`, `--pp-radius-lg`, `--pp-radius-full`
- `--pp-success`, `--pp-warning`, `--pp-danger`, `--pp-info`

**New (if needed):**
```css
--pp-warning-bg: #FEF3C7;
--pp-warning-border: #FCD34D;
--pp-warning-text: #92400E;
```

## Responsive Behavior

### Desktop (≥1024px)
- Tab navigation: Horizontal pills
- Metrics: 4 cards (All Orders), 3 cards (Order Processing)
- Tables: Full width, all columns visible
- Search/filters: Horizontal layout

### Tablet (768px - 1023px)
- Metrics: 2×2 grid (All Orders), 3 cards (Order Processing)
- Tables: Horizontal scroll
- Search/filters: Wrapped layout

### Mobile (<768px)
- Tab navigation: Full width buttons
- Metrics: Stacked (1 column)
- Tables: Horizontal scroll with sticky first column
- Search/filters: Stacked, full width
- Action buttons: Full width, stacked

## Accessibility

### Keyboard Navigation
- Tab through: Tabs, filters, table rows, action buttons
- Enter/Space: Activate tabs, buttons, metric cards
- Escape: Clear search, close dropdowns

### Screen Readers
- Tab navigation: `role="tablist"`, `aria-selected`
- Metric cards: `aria-label` with full context
- Table: Proper `<thead>`, `<th scope>`, sortable column announcements
- Status pills: `aria-label` for color-blind users
- Channel icons: `alt` text or `aria-label`

### Focus States
- All interactive elements: `2px solid --pp-teal-primary` outline
- Skip to main content link (before tabs)

## Migration Strategy

### Phase 1: Create new structure
1. Build OrdersPage.razor with tab routing
2. Build AllOrdersView.razor (new)
3. Copy OrderPlanning.razor content into OrderProcessingView.razor
4. Test both tabs independently

### Phase 2: Update navigation
1. Change NavMenu link from "Order Planning" to "Orders"
2. Add redirect from `/order-planning` to `/orders?tab=processing`
3. Update all internal links

### Phase 3: Refinement
1. Apply mockup styling to both views
2. Add status metrics calculation
3. Implement filtering and search
4. Test responsive layouts

### Phase 4: Cleanup
1. Remove old OrderPlanning.razor (or keep as redirect)
2. Update documentation
3. Remove unused components

## Testing Checklist

### Functionality
- [ ] Tab navigation works (URL updates, correct view renders)
- [ ] All Orders: Search filters orders correctly
- [ ] All Orders: Marketplace filter works
- [ ] All Orders: Sort changes order
- [ ] All Orders: Metric cards filter table
- [ ] All Orders: "Open in Order Processing" navigates correctly
- [ ] Order Processing: All existing features work (import, batches, etc.)
- [ ] Order Processing: Product worklist shows correct data
- [ ] Order Processing: Open orders table matches current
- [ ] Deep links work: `/orders/{orderId}` loads correct view

### Visual
- [ ] Tab navigation matches mockup
- [ ] Metric cards match mockup layout
- [ ] Tables match mockup structure and styling
- [ ] Status pills use correct colors
- [ ] Channel icons display correctly
- [ ] Alert banner appears when sync fails
- [ ] Responsive layouts work on mobile/tablet

### Accessibility
- [ ] All tabs keyboard accessible
- [ ] Screen reader announces tab changes
- [ ] Table headers properly labeled
- [ ] Focus states visible
- [ ] Color contrast meets WCAG AA

### Performance
- [ ] Initial page load < 2s
- [ ] Tab switching instant (client-side)
- [ ] Table filtering/sorting smooth
- [ ] No unnecessary API calls on tab switch

## Open Questions

1. **Single order detail**: Should clicking an order number in All Orders open a detail modal, or navigate to Order Processing?
   - Recommendation: Navigate to Order Processing tab with order highlighted
   
2. **Status calculation**: Where should order status be computed (backend vs frontend)?
   - Recommendation: Backend (more reliable, cacheable)

3. **Real-time updates**: Should orders refresh automatically when Shopify syncs?
   - Recommendation: Manual refresh for MVP, consider WebSocket updates later

4. **Filter persistence**: Should selected filters persist across tab switches?
   - Recommendation: No (each tab has independent state)

5. **Batch creation**: Should "Create batches" button be in All Orders too?
   - Recommendation: No (keep production actions in Order Processing tab)

## Success Metrics

- **Navigation clarity**: Users find orders in one place (not multiple menu items)
- **Context switching**: Easy transition between managing orders and planning production
- **Status visibility**: Users can quickly assess order health (overdue, needs attention)
- **Adoption**: Team uses All Orders view for daily order management
- **Performance**: No regression in existing Order Planning functionality
