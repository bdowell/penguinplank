# Design: Plank HQ Dashboard Refresh - Stage 1

## Overview

This design implements Stage 1 of the Plank HQ visual refresh: the shared shell (MainLayout, NavMenu) and the Dashboard page. The design creates a modern, cohesive visual system using the colors, typography, and component patterns shown in the mockups.

## Design System

### Color Palette
```css
--pp-teal-primary: #0F766E;      /* Primary actions, active tabs */
--pp-teal-hover: #0D6761;        /* Hover state for primary */
--pp-teal-pale: #E6F5F2;         /* Selected nav, light backgrounds */
--pp-teal-light: #CCFBF1;        /* Status pills (In production) */

--pp-gray-50: #F9FAFB;           /* Lightest gray */
--pp-gray-100: #F3F4F6;          /* Workspace background */
--pp-gray-200: #E5E7EB;          /* Borders, dividers */
--pp-gray-300: #D1D5DB;          /* Subtle elements */
--pp-gray-600: #4B5563;          /* Secondary text */
--pp-gray-900: #111827;          /* Headings */

--pp-green-50: #F0FDF4;          /* Status: Ready, Accepted, Matched */
--pp-green-100: #DCFCE7;
--pp-green-600: #16A34A;
--pp-green-700: #15803D;

--pp-amber-50: #FFFBEB;          /* Status: Needs review, Stale */
--pp-amber-100: #FEF3C7;
--pp-amber-600: #D97706;
--pp-amber-700: #B45309;

--pp-red-50: #FEF2F2;            /* Status: Overdue, Failed */
--pp-red-100: #FEE2E2;
--pp-red-600: #DC2626;
--pp-red-700: #B91C1C;

--pp-white: #FFFFFF;
--pp-black: #000000;
```

### Typography Scale
```css
--pp-text-xs: 0.75rem;    /* 12px - small labels */
--pp-text-sm: 0.875rem;   /* 14px - body text, table content */
--pp-text-base: 1rem;     /* 16px - default */
--pp-text-lg: 1.125rem;   /* 18px - card titles */
--pp-text-xl: 1.25rem;    /* 20px - section headings */
--pp-text-2xl: 1.5rem;    /* 24px - page titles (mobile) */
--pp-text-3xl: 1.875rem;  /* 30px - page titles (desktop) */
--pp-text-4xl: 2.25rem;   /* 36px - large numbers in metrics */
```

### Spacing Scale
```css
--pp-space-1: 0.25rem;   /* 4px */
--pp-space-2: 0.5rem;    /* 8px */
--pp-space-3: 0.75rem;   /* 12px */
--pp-space-4: 1rem;      /* 16px */
--pp-space-5: 1.25rem;   /* 20px */
--pp-space-6: 1.5rem;    /* 24px */
--pp-space-8: 2rem;      /* 32px */
--pp-space-10: 2.5rem;   /* 40px */
--pp-space-12: 3rem;     /* 48px */
```

### Border Radius
```css
--pp-radius-sm: 0.25rem;   /* 4px - inputs */
--pp-radius-md: 0.375rem;  /* 6px - buttons */
--pp-radius-lg: 0.5rem;    /* 8px - panels */
--pp-radius-xl: 0.75rem;   /* 12px - cards */
--pp-radius-2xl: 1rem;     /* 16px - pills */
--pp-radius-full: 9999px;  /* Fully rounded */
```

## Component Specifications

### 1. MainLayout

**Structure:**
```
+------------------+----------------------------------+
| Sidebar (220px)  |  Main Content Area               |
|                  |  +----------------------------+  |
| Logo             |  | Page Title    [Actions]    |  |
| Navigation       |  +----------------------------+  |
|   Dashboard      |  |                            |  |
|   Orders         |  |   Content                  |  |
|   Order Planning |  |                            |  |
|   ...            |  |                            |  |
|                  |  |                            |  |
| User Area        |  |                            |  |
+------------------+----------------------------------+
```

**Sidebar:**
- Fixed width: 220px
- Background: white
- Height: 100vh, sticky
- Logo at top (Penguin Plank - black version)
- Navigation items with icons
- User area at bottom with subtle border

**Main Content:**
- Background: `var(--pp-gray-100)`
- Padding: 2rem (32px)
- Min height: 100vh

**Changes from Current:**
- Sidebar background: `#202322` → `#FFFFFF`
- Main background: `#f7f7f4` → `#F3F4F6`
- Logo: Use black version instead of dark-surface version
- Icon style: Outlined instead of filled where applicable

### 2. NavMenu

**Navigation Item States:**

**Default:**
- Background: transparent
- Text: `var(--pp-gray-900)`
- Icon: `var(--pp-gray-600)`
- Border-left: none

**Hover:**
- Background: `var(--pp-gray-50)`

**Active:**
- Background: `var(--pp-teal-pale)`
- Text: `var(--pp-teal-primary)`
- Icon: `var(--pp-teal-primary)`
- Border-left: 3px solid `var(--pp-teal-primary)`

**Icon Updates:**
- Use outline/stroke style consistently
- Size: 20px × 20px
- Stroke width: 1.7px

**Logo:**
- Display "Penguin Plank" text and penguin icon
- Black color scheme
- Size: appropriate for sidebar width

### 3. StatusPill Component

**Component Signature:**
```razor
<StatusPill Status="@status" />
```

**Props:**
- `Status`: string - The status value (Ready, In production, etc.)

**Styling by Status:**

| Status | Background | Text Color | Example |
|--------|-----------|----------|---------|
| Ready, Accepted, Matched | `--pp-green-100` | `--pp-green-700` | ✓ Ready |
| In production | `--pp-teal-light` | `--pp-teal-primary` | ⚙ In production |
| Needs review, Stale, Waiting | `--pp-amber-100` | `--pp-amber-700` | ⚠ Needs review |
| Overdue, Failed | `--pp-red-100` | `--pp-red-700` | ✗ Overdue |
| Draft, Closed | `--pp-gray-200` | `--pp-gray-600` | ○ Draft |

**CSS:**
```css
.status-pill {
    display: inline-flex;
    align-items: center;
    padding: 0.25rem 0.75rem;
    border-radius: var(--pp-radius-2xl);
    font-size: var(--pp-text-sm);
    font-weight: 500;
    white-space: nowrap;
}
```

### 4. MetricCard Component

**Component Signature:**
```razor
<MetricCard Icon="@iconPath" Label="@label" Value="@value" />
```

**Structure:**
```
+------------------------+
| [Icon]  Label          |
|                        |
|         42             |  <- Large number
+------------------------+
```

**Styling:**
- Background: white
- Border: 1px solid `var(--pp-gray-200)`
- Border radius: `var(--pp-radius-xl)`
- Padding: 1.5rem (24px)
- Icon: 24px, `var(--pp-gray-600)`
- Label: `var(--pp-text-sm)`, `var(--pp-gray-600)`
- Value: `var(--pp-text-4xl)`, `var(--pp-gray-900)`, font-weight: bold

### 5. Button Styles

**Primary Button:**
```css
.btn-primary {
    background: var(--pp-teal-primary);
    color: var(--pp-white);
    border: none;
    padding: 0.625rem 1.25rem;  /* 10px 20px */
    border-radius: var(--pp-radius-md);
    font-weight: 600;
    font-size: var(--pp-text-sm);
}

.btn-primary:hover {
    background: var(--pp-teal-hover);
}

.btn-primary:focus {
    outline: 2px solid var(--pp-teal-primary);
    outline-offset: 2px;
}
```

**Secondary Button:**
```css
.btn-secondary {
    background: var(--pp-white);
    color: var(--pp-teal-primary);
    border: 1px solid var(--pp-teal-primary);
    /* ... rest same as primary */
}

.btn-secondary:hover {
    background: var(--pp-teal-pale);
}
```

### 6. Panel/Card Container

```css
.panel {
    background: var(--pp-white);
    border: 1px solid var(--pp-gray-200);
    border-radius: var(--pp-radius-lg);
    padding: 1.5rem;  /* 24px */
}

.panel-title {
    font-size: var(--pp-text-xl);
    font-weight: 700;
    color: var(--pp-gray-900);
    margin-bottom: 1rem;
}
```

### 7. Table Styles

```css
.data-table {
    width: 100%;
    border-collapse: collapse;
}

.data-table thead {
    background: var(--pp-gray-50);
}

.data-table th {
    padding: 0.75rem 1rem;
    text-align: left;
    font-size: var(--pp-text-sm);
    font-weight: 600;
    color: var(--pp-gray-600);
    border-bottom: 1px solid var(--pp-gray-200);
}

.data-table td {
    padding: 0.75rem 1rem;
    font-size: var(--pp-text-sm);
    color: var(--pp-gray-900);
    border-bottom: 1px solid var(--pp-gray-100);
}

.data-table tbody tr:hover {
    background: var(--pp-gray-50);
}
```

## Dashboard Page Layout

### Page Structure
```
+----------------------------------------------------------+
| Dashboard                              [Open Order Planning] |
+----------------------------------------------------------+
| [Metric] [Metric] [Metric] [Metric]                      |
+----------------------------------------------------------+
| Upcoming fulfillment                   | Workshop queue  |
| +----------------------------------+   | +-------------+ |
| | Table with orders due soon        |   | | Batch 1    | |
| +----------------------------------+   | | Progress   | |
|                                        | +-------------+ |
|                                        | | Batch 2    | |
|                                        | +-------------+ |
+----------------------------------------+-----------------+
| Orders by channel                                        |
| +----------------------------------------------------+   |
| | [Bar chart showing order counts per marketplace]   |   |
| +----------------------------------------------------+   |
+----------------------------------------------------------+
```

### Metric Cards Row
- 4 cards in a row on desktop
- Stack on narrower screens
- Equal width, equal spacing
- Icons: cube, calendar, gear, warning triangle

### Upcoming Fulfillment Table
Columns:
- Order (with link)
- Channel (with colored icon)
- Due (formatted date)
- Status (StatusPill component)

Data source: Next 5 orders by ship date

### Workshop Queue
- List of current batches
- Each item shows:
  - Batch name/product
  - Current operation
  - Progress bar (teal fill)
  - Percentage

Data source: Active production batches

### Orders by Channel Chart
- Horizontal bar chart
- Bars use `var(--pp-teal-primary)`
- Show count at end of each bar
- Channels: Shopify, Etsy, Faire, Willaphant

## Accessibility Considerations

### Keyboard Navigation
- Tab order: Skip link → Logo → Nav items → User area → Page actions → Content
- Enter/Space activates buttons and links
- Arrow keys don't navigate (use standard Tab)

### Focus Indicators
- Visible outline on all focusable elements
- Color: `var(--pp-teal-primary)`
- Offset: 2px
- Width: 2px

### Screen Readers
- Proper heading hierarchy (h1 for page title, h2 for sections)
- ARIA labels where needed
- Status pills include status text, not just color
- Icon-only buttons have aria-label

### Color Contrast
All text meets WCAG AA standards:
- Gray-900 on white: 16.7:1 (AAA)
- Gray-600 on white: 7.5:1 (AAA)
- Teal-primary on white: 4.8:1 (AA)
- Status pill text on backgrounds: verified AA minimum

## Implementation Phases

### Phase 1: Theme Foundation
1. Create CSS variables file: `wwwroot/css/theme.css`
2. Update `wwwroot/css/app.css` to import theme
3. Create shared component library folder: `Layout/Components/`

### Phase 2: Shared Components
1. Create `StatusPill.razor`
2. Create `MetricCard.razor`
3. Create `PanelContainer.razor` (optional wrapper)
4. Update button classes in global CSS

### Phase 3: Layout Updates
1. Update `MainLayout.razor` structure
2. Update `MainLayout.razor.css` with new colors and spacing
3. Update `NavMenu.razor` active state styling
4. Update `NavMenu.razor.css` for white sidebar theme
5. Add/update Penguin Plank logo (black version)

### Phase 4: Dashboard Page
1. Create `Pages/Dashboard.razor` (or update existing)
2. Implement metric cards section
3. Implement upcoming fulfillment table
4. Implement workshop queue section
5. Implement orders by channel chart
6. Wire up real data from existing services

### Phase 5: Testing & Refinement
1. Test keyboard navigation
2. Test responsive behavior (desktop widths)
3. Verify color contrast with browser tools
4. Test with actual data volumes
5. Take before/after screenshots

## Migration Strategy

### Existing Code Preservation
- Keep all existing routes and URLs
- Preserve all business logic and permissions
- Maintain existing API contracts
- Keep existing Blazor component functionality
- Don't break existing pages (they'll gradually adopt new theme)

### Gradual Rollout
- Stage 1 ships first (this design)
- Other pages continue using old theme until their stage
- Both themes coexist temporarily
- Use CSS scoping to avoid conflicts

### Rollback Plan
- Changes are primarily CSS and layout
- Can revert to old `MainLayout.razor` and CSS files
- No database changes required
- No API changes required

## Testing Checklist

### Visual Testing
- [ ] Sidebar is white with black logo
- [ ] Active nav item has teal background
- [ ] Main area has gray background
- [ ] All panels have rounded corners and borders
- [ ] Status pills use correct colors
- [ ] Buttons use teal primary color
- [ ] Icons are outline style

### Functional Testing
- [ ] Navigation works (all links)
- [ ] Active nav highlighting works
- [ ] Dashboard metrics show correct numbers
- [ ] Upcoming fulfillment table shows real orders
- [ ] Workshop queue shows real batches
- [ ] Orders chart shows real distribution
- [ ] "Open Order Planning" button navigates correctly

### Responsive Testing
- [ ] Layout works at 1920px width
- [ ] Layout works at 1440px width
- [ ] Layout works at 1024px width
- [ ] Metric cards stack appropriately
- [ ] Tables scroll if needed

### Accessibility Testing
- [ ] Tab key navigates through interface
- [ ] Skip link works
- [ ] Focus indicators visible
- [ ] Screen reader announces headings correctly
- [ ] Status text is announced, not just color
- [ ] All interactive elements have accessible names

### Browser Testing
- [ ] Chrome (latest)
- [ ] Firefox (latest)
- [ ] Edge (latest)
- [ ] Safari (if available)

## Success Metrics

Stage 1 is complete when:
1. All visual testing items pass
2. All functional testing items pass
3. All accessibility testing items pass
4. Before/after screenshots are captured
5. PR is opened for visual review
6. Existing build checks pass
7. No regressions in existing functionality
