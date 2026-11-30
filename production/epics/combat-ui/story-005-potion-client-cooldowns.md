# Story 005: Client Potion Cooldown Timers and Prediction

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete
> **Layer**: Presentation (Foundation / Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: 3 h (set at `/story-readiness` 2026-11-30: one pure C# class, one interface signature change, ~8 table-driven test groups)

## Context

**GDD**: `design/gdd/consumable-use-system.md` Rule 3 Steps 2 and 6b, Rule 5 (11–13, `HPCooldownDurationAtUse` / `MPCooldownDurationAtUse`), EC-1, EC-2, EC-9, EC-15; `production/epics/consumable-use/EPIC.md` D1
**Requirement**: `TR-cui-006`, `TR-cui-010` (the Consumable Use D1 part)
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008 Amendment A1 item 1 (cooldown timers stay in Consumable Use client code; the presenter reads them)
**ADR Decision Summary**: The client keeps two predicted timers; the server stays authoritative and its rejection clears the prediction.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Tick the timers from an injectable clock (no `Time.deltaTime` inside the logic). Logging uses `UnityEngine.Debug` like other Foundation code; tests assert it with `LogAssert`.

**Control Manifest Rules (this layer)**:
- Required: implements `ILocalPotionStateView` (story 004); deterministic tests with an injected clock
- Forbidden: changing stock on prediction (stock changes only on `UseItemResult` or `SetStock`)

---

## Acceptance Criteria

- [x] **Use (predict + send)**: `TryUse(ItemID)` returns `Sent`, `OnCooldown` or `InvalidItem`. On `Sent`: the next `requestId` is taken, the effect type's timer = that item's `CooldownSeconds` and `DurationAtUse` = the same value, the request is recorded as pending (`requestId` → effect type), and `IUseItemRequestSender.SendUseItemRequest(requestId, itemId)` is called once; the other type is untouched; stock is not changed. Unknown item, item without `ConsumableData`, or `CooldownSeconds` ≤ 0 / NaN / infinite → `InvalidItem`, nothing sent, no timer, no id consumed.
- [x] **Tick**: `Tick(float deltaSeconds)` counts both timers down; `<= 0` → 0 (guard, not `== 0`); when a timer reaches 0 its `DurationAtUse` is also 0. A negative, NaN or infinite delta is ignored (no change).
- [x] **Rejected**: `OnRejected(requestId, reason)` for a pending request removes the pending entry and, when it is the newest request of its effect type, clears that type's timer and `DurationAtUse` to 0 (any reason); a late rejection of an older request leaves a newer prediction running (changed at `/code-review` 2026-11-30, see Completion Notes). An unknown `requestId` → ignored (no timer change), one warning logged.
- [x] **Result**: `OnResult(requestId, itemId, newInventoryQuantity)` for a pending request keeps the timer, sets the item's stock to `newInventoryQuantity` (also when the stock is already 0 — EC-15), and removes the pending entry. `newResourceValue` is not handled here (HP / MP bars belong to the Client State Mirror). An unknown `requestId` → ignored (no stock change), one warning logged.
- [x] **Zone entry**: `OnZoneEntry()` (incl. same-zone reconnect) resets both timers and both `DurationAtUse` to 0, clears all pending requests, and resets the counter so the next `requestId` is 1 (CUS epic D3). Stock is kept. A result or rejection carrying a pre-entry `requestId` is then unknown and ignored.
- [x] **Double use**: a second `TryUse` of the same effect type while its timer > 0 returns `OnCooldown` without sending (EC-1); a use of the other type is still `Sent`.
- [x] **Stock and view**: the class implements the whole `ILocalPotionStateView`. `GetStock` returns the last value from `OnResult` or `SetStock(ItemID, int)` (the input the Client State Mirror will call for bag totals, TD-118); an item never set reads 0. `GetCooldownRemaining` / `GetCooldownDurationAtUse` return the timers above.

---

## Implementation Notes

- This is the client half Consumable Use deferred (D1). Logic without Unity lives in Foundation: `src/Foundation/CombatUI/PotionClientCooldowns.cs`, namespace `IronGrind.CombatUI`, plus a small `PotionUseOutcome` enum (`Sent`, `OnCooldown`, `InvalidItem`). Add the new public types to the `SharedAllowList` in `tests/EditMode/Architecture/AssemblyBoundaryLists.cs`.
- Constructor takes `IItemDatabase` (for `ConsumableData.CooldownSeconds` and `EffectType`) and `IUseItemRequestSender`.
- **Interface change (story 004 type):** `IUseItemRequestSender.SendUseItemRequest(ItemID)` becomes `SendUseItemRequest(uint requestId, ItemID itemId)` — this class owns the `requestId` counter and the send.
- Inputs are method calls (`TryUse`, `OnResult`, `OnRejected`, `OnZoneEntry`, `SetStock`, `Tick`), so the Client State Mirror can wire the network messages later and tests drive them now.
- Story 006's potion tap runs its own checks first (Empty, Dead, OnCooldown via the view, out of stock, resource full), then calls `TryUse`; `TryUse`'s own `OnCooldown` refusal is the EC-1 safety net for two taps in one frame.

---

## Performance

`Tick` is called every frame and must not allocate; `TryUse` / `OnResult` / `OnRejected` / `GetStock` allocate nothing after warm-up. Pending requests and stock live in dictionaries pre-sized in the constructor; no LINQ, no closures, no boxing (no enum keys through `object`).

---

## Out of Scope

- Receiving the messages from the network and calling these inputs (Client State Mirror epic); bag totals from pickups and purchases (TD-118, Client State Mirror); the tap pre-checks and rejection feedback (story 006); rendering (story 007).

---

## QA Test Cases

- **AC-1 Use**: HP Medium (30 s) → `Sent`, sender called once with requestId 1, HP timer 30, DurationAtUse 30, MP 0, stock unchanged. Unknown item / item without `ConsumableData` / `CooldownSeconds` 0 / NaN → `InvalidItem`, sender not called, next `Sent` still uses requestId 1.
- **AC-2 Tick**: advance 29.99 s → 0.01; advance 0.02 → 0 and DurationAtUse 0 (not negative); delta −1 / NaN → unchanged.
- **AC-3 Rejected**: predicted, then `OnRejected(1, RejectedOnCooldown)` → HP 0, DurationAtUse 0; `OnRejected(99, …)` → nothing changes, one warning.
- **AC-4 Result**: `OnResult(1, item, newInventoryQuantity = 0)` → stock 0, timer kept; stock already 0 before the result → still 0, no error; unknown requestId → stock unchanged, one warning.
- **AC-5 Zone entry**: timers 15 / 25 → 0 / 0; next `TryUse` sends requestId 1; a result for a pre-entry id → ignored, warning; stock kept.
- **AC-6 Double use**: two HP `TryUse` calls in one frame → first `Sent`, second `OnCooldown`, sender called once; an MP use right after → `Sent`.
- **AC-7 Stock**: `SetStock(item, 5)` → `GetStock` 5; never-set item → 0; `OnResult` overwrites a `SetStock` value.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/CombatUI/PotionClientCooldown_tests.cs` — must exist and pass

**Status**: [x] Created and passing (52 tests; suite !Database 9577/9577 on 2026-11-30)

---

## Dependencies

- Depends on: Story 004 (Complete)
- Unlocks: Story 006

---

## Completion Notes
**Completed**: 2026-11-30
**Criteria**: 7/7 passing (all automated; none deferred)
**Deviations**: ADVISORY — AC-3: a rejection clears the timer only when it is for the newest request of that effect type (`_latestRequestId` per type), so a late rejection of an older, locally expired request cannot wipe a newer prediction (`/code-review` fix); AC-3 reworded. ADVISORY — story 004's `IUseItemRequestSender.SendUseItemRequest` now takes `(uint requestId, ItemID itemId)` (planned at readiness; no implementers yet).
**Test Evidence**: Logic — `tests/EditMode/CombatUI/PotionClientCooldown_tests.cs` (52 tests; zero allocation checked with Unity `Is.Not.AllocatingGCMemory()` plus a guard test)
**Code Review**: Complete (`/code-review` 2026-11-30, all fixes applied); lean mode, QL-TEST-COVERAGE and LP-CODE-REVIEW gates skipped
**Scope note**: `tests/EditMode/Architecture/AssemblyBoundaryLists.cs` gains 2 SharedAllowList entries. Tech debt logged: TD-121 (two Consumable Use zero-allocation asserts use `GC.GetAllocatedBytesForCurrentThread`, which reports nothing on Unity Mono).
