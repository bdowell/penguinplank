# Requirements: Plank HQ Dashboard Refresh

## Overview

Redesign Plank HQ's visual interface to match the provided mockups, creating a modern, consistent, and professional appearance across all screens. The redesign preserves all existing functionality and permissions while applying a cohesive design system.

## Visual Design System

### R1: Color Palette
- R1.1: Use deep teal (#0F766E) for primary action buttons
- R1.2: Use pale teal (#E6F5F2) for selected navigation items and active controls
- R1.3: Use cool gray (#F3F4F6) for the main workspace background
- R1.4: Use white (#FFFFFF) for the sidebar and content panels
- R1.5: Use black text for headings and dark gray for body text

### R2: Layout Structure
- R2.1: Create a fixed white sidebar approximately 220px wide
- R2.2: Position the Penguin Plank logo at the top of the sidebar
- R2.3: Display navigation items with outline icons and labels
- R2.4: Highlight the active navigation item with pale teal background
- R2.5: Use cool gray background for the main content area
- R2.6: Display page title as a bold heading at the top left
- R2.7: Position primary actions (buttons) at the top right

### R3: Typography
- R3.1: Use bold, large font for page titles (Dashboard, All Orders, etc.)
- R3.2: Use bold font for section headings
- R3.3: Use medium weight for card titles and labels
- R3.4: Use regular weight for body text and table content
- R3.5: Maintain consistent font sizing hierarchy

### R4: Navigation Icons
- R4.1: Use outline-style icons for all navigation items
- R4.2: Dashboard: home icon
- R4.3: Orders: cube/box icon
- R4.4: Order Planning: calendar icon
- R4.5: Workshop: wrench/tools icon
- R4.6: Inventory: stacked layers icon
- R4.7: Catalog: tag icon
- R4.8: Markets: storefront icon
- R4.9: Expenses: receipt/document icon
- R4.10: Products: (Stage 2) package icon
- R4.11: Events: (Stage 2) calendar icon
- R4.12: Sales: (Stage 2) trending chart icon
- R4.13: Marketing: (Stage 2) megaphone icon
- R4.14: Settings: (Stage 2) gear icon

### R5: Status Pills
- R5.1: Create rounded pill components for status display
- R5.2: Green background (#D1FAE5 or similar) with green text for: Ready, Accepted, Matched
- R5.3: Teal background (#CCFBF1 or similar) with teal text for: In production
- R5.4: Amber background (#FEF3C7 or similar) with amber text for: Needs review, Stale, Waiting
- R5.5: Red background (#FEE2E2 or similar) with red text for: Overdue, Failed
- R5.6: Gray background (#F3F4F6 or similar) with gray text for: Draft, Closed
- R5.7: Use consistent padding and font size across all pills

### R6: Panels and Cards
- R6.1: Create white panels with rounded corners (8px radius)
- R6.2: Apply subtle border (1px, light gray)
- R6.3: Use consistent padding inside panels (16-24px)
- R6.4: Add subtle shadow for depth (optional, very light)
- R6.5: Use panels for metric cards, data tables, and content sections

### R7: Buttons
- R7.1: Primary action buttons: deep teal background, white text, rounded corners
- R7.2: Secondary action buttons: white background, teal border, teal text
- R7.3: Hover state: slightly darker teal for primary, pale teal background for secondary
- R7.4: Consistent padding and font weight
- R7.5: Focus state: visible outline for keyboard navigation

### R8: Tables
- R8.1: Keep tables compact with appropriate row height
- R8.2: Use light gray background for header row
- R8.3: Align text appropriately (left for text, right for numbers)
- R8.4: Use subtle border between rows
- R8.5: Hover state: light background on row hover
- R8.6: Display marketplace icons in color

### R9: Forms and Inputs
- R9.1: Use appropriately sized input fields
- R9.2: Rounded corners on inputs (4-6px)
- R9.3: Light border in default state
- R9.4: Teal border on focus
- R9.5: Clear focus indicators for accessibility

### R10: Tabs
- R10.1: Create rounded tab design
- R10.2: Active tab: deep teal background, white text
- R10.3: Inactive tab: light gray background, dark text
- R10.4: Hover state on inactive tabs: slightly darker gray
- R10.5: Consistent spacing between tabs

## Stage 1: Shared Shell and Dashboard

### R11: Shared Layout Component
- R11.1: Create a MainLayout component with sidebar and content area
- R11.2: Sidebar displays Penguin Plank logo at top
- R11.3: Sidebar lists navigation items for current user role
- R11.4: Active route highlighted with pale teal background
- R11.5: Content area uses cool gray background
- R11.6: Content area contains page title and action buttons region

### R12: Dashboard Page
- R12.1: Display "Dashboard" as page title (bold, large)
- R12.2: Show "Open Order Planning" button at top right (deep teal)
- R12.3: Display 4 metric cards in a row: Open orders, Due this week, In production, Needs review
- R12.4: Each metric card shows icon, label, and large number
- R12.5: Display "Upcoming fulfillment" table showing next orders to ship
- R12.6: Display "Workshop queue" section showing current batches with progress bars
- R12.7: Display "Orders by channel" bar chart showing order counts per marketplace
- R12.8: Use actual data from existing system
- R12.9: Maintain existing permissions and business logic

### R13: Responsive Behavior
- R13.1: Dashboard adapts to desktop widths gracefully
- R13.2: Sidebar remains visible on desktop
- R13.3: Metric cards stack appropriately on narrower screens
- R13.4: Tables remain readable and scrollable if needed

### R14: Accessibility
- R14.1: Keyboard navigation works throughout interface
- R14.2: Focus indicators are clearly visible
- R14.3: Color is not the only indicator of status (use labels)
- R14.4: Semantic HTML structure
- R14.5: Appropriate ARIA labels where needed

### R15: Theme Implementation
- R15.1: Create CSS variables for the design system colors
- R15.2: Create reusable Blazor components for common patterns (StatusPill, MetricCard, etc.)
- R15.3: Ensure theme is consistent across all Stage 1 pages
- R15.4: Keep existing Blazor component functionality intact

## Acceptance Criteria

### AC1: Visual Consistency
- AC1.1: Sidebar appears white with outlined navigation icons
- AC1.2: Active navigation item has pale teal background
- AC1.3: Main content area has cool gray background
- AC1.4: All panels are white with rounded corners and subtle borders
- AC1.5: Primary action buttons use deep teal color

### AC2: Dashboard Functionality
- AC2.1: Metric cards display correct real-time counts
- AC2.2: "Upcoming fulfillment" table shows next orders to ship
- AC2.3: "Workshop queue" shows current batches with accurate progress
- AC2.4: "Orders by channel" chart displays correct order distribution
- AC2.5: "Open Order Planning" button navigates to Order Planning page

### AC3: Status Display
- AC3.1: Status pills use correct colors for each status type
- AC3.2: Status text is readable against pill background
- AC3.3: Pills have consistent size and shape

### AC4: Responsiveness
- AC4.1: Dashboard layout works on desktop widths (1024px+)
- AC4.2: Metric cards remain readable when viewport narrows
- AC4.3: Tables scroll horizontally if needed on narrow screens

### AC5: Accessibility
- AC5.1: Keyboard Tab key navigates through interactive elements
- AC5.2: Enter/Space activates buttons and links
- AC5.3: Focus indicators are visible
- AC5.4: Screen readers can navigate the page structure

### AC6: Existing Functionality Preserved
- AC6.1: All existing permissions remain enforced
- AC6.2: All existing business logic continues to work
- AC6.3: Existing links and routes remain functional
- AC6.4: Build checks pass without warnings

## Out of Scope

- Stage 2-4 pages (Orders, Products, Events, Sales, Marketing, Expenses, Settings)
- Mobile-specific layouts (target is desktop/tablet)
- Dark mode variant
- Animation or transitions (unless minimal)
- Changes to business logic or data models
- New features beyond visual refresh

## Implementation Notes

- Use existing Blazor components where possible, enhance with new styling
- Create shared CSS/component library for reuse in later stages
- Maintain existing authentication and authorization
- Keep existing API contracts unchanged
- Preserve existing route URLs
- Use Tailwind CSS or similar utility framework if already in use, or create custom CSS
- Test with actual production data shape and volume
