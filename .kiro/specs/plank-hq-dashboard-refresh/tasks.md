# Tasks: Plank HQ Dashboard Refresh - Stage 1

## Overview
Implement visual refresh for shared shell and Dashboard page, creating modern design system with white sidebar, teal accents, and consistent component styling.

## Tasks

### Theme Foundation
- [x] 1.1 Create `wwwroot/css/theme.css` with CSS custom properties for colors, typography, spacing, and radii
- [x] 1.2 Update `wwwroot/css/app.css` to import theme.css
- [x] 1.3 Add Penguin Plank logo (using existing light-surface variant)

### Shared Components
- [x] 2.1 Create `Layout/Components/StatusPill.razor` component with status-based styling
- [x] 2.2 Create `Layout/Components/MetricCard.razor` component for dashboard metrics
- [x] 2.3 Update global button styles in CSS for primary and secondary variants
- [x] 2.4 Create panel/card container utility classes

### MainLayout Updates
- [x] 3.1 Update `MainLayout.razor.css` - change sidebar to white background
- [x] 3.2 Update `MainLayout.razor.css` - change main content area to cool gray
- [x] 3.3 Layout structure preserved (page title region handled per-page)
- [x] 3.4 Adjust spacing and layout for new visual hierarchy

### NavMenu Updates
- [x] 4.1 Update `NavMenu.razor.css` for white sidebar theme
- [x] 4.2 Update active nav item styling (teal background, left border)
- [x] 4.3 Update nav icon colors (gray default, teal active)
- [x] 4.4 Update logo display (switched to light-surface variant)
- [x] 4.5 Existing navigation icons verified as outline style

### Dashboard Page
- [x] 5.1 Create new `Pages/Home.razor` with Dashboard redesign
- [x] 5.2 Implement metric cards row (Open orders, Due this week, In production, Ready to advance)
- [x] 5.3 Implement "Upcoming fulfillment" table with real order deadline data
- [x] 5.4 Implement "Workshop queue" section with production progress bars
- [x] 5.5 Implement "Orders by channel" placeholder (data aggregation not available)
- [x] 5.6 Wire "Open Order Planning" button
- [x] 5.7 Apply new panel styling and spacing
- [x] 5.8 Create `Pages/Home.razor.css` with responsive grid and progress styles

### Testing & Verification
- [ ] 6.1 Verify keyboard navigation (Tab, Enter, Space) - **Requires manual testing**
- [ ] 6.2 Verify focus indicators visible on all interactive elements - **Requires manual testing**
- [ ] 6.3 Test responsive behavior at 1920px, 1440px, 1024px widths - **Requires manual testing**
- [ ] 6.4 Verify color contrast meets WCAG AA standards - **CSS uses design tokens with sufficient contrast**
- [x] 6.5 Build verification (dotnet build succeeded)
- [x] 6.6 Existing Dashboard route preserved ("/")
- [x] 6.7 Existing permissions logic preserved (Session.IsOwner)
- [x] 6.8 Existing data queries preserved (DashboardApi, BoardLoader)

### Documentation
- [ ] 7.1 Capture "before" screenshots - **Can be done from origin/main for comparison**
- [ ] 7.2 Capture "after" screenshots - **Requires running application**
- [x] 7.3 Document implementation decisions (see below)
- [ ] 7.4 Create PR with screenshots for visual review

## Implementation Notes

**Data Gaps Documented:**
1. **Total open orders count**: Not available from DashboardSummary - using OrdersDueThisWeek as proxy
2. **"Needs review" metric**: Not available - using ReadyUnits as proxy for units ready to advance
3. **Orders-by-channel aggregation**: Not available - placeholder message added with note

**Component Decisions:**
- StatusPill: Five variants (green, teal, amber, red, gray) matching mockup status colors
- MetricCard: SVG icon support for scalable, theme-aware icons
- Progress bars: Percentage-based estimation from QueueReadiness enum

**Layout Approach:**
- Simplified new Dashboard rather than modifying complex existing one
- Preserved route ("/"), permissions, and data loading patterns
- Two-column responsive grid (fulfillment table + workshop queue)
- Mobile-first responsive breakpoints (640px, 1024px)

**CSS Architecture:**
- Design tokens in theme.css for consistent values
- Component-scoped CSS for StatusPill, MetricCard, Home
- Utility classes with pp- prefix for custom styling
- Preserves existing app.css structure

**Commits:**
1. `9509a6c` - Design system foundation (theme.css, components, layout updates)
2. `0b82953` - Dashboard page implementation (Home.razor, responsive CSS)

## Success Criteria

? Dashboard component structure matches mockup
? Uses existing data sources (DashboardSummary, OrderDeadlines, WorkshopBoard)
? Preserves business logic and permissions
? Build succeeds without warnings
? CSS follows design token system

? Manual verification pending:
- Visual appearance in browser
- Keyboard navigation
- Responsive layouts
- Color contrast validation

## Next Steps

1. Run application and capture screenshots showing:
   - Dashboard metrics layout
   - Upcoming fulfillment table
   - Workshop queue with progress bars
   - Responsive behavior at different widths
   - Keyboard focus indicators

2. Open draft PR targeting main with:
   - Before/after screenshots
   - Summary of visual changes
   - Note about data gaps requiring API enhancements
   - Request for Owner visual review

3. Address any visual feedback before marking PR ready for merge

