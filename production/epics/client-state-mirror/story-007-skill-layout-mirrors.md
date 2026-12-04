# Story 007: Skill State and Action-Bar Layout Mirrors

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

## Context

**GDD**: `design/gdd/combat-ui.md` (CR-CUI cooldown arc, unlocks, layout), `design/gdd/skill-system.md` CR-SK-12 / CR-SK-23; quick spec action-bar-layout-save; TD-127 rows AC-CUI-3, 6, 8, 9, 18, 21, AC-AB-11, 17
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (mirror implements the Foundation view), ADR-008 (cooldown updates enqueued, drained in `Update`)
**ADR Decision Summary**: The skill view's dynamic half (unlocked, cooldown expiry) and the server layout come from server messages; the presenter's prediction (`ISkillCooldownPrediction`) stays in Combat UI code.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#.

**Control Manifest Rules (this layer)**:
- Required: absolute expiry ticks as sent (CR-SK-12); no client-side recomputation
- Forbidden: the mirror changing the layout on its own (layout edits go out through story 004's sender)

---

## Acceptance Criteria

- [ ] **Snapshot**: `SkillCooldownSnapshot` (0xE150) sets unlocked flags and cooldown expiry for every listed skill; `HasCooldownData` is true for them afterwards; skills not listed read locked / no data.
- [ ] **Update**: `SkillCooldownUpdate` (0x030A) and `SkillCastResult` (0x0309) set the skill's expiry tick (accepted cast or OnCooldown rejection); an older tick than the stored one is ignored (stale guard; settle the rule at readiness against `StaleDiscardComparer`).
- [ ] **Unlock**: `SkillUnlockNotification` (0xE151) sets the skill unlocked in the same drain, so S2 and S6 can flip in one frame (AC-CUI-21).
- [ ] **Cast result to presenter**: the cast result (accepted / rejection code) is exposed to the tap pipeline so it can revert prediction and show feedback (the hook the harness fakes today; name settled at readiness).
- [ ] **Layout**: `ActionBarLayoutMessage` (0xE1A1) replaces `ILocalActionBarView.Layout` and raises `LayoutChanged` once; `LocalActionBarLayout` wraps this view unchanged.
- [ ] **Zone entry reset**: cooldown data and unlocks cleared on entry; the layout is kept until the new one arrives (settle at readiness against AC-CUI-6 / 18).

---

## Implementation Notes

- The server half is Combat UI stories 002–003 (layout first-fill, persistence) and Skill System stories.
- `IClientTickClock` (story 012) gives the presenter the current server tick from `_lastServerTick`.

---

## Out of Scope

- Story 005: static skill data.
- Story 012: wiring to the presenter.

---

## QA Test Cases

- **AC Snapshot**: snapshot with S1 unlocked expiry 100 and S2 locked → `IsUnlocked(S1)`, `GetCooldownExpiryTick(S1)` 100, `IsUnlocked(S2)` false.
- **AC Update**: update 150 → 150; then 120 → stays 150.
- **AC Unlock**: two notifications in one drain → both unlocked after the drain, one change notification per drain if the view has one.
- **AC Layout**: message → `Layout` equal to decoded, `LayoutChanged` raised once.
- **AC Reset**: entry → no cooldown data.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/SkillLayoutMirror_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001, Story 005
- Unlocks: Story 012
