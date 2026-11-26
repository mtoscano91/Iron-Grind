# Story 004: Use Request — Rejection Paths and Auto-Attack Independence

> **Epic**: Consumable Use
> **Status**: Complete (2026-11-26)
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06
> **Estimate**: 3 h (user decision 2026-11-26 at readiness; most rejection paths already exist from Story 003)

## Context

**GDD**: `design/gdd/consumable-use-system.md` Rule 3 Step 4 and 6b, Rule 4 note (items without `ConsumableData`), Rule 7, EC-8, EC-14, F-CUS-2 MaxMP = 0 guard
**Requirement**: `TR-cus-001`, `TR-cus-006`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: The request is handled in the dispatch step of the tick, before simulation; it has no effect on the auto-attack schedule, which runs in the simulation step.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C#.

**Control Manifest Rules (this layer)**:
- Required: validation in the GDD's order; every read of `ConsumableData` null-checked first (Rule 4 note)
- Forbidden: consuming an item or starting a cooldown before every check has passed

---

## Acceptance Criteria

Every rejection below sends `UseItemRejected { requestId, reason }`, calls neither `ConsumeItem` nor a regen method, and starts no cooldown; the first failing check in GDD order wins.

- [ ] **AC-1 Dead**: death state `Dead` or `Respawning` → `CharacterDead`, checked before anything else (AC-CUS-09, EC-8) — including when the item is missing and a cooldown is active.
- [ ] **AC-2 No item**: `HasItem(itemId)` false → `RejectedNoItem`, inventory unchanged (AC-CUS-10).
- [ ] **AC-3 Cooldown**: server cooldown for the item's EffectType active → `RejectedOnCooldown`, inventory unchanged (AC-CUS-26).
- [ ] **AC-4 Invalid item (Step 4d)**: an item with `ConsumableData == null` (an Enhancement Scroll), a weapon record (`ConsumableData == null`), or `EffectMagnitude ≤ 0` (test-authored record) → `RejectedInvalidItem`; the scroll stays in the bag.
- [ ] **AC-5 No pool (Step 4e)**: `GetEffectiveStat(MaxMP) = 0` and a RestoreMP item → `RejectedInvalidTarget`; same rule for MaxHP / RestoreHP (AC-CUS-27, EC-14).
- [ ] **AC-6 Quantity**: `quantity ≠ 1` → `ServerError` (wire GDD; user decision 2026-11-26 at Story 001 readiness); nothing consumed.
- [ ] **AC-7 Auto-attack untouched (restated AC-CUS-19)**: with auto-attack on and a pending next attack, a successful use and a rejected use leave the auto-attack toggle, target and next-attack timing exactly as before (Rule 7). State read through the existing `AutoAttackCombatSystem` accessors `GetState` (Idle / CombatActive / OutOfRange / Prohibited — covers the toggle), `GetTarget`, `GetActionTimer`, `GetCycleTicks`; all four equal before and after, and one further `Run` tick advances the action timer by exactly one tick (the GDD's `IAutoAttackScheduler` does not exist; no new accessor).
- [ ] **AC-8a Fault during checks**: the stats fake throws from `GetMaxMP` during Step 4(e) → the request-cache entry is abandoned, the exception is rethrown, no reply is sent, nothing is consumed and no cooldown starts; the same `requestId` sent again runs the handler again (user decision 2026-11-26: split AC-8 to match the Story 003 code).
- [ ] **AC-8b Fault after consume**: an exception once `ConsumeItem` has started → `UseItemFailedDuringExecution` logged, `ServerError` cached and sent, rethrown; a retry replays the cached reply and consumes nothing. Already covered by Story 003's test (`ConsumableUse_Use_tests.cs`); reference it, do not duplicate.

---

## Implementation Notes

- Order (as implemented in Story 003, GDD Step 4 / EC-8): (a) dead / respawning via `IPlayerDeathStateReader`; `quantity != 1` → `ServerError`; (b) `HasItem`; record has `ConsumableData` with EffectType RestoreHP / RestoreMP (needed for (c); null `ConsumableData` or other type → `RejectedInvalidItem`, (c) is never reached); (c) cooldown for that EffectType; rest of (d) (magnitude > 0 and finite, cooldown finite and >= 0) → `RejectedInvalidItem`; **(e) new**: `GetMaxHP` (RestoreHP) / `GetMaxMP` (RestoreMP) `<= 0` → `RejectedInvalidTarget`; only then `ConsumeItem`.
- Add `float GetMaxHP(EntityID entityId)` and `float GetMaxMP(EntityID entityId)` to `IConsumableStats` (effective max, i.e. `GetEffectiveStat(MaxHP / MaxMP)`; the adapter over `CharacterStats` is Story 006). Update the stats fake used by `ConsumableUse_Use_tests.cs` to implement them (default a positive max so Story 003 tests stay green).
- Step 4(e) runs inside the checks block, so an exception there takes the abandon-and-rethrow path (AC-8a).
- AC-7: build a real `AutoAttackCombatSystem` as `AutoAttackCombat_Activation_tests.NewCombat` does; `SetTarget` + `SetAutoAttack(true)`, `Run` until the action timer is mid-cycle, snapshot the four accessors, handle one accepted and one rejected use, compare. `ConsumableUseService` holds no reference to combat.

## Performance

No per-request heap allocation on any rejection path, Step 4(e) included (same reused reply buffer as Story 003).

---

## Out of Scope

- Story 003: the success path, dedup and rate limit.
- Client toasts / slot reset on rejection (presentation, epic D1).

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.* Same fakes as Story 003.

- **AC-1**: Dead + item + no cooldown → `CharacterDead`; Respawning → same; Dead + no item + cooldown active → still `CharacterDead`.
- **AC-2**: empty bag → `RejectedNoItem`; call log empty.
- **AC-3**: start HP cooldown, use HP Small → `RejectedOnCooldown`; count unchanged.
- **AC-4**: scroll in bag → `RejectedInvalidItem`, scroll count unchanged; weapon record in bag → same; magnitude-0 test record → same.
- **AC-5**: MaxMP 0 + MP Small → `RejectedInvalidTarget`, count unchanged, MP cooldown inactive.
- **AC-6**: quantity 0 and 2 → rejected; nothing consumed.
- **AC-7**: real `AutoAttackCombatSystem`, mid-cycle; snapshot `GetState` / `GetTarget` / `GetActionTimer` / `GetCycleTicks`, one success + one rejection, compare → equal; one more `Run` tick → timer advanced by exactly 1.
- **AC-8a**: stats fake throws from `GetMaxMP` → exception propagates, outbox empty, item count and MP cooldown unchanged; same requestId again (fake no longer throws) → handled as new (`RejectedInvalidTarget` or result).
- **AC-8b**: covered by Story 003 (`ConsumableUse_Use_tests.cs`, exception-after-consume test).

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_Rejections_tests.cs` — must exist and pass

**Status**: [x] Created — 23 cases (17 [Test] + 6 [TestCase]), passing (suite 9136/9136, 2026-11-26)

---

## Dependencies

- Depends on: Story 001 (reason enum), Story 002, Story 003 (handler)
- Unlocks: Story 006

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 9/9 passing (AC-8b by Story 003's `test_use_item_exception_after_the_consume_caches_server_error_and_a_retry_consumes_nothing`)
**Deviations** (advisory): Step 4(e) uses `!(max > 0f)`, so NaN max is also `RejectedInvalidTarget` (stricter than `<= 0`; accepted at code review). Test file lives in `tests/EditMode/ConsumableUse/` (project convention) rather than `tests/integration/`.
**Test Evidence**: Integration: `tests/EditMode/ConsumableUse/ConsumableUse_Rejections_tests.cs` (23 cases); full EditMode suite 9136/9136 (13:30:47Z)
**Code Review**: Complete (`/code-review` 2026-11-26, APPROVED WITH SUGGESTIONS, all applied)
