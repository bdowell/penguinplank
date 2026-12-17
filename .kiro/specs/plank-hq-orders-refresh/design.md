# Design: Plank HQ Orders Page Refresh - Stage 2

## Overview

Stage 2 applies the refreshed Plank HQ visual design to the Order Planning page. This page shows all open orders across marketplaces (Shopify, Etsy, Faire, Willaphant) with filtering, sorting, and batch planning capabilities.

## Current State Analysis

The Order Planning page (`/order-planning`) currently displays:
- All open orders in a table format
- Order details: channel, order number, retailer, ship date, ordered units
- Batch planning capabilities with "Batches" button
- Status indicators and ship date highlighting
- Filter controls (channel, search)

## Design Goals

1. **Apply Stage 1 design system** - Use established colors, typography, spacing
2. **Improve visual hierarchy** - Clear page structure, better typography scales
3. **Enhance readability** - Better table design, clearer status indicators
4. **Maintain functionality** - Preserve all existing features and workflows
5. **Responsive layout** - Ensure mobile-friendly design

## Page Layout

### Header Section
```
+----------------------------------------------------------+
| Order Planning                           [Filter] [Search] |
+----------------------------------------------------------+
```

**Elements:**
- Page title: "Order Planning" (h1, `--pp-text-3xl`, `--pp-gray-900`)
- Subtitle: "X open orders" (`--pp-text-sm`, `--pp-gray-600`)
- Filter dropdown: Channel filter (All, Shopify, Etsy, Faire, Willaphant)
- Search input: Order number or retailer search

### Orders Table

**Container:**
- White panel (`.pp-panel`)
- Border radius: `--pp-radius-lg`
- Padding: `1.5rem`

**Columns:**
1. **Channel** - Icon + name (120px fixed)
2. **Order** - Order number + retailer (flex, min 200px)
3. **Ship Date** - Formatted date (120px)
4. **Units** - Ordered quantity (80px, right-aligned)
5. **Status** - Status pill (120px)
6. **Actions** - Batches button (100px)

**Row States:**
- Default: white background
- Hover: `--pp-gray-50` background
- Overdue: subtle left border in `--pp-red-600`

### Empty State
When no orders match filter:
```
+----------------------------------------------------------+
|                                                          |
|                    [Icon]                                |
|                                                          |
|                No orders found                           |
|          Try adjusting your filters                      |
|                                                          |
+----------------------------------------------------------+
```

## Component Specifications

### 1. Channel Display

**Visual:**
- Channel icon (20x20px) + channel name
- Icon uses marketplace logos (Shopify, Etsy, Faire, Willaphant)
- Name in `--pp-gray-900`, `--pp-text-sm`

**Layout:**
```css
.order-channel {
    display: flex;
    align-items: center;
    gap: 0.5rem;
}

.order-channel-icon {
    width: 20px;
    height: 20px;
    flex-shrink: 0;
}
```

### 2. Order Identifier

**Display Format:**
- **With retailer**: `Retailer Name · Order #12345`
- **Without retailer**: `Order #12345`

**Styling:**
- Order number: `--pp-gray-900`, font-weight: 600
- Retailer: `--pp-gray-600`, font-weight: 500
- Separator: ` · ` (middle dot with spaces)

**Link:**
- Clickable to open order detail
- Underline on hover
- Color: inherit (not blue)

### 3. Ship Date Display

**Format:**
- `Mon, Dec 16` (abbreviated day, month, day number)
- Color based on status:
  - Overdue (< today): `--pp-red-700`, font-weight: 600
  - Due soon (= 3 days): `--pp-amber-700`, font-weight: 600
  - Normal: `--pp-gray-900`, font-weight: 500

**Additional Indicator:**
- Overdue orders: small red dot before date

### 4. Units Display

**Format:**
- Number only (e.g., `42`)
- Right-aligned in column
- `--pp-gray-900`, `--pp-text-sm`, font-weight: 600

### 5. Status Pills

Reuse the StatusPill component from Stage 1:
- **Open**: Green (`--pp-green-100` bg, `--pp-green-700` text)
- **In Progress**: Teal (`--pp-teal-light` bg, `--pp-teal-primary` text)  
- **Needs Batches**: Amber (`--pp-amber-100` bg, `--pp-amber-700` text)

### 6. Batches Button

**Visual:**
- Secondary button style (outlined)
- Border: `--pp-teal-primary`
- Text: `--pp-teal-primary`
- Background: white
- Hover: `--pp-teal-pale` background

**States:**
- Default: "Batches"
- With count: "Batches (3)"
- Loading: "Loading..."

**Action:**
- Opens batch planning modal/panel
- Maintains existing functionality

### 7. Filter Controls

**Channel Filter Dropdown:**
```css
.filter-dropdown {
    padding: 0.5rem 1rem;
    border: 1px solid var(--pp-gray-300);
    border-radius: var(--pp-radius-md);
    background: var(--pp-white);
    font-size: var(--pp-text-sm);
    color: var(--pp-gray-900);
}

.filter-dropdown:hover {
    border-color: var(--pp-gray-400);
}

.filter-dropdown:focus {
    outline: 2px solid var(--pp-teal-primary);
    outline-offset: 2px;
    border-color: var(--pp-teal-primary);
}
```

**Search Input:**
```css
.search-input {
    padding: 0.5rem 1rem 0.5rem 2.5rem;  /* Extra left padding for icon */
    border: 1px solid var(--pp-gray-300);
    border-radius: var(--pp-radius-md);
    background: var(--pp-white);
    font-size: var(--pp-text-sm);
    min-width: 240px;
}

.search-input::placeholder {
    color: var(--pp-gray-500);
}

.search-input:focus {
    outline: 2px solid var(--pp-teal-primary);
    outline-offset: 2px;
    border-color: var(--pp-teal-primary);
}
```

**Search Icon:**
- Position: Absolute, left side of input
- Color: `--pp-gray-400`
- Size: 16x16px

## Table Styling

### Header Row
```css
.orders-table thead {
    background: var(--pp-gray-50);
    border-bottom: 1px solid var(--pp-gray-200);
}

.orders-table th {
    padding: 0.75rem 1rem;
    text-align: left;
    font-size: var(--pp-text-sm);
    font-weight: 600;
    color: var(--pp-gray-600);
    text-transform: none;
}

.orders-table th.align-right {
    text-align: right;
}
```

### Body Rows
```css
.orders-table td {
    padding: 1rem;
    font-size: var(--pp-text-sm);
    color: var(--pp-gray-900);
    border-bottom: 1px solid var(--pp-gray-100);
    vertical-align: middle;
}

.orders-table tbody tr {
    transition: background-color 0.15s ease;
}

.orders-table tbody tr:hover {
    background: var(--pp-gray-50);
}

.orders-table tbody tr.order-overdue {
    border-left: 3px solid var(--pp-red-600);
}
```

## Responsive Behavior

### Desktop (=1024px)
- Full table with all columns visible
- Fixed column widths for consistent alignment

### Tablet (640px - 1023px)
- Table scrolls horizontally if needed
- Minimum table width enforced

### Mobile (<640px)
- Card-based layout instead of table
- Each order becomes a card
- Stacked information with clear labels

## Accessibility Requirements

### Keyboard Navigation
- Tab through filter, search, and each order row
- Enter/Space activates buttons and links
- Escape closes filter dropdown

### Screen Readers
- Table has proper `<thead>` and `<th>` structure
- Order links have descriptive text
- Status pills announce status text, not just color
- Filter dropdown properly labeled
- Search input has associated label

### Focus Management
- Visible focus indicators on all interactive elements
- Focus ring: 2px `--pp-teal-primary`, 2px offset
- Filter dropdown shows focus on open/closed state

### ARIA Labels
- Filter dropdown: `aria-label="Filter by channel"`
- Search input: `aria-label="Search orders"`
- Batches button: `aria-label="Manage batches for order {number}"`

## Implementation Notes

### Reuse Existing Logic
- Keep current OrderPlanning component structure
- Maintain existing API calls and data models
- Preserve batch planning functionality
- Keep filtering and search logic

### Apply Visual Updates Only
- Replace CSS with new design system classes
- Update HTML structure for better semantics
- Add channel icons (reuse from Dashboard)
- Upgrade status pills to use StatusPill component

### No Breaking Changes
- All routes stay the same (`/order-planning`, `/order-planning/faire/{id}`)
- API contracts unchanged
- Business logic preserved
- Existing tests should pass

## Testing Checklist

### Visual Testing
- [ ] Page uses white panel background
- [ ] Table headers have gray background
- [ ] Rows have hover state
- [ ] Overdue orders show red left border
- [ ] Channel icons display correctly
- [ ] Status pills use correct colors
- [ ] Batches button uses outline style

### Functional Testing
- [ ] Channel filter works
- [ ] Search filters orders
- [ ] Order links navigate correctly
- [ ] Batches button opens planning modal
- [ ] Overdue highlighting works
- [ ] All existing features preserved

### Responsive Testing
- [ ] Desktop layout (1920px, 1440px, 1024px)
- [ ] Tablet horizontal scroll works
- [ ] Mobile card layout displays correctly

### Accessibility Testing
- [ ] Tab navigation works
- [ ] Screen reader announces table structure
- [ ] Focus indicators visible
- [ ] All buttons have accessible names
- [ ] ARIA labels present

## Success Criteria

Stage 2 is complete when:
1. Order Planning page matches Stage 1 visual design
2. All existing functionality preserved
3. Build checks pass
4. Accessibility requirements met
5. Screenshots captured for PR review
6. No regressions in order management workflow