# Story 002: Per-Type Cooldown State

> **Epic**: Consumable Use
> **Status**: Ready
> **Layer**: Feature
> **Type**: Logic
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/consumable-use-system.md` Rule 5 (11–13), States and Transitions (Cooldown Timer State), §CooldownSeconds, EC-7, EC-9
**Requirement**: `TR-cus-003`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: Requests are handled on the tick, one at a time per character, so the cooldown check and the cooldown set in the use handler run without interleaving (GDD Atomicity note).

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C#; no `Time.deltaTime` on the server (injectable clock).

**Control Manifest Rules (this layer)**:
- Required: gameplay values data-driven — the duration comes from the item's `ConsumableData.CooldownSeconds`, never a constant in code
- Required: dependency injection over singletons; time injected
- Guardrail: no per-call allocation on the check / set path

---

## Acceptance Criteria

- [ ] **AC-1 Independent types**: per character, an HP and an MP cooldown. Starting HP (duration `d`) leaves MP at 0 and vice versa (Rule 5.11; AC-CUS-14/15 server side).
- [ ] **AC-2 Duration from data**: `Start(charId, effectType, cooldownSeconds)` sets the remaining time to the passed `CooldownSeconds` of the consumed item (Small 20 / Medium 30 / Large 45 read from the item records in tests, not hardcoded).
- [ ] **AC-3 Expiry**: `IsActive` is true while remaining `> 0` and false once remaining `<= 0` (guard `<= 0`, not `== 0`); `Remaining` never reports a negative value.
- [ ] **AC-4 Reset**: `ResetCharacter(charId)` sets both cooldowns to 0 at once (zone entry, EC-9); other characters untouched. `NotifySessionEnded(charId)` drops the character's state.
- [ ] **AC-5 Shared by paths**: the store has no notion of hotbar vs bag — a second start/check of the same EffectType sees the first (EC-7, AC-CUS-12 server side).
- [ ] **AC-6 Not persisted**: the state lives only in memory; nothing reads or writes it from the save (Rule 5.13).

---

## Implementation Notes

- New `src/ServerLogic/ConsumableUse/ConsumableCooldowns.cs` (namespace `IronGrind.ServerLogic.ConsumableUse`).
- **Clock (epic open item 4, decide at readiness)**: wall-clock `Func<double> clockSeconds` (same shape as `ShopRequestCache` / `NpcInteractionSessionTracker`; store the expiry time, compare lazily — no per-tick decrement) vs tick count. Recommendation: wall clock with stored expiry; the GDD's `Time.deltaTime` wording describes the client timer.
- Only `RestoreHP` / `RestoreMP` are valid effect types; anything else is an argument error (the handler validates first).

---

## Out of Scope

- Story 003 / 004: calling the store from the use handler.
- Story 005: wiring `ResetCharacter` to zone entry / reconnect and `NotifySessionEnded` to session release.
- Client cooldown timers and slot states (presentation, epic D1).

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.* Fake clock over a field.

- **AC-1**: start HP 20 s → HP active, MP inactive; start MP → both active; advance 20 s → HP inactive, MP still active.
- **AC-2**: durations read from the HP Small / Medium / Large records → remaining equals each at start.
- **AC-3**: at `+d − 0.001` active; at `+d` inactive; at `+d + 5` inactive, `Remaining == 0`.
- **AC-4**: two characters active; `ResetCharacter(a)` → a both 0, b unchanged; `NotifySessionEnded(a)` then check → inactive, no exception.
- **AC-5**: start HP from one call, `IsActive(HP)` from a second caller → true.
- **AC-6**: structural — the class has no persistence dependency (review check).
- No allocation: warm up, then `GC.GetAllocatedBytesForCurrentThread()` delta over Start / IsActive / Reset → 0.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_Cooldowns_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: None
- Unlocks: Stories 003, 004, 005
