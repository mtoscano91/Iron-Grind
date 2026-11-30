# Epic: Combat UI (Action Bar)

> **Layer**: Presentation
> **GDD**: design/gdd/combat-ui.md (Approved 2026-11-30)
> **UX spec**: design/ux/action-bar.md (Approved 2026-11-30); inventory bar editor in design/ux/inventory-screen.md (AC-INVS-19)
> **Quick spec**: design/quick-specs/action-bar-layout-save-2026-11-30.md (layout save)
> **Architecture Module**: Presentation → Combat UI (`docs/architecture/architecture.md`)
> **Status**: Ready
> **Stories**: Not yet created — run `/create-stories combat-ui`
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
| TR-cui-009 | Inventory "Edit bar" / "Put on bar" bar editor | ADR-005 ✅ |
| TR-cui-010 | Client prerequisites (OQ-AB-4): CUS client timers (D1), dead flag (OQ-DO-3), party state (OQ-PP-4), chat state + local line (OQ-PCP-1), stock from pickups / buys (TD-118) | Per owning system's ADRs (ADR-004 delivery); no new decision |

## Sequencing Notes

- TR-cui-010 prerequisites come first: the bar's potion, dead, solo/party and chat behaviour cannot be verified without them. Each may land as its own story here or in the owning system's epic — decide in `/create-stories`.
- TR-cui-007 (server side: column, load step 5b, message handling) is independent of the UI and can go early.
- The client build pipeline is still the shared blocker for on-device evidence (Linux / VPS / iOS build — project status 2026-11-12); UI stories can be verified in the Editor with screenshots until then.
- ADR-008 Engine Compatibility verification items (Painter2D `Arc` signature; USS `opacity` / `translate` transitions on iOS Metal) must be checked in the first story that touches them.

## Definition of Done

This epic is complete when:
- All stories are implemented, reviewed, and closed via `/story-done`
- All acceptance criteria from `design/gdd/combat-ui.md` (AC-CUI-1..22), `design/ux/action-bar.md` (AC-AB-01..17), the layout-save quick spec, and `design/ux/inventory-screen.md` AC-INVS-19 are verified
- All Logic and Integration stories have passing test files in `tests/`
- All Visual/Feel and UI stories have evidence docs with sign-off in `production/qa/evidence/`

## Next Step

Run `/create-stories combat-ui` to break this epic into implementable stories.
