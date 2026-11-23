# Story 005: Sell Transaction

> **Epic**: NPC Shop
> **Status**: Complete
> **Layer**: Feature
> **Type**: Integration
> **Estimate**: 4 h
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/npc-shop.md` — CR-SHOP-7, CR-SHOP-8 (server half), CR-SHOP-9, F-NS-2, Edge Cases (Gold balance, Sell-back, Stale UI)
**Requirement**: `TR-shop-004`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-001: Purchase Transaction Integrity (note 2026-11-19: no `PendingSell`); ADR-014
**ADR Decision Summary**: A sell changes only in-memory bag and gold, saved together by `SaveSession`; no store write of its own. Handled on the tick.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A.

**Control Manifest Rules (this layer)**:
- Required: server-authoritative validation in GDD order; dedup + rate limit (Story 004)
- Forbidden: `AddGold(0)`

---

## Acceptance Criteria

- [x] **AC-0 Cache first**: the handler calls `TryBegin(charId, SellRequest.MessageTypeId, requestId)` before any check. `Hit` → the cached reply is enqueued again (same message type and body), nothing else runs; `InFlight` → nothing sent; `RateLimited` → `RejectedRateLimited(requestId)` sent, not cached, nothing sold; `New` → the checks below run, and every reply (`SellResult` or a `Rejected*`) is passed to `Complete(ticket, type, body)` and then enqueued. A body of the wrong length or one `SellRequest.TryRead` rejects → one warning (clientId, charId, length), no reply, no `TryBegin`.
- [x] **AC-1 Order**: checks run in this order and stop at the first failure, each answered with its rejection carrying `requestId`, gold and bag unchanged: no session → `RejectedNoNPCSession` (AC-NS-20); slot outside 0–19 → `RejectedInvalidSlot` (AC-NS-21); slot does not hold `itemId` → `RejectedItemMismatch` (AC-NS-22); slot locked → `RejectedSlotLocked` (AC-NS-23); `GetItem(itemId)` null or `SellPriceGold = 0` → `RejectedUnsellable` (null also logs charId + id) (AC-NS-24); `quantity < 1` or `> stack` → `RejectedInvalidQuantity`.
- [x] **AC-2 Success**: `SellItem(charId, slot, itemId, quantity)` then `AddGold(charId, SellPriceGold × QuantitySold, ItemSell)` (always ≥ 1 here: price > 0 and quantity ≥ 1, so `AddGold(0)` cannot occur); `SellResult(requestId, itemId, quantitySold, goldEarned, newGoldBalance)` with `goldEarned = NewBalance − PreviousBalance` and `newGoldBalance = NewBalance` from the `GoldMutationResult`; the slot decrements by `quantity` (AC-NS-17). Vectors: 1× HP Small → 2 g; 10× HP Large → 180 g; 1× MP Medium → 6 g (AC-NS-18).
- [x] **AC-3 Stack**: a 10-stack of HP Large sold with quantity 10 → slot empty (AC-NS-19); with quantity 3 → 7 left, 54 g (AC-NS-19b).
- [x] **AC-4 Enhanced gear**: a +7 Iron Sword sells for its base `SellPriceGold` (30 g) (AC-NS-25).
- [x] **AC-5 Gold cap**: balance at `GOLD_CAP` → `goldEarned = 0`, `SellResult` still sent with 0; balance `GOLD_CAP − 5` selling 18 g → `goldEarned = 5` — the amount actually credited, not the F-NS-2 product.
- [x] **AC-6 Corruption guard**: after all checks pass, `SellItem` returning `Success = false`, or `Success = true` with `QuantitySold = 0` → one `LogError` (charId, slot, itemId, quantity, reason), no `AddGold`, no reply, `Abandon(ticket)`.
- [x] **AC-6b Gold failure**: `AddGold` returning `Success = false` (e.g. `CharacterNotFound`) after a successful `SellItem` → one `LogError` (charId, itemId, quantitySold, error), no reply, `Abandon(ticket)`; nothing is rolled back.
- [x] **AC-7 Gold sync**: a successful sell raises exactly one `ICurrencyService.OnGoldSync` with `NewBalance = prior + goldEarned` and reason `ItemSell` (AC-NS-33); it fires at `GOLD_CAP` too (balance unchanged, version + 1).
- [x] **AC-8 Dedup**: a repeated `SellRequest` with the same `requestId` gets the same `SellResult` bytes and sells nothing more; a repeated rejected request gets the same rejection; an 11th new request inside the window gets `RejectedRateLimited` and sells nothing.

---

## Implementation Notes

- `NpcShopService.HandleSell(in InboundRequestContext context, ReadOnlySpan<byte> body)` in `src/ServerLogic/NpcShop/`, namespace `IronGrind.ServerLogic.NpcShop` (same as Story 004), following `EnhancementClientRequestHandlers`. Constructor seams: `INpcInteractionSessions` (`IsActive`), `IInventoryService` (`GetSlot`, `IsSlotLocked`, `SellItem` → `SellItemResult`), `IItemDatabase` (`GetItem`), `ICurrencyService` (`AddGold` → `GoldMutationResult`), `ShopRequestCache`, `IClientMessageOutbox`. Charge nothing to the store (D2).
- Replies go to `context.ClientId` via `IClientMessageOutbox.Enqueue(clientId, typeId, body, isCapExempt: true)`: `SellResult` and every rejection release the client's pending transaction (CR-NET-7.7). Bodies are written into a `stackalloc` buffer; no per-request allocation.
- `AddGold` clamps to `GOLD_CAP` and reports `PreviousBalance`/`NewBalance`; at the cap it still succeeds and raises `OnGoldSync`.
- Compute the gold amount in `long` from `SellPriceGold` (int) × `QuantitySold` and pass it as `uint`.

---

## Out of Scope

- Story 006: buy; Story 009: dispatcher registration and composition wiring (`ClearCharacter` subscribed to `SessionOpened`; tracker and cache `NotifySessionEnded` on session end)

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-19; refined at `/story-readiness` 2026-11-23.*

- **AC-0**: Hit → cached bytes re-enqueued; InFlight (ticket held open by a test) → nothing sent; RateLimited → `RejectedRateLimited`; malformed body → one warning, no reply.
- **AC-1**: one test per rejection, each built so every earlier check passes; assert the message type, echoed `requestId`, unchanged slot and balance. Null item test also expects one log.
- **AC-2**: the three vectors → `goldEarned`, balance, slot counts.
- **AC-3**: quantity 10 → slot empty; quantity 3 → 7 left, 54 g.
- **AC-4**: item instance with enhancement level 7 → 30 g.
- **AC-5**: at cap → 0 and result sent; cap − 5 → 5.
- **AC-6**: fake inventory returning `Succeeded(0)` and `Fail(...)` → one error log each, balance unchanged, no reply; a retry of the same `requestId` runs again (abandoned).
- **AC-6b**: fake currency returning `CharacterNotFound` → one error log, no reply, retry runs again.
- **AC-7**: subscribe to `OnGoldSync` → one event with the new balance and `ItemSell`; also at the cap.
- **AC-8**: same request twice → one sale, two identical results; rejected request twice → two identical rejections; 11 distinct requests → the 11th `RejectedRateLimited`.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/NpcShop/NpcShop_Sell_tests.cs` — must exist and pass

**Status**: [x] Created — 48 test cases, passing (full EditMode `!Database` 8850/8850, 2026-11-23)

---

## Dependencies

- Depends on: Stories 002, 003, 004
- Unlocks: Stories 009, 010

---

## Completion Notes

**Completed**: 2026-11-23
**Criteria**: 10/10 passing (all automated)
**Deviations** (advisory):
- Added at `/code-review`: `NpcShopService.NotifySessionEnded(charId)` clears the once-per-session `SellItemNotInDatabase` log flag (Story 009 AC-3 now wires it); public `REJECTION_BODY_BYTES = 4`, pinned by a test against every shop `Rejected*.BodySize`; an exception inside the transaction `Abandon`s the cache entry and is rethrown for the dispatcher.
- Scope: `tests/EditMode/Integration/EnhancementSystem/EnhancementTestDoubles.cs` — `RecordingInventoryDecorator.SellItemOverride` and `SellItemException` test hooks.
**Test Evidence**: Integration — `tests/EditMode/NpcShop/NpcShop_Sell_tests.cs`, 48 test cases
**Code Review**: Complete (`/code-review` 2026-11-23: CHANGES REQUIRED → all fixed); lean mode, QL-TEST-COVERAGE and LP-CODE-REVIEW skipped
