# Tasks: Plank HQ Unified Orders Experience

## Overview

Implement a unified Orders page with two tabs: All Orders (new list/management view) and Order Processing (redesigned production planning view). This consolidates order management into a single navigation item while preserving all existing Order Planning functionality.

## Prerequisites

- [x] Stage 1 design system complete (theme.css, StatusPill, MetricCard)
- [x] Stage 2 design system applied to Order Planning
- [x] Channel icons available (shopify.svg, etsy.jpeg, faire.png, willaphant.png, stock.svg, event.svg)

## Task List

### Phase 1: Foundation and Structure

#### 1.1 Create Orders page structure
- [ ] Create `src/PenguinPlank.Web/Pages/Orders/OrdersPage.razor`
- [ ] Create `src/PenguinPlank.Web/Pages/Orders/OrdersPage.razor.css`
- [ ] Add route: `@page "/orders"`
- [ ] Add tab query parameter handling: `?tab=processing`
- [ ] Create tab navigation component (All Orders | Order Processing)
- [ ] Add tab CSS: pill-style toggle, active state, hover states
- [ ] Implement tab switching logic
- [ ] Test: Navigate to `/orders`, `/orders?tab=processing`, back/forward buttons work

#### 1.2 Update navigation menu
- [ ] Modify `src/PenguinPlank.Web/Layout/NavMenu.razor`
- [ ] Remove "Order Planning" link
- [ ] Add "Orders" link pointing to `/orders`
- [ ] Update active state detection for `/orders` route
- [ ] Test: "Orders" highlights when on /orders or /orders?tab=processing

#### 1.3 Set up redirect from old Order Planning URL
- [ ] Update `src/PenguinPlank.Web/Pages/Costing/OrderPlanning.razor` route
- [ ] Add redirect logic: `/order-planning` → `/orders?tab=processing`
- [ ] Test: Old bookmarks and links redirect correctly

### Phase 2: All Orders View (New)

#### 2.1 Create All Orders view component
- [ ] Create `src/PenguinPlank.Web/Pages/Orders/AllOrdersView.razor`
- [ ] Create `src/PenguinPlank.Web/Pages/Orders/AllOrdersView.razor.css`
- [ ] Add page header: "All Orders" title
- [ ] Add action buttons container: "Refresh Shopify", "Sync Faire", "Sync Willaphant"
- [ ] Render component when tab is "All Orders" (default)
- [ ] Test: Component renders with header and buttons

#### 2.2 Implement status metrics cards
- [ ] Create `CalculateMetrics()` method: open, attention, overdue, due today
- [ ] Render 4 MetricCard components in grid
- [ ] Add icons: 📦 (box), ⚠ (alert triangle), 📅 (calendar), 📅 (calendar)
- [ ] Style metric grid: 4 columns → 2 → 1 responsive
- [ ] Add click handlers to filter table
- [ ] Test: Metrics show correct counts, clicking filters table

#### 2.3 Add sync status alert banner
- [ ] Create alert banner component
- [ ] Add logic to detect sync failures (from Shopify sync status)
- [ ] Display failure message, timestamp, "Stale" badge
- [ ] Style with warning colors (`--pp-warning-bg`, `--pp-warning-border`)
- [ ] Add session-based dismissal
- [ ] Test: Banner shows when sync fails, hides when healthy

#### 2.4 Create search and filter controls
- [ ] Add search input: placeholder "Recipient, order number, product or SKU"
- [ ] Add search icon (left), clear button (right, when text present)
- [ ] Add marketplace filter dropdown: All, Shopify, Etsy, Faire, Willaphant
- [ ] Add sort dropdown: Ship-by date (soonest/latest), Ordered date, Status
- [ ] Style controls: flex layout, wraps on mobile
- [ ] Implement debounced search (300ms)
- [ ] Test: Search filters as typed, dropdowns update results

#### 2.5 Build orders table component
- [ ] Create `src/PenguinPlank.Web/Pages/Orders/Components/OrdersTable.razor`
- [ ] Add columns: Marketplace, Order, Recipient, Ordered, Ship by, Status, Items, Products, Action
- [ ] Render table headers with proper semantic HTML
- [ ] Style table: white panel, gray borders, hover states
- [ ] Add horizontal scroll for mobile
- [ ] Test: Table structure is accessible, scrolls on mobile

#### 2.6 Implement orders table data rendering
- [ ] Fetch orders data: combine Faire, Shopify, Etsy, Willaphant orders
- [ ] Map to unified `UnifiedOrderResponse` model
- [ ] Render Marketplace column: channel icon + name
- [ ] Render Order column: order number (clickable link)
- [ ] Render Recipient column: customer/retailer name
- [ ] Render Ordered column: formatted date
- [ ] Render Ship by column: formatted date
- [ ] Render Status column: StatusPill component with correct color
- [ ] Render Items column: count, right-aligned
- [ ] Render Products column: match status pill
- [ ] Render Action column: "Open in Order Processing" button
- [ ] Test: All columns display correct data

#### 2.7 Implement table filtering and sorting
- [ ] Apply search filter to table rows
- [ ] Apply marketplace filter to table rows
- [ ] Apply sort to table rows
- [ ] Update metrics when filters change
- [ ] Preserve filter state within session (not across reload)
- [ ] Test: Filters combine correctly, sort orders change, metrics update

#### 2.8 Implement "Open in Order Processing" action
- [ ] Add click handler to button
- [ ] Navigate to `/orders?tab=processing&order={orderId}`
- [ ] Test: Clicking button switches to Order Processing tab

### Phase 3: Order Processing View (Redesigned)

#### 3.1 Create Order Processing view component
- [ ] Create `src/PenguinPlank.Web/Pages/Orders/OrderProcessingView.razor`
- [ ] Copy content from existing `OrderPlanning.razor`
- [ ] Update imports and namespaces
- [ ] Render component when tab is "processing"
- [ ] Test: Order Processing tab shows existing planning functionality

#### 3.2 Apply redesigned layout and styling
- [ ] Create `src/PenguinPlank.Web/Pages/Orders/OrderProcessingView.razor.css`
- [ ] Update page header structure
- [ ] Move action buttons ("Import packing slip", "Paste Willaphant") to header
- [ ] Apply mockup styling to all sections
- [ ] Test: Layout matches mockup, all existing features still work

#### 3.3 Update production metrics display
- [ ] Keep existing metric calculations (Ready to pull, Need to make, Lumber)
- [ ] Update MetricCard rendering to match mockup
- [ ] Add detail text to metrics
- [ ] Style metrics grid: 3 columns → 1 on mobile
- [ ] Remove click handlers (metrics are informational only)
- [ ] Test: Metrics show correct values, detail text appears

#### 3.4 Redesign Product Worklist table
- [ ] Create `src/PenguinPlank.Web/Pages/Orders/Components/ProductWorklistTable.razor`
- [ ] Update table structure to match mockup
- [ ] Add "Product worklist" section header
- [ ] Columns: Product, Ordered, Pull from stock, Reserved in Shopify, Need to make, Ship by
- [ ] Style product column: name + variant, two lines
- [ ] Style numeric columns: right-aligned, tabular numbers
- [ ] Style "Need to make" values: amber color for positive
- [ ] Add em dash (—) for not applicable values
- [ ] Test: Table displays correctly, calculations match existing logic

#### 3.5 Redesign Open Orders table
- [ ] Create `src/PenguinPlank.Web/Pages/Orders/Components/OpenOrdersTable.razor`
- [ ] Add "Open orders" section header with "Create batches" button
- [ ] Columns: Order, Channel, Units, Status, Ship by
- [ ] Render Channel column: icon only with tooltip
- [ ] Render Units column: quantity with "unit/units" text
- [ ] Render Status column: StatusPill component
- [ ] Render Ship by column: "Ships {date}" format
- [ ] Style rows: compact padding
- [ ] Test: Table is compact, all data displays correctly

#### 3.6 Preserve all existing Order Planning features
- [ ] Verify "Import packing slip" panel works
- [ ] Verify "Paste Willaphant email" panel works
- [ ] Verify Shopify sync and refresh work
- [ ] Verify batch creation modal works
- [ ] Verify product matching/mapping works
- [ ] Verify retailer name editing works
- [ ] Verify Shopify order linking works
- [ ] Verify lumber shopping list works
- [ ] Verify manual items management works
- [ ] Verify all filters and toggles work
- [ ] Verify printing functionality works
- [ ] Test: Every existing feature is accessible and functional

#### 3.7 Implement order highlighting from URL parameter
- [ ] Parse `order={orderId}` from query string
- [ ] Scroll to order in Open Orders table
- [ ] Add highlight/focus styling to order row
- [ ] Test: Deep link `/orders?tab=processing&order=12345` highlights order

### Phase 4: Cross-View Integration

#### 4.1 Implement cross-view navigation
- [ ] Update order number links in All Orders to navigate with context
- [ ] Ensure browser back/forward buttons work correctly
- [ ] Update active tab when navigating
- [ ] Test: Navigation between views preserves context

#### 4.2 Add data refresh on tab switch
- [ ] Reload orders data when switching to All Orders (if stale)
- [ ] Reload plan data when switching to Order Processing (if stale)
- [ ] Add loading indicators during refresh
- [ ] Cache data for 30 seconds to avoid unnecessary API calls
- [ ] Test: Tab switching is fast, data is fresh

#### 4.3 Handle unsaved changes warning
- [ ] Detect unsaved changes in Order Processing view (if applicable)
- [ ] Warn user before switching tabs with unsaved data
- [ ] Provide "Save and switch" option
- [ ] Test: User is not surprised by data loss

### Phase 5: Responsive and Accessibility

#### 5.1 Implement responsive layouts
- [ ] Test desktop (≥1024px): Full layout
- [ ] Test tablet (768-1023px): Metrics wrap, tables scroll
- [ ] Test mobile (<768px): Metrics stack, filters stack, actions stack
- [ ] Add horizontal scroll indicators
- [ ] Ensure touch targets meet 44×44px minimum
- [ ] Test: All views work on iPhone, iPad, Android

#### 5.2 Implement keyboard navigation
- [ ] Tab through: Tab links, filters, table rows, action buttons
- [ ] Enter/Space: Activate tabs, buttons, metric cards
- [ ] Escape: Clear search, close dropdowns
- [ ] Add focus trap in modals (if applicable)
- [ ] Test: All functionality keyboard accessible

#### 5.3 Add ARIA attributes and screen reader support
- [ ] Add `role="tablist"`, `role="tab"`, `aria-selected` to tab navigation
- [ ] Add `aria-label` to metric cards with full context
- [ ] Add `aria-label` to status pills for color-blind users
- [ ] Add `alt` text or `aria-label` to channel icons
- [ ] Add `aria-live` region for filter result updates
- [ ] Add skip to content link
- [ ] Test: Screen reader announces tab changes, filter updates, table structure

#### 5.4 Ensure focus states and color contrast
- [ ] Add visible focus states (2px teal outline) to all interactive elements
- [ ] Verify color contrast meets WCAG AA for all text
- [ ] Test status pill colors against backgrounds
- [ ] Test button colors against backgrounds
- [ ] Test: Focus states visible, colors pass contrast checker

### Phase 6: Testing and Polish

#### 6.1 Unit test key components
- [ ] Test tab navigation logic
- [ ] Test metric calculations
- [ ] Test filter/sort logic
- [ ] Test order status mapping
- [ ] Test: All unit tests pass

#### 6.2 Integration testing
- [ ] Test full workflow: All Orders → Open in Processing → Create batches
- [ ] Test full workflow: Order Processing → Import slip → View in All Orders
- [ ] Test Shopify sync updates both views
- [ ] Test navigation menu highlights correctly
- [ ] Test deep links work from external sources
- [ ] Test: All workflows complete without errors

#### 6.3 Performance testing
- [ ] Measure initial page load time (target: < 2s)
- [ ] Measure tab switching time (target: < 100ms)
- [ ] Measure search filtering time (target: < 200ms)
- [ ] Measure table sorting time (target: < 100ms)
- [ ] Identify and optimize slow operations
- [ ] Test: Performance targets met

#### 6.4 Cross-browser testing
- [ ] Test Chrome (latest)
- [ ] Test Firefox (latest)
- [ ] Test Safari (latest)
- [ ] Test Edge (latest)
- [ ] Test iOS Safari
- [ ] Test Chrome Android
- [ ] Test: No critical errors, layouts work correctly

#### 6.5 Visual polish and final adjustments
- [ ] Review spacing, alignment, typography
- [ ] Verify icons render correctly
- [ ] Verify status pill colors match mockup
- [ ] Verify responsive breakpoints are smooth
- [ ] Add loading states where needed
- [ ] Add empty states where needed
- [ ] Test: UI matches mockup, polish is complete

### Phase 7: Migration and Deployment

#### 7.1 Update documentation
- [ ] Update user guide with new Orders page
- [ ] Document All Orders view features
- [ ] Document Order Processing changes
- [ ] Add screenshots of new interface
- [ ] Test: Documentation is clear and accurate

#### 7.2 Clean up old Order Planning page
- [ ] Decide: Keep as redirect or delete?
- [ ] If redirect: Add permanent redirect notice
- [ ] If delete: Remove OrderPlanning.razor and related files
- [ ] Update any internal links pointing to old URL
- [ ] Test: Old URLs redirect correctly, no broken links

#### 7.3 Staged rollout (optional)
- [ ] Deploy to staging environment
- [ ] Owner testing and feedback
- [ ] Address any issues found
- [ ] Deploy to production
- [ ] Monitor for errors or complaints
- [ ] Test: Production deployment successful, no regressions

#### 7.4 Post-launch monitoring
- [ ] Monitor page load times
- [ ] Monitor error logs for new issues
- [ ] Check analytics for adoption (All Orders usage)
- [ ] Gather user feedback
- [ ] Address any bugs or usability issues
- [ ] Test: System is stable, users are satisfied

## Definition of Done

A task is complete when:

- [ ] Code is written and follows coding standards
- [ ] Component renders correctly on desktop, tablet, mobile
- [ ] Functionality is tested manually
- [ ] Unit tests written (where applicable)
- [ ] Accessibility checked (keyboard nav, screen reader, focus states)
- [ ] No console errors or warnings
- [ ] Code is committed with clear message
- [ ] PR is reviewed and approved (if required)

## Success Criteria

The unified Orders experience is successful when:

- [ ] Navigation menu shows single "Orders" item
- [ ] All Orders view loads in < 2 seconds
- [ ] Tab switching is instant (< 100ms)
- [ ] All existing Order Planning features work without regression
- [ ] Search and filtering are smooth and accurate
- [ ] Mobile layout is usable on 375px viewport
- [ ] Keyboard navigation works for all features
- [ ] Screen reader announces all interactions
- [ ] No critical bugs or usability issues
- [ ] Owner adopts All Orders view for daily order management

## Notes

- Preserve all existing Order Planning functionality during migration
- Use existing API endpoints; avoid backend changes unless necessary
- Reuse Stage 1/2 components (StatusPill, MetricCard, channel icons)
- Test thoroughly on mobile (critical for field use)
- Monitor performance; optimize if page becomes slow with many orders
- Consider pagination if order count exceeds 100
