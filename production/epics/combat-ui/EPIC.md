# Epic: Combat UI (Action Bar)

> **Layer**: Presentation
> **GDD**: design/gdd/combat-ui.md (Approved 2026-11-30)
> **UX spec**: design/ux/action-bar.md (Approved 2026-11-30); inventory bar editor in design/ux/inventory-screen.md (AC-INVS-19)
> **Quick spec**: design/quick-specs/action-bar-layout-save-2026-11-30.md (layout save)
> **Architecture Module**: Presentation → Combat UI (`docs/architecture/architecture.md`)
> **Status**: Complete (2026-12-03, with deferrals — see AC Coverage)
> **Stories**: 9 created 2026-11-30 — see Stories
> **Created**: 2026-11-30 (`/create-epics`, lean review mode — PR-EPIC skipped)

## Overview

The Combat UI epic builds the in-combat action bar: 8 slots in HUD Zone E that each hold a class skill, one exact potion item, or nothing (Knight Online style, user decision 2026-11-30), with a radial cooldown arc, stock badges for potions, a long-press icon-grid binding menu, client pre-checks and rejection feedback, the expand/collapse second row, and the HUD-owned auto-attack toggle placed above [+]. Skill taps send `SkillCastRequest` (Skill System); potion taps go through the Consumable Use client path (`UseItemRequest`, shared per-type cooldowns). The layout (bindings + expanded flag) is saved server-side in the character record and pushed to the client at zone entry. The epic also carries the client-side prerequisites that other epics deferred (action-bar.md OQ-AB-4): Consumable Use client timers, the shared dead flag, client party and chat state, and bag stock from pickups and purchases. Presentation code owns view state only; gameplay truth stays with the server and the owning systems.

## Governing ADRs

| ADR | Decision Summary | Engine Risk |
|-----|-----------------|-------------|
| ADR-008: Combat UI Framework (+ Amendment A1, 2026-11-30) | Painter2D `generateVisualContent` cooldown arc; `SkillBarPresenter` MonoBehaviour with queued inputs; Unity 6.0 USS event names; A1: potion slot state, potion arc, slide/fade animation, layout messages | HIGH |
| ADR-005: HUD UI Framework — UI Toolkit | UIDocument / VisualElement / UXML / USS; no UGUI; USS CI gate; no `VisualElement.transform` setter | HIGH |
| ADR-004: Netcode for GameObjects | Client/server message delivery for cast, use-item and layout messages | MEDIUM |
| ADR-014: Inbound Request Dispatch and Tick Order | `SetActionBarLayout` inbound row (R-OD, no dedup, > 4/s dropped) | LOW |
| ADR-006: Persistence Layer | New nullable `ActionBarLayout` column on the character record (migration, no new table) | LOW |

## GDD Requirements

| TR-ID | Requirement | ADR Coverage |
|-------|-------------|--------------|
| TR-cui-001 | 8 mixed slots, primary + expanded rows, Zone E 292dp footprint | ADR-005, ADR-008 ✅ |
| TR-cui-002 | Cooldown arc 60fps, F-CUI-1 guards, countdown, 8-arc budget | ADR-008 ✅ |
| TR-cui-003 | Expand/collapse slide + fade 160/100ms, guard, persisted flag | ADR-008 A1 ✅ |
| TR-cui-004 | Long-press icon-grid binding menu, select-then-bind, works while dead | ADR-008 ✅ |
| TR-cui-005 | Skill tap pre-checks, optimistic cast, rejection feedback, cooldown chat line | ADR-008 ✅ |
| TR-cui-006 | Potion slots: shared per-type cooldown, stock badge, potion pre-checks, `UseItemRequest`, rejections | ADR-008 A1 ✅ |
| TR-cui-007 | Layout save: record field, load validation / first-fill, `SetActionBarLayout` / `ActionBarLayout` | ADR-006, ADR-014, ADR-004 ✅ (message ids proposed 0xE1A0 / 0xE1A1 — confirm at story readiness) |
| TR-cui-008 | Auto-attack toggle in Zone E above [+] | ADR-005 ✅ |
| TR-cui-009 | Inventory "Edit bar" / "Put on bar" bar editor | **Moved to the Inventory UI epic** (user decision 2026-11-30 — the Inventory screen is not built) |
| TR-cui-010 | Client prerequisites (OQ-AB-4): CUS client timers (D1), dead flag (OQ-DO-3), party state (OQ-PP-4), chat state + local line (OQ-PCP-1), stock from pickups / buys (TD-118) | **Split (user decision 2026-11-30):** the Consumable Use D1 timers are story 005 here; the client message mirror (skills, potions, inventory, dead flag, party, chat) and TD-118 go to a separate **Client State Mirror** epic |

## Sequencing Notes

- TR-cui-010 prerequisites come first: the bar's potion, dead, solo/party and chat behaviour cannot be verified without them. Each may land as its own story here or in the owning system's epic — decide in `/create-stories`.
- TR-cui-007 (server side: column, load step 5b, message handling) is independent of the UI and can go early.
- The client build pipeline is still the shared blocker for on-device evidence (Linux / VPS / iOS build — project status 2026-11-12); UI stories can be verified in the Editor with screenshots until then.
- ADR-008 Engine Compatibility verification items (Painter2D `Arc` signature; USS `opacity` / `translate` transitions on iOS Metal) must be checked in the first story that touches them.

## Definition of Done

This epic is complete when:
- All stories are implemented, reviewed, and closed via `/story-done`
- All acceptance criteria from `design/gdd/combat-ui.md` (AC-CUI-1..22), `design/ux/action-bar.md` (AC-AB-01..17) and the layout-save quick spec are verified (AC-INVS-19, the bar editor, moved to the Inventory UI epic; AC-AB-14 is verified there)
- All Logic and Integration stories have passing test files in `tests/`
- All Visual/Feel and UI stories have evidence docs with sign-off in `production/qa/evidence/`

## Next Step

All 10 stories Complete (001–009, 007b). Epic closed 2026-12-03 with deferrals (user decision): see AC Coverage below. Open: TD-122, TD-124 (iOS build), TD-126 (AC-CUI-16, no owning epic), TD-127 (end-to-end checks — Client State Mirror epic, still to create).

## Stories

*Created 2026-11-30 (`/create-stories`, lean — QL-STORY-READY skipped). Client stories build on Foundation views + the DevHarness (ADR-012 pattern); real server data reaches the bar through the separate Client State Mirror epic.*

| # | Story | Type | Status | ADR |
|---|-------|------|--------|-----|
| 001 | [Layout types, codec and message ids](story-001-layout-wire-types.md) | Logic | Complete (2026-11-30) | ADR-004, ADR-014 |
| 002 | [Layout persistence — column, load step 5b, save](story-002-layout-persistence.md) | Integration | Complete (2026-11-30) | ADR-006 |
| 003 | [Server layout messages — handler and push](story-003-layout-server-messages.md) | Integration | Complete (2026-11-30) | ADR-014, ADR-004 |
| 004 | [Action slot state model and client views](story-004-action-slot-state-model.md) | Logic | Complete (2026-11-30) | ADR-008 A1 |
| 005 | [Client potion cooldown timers and prediction](story-005-potion-client-cooldowns.md) | Logic | Complete (2026-11-30) | ADR-008 A1 |
| 006 | [Tap pipeline and layout send debounce](story-006-tap-pipeline.md) | Logic | Complete (2026-11-30) | ADR-008 A1 |
| 007 | [Action bar presenter and layout](story-007-action-bar-presenter.md) | UI | Complete (2026-12-02) | ADR-008, ADR-005 |
| 007b | [Action bar taps and feedback](story-007b-action-bar-feedback.md) | UI | Complete (2026-12-02) | ADR-008, ADR-005 |
| 008 | [Long-press and icon-grid binding menu](story-008-binding-menu.md) | UI | Complete (2026-12-03) | ADR-008, ADR-005 |
| 009 | [Auto-attack toggle](story-009-auto-attack-toggle.md) | UI | Complete (2026-12-03) | ADR-005 |

Order: 001 → 002 → 003 (server), 004 → 005 → 006 → 007 → 007b → 008, and 007 → 009 (client; 007b split from 007 at readiness 2026-12-02). The two tracks are independent after 001. Story 007's 8-arc perf gate needs a device profile once the iOS build exists.

## AC Coverage (epic close, 2026-12-03)

| AC | Covered by | Status |
|---|---|---|
| AC-CUI-1, AC-AB-01 | Story 007 AC-1, Story 009 (toggle) — harness rect logs | Verified |
| AC-CUI-2 | Story 007 AC-4 | Verified |
| AC-CUI-4, 5, 7; AC-AB-08, 10 | Story 008 (+ 007b AC-1 drag) | Verified (two-finger / Control Center rows → TD-124) |
| AC-CUI-10, 11, 12, 13, 14, 15, 19, 20; AC-AB-05, 06, 07, 12 | Story 006 (unit) + Story 007b (harness) | Verified |
| AC-CUI-22; AC-AB-03, 04 | Stories 005, 006, 007, 007b | Verified |
| AC-AB-09 | Story 004 (unit) | Verified |
| AC-AB-13, 15 | Story 009 | Verified |
| AC-AB-16 | Stories 007, 007b, 009 (sizes, Reduce Motion) | Verified (VoiceOver labels deferred, story 009 review) |
| Layout-save quick spec ACs | Stories 001, 002, 003 (tests), 006 (debounce) | Verified |
| AC-CUI-3, AC-AB-11 | Story 002 (server first-fill, tests) | Client end-to-end → TD-127 |
| AC-CUI-6, AC-CUI-18, AC-AB-17 | Stories 002, 003 (server, tests) | Client end-to-end → TD-127 |
| AC-CUI-8, AC-CUI-9, AC-CUI-21 | Stories 004, 007 (unit + harness) | Real server data → TD-127 |
| AC-CUI-17, AC-AB-02 | Story 006 (unit), 007b (harness) | Device → TD-127 / TD-124 |
| AC-CUI-16 | — (HUD chat panel composition) | No owning epic → TD-126 |
| AC-AB-14 | Inventory UI epic | Moved (user decision 2026-11-30) |
