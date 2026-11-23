# Story 007: Buy Failure and Refund Paths

> **Epic**: NPC Shop
> **Status**: Complete
> **Layer**: Feature
> **Type**: Integration
> **Estimate**: 7 h (revised at readiness 2026-11-23 from 4 h: two retry loops, about 10 branches, test-double extension)
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/npc-shop.md` — CR-SHOP-5 steps 9d–9e, Edge Cases (Inventory full / PickupRequest failure, Session flag / zone change during transaction)
**Requirement**: `TR-shop-003`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-001 Decision 3, Amendment A2 + addendum (store-first refund, `OutcomeUnknown`, idempotent `BeginPurchase`)
**ADR Decision Summary**: `BeginPurchase` failure → in-memory refund only. Grant failure → `RefundPurchase` (store first, cap-safe balance + total, version + 1) then `AddGold(CompensatingRefund)` only on success. `OutcomeUnknown` → retry the same call, touch nothing. A failed refund keeps the record for reconnect and logs a critical alert.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A.

**Control Manifest Rules (this layer)**:
- Required: refund store first (ADR-001 A2); on `OutcomeUnknown` no compensation and no memory change, retry same arguments (A2 addendum 2)
- Forbidden: crediting memory before `RefundPurchase` succeeds

---

## Decisions (readiness 2026-11-23)

- **D1 Failure reply**: every failure branch that replies sends `RejectedInventoryFull` (the GDD has no server-error code; no new wire message). Known UX gap: the client shows "inventory full" for a store failure.
- **D2 Retry bound**: `PURCHASE_WRITE_ATTEMPTS = 5` (total attempts, first call included), a public constant on `NpcShopService`, used separately by the `BeginPurchase` loop and the `RefundPurchase` loop. Each retry is started from the completion callback, so it runs on a later tick. The ADR says "until a definite result"; the bound is a server-side safety stop, and its exhaustion is a critical log, not a compensation.
- **D3 Outcome classification** (both loops): definite failure = `TickTaskStatus.Completed` with value `DatabaseError` (Begin: `PendingPurchaseResult.DatabaseError`; Refund: `CharacterSaveResult.DatabaseError` or `CharacterNotFound`). Unknown = `Completed` with `OutcomeUnknown`, or status `TimedOut`, `Faulted` or `Cancelled` → retry. A synchronous throw from the retry call itself counts as an unknown attempt. This covers the Story 006 review question on a timed-out `BeginPurchase` that commits late: the retry reuses the same `requestId`, and the idempotent `BeginPurchase` (A2 addendum 3) returns the existing record's id.
- **D3 amendment (`/code-review` 2026-11-23, user "fix all")**: a `DatabaseError` on a retry (after any unknown attempt) is treated as unknown for both loops: an earlier attempt may have committed, so no in-memory refund; retry, then exhaustion. This is stricter than ADR-001 A2 addendum 4, which accepted a compensation after a later definite error. A synchronous throw on a retry is tracked as a faulted task, so it is handled on the next tick (a throwing store cannot burn every attempt in one tick). If `Track` itself throws after the store call, the write may still commit: critical `BuyPurchaseWriteUntracked`, no memory change, `RejectedInventoryFull`. If `Pickup` throws after the record exists: critical `BuyGrantThrew`, no refund (grant state unknown; the record stays for reconnect), cached `RejectedInventoryFull` — never `Abandon`, so a repeat cannot debit twice. `Compensate` never throws (an `AddGold` exception is logged as `BuyCompensationFailed`).
- **D4 Cache**: every branch that sends a reply calls `ShopRequestCache.Complete` (through `Reply`), so a repeat of the same `requestId` gets the cached rejection and never debits again. Only the no-reply branches of AC-7 `Abandon`.
- **D5 Refund values**: when the refund starts, read the current state with `ICurrencyStateRestore.TryGetState` (not the post-debit `BalanceAfter`: other gold changes can land between ticks), compute `goldBalance = min(balance + totalCost, GOLD_CAP)` (F-CS-1) and `goldVersion = version + 1`, and freeze both for every retry of that refund. If `TryGetState` fails at that point → AC-4 path (no store call, record kept, critical log, `RejectedInventoryFull`).

---

## Acceptance Criteria

- [x] **AC-1 Inventory full**: 20 slots full with no stack room → after the debit and `BeginPurchase` Success, `IInventoryService.Pickup` fails → `RefundPurchase(purchaseId, charId, goldBalance, goldVersion)` with the D5 values → on `Success`, `AddGold(charId, totalCost, CompensatingRefund)` → `RejectedInventoryFull` (cache Completed); final balance = prior, bag unchanged, record gone (AC-NS-15). Call order: `TrySpendGold`, `BeginPurchase`, `Pickup`, `RefundPurchase`, `AddGold`. No `CompletePurchase`, no `BuyResult`.
- [x] **AC-2 Begin failure**: `BeginPurchase` → `Completed` + `DatabaseError` → `AddGold(totalCost, CompensatingRefund)` in memory, no `RefundPurchase`, no `Pickup`, `RejectedInventoryFull` (D1, cache Completed), balance = prior.
- [x] **AC-3 Unknown outcome**: `BeginPurchase` or `RefundPurchase` → unknown (D3) → the same call is retried with identical arguments (Begin: same record / `requestId`, balance, version; Refund: same `purchaseId` and frozen D5 values) on a later tick, with no currency call and no inventory call in between, until a definite result; then the normal path continues (Begin Success → grant; Refund Success → `AddGold`). After `PURCHASE_WRITE_ATTEMPTS` (5) unknown attempts: no memory change, one critical log (`BuyBeginPurchaseExhausted` / `BuyRefundExhausted`) with charId, requestId, purchaseId (Refund), totalCost, attempts and the last outcome, then `RejectedInventoryFull` (cache Completed). Begin exhausted: gold stays debited; if the record committed, the next reconnect refunds it (Story 008), otherwise the log is the manual-remediation trail.
- [x] **AC-4 Refund failure**: `RefundPurchase` → definite failure (D3: `DatabaseError` or `CharacterNotFound`), or `TryGetState` fails before the refund (D5) → no `AddGold`, one critical log (`BuyRefundFailed`) with charId, purchaseId, totalCost and the result, record kept (reconnect refunds it, Story 008), `RejectedInventoryFull` (cache Completed).
- [x] **AC-5 Zone change mid-buy**: the session closes (`NpcInteractionSessionTracker.NotifyZoneTransition`, TTL, or `NotifySessionEnded`) after the debit and before the grant → the buy still completes or refunds by the rules above, with no session re-check in the continuation; final balance = prior when the grant fails (AC-NS-36). A session close before the request is handled → `RejectedNoNPCSession`, no debit.
- [x] **AC-6 Partial pickup**: pickup is atomic; a quantity that only partly fits (room for 3 of 5) takes the AC-1 path (no partial grant, bag unchanged).
- [x] **AC-7 Debit with no record** (Story 006 review question 1): `BuyGoldStateMissing` (`TryGetState` fails right after `TrySpendGold`) and `BuyBeginPurchaseThrew` (synchronous throw from `BeginPurchase`, nothing queued) → `AddGold(totalCost, CompensatingRefund)` in memory at once (nothing durable exists, so it is safe), error log, cache `Abandon`, no reply; the throw case still rethrows. Balance = prior.
- [x] **AC-8 Compensating AddGold fails** (GDD Edge Cases): `AddGold(CompensatingRefund)` after `RefundPurchase` Success (AC-1) or after a definite Begin failure (AC-2) or in AC-7 returns a failure → one critical log (`BuyCompensationFailed`) with charId, totalCost and the `GoldMutationError` code, flagged for manual remediation; the AC-1/AC-2 branches still send `RejectedInventoryFull` (cache Completed). Nothing is retried.

---

## Implementation Notes

- Extend Story 006's per-purchase `PurchaseInFlight` object with the failure branches (attempt counters, frozen refund values, purchaseId); no shared mutable state between characters. These branches replace Story 006 AC-5b (interim: error log + `Abandon`, no reply) and the interim `BuyBeginPurchaseFailed` / `BuyGrantFailed` logs.
- Story 006 review question 1 → AC-7. Question 2 (timed-out `BeginPurchase` that may commit later) → D3: covered by the same-`requestId` retry and idempotent `BeginPurchase`.
- Zone change mid-buy: the session flag is read only at step a; the async continuation must not re-check it (refund obligation survives session closure).
- `RefundPurchase` returning `Success` for a record that no longer exists (an earlier unknown attempt already committed) is a correct single refund: credit memory once.
- Residual risk (accepted, ADR-001 A2 addendum 4): memory can change while a refund retries across ticks, so the stored balance may briefly lag memory; the next queued `SaveSession` writes the current value.
- `CompletePurchase` keeps Story 006's behaviour (`COMPLETE_PURCHASE_ATTEMPTS = 2`, then error log); not changed here.
- **Test seam**: extend `ScriptedPurchasePersistence` (`tests/EditMode/NpcShop/NpcShopTestDoubles.cs`) — `RefundPurchase` currently throws `NotSupportedException`; give it a recorded-call list (`Refunds`: purchaseId, charId, goldBalance, goldVersion), a scripted result queue (`RefundResults`), and fault / throw queues like `CompleteFaults` / `CompleteThrows`; Begin needs a scripted result queue for retries (`OutcomeUnknown`, then `Success`) and fault / timeout support. Use the real in-memory store for AC-1 (record gone) and the existing `RecordingInventoryDecorator` for pickup failure. Rewrite the "AC-5b: interim failure branches" block in `tests/EditMode/NpcShop/NpcShop_Buy_tests.cs` (line ~736) as the new failure tests, or move it to the new file.

---

## Out of Scope

- Story 008: reconnect refunds of records left by AC-3 (Begin exhausted) and AC-4
- A dedicated server-error rejection message (D1)
- Changing `CompletePurchase` retry behaviour (Story 006 AC-5)

---

## QA Test Cases

*Refined at `/story-readiness` 2026-11-23.*

- **AC-1**: full bag → call order on the fakes: `TrySpendGold`, `BeginPurchase`, `Pickup`, `RefundPurchase`, `AddGold`; refund args = current balance + total (clamped), version + 1; balance and bag unchanged; record gone; reply `RejectedInventoryFull`; repeat of the same `requestId` → cached rejection, no second debit. Balance near `GOLD_CAP` → refund balance clamped.
- **AC-2**: Begin → `DatabaseError` → `AddGold` once, no Refund call, no Pickup, balance = prior, `RejectedInventoryFull`.
- **AC-3**: Begin → `OutcomeUnknown`, `OutcomeUnknown`, `Success` → three calls with identical arguments, no currency call between them, then the happy path. Same for Refund (`OutcomeUnknown` then `Success` → one `AddGold`). `TimedOut` and `Faulted` statuses → retried. Five unknown results → critical log, no memory change, `RejectedInventoryFull`, no sixth call.
- **AC-4**: Refund → `DatabaseError` → `AddGold` count 0, record present, one critical log, `RejectedInventoryFull`. Same for `CharacterNotFound`.
- **AC-5**: debit, then `NotifyZoneTransition`, then failing pickup → balance = prior; close before handling → `RejectedNoNPCSession`, no debit.
- **AC-6**: bag with room for 3 of 5 → refund path, bag unchanged.
- **AC-7**: state missing after spend → `AddGold` once, balance = prior, no store call, no reply, entry abandoned; Begin throws synchronously → `AddGold` once, exception rethrown, no reply.
- **AC-8**: `AddGold` fails after Refund Success → one critical log with the error code, `RejectedInventoryFull`.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/NpcShop/NpcShop_BuyFailure_tests.cs` — must exist and pass; Story 006 AC-5b tests in `NpcShop_Buy_tests.cs` rewritten or removed

**Status**: [x] Created 2026-11-23 — 42 cases after `/code-review` fixes, passing; Story 006 AC-5b tests and the Pickup-throw test moved out of `NpcShop_Buy_tests.cs` (44 cases remain); full EditMode `-testCategory "!Database"` 8936/8936

---

## Dependencies

- Depends on: Story 006 (Complete)
- Unlocks: Stories 008, 010

---

## Completion Notes

**Completed**: 2026-11-23
**Criteria**: 8/8 passing, all automated (`tests/EditMode/NpcShop/NpcShop_BuyFailure_tests.cs`, 42 cases); full EditMode `-testCategory "!Database"` 8936/8936
**Deviations** (advisory):
- D3 amendment (`/code-review`): a `DatabaseError` after an unknown attempt is treated as unknown (no in-memory refund), stricter than ADR-001 A2 addendum 4. Worth a note in ADR-001 when it is next amended.
- `PURCHASE_WRITE_ATTEMPTS = 5` is a code constant (server safety bound, like `COMPLETE_PURCHASE_ATTEMPTS`), not data-driven.
**Scope**: plus `tests/EditMode/Integration/EnhancementSystem/EnhancementTestDoubles.cs` (`RecordingInventoryDecorator.OnPickup` hook, test-only)
**Test Evidence**: Integration — `tests/EditMode/NpcShop/NpcShop_BuyFailure_tests.cs`
**Code Review**: Complete (`/code-review` 2026-11-23, CHANGES REQUIRED → fixed); QL-TEST-COVERAGE and LP-CODE-REVIEW skipped (lean)
