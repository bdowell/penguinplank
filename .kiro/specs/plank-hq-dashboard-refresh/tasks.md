# Tasks: Plank HQ Dashboard Refresh - Stage 1

## Overview
Implement visual refresh for shared shell and Dashboard page, creating modern design system with white sidebar, teal accents, and consistent component styling.

## Tasks

### Theme Foundation
- [ ] 1.1 Create `wwwroot/css/theme.css` with CSS custom properties for colors, typography, spacing, and radii
- [ ] 1.2 Update `wwwroot/css/app.css` to import theme.css
- [ ] 1.3 Add Penguin Plank black logo to `wwwroot/images/` if not present

### Shared Components
- [ ] 2.1 Create `Layout/Components/StatusPill.razor` component with status-based styling
- [ ] 2.2 Create `Layout/Components/MetricCard.razor` component for dashboard metrics
- [ ] 2.3 Update global button styles in CSS for primary and secondary variants
- [ ] 2.4 Create panel/card container utility classes

### MainLayout Updates
- [ ] 3.1 Update `MainLayout.razor.css` - change sidebar to white background
- [ ] 3.2 Update `MainLayout.razor.css` - change main content area to cool gray
- [ ] 3.3 Update `MainLayout.razor` structure for new page title region
- [ ] 3.4 Adjust spacing and layout for new visual hierarchy

### NavMenu Updates
- [ ] 4.1 Update `NavMenu.razor.css` for white sidebar theme
- [ ] 4.2 Update active nav item styling (teal background, left border)
- [ ] 4.3 Update nav icon colors (gray default, teal active)
- [ ] 4.4 Update logo display (use black version)
- [ ] 4.5 Verify all navigation icons are outline style

### Dashboard Page
- [ ] 5.1 Create or update `Pages/Dashboard.razor` with new layout
- [ ] 5.2 Implement metric cards row (Open orders, Due this week, In production, Needs review)
- [ ] 5.3 Implement "Upcoming fulfillment" table with real order data
- [ ] 5.4 Implement "Workshop queue" section with production batch progress
- [ ] 5.5 Implement "Orders by channel" bar chart
- [ ] 5.6 Wire "Open Order Planning" button
- [ ] 5.7 Apply new panel styling and spacing

### Testing & Verification
- [ ] 6.1 Verify keyboard navigation (Tab, Enter, Space)
- [ ] 6.2 Verify focus indicators visible on all interactive elements
- [ ] 6.3 Test responsive behavior at 1920px, 1440px, 1024px widths
- [ ] 6.4 Verify color contrast meets WCAG AA standards
- [ ] 6.5 Test with actual production data
- [ ] 6.6 Verify all existing routes still work
- [ ] 6.7 Verify existing permissions enforced
- [ ] 6.8 Run existing build checks (dotnet build, format, tests if applicable)

### Documentation
- [ ] 7.1 Capture "before" screenshots of Dashboard and navigation
- [ ] 7.2 Capture "after" screenshots of Dashboard and navigation
- [ ] 7.3 Document any notable implementation decisions
- [ ] 7.4 Create PR with before/after screenshots for visual review

## Notes

**Design Tokens:**
- Primary: #0F766E (teal)
- Background: #F3F4F6 (cool gray)
- Sidebar: #FFFFFF (white)
- Radius: 8px (panels), 12px (cards)

**Component Reuse:**
- Existing StatusBadge.razor can inform StatusPill design
- Existing navigation structure remains, only styling changes
- Existing data queries and permissions unchanged

**Migration:**
- Changes are CSS and layout only
- No database migrations
- No API changes
- Other pages can adopt new theme incrementally

**Success Criteria:**
- Dashboard matches mockup visual appearance
- All functionality preserved
- Keyboard accessible
- No build warnings
- Ready for visual review PR
