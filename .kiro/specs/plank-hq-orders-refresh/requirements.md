# Requirements: Plank HQ Orders Page Refresh - Stage 2

## User Story

As an Owner viewing open orders, I want the Order Planning page to match the refreshed Plank HQ visual design so that the interface is cohesive, modern, and easier to use.

## Functional Requirements

### FR1: Visual Design Consistency
The Order Planning page MUST apply the Stage 1 design system including:
- Color palette (teal primary, gray scale, status colors)
- Typography scale and weights
- Spacing and border radius values
- Component styles (panels, buttons, pills)

### FR2: Table Display
The orders table MUST display:
- Channel with marketplace icon and name
- Order number with optional retailer name
- Ship date in `Mon, Dec 16` format
- Ordered units count
- Order status as a colored pill
- Batches action button

### FR3: Channel Icons
Channel column MUST show:
- Official marketplace logos (20x20px) for Shopify, Etsy, Faire, Willaphant
- Icon beside channel name
- Same icons used in Dashboard (consistent)

### FR4: Status Indicators
Orders MUST show visual status:
- Overdue orders (ship date < today): red left border + red date text
- Due soon orders (= 3 days): amber date text
- Normal orders: standard gray text
- Status pill with appropriate color

### FR5: Filtering
Page MUST support filtering by:
- Channel (All, Shopify, Etsy, Faire, Willaphant)
- Search query (order number or retailer name)
- Filter preserves existing logic

### FR6: Interactive Elements
Interactive elements MUST:
- Order rows show hover state (gray background)
- Order numbers link to order detail
- Batches button opens batch planning
- All maintain existing functionality

### FR7: Responsive Layout
Page MUST be responsive:
- Desktop (=1024px): Full table with all columns
- Tablet (640-1023px): Horizontal scroll if needed
- Mobile (<640px): Card-based layout

### FR8: Accessibility
Page MUST be accessible:
- Proper table semantics (`<thead>`, `<th>`)
- Keyboard navigable (Tab, Enter, Escape)
- Visible focus indicators
- ARIA labels on inputs and buttons
- Screen reader compatible

## Non-Functional Requirements

### NFR1: Performance
- Page load time unchanged from current implementation
- Rendering performance maintained
- No additional API calls introduced

### NFR2: Compatibility
- Works in Chrome, Firefox, Edge, Safari (latest versions)
- Responsive breakpoints tested
- Keyboard navigation functional

### NFR3: Maintainability
- Reuses existing components where possible
- CSS follows Stage 1 conventions
- Code structure preserved for consistency

## Constraints

### Technical Constraints
1. Must preserve existing routes (`/order-planning`)
2. Must maintain current API contracts
3. Must not break existing tests
4. Must reuse StatusPill component from Stage 1
5. Must use same icon set as Dashboard

### Business Constraints
1. No changes to order management workflow
2. All existing features must remain functional
3. Owner-only access rules unchanged
4. Batch planning capabilities preserved

## Acceptance Criteria

### AC1: Visual Design
- [ ] Page header uses `--pp-text-3xl` for title
- [ ] Table in white panel with `--pp-radius-lg` corners
- [ ] Table headers have `--pp-gray-50` background
- [ ] Row hover shows `--pp-gray-50` background
- [ ] Overdue orders have 3px red left border

### AC2: Channel Display
- [ ] Shopify icon displays correctly
- [ ] Etsy icon displays correctly
- [ ] Faire icon displays correctly
- [ ] Willaphant icon displays correctly
- [ ] Icons are 20x20px and aligned with text

### AC3: Status Pills
- [ ] StatusPill component used for all statuses
- [ ] Open status is green
- [ ] In Progress status is teal
- [ ] Needs Batches status is amber
- [ ] Pills have rounded corners (`--pp-radius-2xl`)

### AC4: Interactive Behavior
- [ ] Channel filter dropdown works
- [ ] Search input filters orders
- [ ] Order links navigate to detail view
- [ ] Batches button opens planning modal
- [ ] Hover states visible on all interactive elements

### AC5: Responsive Design
- [ ] Desktop: all 6 columns visible
- [ ] Tablet: table scrolls horizontally
- [ ] Mobile: cards stack vertically
- [ ] No horizontal overflow on any viewport

### AC6: Accessibility
- [ ] Tab key navigates through all interactive elements
- [ ] Focus rings visible (teal, 2px, 2px offset)
- [ ] Screen reader announces table headers
- [ ] All buttons have accessible names
- [ ] Filter and search have labels

### AC7: Functionality Preservation
- [ ] Filtering by channel works as before
- [ ] Search functionality unchanged
- [ ] Order detail navigation works
- [ ] Batch planning opens correctly
- [ ] All existing tests pass
- [ ] No console errors

## Out of Scope

The following are explicitly OUT OF SCOPE for Stage 2:
- Changes to batch planning functionality
- New filtering or sorting options
- Order detail page redesign (future stage)
- API changes or new endpoints
- Mobile app changes
- Performance optimizations beyond CSS updates
- New features or workflow changes

## Dependencies

- Stage 1 (Dashboard + shared shell) must be complete
- StatusPill component from Stage 1
- Icon files from Stage 1 (shopify.svg, etsy.jpeg, faire.png, willaphant.png)
- CSS theme variables from Stage 1 (theme.css)

## Risks

| Risk | Impact | Mitigation |
|------|--------|------------|
| Breaking existing tests | High | Run full test suite before merge |
| Responsive layout issues | Medium | Test on actual devices, multiple breakpoints |
| Accessibility regressions | Medium | Test with keyboard and screen reader |
| Performance degradation | Low | Monitor rendering performance, compare before/after |

## Success Metrics

Stage 2 is successful when:
1. Order Planning page matches Stage 1 design system
2. All 7 acceptance criteria groups pass
3. Zero regressions in existing functionality
4. Build and test suite passes
5. Visual review approved by stakeholder