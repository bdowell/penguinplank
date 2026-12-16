---
inclusion: always
---

# Delivery and testing priorities

Penguin Plank is an internal business management system for a small woodworking business. Prefer usable functionality, maintainability and efficient use of development effort. Effective 2026-12-16.

## Delivery

- Build vertical slices: a PR should leave the Owner with something they can actually use, not only interfaces, fakes or documentation.
- Combine related tasks into one meaningful PR. Do not open separate PRs for small interfaces, fakes or docs.
- Reuse existing components. Extend the Social Content Planner; do not build a competing planner.
- Add no abstraction layer, specification, acceptance criteria or documentation beyond what the current slice needs. Do not speculate about future features.
- Do not ask the Owner for decisions that are routine implementation details within an approved scope.
- Locally planned or scheduled content must be clearly labelled as different from content actually scheduled or published through Meta.

## Testing

Keep existing tests and CI. Do not delete or weaken a passing test just to reduce counts.

For new work:

- Write focused tests for important business behaviour and meaningful failure conditions. Prefer observable behaviour over implementation detail. Reuse existing fixtures.
- Add a regression test for each confirmed defect.
- Always cover: database integrity, credential protection, authorization (Owner-only), and duplicate-publication safeguards.
- Do not write by default: mutation testing, exhaustive permutation matrices, large adversarial simulations, reruns of passing tests without a specific reliability concern, property tests that duplicate deterministic coverage, or tests of trivial constructors, DTOs and straightforward mappings.
- One focused review and a green CI run are normally enough. Add a further review round only when a finding justifies it.
- There is no required ratio of test code to production code.

## Safety boundaries (unchanged)

Explicit Owner authorization is still required for: production database migrations, production credential handling, live Meta calls, external publishing or scheduling, deployment and permission changes. Publishing and Live mode stay disabled by default.
