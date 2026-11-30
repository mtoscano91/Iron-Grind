# Story 004: Action Slot State Model, Cooldown Fraction and Client Views

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete
> **Layer**: Presentation (Foundation code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: 3–4 h (set at `/story-readiness` 2026-11-30: pure state function, skill + potion fractions, 7 interfaces with fakes, ~6 table-driven test groups)

## Context

**GDD**: `design/gdd/combat-ui.md` States and Transitions (skill + potion), F-CUI-1 (skill + potion line, wrap guard), CR-CUI-2, CR-CUI-4, CR-CUI-20, EC-CUI-3, EC-CUI-8; `design/ux/action-bar.md` States & Variants
**Requirement**: `TR-cui-001`, `TR-cui-002`, `TR-cui-006`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008: Combat UI Framework (+ Amendment A1); ADR-012 client/foundation split (control manifest)
**ADR Decision Summary**: `SkillBarState` / slot state are structs; A1: 8 `ActionSlotState` entries (Skill / Potion / Empty). Presenters read Foundation view interfaces; actions go out through request-sender interfaces.

**Engine**: Unity 6.3 LTS | **Risk**: LOW (pure C#)
**Engine Notes**: No Unity API in this story.

**Control Manifest Rules (this layer)**:
- Required: `SkillBarState` and slot state are `struct` types (zero allocation on copy)
- Required: views and senders declared in Foundation; client implementations live in `IronGrind.Client` (later, Client State Mirror epic)
- Forbidden: game state owned by UI — the model derives state from view inputs only

---

## Acceptance Criteria

- [x] A pure function derives each slot's state — Empty, Locked, Ready, OnCooldown, OutOfStock, OutOfStockOnCooldown, Disabled — from the layout and view inputs (skill unlocked + `cooldownExpiryTick` + `clientCurrentTick` + per-skill cooldown-data flag; potion stock + effect-type timer; dead flag), matching combat-ui.md States table; Disabled overrides all for taps.
- [x] Skill fraction implements F-CUI-1 exactly: `CooldownTicks == 0` → no overlay; expired → hidden; signed subtraction; `remainingTicks > CooldownTicks × 2` → Ready + warning; clamp01.
- [x] Potion fraction = `EffectTypeCooldownRemaining / EffectTypeCooldownDurationAtUse` (clamp01; ≤ 0 → hidden); every slot of one effect type gets the same fraction.
- [x] Countdown seconds: skill `ceil(remainingTicks / 20)`, potion `ceil(remaining)`; hidden at fraction 0.
- [x] Duplicate skill / potion bindings produce identical state (EC-CUI-3, CR-CUI-4).
- [x] Before `SkillCooldownSnapshot` arrives every unlocked skill slot is Ready (CR-CUI-20).
- [x] Foundation interfaces exist: a local action bar view (layout + change event), skill state view (incl. per-skill `HasCooldownData(SkillID)`, false until this zone session's `SkillCooldownSnapshot` or a `SkillCooldownUpdate` / optimistic cooldown for that skill is recorded — changed from a single `HasCooldownSnapshot` flag at /story-done 2026-11-30, see Completion Notes), potion state view (timers, durations, stock), dead-state view, `ISkillCastRequestSender`, `IUseItemRequestSender`, `IActionBarLayoutSender`; plus fakes in tests.

---

## Implementation Notes

- Working names from ADR-012 style: `ILocalActionBarView`, `ILocalSkillStateView`, `ILocalPotionStateView`, `ILocalDeathStateView`. Keep them minimal — only what the bar reads.
- F-CUI-1 lives as a static in Foundation (one copy; the server does not need it, but the control manifest's "client formula in Foundation" rule applies).

---

## Out of Scope

- Story 005: the potion timers themselves; Story 006: tap pipeline; Story 007: rendering.

---

## Performance

Pure struct math, zero heap allocation per call (no LINQ, no boxing, no closures); called 8× per frame. No other performance impact.

---

## QA Test Cases

- **AC-1 States**: table-driven — one case per row of combat-ui.md States (incl. potion stock 0 + timer > 0 → OutOfStockOnCooldown; dead → Disabled over OnCooldown).
- **AC-2 F-CUI-1**: Stab cast at 4000, CooldownTicks 40, now 4020 → 0.5; now 4040 → hidden; CooldownTicks 0 → no overlay; expiry 4,294,967,290, now 10 (client tick wrapped, EC-CUI-8) → Ready + warning; expiry 10, now 4,294,967,290 → Ready, no warning (caught by the expired guard); now < cast tick by 2 (client lag) → 1.0.
- **AC-3 Potion**: HP timer 18 s of 30 → 0.6 on an HP Small and an HP Medium slot; MP slot 0.
- **AC-4 Countdown**: 39 ticks → "2"; 20 → "1"; 0.2 s → "1"; 0 → hidden.
- **AC-5 Duplicates**: same skill in S1 and S8 → equal states each frame.
- **AC-6 Cold start**: no snapshot yet + expiry in the future → Ready.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/CombatUI/ActionSlotState_tests.cs` — must exist and pass

**Status**: [x] Created and passing (50 tests; suite !Database 9524/9525 on 2026-11-30, the one failure is the unrelated flaky TickLoop_CommitBeforeBroadcast test, 14/14 when re-run alone)

---

## Dependencies

- Depends on: Story 001 (layout types)
- Unlocks: Story 005, Story 006, Story 007

---

## Completion Notes
**Completed**: 2026-11-30
**Criteria**: 7/7 passing (all automated; none deferred)
**Deviations**: ADVISORY — AC-7 originally named one global `HasCooldownSnapshot` flag; implemented as per-skill `ILocalSkillStateView.HasCooldownData(SkillID)`, because a single flag would ignore a `SkillCooldownUpdate` or Story 006 optimistic cooldown that arrives before the snapshot (EC-CUI-4). CR-CUI-20 cold-start behaviour unchanged. AC-1 and AC-7 reworded to match.
**Test Evidence**: Logic — `tests/EditMode/CombatUI/ActionSlotState_tests.cs` (50 tests)
**Code Review**: Complete (`/code-review` 2026-11-30, all fixes applied); lean mode, QL-TEST-COVERAGE and LP-CODE-REVIEW gates skipped
**Scope note**: `tests/EditMode/Architecture/AssemblyBoundaryLists.cs` gains 11 SharedAllowList entries for the new Foundation types.
