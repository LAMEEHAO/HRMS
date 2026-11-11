# LMS UI Design System & Component Guide

## Overview
The Learning Management System (LMS) UI has been redesigned as a modern, calm, accessible enterprise learning platform (inspired by Workday Learning, Coursera for Business, and Udemy Business).

It eliminates dense administrative forms, inline CSS styles, and ad-hoc layouts in favor of an organized, tokenized design system aligned with the core HRMS dashboard shell.

---

## 1. Design Tokens (`wwwroot/css/learning.css`)

### Color Palette
- **Primary Accent**: `--lms-primary` (`#0f766e`), `--lms-primary-hover` (`#0d5f57`), `--lms-primary-light` (`#f0fdfa`), `--lms-primary-border` (`#99f6e4`)
- **Secondary Blue**: `--lms-secondary` (`#0284c7`), `--lms-secondary-light` (`#f0f9ff`)
- **HRMS Accent**: `--lms-accent` (`#4358ed`)
- **Canvas & Surface**: `--lms-canvas` (`#f8fafc`), `--lms-surface` (`#ffffff`), `--lms-surface-subtle` (`#f8fafc`), `--lms-surface-muted` (`#f1f5f9`)
- **Text & Contrast (WCAG AA)**:
  - Primary text: `--lms-text-primary` (`#0f172a`, 15.5:1 ratio on white)
  - Secondary text: `--lms-text-secondary` (`#334155`, 9.4:1 ratio on white)
  - Muted text: `--lms-text-muted` (`#64748b`, 4.6:1 ratio on white)

### Status Tokens (Paired text, background, and border)
Status is **never indicated by color alone**; all statuses include icon/indicator dots and clear text labels:
- **Completed / Published / Success**: `--lms-status-success-*` (`#166534` text, `#f0fdf4` bg, `#bbf7d0` border)
- **In Progress / Info**: `--lms-status-info-*` (`#1e40af` text, `#eff6ff` bg, `#bfdbfe` border)
- **Warning / Due Soon / Expiring**: `--lms-status-warning-*` (`#92400e` text, `#fffbeb` bg, `#fde68a` border)
- **Overdue / Action Needed**: `--lms-status-danger-*` (`#991b1b` text, `#fef2f2` bg, `#fecaca` border)
- **Not Started / Draft / Retired**: `--lms-status-neutral-*` (`#334155` text, `#f8fafc` bg, `#e2e8f0` border)

### Spacing & Typography Scale
- Spacing: `--lms-space-xs` (8px), `--lms-space-sm` (12px), `--lms-space-md` (16px), `--lms-space-lg` (24px), `--lms-space-xl` (32px), `--lms-space-2xl` (48px)
- Type scale: `--lms-font-xs` (12px), `--lms-font-sm` (13px), `--lms-font-base` (14px), `--lms-font-md` (16px), `--lms-font-lg` (18px), `--lms-font-xl` (22px), `--lms-font-2xl` (28px)
- Touch targets: `--lms-touch-min` (44px minimum touch target on all interactive elements)

---

## 2. Reusable Components

| Component | Class Name(s) | Purpose |
| :--- | :--- | :--- |
| **Page Header** | `.lms-page-header`, `.lms-header-kicker`, `.lms-header-actions` | Clean visual hierarchy at top of each screen with title, summary, and action bar |
| **Card / Panel** | `.lms-card`, `.lms-card-header`, `.lms-card-body`, `.lms-card-footer` | Structured content container replacing scattered inline borders |
| **Hero Card** | `.lms-hero`, `.lms-hero-btn`, `.lms-hero-meta` | Prominent "Continue Learning" banner on learner home |
| **Course Card** | `.lms-course-card`, `.lms-course-thumb`, `.lms-course-card-body` | Catalog and dashboard card with thumbnail, duration, badge, and primary action |
| **Progress Bar** | `.lms-progress-bar`, `.lms-progress-fill` | Accessible horizontal progress indicator with percentage meta |
| **Progress Ring** | `.lms-progress-ring`, `.lms-progress-ring-circle` | Compact SVG circular indicator |
| **Status Pill** | `.lms-status-pill` (`.completed`, `.in-progress`, `.overdue`, etc.) | Semantic status chip with dot indicator and accessible text |
| **Due Date Chip** | `.lms-due-chip` (`.is-overdue`, `.is-due-soon`) | Clear completion window chip with calendar indicator |
| **Badge** | `.lms-badge` (`.badge-group`, `.badge-company`, `.badge-required`) | Scope and requirement marker |
| **Tabs** | `.lms-tabs`, `.lms-tab-link`, `.lms-tab-count` | Accessible segmented control with active pill state and count badge |
| **Toolbar** | `.lms-toolbar`, `.lms-search-input`, `.lms-filter-pill` | Search and filter container with instant filter pills |
| **Data Table** | `.lms-table`, `.lms-table-wrap` | Sticky-header table on desktop; transforms into stacked cards on mobile (`<=600px`) using `data-label` |
| **Empty State** | `.lms-empty-state`, `.lms-empty-icon`, `.lms-empty-title` | Friendly guidance with illustration and call to action when no data exists |
| **Skeleton State**| `.lms-skeleton`, `.lms-skeleton-card`, `.lms-skeleton-text` | Smooth pulse loader for async transitions |
| **Alert / Banner**| `.lms-alert` (`.info`, `.warning`, `.error`, `.success`) | High-contrast callout for system messages |
| **Stepper** | `.lms-stepper`, `.lms-step-item`, `.lms-step-num` | Multi-tab wizard for course creation and editing |
| **Modal Dialog** | `.lms-modal-backdrop`, `.lms-modal` | Accessible confirm dialogs |
| **Radio Card** | `.lms-radio-card` | Large (>=44px) tap targets for quiz questions and audience pickers |
| **Outline Sidebar**| `.lms-outline-sidebar`, `.lms-outline-item` | Course curriculum sidebar in the player; transforms into a responsive drawer on mobile |
| **Module Card** | `.lms-module-card`, `.lms-module-header`, `.lms-module-preview` | Collapsible lesson block card with reordering and live preview in authoring |
| **Question Card**| `.lms-question-card`, `.lms-option-list`, `.lms-option-item` | Accessible assessment question builder with 4 options and radio selector |
| **Review Grid** | `.lms-review-grid`, `.lms-review-card`, `.lms-validation-card` | Live summary cards and validation checklist before saving or publishing |
| **Sticky Action Footer** | `.lms-sticky-footer`, `.lms-footer-indicator` | Persistent bottom bar with step indicator, Prev/Next navigation, Cancel, and primary Save action |

---

## 3. Responsive Breakpoints

1. **Desktop (`1200px+`)**: Multi-column layouts, sticky course curriculum sidebar (340px), 3–4 card catalog grid.
2. **Tablet & Laptop (`960px - 1199px`)**: Sidebar condenses to 280px, catalog displays 2–3 cards per row, touch targets remain >= 44px.
3. **Small Tablet (`601px - 959px`)**: Player layout collapses to single column with curriculum outline on top.
4. **Phone (`<= 600px`)**:
   - Headers collapse vertically.
   - Action buttons take full width for effortless one-handed thumb interaction.
   - Course catalog grid drops to single-column cards.
   - Tables automatically convert from tabular format to stacked cards using `td::before { content: attr(data-label); }`.
   - Action footers stick to bottom with prominent thumb target.

---

## 4. Accessibility (a11y) Standards

- **Color Contrast**: All text pairings meet or exceed WCAG AA standards (minimum 4.5:1 for regular text, 3:1 for large text).
- **Focus Indicators**: Visible focus rings (`:focus-visible`) on all interactive buttons, links, and inputs.
- **Screen Reader Support**: `.sr-only` utility for assistive text where visual icons are decorative.
- **Motion Preference**: Full respect for `@media (prefers-reduced-motion: reduce)`, disabling animations and transitions.
- **Touch Ergonomics**: All interactive elements (buttons, inputs, radio cards, pills) enforce minimum 44px height/touch area.
