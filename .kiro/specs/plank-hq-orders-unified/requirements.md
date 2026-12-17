# Requirements: Plank HQ Unified Orders Experience

## Business Context

The Owner currently manages orders across multiple marketplaces (Shopify, Etsy, Faire, Willaphant) using separate interfaces:
- Order Planning page for production planning
- Individual marketplace views for order details
- Dashboard for high-level metrics

This fragmentation makes it difficult to get a quick overview of order status, find specific orders, or transition between management and planning tasks.

## Business Goals

1. **Consolidate order management** into a single, unified interface
2. **Improve order visibility** with status metrics and filtering
3. **Reduce navigation complexity** by combining related functions
4. **Maintain production planning** capabilities without disruption
5. **Support multi-channel operations** with consistent experience across marketplaces

## User Needs

### As the Business Owner, I need to:

1. **See all open orders at a glance** across all marketplaces
   - Quickly identify orders needing attention
   - Spot overdue orders immediately
   - Know what's due today

2. **Search and filter orders efficiently**
   - Find orders by recipient name
   - Find orders by order number
   - Filter by marketplace channel
   - Sort by ship date or status

3. **Understand order status visually**
   - See which orders are ready to ship
   - Identify orders in production
   - Flag orders needing review or action

4. **Transition easily between management and planning**
   - Switch from order list to production planning
   - Open specific orders in planning view
   - Maintain context when switching views

5. **Access all existing planning functionality**
   - Import packing slips
   - Paste Willaphant emails
   - Create production batches
   - View product worklists
   - See lumber requirements

## Scope

### In Scope

**New Functionality:**
- Unified Orders page with tab navigation
- All Orders list view with search and filtering
- Status metrics (open, attention, overdue, due today)
- Marketplace filter dropdown
- Sort by ship date or status
- "Open in Order Processing" action per order
- Alert banner for sync issues

**Redesigned Functionality:**
- Order Processing view (renamed from Order Planning)
- Production metrics display
- Product worklist table
- Open orders table (compact)
- Tab-based navigation between views

**Maintained Functionality:**
- All current Order Planning features
- Import packing slip
- Paste Willaphant email
- Shopify sync and refresh
- Batch creation
- Order matching and mapping
- Retailer name editing
- Shopify order linking

### Out of Scope

- Order creation or editing (done in marketplaces)
- Payment processing
- Shipping label generation
- Customer communication
- Order fulfillment tracking (beyond status)
- Historical order archive
- Bulk order operations
- Export to CSV/PDF
- WebSocket real-time updates

## Functional Requirements

### FR-1: Unified Orders Navigation

**Description:** Replace separate Order Planning navigation with unified Orders entry point

**Acceptance Criteria:**
1. Navigation menu shows single "Orders" item
2. "Order Planning" link is removed or redirects
3. Clicking "Orders" navigates to `/orders` (All Orders view)
4. Browser back/forward buttons work correctly
5. Active nav item highlights when on /orders

### FR-2: Tab Navigation

**Description:** Toggle between All Orders and Order Processing views

**Acceptance Criteria:**
1. Tab navigation displays: "All Orders" | "Order Processing"
2. Active tab is visually highlighted
3. Clicking tab updates URL (`/orders` or `/orders?tab=processing`)
4. Active tab persists on page refresh
5. Tabs are keyboard accessible (Tab key, Enter to activate)
6. Screen reader announces tab changes

### FR-3: All Orders View - Status Metrics

**Description:** Display four metric cards showing order health

**Acceptance Criteria:**
1. "Open orders" card shows total count of unfulfilled orders
2. "Need attention" card shows orders requiring action (unmatched, needs review)
3. "Overdue" card shows orders past ship-by date
4. "Due today" card shows orders shipping today
5. Metrics update when filters are applied
6. Clicking metric card filters table to show relevant orders
7. Cards are responsive (4 columns → 2 → 1 as screen narrows)

### FR-4: All Orders View - Search and Filters

**Description:** Search and filter orders by multiple criteria

**Acceptance Criteria:**
1. Search input filters by: recipient name, order number, product name, SKU
2. Search is case-insensitive
3. Search updates results as user types (debounced 300ms)
4. Marketplace filter shows: All, Shopify, Etsy, Faire, Willaphant
5. Only available channels appear in filter
6. Sort dropdown shows: Ship-by date (soonest), Ship-by date (latest), Ordered date, Status
7. Filters combine (search + marketplace + sort)
8. Clear button appears when search has text
9. Filter state persists within session (not across page reload)

### FR-5: All Orders View - Orders Table

**Description:** Display all orders with key information and actions

**Acceptance Criteria:**
1. Table shows columns: Marketplace, Order, Recipient, Ordered, Ship by, Status, Items, Products, Action
2. Marketplace column displays channel icon + name
3. Order column displays order number (clickable)
4. Recipient column displays customer/retailer name
5. Ordered column displays order date (formatted)
6. Ship by column displays ship date (formatted)
7. Status column displays colored pill (Ready, In production, Needs review, Overdue, etc.)
8. Items column displays item count (right-aligned)
9. Products column displays match status (Matched, Accepted, Draft)
10. Action column displays "Open in Order Processing" button
11. Rows are sorted by current sort selection
12. Rows highlight on hover
13. Table is horizontally scrollable on mobile
14. All columns remain visible (no hiding on mobile)

### FR-6: All Orders View - Sync Status Alert

**Description:** Display alert when Shopify sync fails or data is stale

**Acceptance Criteria:**
1. Alert banner appears when last sync failed
2. Alert shows failure timestamp and reason
3. "Stale" badge appears when data is older than threshold
4. Alert is dismissible per session
5. Alert styling matches warning color scheme
6. Alert is not shown when sync is healthy

### FR-7: Order Processing View - Production Metrics

**Description:** Display three metric cards for production planning

**Acceptance Criteria:**
1. "Ready to pull" card shows units available from finished stock
2. "Need to make" card shows units requiring production, with detail "of X units ordered"
3. "Estimated lumber purchase" card shows calculated lumber needs or "Unknown" state
4. Metrics reflect current production plan (all open orders)
5. Metrics update when orders are imported or status changes
6. Cards are responsive (3 columns → 1 on mobile)
7. Cards are informational only (not clickable)

### FR-8: Order Processing View - Product Worklist

**Description:** Display aggregated product requirements across all orders

**Acceptance Criteria:**
1. Table shows columns: Product, Ordered, Pull from stock, Reserved in Shopify, Need to make, Ship by
2. Product column shows name and variant (two lines)
3. Numeric columns are right-aligned, tabular numbers
4. "Need to make" shows positive numbers in amber color (e.g., +10)
5. Zero values displayed in gray
6. Em dash (—) shown when value is not applicable
7. Ship by column shows earliest ship date for that product
8. Rows sorted by ship date (earliest first), then product name
9. Table preserves all current calculations from Order Planning

### FR-9: Order Processing View - Open Orders Table

**Description:** Display compact list of open orders with status

**Acceptance Criteria:**
1. Table shows columns: Order, Channel, Units, Status, Ship by
2. Order column displays order number
3. Channel column displays icon only (with tooltip)
4. Units column displays quantity with "unit/units" text
5. Status column displays colored pill
6. Ship by column displays formatted date with "Ships" prefix
7. Table is sorted by ship date (earliest first)
8. Rows are compact (less padding than All Orders)
9. "Create batches" button appears above table (top right)

### FR-10: Order Processing - Preserve Existing Features

**Description:** All current Order Planning functionality remains accessible

**Acceptance Criteria:**
1. "Import packing slip" button opens import panel
2. "Paste Willaphant email" opens paste panel
3. Shopify sync and refresh work as before
4. Batch creation modal opens from "Create batches" button
5. Product matching and mapping work as before
6. Retailer name editing works as before
7. Shopify order linking works as before
8. Lumber shopping list accessible
9. Manual items management works
10. All filters and toggles work as before
11. Printing functionality preserved

### FR-11: Cross-View Navigation

**Description:** Navigate between views with context

**Acceptance Criteria:**
1. Clicking "Open in Order Processing" in All Orders:
   - Navigates to `/orders?tab=processing`
   - Updates active tab
   - Optionally scrolls to/highlights that order
2. Clicking order number in All Orders:
   - Same behavior as "Open in Order Processing" button
3. Browser back button returns to previous view/tab
4. Deep links work: `/orders/{orderId}` loads Order Processing with order highlighted
5. Switching tabs does not lose unsaved data (warn user if applicable)

### FR-12: Responsive Design

**Description:** All views work on desktop, tablet, and mobile

**Acceptance Criteria:**
1. Desktop (≥1024px): Full layout as designed
2. Tablet (768-1023px): Metrics wrap to 2×2, tables scroll horizontally
3. Mobile (<768px): Metrics stack, tables scroll, filters stack, actions stack
4. Tab navigation remains usable on all screen sizes
5. Touch targets meet minimum 44×44px size
6. Horizontal scroll indicators appear where needed
7. No content is inaccessible on small screens

## Non-Functional Requirements

### NFR-1: Performance

**Acceptance Criteria:**
1. Initial page load completes in < 2 seconds
2. Tab switching is instant (< 100ms, client-side only)
3. Search filtering completes in < 200ms
4. Table sorting completes in < 100ms
5. No unnecessary API calls on tab switch
6. Orders data cached for 30 seconds

### NFR-2: Accessibility

**Acceptance Criteria:**
1. All interactive elements keyboard accessible
2. Tab navigation uses proper ARIA roles
3. Status pills have text labels for screen readers
4. Tables use semantic HTML (<thead>, <th scope>)
5. Focus states visible (2px teal outline)
6. Color contrast meets WCAG AA standard
7. Skip to content link present
8. Screen reader announces tab changes and filter updates

### NFR-3: Browser Compatibility

**Acceptance Criteria:**
1. Works in latest Chrome, Firefox, Safari, Edge
2. No critical errors in browser console
3. Responsive design tested on iOS Safari and Chrome Android
4. Touch interactions work on mobile devices

### NFR-4: Data Accuracy

**Acceptance Criteria:**
1. Order counts match across All Orders and Order Processing views
2. Status calculations are consistent
3. Production metrics match existing Order Planning calculations
4. No data loss when switching tabs
5. Import/sync operations refresh both views

## User Acceptance Criteria

### UAC-1: Finding Orders is Faster

**Scenario:** Owner needs to find a specific order by customer name

**Steps:**
1. Navigate to Orders page
2. Type customer name in search box
3. See filtered results instantly
4. Click order to view details

**Success:** Owner finds order in < 10 seconds (vs. current ~30 seconds hunting through separate pages)

### UAC-2: Order Status is Clear at a Glance

**Scenario:** Owner arrives in morning to assess daily workload

**Steps:**
1. Navigate to Orders page (All Orders view)
2. See metric cards immediately
3. Identify overdue orders (red pill in table)
4. Click "Due today" metric to see today's work

**Success:** Owner understands daily workload in < 5 seconds

### UAC-3: Switching Between Management and Planning is Seamless

**Scenario:** Owner reviewing orders, needs to plan production for one order

**Steps:**
1. In All Orders view, find order
2. Click "Open in Order Processing"
3. See production plan for that order
4. Create batches or adjust plan
5. Click "All Orders" tab to return

**Success:** Owner switches context without losing place, no extra navigation clicks

### UAC-4: All Existing Planning Features Work

**Scenario:** Owner needs to import Faire packing slip and create batches

**Steps:**
1. Navigate to Orders → Order Processing tab
2. Click "Import packing slip"
3. Upload PDF
4. See order appear in worklist
5. Click "Create batches"
6. Complete batch creation

**Success:** Workflow identical to current Order Planning, no functionality lost

## Success Criteria

The unified Orders experience is successful when:

1. **Navigation is simplified**: One "Orders" menu item instead of multiple entry points
2. **Status visibility improves**: Owner can assess order health in < 5 seconds
3. **Search is faster**: Finding specific orders takes < 10 seconds
4. **Context switching is easy**: Moving between views requires 1 click
5. **No functionality lost**: All Order Planning features remain accessible
6. **Adoption is high**: Owner uses All Orders view daily for order management
7. **No complaints**: No regression bugs or usability issues reported
8. **Performance is maintained**: Page load times do not increase

## Assumptions

1. Order data structure remains unchanged (existing API contracts)
2. Status calculation logic can be moved to backend if needed
3. Browser local storage available for filter state persistence
4. Users have screens ≥320px wide (minimum mobile support)
5. All marketplace APIs continue to work as currently implemented

## Dependencies

1. Existing Order Planning functionality must remain stable during migration
2. StatusPill component (from Stage 1) must be available
3. Channel icons (from Stage 1/2) must be available
4. Theme CSS variables (from Stage 1) must be defined
5. Existing API endpoints for orders, planning, sync must work

## Risks and Mitigations

| Risk | Impact | Mitigation |
|------|--------|------------|
| Breaking existing Order Planning workflows | High | Incremental migration, preserve OrderPlanning.razor as redirect initially |
| Performance degradation with large order counts | Medium | Pagination or virtual scrolling if >100 orders |
| Confusion during transition period | Medium | Clear communication, training, gradual rollout |
| Mobile usability issues with complex tables | Medium | Extensive mobile testing, horizontal scroll with sticky columns |
| Backend changes required for unified API | Medium | Start with client-side data aggregation, refactor backend later if needed |

## Future Enhancements (Out of Scope for MVP)

1. Order detail modal (instead of full tab switch)
2. Bulk order operations (mark multiple as shipped)
3. Export orders to CSV/PDF
4. Real-time updates via WebSocket
5. Order history/archive view
6. Advanced filtering (date ranges, custom fields)
7. Saved filter presets
8. Order notifications/alerts
9. Mobile app version
10. Order analytics and reporting
