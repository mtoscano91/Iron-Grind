# Story 006: Buy Transaction — Happy Path and Rejections

> **Epic**: NPC Shop
> **Status**: Complete
> **Layer**: Feature
> **Type**: Integration
> **Estimate**: 5 h
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/npc-shop.md` — CR-SHOP-2, CR-SHOP-5, F-NS-1, Edge Cases (Quantity boundaries, Gold balance)
**Requirement**: `TR-shop-003`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-001: Purchase Transaction Integrity (Amendment A2 + addendum); ADR-006; ADR-011
**ADR Decision Summary**: `TrySpendGold` in memory is the funds gate; `BeginPurchase(charId, record, goldBalance, goldVersion)` makes the debit durable together with the record; the grant follows; `CompletePurchase` deletes the record. Store calls are async through the per-character write queue; the tick never awaits.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — no engine API; plain C# over server seams.

**Control Manifest Rules (this layer)**:
- Required: buy order (a) `TrySpendGold` → (b) `BeginPurchase` with the in-memory balance and version after (a) → grant → `CompletePurchase` (ADR-001 A2); tick thread never blocks on persistence (ADR-011)
- Forbidden: calling the store before `TrySpendGold`; awaiting on the tick

**Performance**: no per-request allocation beyond the one per-purchase state object handed to `ITickCompletionQueue.Track`; reply bodies `stackalloc`; the tick never awaits.

---

## Acceptance Criteria

- [x] **AC-0 Cache flow** (Story 004, same as Story 005 AC-0): `HandleBuy(in InboundRequestContext, ReadOnlySpan<byte>)`. A body `BuyRequest.TryRead` rejects → `InboundMessageMalformed` warning, no reply, no cache call. Otherwise `ShopRequestCache.TryBegin(charId, BuyRequest.MessageTypeId, requestId, …)` first: Hit → the cached reply re-enqueued; InFlight → nothing; RateLimited → `RejectedRateLimited`, not cached. On New, every reply (rejection or `BuyResult`) goes through `Complete` then `IClientMessageOutbox.Enqueue(clientId, …, isCapExempt: true)`. The entry stays InFlight from `TryBegin` until the async completion on a later tick. An exception before `Track` returns → `Abandon` + rethrow.
- [x] **AC-1 Rejections before gold**: in order, with zero `TrySpendGold` and zero store calls for any of them: no session (`INpcInteractionSessions.IsActive` false) → `RejectedNoNPCSession` (AC-NS-09); `quantity < 1` or `quantity > ValidatedNpcShopCatalog.QuantityCap` (default 99; tested with 0 and 100) → `RejectedInvalidQuantity` (AC-NS-10, AC-NS-11); item not in catalog (`TryGetEntry` false, e.g. Iron Sword) → `RejectedItemNotInCatalog` (AC-NS-12, AC-NS-31). Gold, bag and store unchanged. **AC-NS-37 (negative quantity)**: met by the wire type — `BuyRequest.Quantity` is a `byte` (Story 003), so a negative value cannot be sent — plus the `< 1` check; no separate test.
- [x] **AC-2 Funds**: balance 0 buying 1 HP Small → `RejectedInsufficientFunds`, balance 0 (AC-NS-13); balance `price × qty − 1` → `RejectedInsufficientFunds`, unchanged (AC-NS-14, separate test). The store is not called.
- [x] **AC-3 Happy path**: open session, enough gold, bag room → `ICurrencyService.TrySpendGold(charId, totalCost (F-NS-1), entry.Reason)` → `ICurrencyStateRestore.TryGetState(charId, out balance, out version)` → `ICharacterPersistence.BeginPurchase(charId, record, balance, version, ct)` with `record = new CharacterPersistence.PendingPurchaseRecord(id: 0, charId, requestId, itemId, quantity, totalCost, PendingPurchaseState.GoldDebited)`, tracked through `ITickCompletionQueue.Track` → on the completing tick, on `PendingPurchaseResult.Success`: `IInventoryService.Pickup(charId, itemId, quantity)` → on `PickupResult.Success`: `BuyResult(requestId, itemId, quantity, newGoldBalance)` completed in the cache and enqueued, then `CompletePurchase(purchaseId, charId, ct)` tracked. Bag holds `quantity` more; record gone after the `CompletePurchase` completion (AC-NS-07).
- [x] **AC-4 F-NS-1 vectors**: 1× Bronze Scroll → 90; 99× HP Small → 297; 3× Dark Steel → 1,050; 1× HP Large → 30 (AC-NS-08).
- [x] **AC-5 Async and `CompletePurchase` failure** (decision 2026-11-23): `BeginPurchase` completes on a later tick through the tick completion queue; until then no `BuyResult` is sent and a duplicate request gets nothing (InFlight). `BuyResult` is sent as soon as `Pickup` succeeds — it does not wait for `CompletePurchase`. `CompletePurchase` is idempotent (`CharacterPersistenceService.CompletePurchase` remarks): on `DatabaseError` or `OutcomeUnknown` it is retried once with the same arguments; if the retry is not `Success`, one error is logged naming `purchaseId` and `charId`. **Accepted residual risk**: the record stays `GoldDebited`, so the next reconnect (Story 008) refunds `totalCost` while the player keeps the item — a gold duplication bounded by one purchase, visible in the error log.
- [x] **AC-5b Interim failure branches** (replaced by Story 007): a `BeginPurchase` result other than `Success`, or a `Pickup` failure, logs one error, calls `Abandon`, sends no reply, and makes no further store or gold call. Tested only for "no `BuyResult`, entry abandoned, one error".
- [x] **AC-6 Infinite stock and replace**: after 5 Bronze Scrolls, a 6th buy succeeds (AC-NS-34); after the Story 002 replace test (Enhancement npc → shop npc), a buy succeeds (AC-NS-03 (2)).
- [x] **AC-7 Gold sync**: a successful buy raises exactly one `ICurrencyService.OnGoldSync` with `NewBalance = prior − totalCost` and the catalog entry's reason (`ScrollPurchase` or `ItemPurchase`) (AC-NS-32).

---

## Implementation Notes

- **Constructor**: `NpcShopService` gains `ValidatedNpcShopCatalog catalog`, `ICurrencyStateRestore currencyState`, `ICharacterPersistence persistence`, `ITickCompletionQueue completions` (null-checked like the existing six). The Sell fixture's factory in `tests/EditMode/NpcShop/NpcShop_Sell_tests.cs` is updated to pass them; Sell behaviour is unchanged.
- `TryGetState` is on `ICurrencyStateRestore` (`src/ServerLogic/Currency/ICurrencyStateRestore.cs`), not `ICurrencyService`; `CurrencySystem` implements both. Call it right after `TrySpendGold` on the same tick, so balance and version are the post-debit values.
- `PendingPurchaseRecord` exists twice; use `IronGrind.ServerLogic.CharacterPersistence.PendingPurchaseRecord` (not the `ConnectionStateMachine` one).
- Async pattern: `EnhancementCommitOrchestrator` (per-call state object, `Track(task, cts, onCompletedOnTick)`, completion on the tick).
- Test persistence: a fake `ICharacterPersistence` whose `BeginPurchase` / `CompletePurchase` return controllable tasks (`TaskCompletionSource`) and record their arguments, as in `Enhancement_Broadcast_integration_tests.cs` `ControlledPersistence`; a real `ITickCompletionQueue` drained by the test.

---

## Out of Scope

- Story 007: `BeginPurchase` failure, `OutcomeUnknown` retry, inventory-full refund (`RefundPurchase` + `CompensatingRefund`), zone change or disconnect mid-buy — replaces AC-5b
- Story 008: reconnect refunds
- Story 009: wiring `HandleBuy` into the dispatcher and the composition root

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-19; refined at `/story-readiness` 2026-11-23.*

- **AC-0**: malformed body → warning, no reply, no `TryBegin`; cached repeat after a rejection and after a `BuyResult` → same bytes, one `TrySpendGold` total; duplicate while InFlight → nothing; rate-limited → `RejectedRateLimited`, not cached; exception from `TrySpendGold` hook → entry abandoned, retry runs.
- **AC-1**: each rejection with a recording currency fake → zero `TrySpendGold` calls, zero store calls; quantity 0 and 100 (default cap); a lowered `QuantityCap` boundary (cap, cap + 1).
- **AC-2**: two separate tests; store call count 0.
- **AC-3**: fake persistence + drained completion queue → record fields (`id 0`, `GoldDebited`, requestId, itemId, quantity, totalCost) and post-debit balance / version passed to `BeginPurchase`; after drain → bag +qty, `BuyResult` fields, one `CompletePurchase(purchaseId, charId)`.
- **AC-4**: four vectors → debit amounts.
- **AC-5**: before drain → no result; duplicate → no reply; after drain → one result. `BuyResult` sent before `CompletePurchase` resolves. `CompletePurchase` returning `DatabaseError` then `Success` → one retry, no error; `DatabaseError` twice → result still sent, exactly two calls, one error log.
- **AC-5b**: `BeginPurchase` → `DatabaseError`; `Pickup` failure → no `BuyResult`, one error, entry abandoned (a repeat request runs again).
- **AC-6**: 6 buys → all succeed; buy after the Story 002 replace.
- **AC-7**: subscribe to `OnGoldSync` → one event, new balance, catalog reason.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/NpcShop/NpcShop_Buy_tests.cs` — must exist and pass

**Status**: [x] Created — 50 test cases, passing (full EditMode `!Database` 8900/8900, 2026-11-23)

---

## Dependencies

- Depends on: Stories 001, 002, 003, 004 (all Complete)
- Unlocks: Stories 007, 009, 010

---

## Completion Notes

**Completed**: 2026-11-23
**Criteria**: 9/9 passing (AC-0 to AC-7 plus AC-5b, all automated)
**Deviations** (advisory):
- `BuyResult.NewGoldBalance` is the balance right after the debit (AC-NS-07: prior − cost), not the balance on the completing tick; pinned by a test. A later gold change reaches the client through its own `GoldSyncEvent`.
- Interim (until Story 007): `BuyGoldStateMissing` and `BuyBeginPurchaseThrew` leave gold debited in memory with no durable record; a timed-out `BeginPurchase` may commit later. Both recorded as readiness decisions in Story 007.
- Added at `/code-review`: once the item is granted, `CompletePurchase` always starts (reply in try / finally) and the cache entry is no longer abandoned; `NpcShopService.COMPLETE_PURCHASE_ATTEMPTS = 2`.
- Scope: `tests/EditMode/Integration/EnhancementSystem/EnhancementTestDoubles.cs` — `RecordingInventoryDecorator.PickupException` test hook; new `tests/EditMode/NpcShop/NpcShopTestDoubles.cs` (`ScriptedPurchasePersistence`, `MissingCurrencyState`, `NpcShopTestCatalog`) for Story 007 reuse.
**Test Evidence**: Integration — `tests/EditMode/NpcShop/NpcShop_Buy_tests.cs`, 50 test cases
**Code Review**: Complete (`/code-review` 2026-11-23: CHANGES REQUIRED → all fixed); lean mode, QL-TEST-COVERAGE and LP-CODE-REVIEW skipped
