# Story 004: Use Request — Rejection Paths and Auto-Attack Independence

> **Epic**: Consumable Use
> **Status**: Ready
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06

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
- [ ] **AC-4 Invalid item (Step 4d)**: an item with `ConsumableData == null` (an Enhancement Scroll), an item that is not a consumable, or `EffectMagnitude ≤ 0` (test-authored record) → `RejectedInvalidItem`; the scroll stays in the bag.
- [ ] **AC-5 No pool (Step 4e)**: `GetEffectiveStat(MaxMP) = 0` and a RestoreMP item → `RejectedInvalidTarget`; same rule for MaxHP / RestoreHP (AC-CUS-27, EC-14).
- [ ] **AC-6 Quantity**: `quantity ≠ 1` → `ServerError` (wire GDD; user decision 2026-11-26 at Story 001 readiness); nothing consumed.
- [ ] **AC-7 Auto-attack untouched (restated AC-CUS-19)**: with auto-attack on and a pending next attack, a successful use and a rejected use leave the auto-attack toggle, target and next-attack timing exactly as before (Rule 7). The precise state fields are named at readiness from the Auto-Attack Combat code (the GDD's `IAutoAttackScheduler` does not exist).
- [ ] **AC-8 Fault**: an exception inside execution → `ServerError`, the request-cache entry abandoned (retry runs again), error logged.

---

## Implementation Notes

- Order (GDD Step 4): (a) death state via `IPlayerDeathStateReader`; (b) `HasItem`; (c) cooldown for the item's EffectType — requires reading the item first to know its EffectType; if the item record is missing / has no `ConsumableData`, (c) cannot be evaluated: confirm at readiness that a null `ConsumableData` with the item in the bag skips (c) and lands on (d).
- `quantity` check placement (before (a), or after) — decide at this story's readiness; the reason is `ServerError` either way.
- AC-7: find the auto-attack state owner (Auto-Attack Combat epic, `src/ServerLogic/AutoAttackCombat/` or similar) and snapshot it before / after in a composed test; if no read seam exists, add a read-only accessor rather than a scheduler interface.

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
- **AC-4**: scroll in bag → `RejectedInvalidItem`, scroll count unchanged; magnitude-0 test record → same.
- **AC-5**: MaxMP 0 + MP Small → `RejectedInvalidTarget`, count unchanged, MP cooldown inactive.
- **AC-6**: quantity 0 and 2 → rejected; nothing consumed.
- **AC-7**: snapshot auto-attack state, run one success and one rejection, compare → equal.
- **AC-8**: stats fake throws → `ServerError`, then same requestId → handler runs again.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_Rejections_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001 (reason enum), Story 002, Story 003 (handler)
- Unlocks: Story 006
