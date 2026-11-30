# Story 005: Client Potion Cooldown Timers and Prediction

> **Epic**: Combat UI (Action Bar)
> **Status**: Ready
> **Layer**: Presentation (Foundation / Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27

## Context

**GDD**: `design/gdd/consumable-use-system.md` Rule 3 Steps 2 and 6b, Rule 5 (11–13, `HPCooldownDurationAtUse` / `MPCooldownDurationAtUse`), EC-1, EC-2, EC-9, EC-15; `production/epics/consumable-use/EPIC.md` D1
**Requirement**: `TR-cui-006`, `TR-cui-010` (the Consumable Use D1 part)
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008 Amendment A1 item 1 (cooldown timers stay in Consumable Use client code; the presenter reads them)
**ADR Decision Summary**: The client keeps two predicted timers; the server stays authoritative and its rejection clears the prediction.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Tick the timers from an injectable clock (no `Time.deltaTime` inside the logic).

**Control Manifest Rules (this layer)**:
- Required: implements the `ILocalPotionStateView` timer part (story 004); deterministic tests with an injected clock
- Forbidden: changing stock on prediction (stock changes only on `UseItemResult`)

---

## Acceptance Criteria

- [ ] On a potion use (predict): the effect type's timer = that item's `CooldownSeconds` and `DurationAtUse` = the same value; the other type is untouched.
- [ ] Timers count down with the clock; `<= 0` → 0 (guard, not `== 0`).
- [ ] `UseItemRejected` for a pending request clears that type's timer to 0 (any reason).
- [ ] `UseItemResult` keeps the timer and sets the item's stock to `newInventoryQuantity`; a late result for a slot already Out of stock still applies the HP / MP value path (EC-15) — stock only here.
- [ ] Zone entry (incl. same-zone reconnect) resets both timers to 0.
- [ ] A second use of the same type while its timer > 0 is refused locally (EC-1) — returns "on cooldown" to the caller without sending.
- [ ] Pending requests are matched by `requestId`; the counter resets per zone entry (CUS epic D3).

---

## Implementation Notes

- This is the client half Consumable Use deferred (D1). Put the logic in Foundation or `IronGrind.Client` per ADR-012 (logic without Unity in Foundation; message receiving belongs to the Client State Mirror epic, which will call these methods).
- Inputs are method calls (`Predict`, `OnResult`, `OnRejected`, `OnZoneEntry`, `Tick`), so the mirror can wire them later and tests drive them now.

---

## Out of Scope

- Receiving the messages from the network (Client State Mirror epic); the tap pre-checks (story 006).

---

## QA Test Cases

- **AC-1 Predict**: HP Medium used (30 s) → HP timer 30, DurationAtUse 30, MP 0.
- **AC-2 Tick**: advance 29.99 s → 0.01; advance 0.02 → 0 (not negative).
- **AC-3 Rejected**: predicted, then `UseItemRejected(RejectedOnCooldown)` → HP 0.
- **AC-4 Result**: `UseItemResult(newInventoryQuantity = 0)` → stock 0, timer kept.
- **AC-5 Zone entry**: timers 15 / 25 → 0 / 0.
- **AC-6 Double tap**: two uses in one frame → one request, second refused.
- **AC-7 Matching**: result with an unknown requestId → ignored, logged.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/CombatUI/PotionClientCooldown_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 004
- Unlocks: Story 006
