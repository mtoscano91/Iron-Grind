# Story 008: Reconnect Purchase Refunds

> **Epic**: NPC Shop
> **Status**: Complete (2026-11-25)
> **Layer**: Feature
> **Type**: Integration
> **Estimate**: 8 h (was 4 h; raised at readiness 2026-11-25: two async paths, lifecycle edges, `CompleteReAuthSuccess` signature change across ~40 test call sites)
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/networking-session.md` CR-NET-6.4 step 2; `character-persistence.md` CR-CP-12; `npc-shop.md` CR-SHOP-5 note
**Requirement**: `TR-shop-007`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-001 Decision 4, Amendment A2; ADR-011
**ADR Decision Summary**: After the session is accepted and before any gameplay message runs, every `GoldDebited` record of the character is refunded once — store first (`RefundPurchase`), then the memory credit — and logged.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — no engine API involved (server logic, tick completion queue).

**Control Manifest Rules (this layer)**:
- Required: refund store first (A2); reconciliation before gameplay messages (Decision 4); tick never awaits (ADR-011: every async call started and tracked in the same statement, completions on the tick)
- Forbidden: memory credit before the store write

---

## Decisions (readiness 2026-11-25, user "apply all the fixes")

- **D1 Shape.** One shop-agnostic `PendingPurchaseReconciler` (ServerLogic), run by `ZoneEntryAdmission` on both entry paths, before the character can send gameplay requests:
  - **Load path (fresh login).** A new async step between `LoadCharacter` completing and `ApplyLoadedRecord`: `LoadOutstandingPurchases(charId)`, then for each record `RefundPurchase(purchaseId, charId, min(GOLD_CAP, record.GoldBalance + totalCost), record.GoldVersion + 1)`, sequentially, each value computed from the record as updated by the previous refund. On `Success` the loaded `CharacterRecord`'s `GoldBalance` / `GoldVersion` are set to the written values; the record is then applied as today. The applied record **is** the memory credit — no separate `AddGold` (no Currency state exists yet). No entity exists while this runs, so no gameplay request for the character can be processed early (AC-5 by construction).
  - **Re-auth path (token reconnect).** The reconciler runs after `TryBeginReconnect` (session `Reconnecting`) and before `RebindAndComplete`. Refund values come from the live Currency state (`TryGetState`: cap-safe balance + `totalCost`, version + 1, as Story 007 D5), and `AddGold(totalCost, CompensatingRefund)` runs only on `Success`. The new client is not bound yet and the ghost's old connection is closed, so no gameplay request for the character is processed early (AC-5 by construction).
  - `ConnectionStateMachine.CompleteReAuthSuccess` loses its `queryGoldDebitedPurchases` / `markPurchaseRefunded` parameters and its refund loop (reconciliation now runs before it is called; its "handshake gold is post-reconciliation" guarantee holds because the call happens after the reconciler finished). The old AC-3 "reorder the loop" becomes "delete the loop". All callers and tests are updated.
- **D2 Purchases still in flight.** The reconciler takes an in-flight query seam, `IPurchaseInFlightQuery.IsInFlight(CharacterID, uint requestId)`, and skips records it reports in flight (they resolve themselves: grant + `CompletePurchase`, or Story 007 refund; one that ends outstanding is refunded at the next reconnect). Story 008 ships the seam with a "nothing in flight" implementation for tests and default composition; the shop-backed implementation (from `NpcShopService` / `ShopRequestCache` in-flight state) is composed in Story 009 AC-4. **Residual risk:** a purchase still in flight in **another** zone process (zone transfer during a purchase) is not visible to the seam and can be refunded while it completes — record it next to ADR-001 A2 addendum 4 when ADR-001 is next amended.
- **D3 Failures.** Per record, as Story 007 D2/D3: `OutcomeUnknown`, `TimedOut`, `Faulted`, `Canceled` and a synchronous throw on retry → `PurchaseReconcileRetry` warning, same arguments, up to `PURCHASE_WRITE_ATTEMPTS` (5; reuse the constant, do not duplicate it), then `CRITICAL PurchaseReconcileExhausted`; `DatabaseError` / `CharacterNotFound` → `CRITICAL PurchaseReconcileFailed`. In every failure case: the record stays, memory (or the loaded record) is not credited, and the reconciler moves on to the next record. `LoadOutstandingPurchases` failing (any non-Completed status or throw) → `CRITICAL PurchaseReconcileLoadFailed`, no refunds. **A reconciliation failure never blocks entry or reconnect** — the player is admitted / reconnected and the next reconnect refunds the outstanding record once.
- **D4 Lifecycle while waiting.** Load path: the entry stays in `_pending` during reconciliation; supersede, client drop and zone not accepting are handled as during the load (entry dropped, `TryPreCheck` re-run after reconciliation as after the load); a refund that already committed stays committed (the record is gone, the gold is in the store and is read by the next load). Re-auth path: a client drop or zone teardown while reconciling reverts to the ghost (`RevertReconnect`); committed refunds whose `AddGold` has not run yet are credited when their completion arrives if the Currency state still exists, else `CRITICAL PurchaseReconcileCreditLost` (store already holds the gold; the next load reads it).
- **D5 Code-review amendments (2026-11-25, user "fix all").** (a) A gateway `Evict` of an account whose reconnect is still reconciling is held (`ZoneEntryAdmission.TryDeferEvictionUntilReconciled`): when the run ends the session reverts to the ghost with the refunds credited, then the eviction runs, so its session-end save cannot overwrite a stored refund with older gold. (b) A reconnect whose session is no longer `Reconnecting` when the run ends only closes the new client (`ReconnectEndedDuringReconciliation`). (c) A throwing seam fails only its record, a throwing callback is logged, so a run always ends (a stuck run would block every later entry of the character). (d) Zone close with runs in progress logs one `PurchaseReconcileAbandoned` warning. (e) The composition reconciles only when `CharacterPersistenceService.HasPurchaseStore`. **Residual risk:** a zone teardown while a re-auth refund write is in flight can save the ghost with pre-credit gold after the refund commits (the record is already gone); note it next to ADR-001 A2 addendum 4 with the D2 cross-process case.

---

## Acceptance Criteria

- [x] **AC-1 Fresh login**: a character with outstanding records entering the zone (load path) gets each refunded before `ApplyLoadedRecord`: `RefundPurchase(id, charId, min(GOLD_CAP, balance + totalCost), version + 1)` with balance/version taken from the loaded record (updated after each refund); the applied record's `GoldBalance` / `GoldVersion` equal the last written values; one `PendingPurchaseReconciled` log line per refund (charId, itemId, quantity, totalCost, requestId); the admitted character's Currency balance includes the refunds.
- [x] **AC-2 Re-auth**: the same on the token-reconnect path, run before `RebindAndComplete`, with values from the live Currency state and `AddGold(totalCost, CompensatingRefund)` after each `Success`; `QueryNoPurchases` / `MarkNoPurchase` are gone from `ZoneInstancingWiring` (grep).
- [x] **AC-3 Loop removed**: `CompleteReAuthSuccess` no longer takes purchase delegates or refunds anything; the handshake balance read in it includes the refunds because reconciliation finished before it was called; all callers and tests compile and pass.
- [x] **AC-4 Once**: two reconnects in a row refund a record once (the second finds nothing); n > 1 outstanding records → all refunded and one `PendingPurchaseReconcileMultiple` warning with the count (ADR-001 Performance note).
- [x] **AC-5 No early processing**: during reconciliation the character has no entity (load path) or no bound client (re-auth path); a test shows a gameplay request sent by the connecting client before reconciliation completes is not processed for the character.
- [x] **AC-6 OutcomeUnknown**: a refund returning `OutcomeUnknown`, then `Success` → two calls with identical arguments, one credit; five unknown outcomes → `CRITICAL PurchaseReconcileExhausted`, record kept, no credit, entry still admitted.
- [x] **AC-7 Definite failure**: `DatabaseError` → `CRITICAL PurchaseReconcileFailed`, record kept, no credit, next record still processed, entry admitted; a later reconnect with `Success` refunds it once. `LoadOutstandingPurchases` faulting → `CRITICAL PurchaseReconcileLoadFailed`, entry admitted with the loaded balance.
- [x] **AC-8 In flight skipped**: a record whose `(charId, requestId)` the in-flight query reports in flight is neither refunded nor credited; the others are.
- [x] **AC-9 Lifecycle**: load path — client dropped or superseded during reconciliation → entry dropped, no slot allocated; re-auth path — client dropped during reconciliation → reverted to ghost, session back to `Disconnected_SessionActive` with its original expiry.

---

## Implementation Notes

- Read first: `ZoneEntryAdmission.OnLoadCompleted` (~line 651) and `BeginReconnect` / `RebindAndComplete` (~line 423 / 487); `ConnectionStateMachine.CompleteReAuthSuccess` (~line 999); `ZoneInstancingWiring.ReconnectSessionAdapter` (~line 306); `CharacterPersistenceService.LoadOutstandingPurchases` / `RefundPurchase`; Story 007's `NpcShopService.StartRefund` / `RefundTracked` / `OnRefundUnknown` (same retry shape, reuse the pattern, not the shop class).
- The reconciler is shop-agnostic (Consumable Use will share it, ADR-001 affected systems): it depends on `ICharacterPersistence`, `ICurrencyService` (re-auth credit), `ITickCompletionQueue` and `IPurchaseInFlightQuery` only. It reports completion through a callback per character; admission resumes the entry / reconnect from that callback on the tick.
- `CompleteReAuthSuccess` callers: `tests/EditMode/Networking/Session_ConnectionStateMachine_Reconnect_tests.cs` (29), `GhostSession_RewardForfeitPolicy_tests.cs` (5), `GhostSession_SnapshotWriteOrdering_tests.cs` (4), `CharacterPersistence_SessionEnd_tests.cs` (1), `ZoneInstancing_SessionEndInputs_tests.cs` (1); reconnect-ordering tests that asserted refund calls before the handshake move to the reconciler tests.
- Test doubles: reuse `tests/EditMode/NpcShop/NpcShopTestDoubles.cs` (`StoreBackedPurchasePersistence` over the real `InMemoryCharacterRecordStore`, `ScriptedPurchasePersistence` refund queue, `RecordingCurrency`).

---

## Out of Scope

- Composing the shop-backed `IPurchaseInFlightQuery` in the zone server (Story 009 AC-4).
- Cross-process in-flight purchases (D2 residual risk).
- Any new wire message or client notification of a refund (the balance arrives through the existing load / `GoldSyncEvent` paths).

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-19; refined at `/story-readiness` 2026-11-25.*

- **AC-1**: in-memory store, record balance 100 v3, one outstanding record total 90 → after pumping, store record gone, store gold 190 v4, applied Currency balance 190, one log line; two records (90, 40) → second refund written as 230 v5; record at GOLD_CAP − 10 with total 90 → written GOLD_CAP.
- **AC-2**: ghost with Currency 100 v3 and one record (90) → reconnect → `RefundPurchase(…, 190, 4)` then `AddGold(90, CompensatingRefund)`, then `CompleteReconnect`; grep `QueryNoPurchases|MarkNoPurchase` in `src/` → none.
- **AC-3**: `CompleteReAuthSuccess` signature has no purchase delegates (compile); existing reconnect tests pass.
- **AC-4**: two reconnects → one refund; three records → three refunds + one warning with count 3.
- **AC-5**: load path — gameplay request from the connecting client queued before the reconciliation completes → no handler call for the character; re-auth — same with the new client.
- **AC-6**: refund script OutcomeUnknown, Success → two identical calls, one credit; 5 × OutcomeUnknown → critical log, record kept, entry admitted.
- **AC-7**: DatabaseError → critical, record kept, admitted; next reconnect with Success → refunded once. LoadOutstandingPurchases faulted → critical, admitted with balance 100.
- **AC-8**: two records, one reported in flight → only the other refunded.
- **AC-9**: client removed mid-reconciliation (load) → no `TryAllocatePlayer`; (re-auth) → `RevertToGhost`, session state and expiry restored.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/NpcShop/NpcShop_Reconciliation_tests.cs` — must exist and pass (plus the updated reconnect tests)

**Status**: [x] Created and passing — 42 cases; full EditMode `-testCategory "!Database"` 8973/8973 (2026-11-25 17:01:49Z)

---

## Dependencies

- Depends on: Story 007 (Complete)
- Unlocks: Stories 009, 010

---

## Completion Notes

**Completed**: 2026-11-25
**Criteria**: 9/9 passing, all automated (`tests/EditMode/NpcShop/NpcShop_Reconciliation_tests.cs`, 42 cases; full EditMode `-testCategory "!Database"` 8973/8973).
**Deviations** (advisory, accepted):
- AC-5 is proven by construction: while a refund runs the character has no entity (load path) or no bound client (re-auth); no test injects a gameplay message through the dispatcher.
- Load path credits through the applied record, not `AddGold` (D1); same effect, minor deviation from ADR-001 A2 wording.
- Residual risks recorded in D2 (cross-process in-flight purchase) and D5 (zone teardown during a re-auth refund write) — note both next to ADR-001 A2 addendum 4 when ADR-001 is next amended.
- Release gate on Story 009 AC-4: production reconciles with `NoPurchaseInFlight` until the shop-backed query is composed.
- A fresh entry is admitted 1–2 ticks later when reconciliation is on; the composition reconciles only when `CharacterPersistenceService.HasPurchaseStore`.
- Files outside the listed scope: `CharacterPersistenceService.cs` (`HasPurchaseStore`), `GatewayEvictHandler.cs` (held eviction), `IZoneReconnect.cs` (`IsReconnecting`), `NpcShopService.cs` (constant alias), `ZoneCrashCleanupHandler.cs` (doc), `Networking.PendingPurchaseRecord` deleted, 5 test files lost the purchase delegate arguments.
**Test Evidence**: Integration — `tests/EditMode/NpcShop/NpcShop_Reconciliation_tests.cs`.
**Code Review**: Complete (`/code-review` 2026-11-25: CHANGES REQUIRED → "fix all" applied, D5); lean mode skipped QL-TEST-COVERAGE and LP-CODE-REVIEW.
