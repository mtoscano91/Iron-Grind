# Story 008: GoldSyncEvent Outbound Delivery

> **Epic**: Currency System
> **Status**: Complete (2026-11-25)
> **Layer**: Foundation
> **Type**: Integration
> **Estimate**: 5 h
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/currency-system.md` — Rule 2 (the client holds a read-only display copy pushed via `GoldSyncEvent`) and "Client sync" (after every successful balance mutation the server emits `GoldSyncEvent(CharacterID, NewBalance, Version, Reason)` to the owning client; `NewBalance` absolute, never a delta); `design/gdd/networking-wire-protocol.md` — `GoldSyncEvent` is an R-U batch sub-message (13-byte body, 17 bytes in batch), written after `SkillCastResult` in the batch priority order.
**Requirement**: `TR-currency-004`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-010: Event Messaging Architecture; ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: `CurrencySystem.OnGoldSync` is a C# event raised on the success path of `AddGold` / `TrySpendGold` (ADR-010, Currency Story 005). Outbound messages are written in the tick's outbound phase; R-U sub-messages go through `RUBatchOutboundStep`, one batch per client per tick (ADR-014 tick order).

**Origin**: found at NPC Shop Story 010 readiness (2026-11-25, user decision A). Currency Story 005 raised the event but left "network transport of `GoldSyncEvent`" to Networking Core, and no story picked it up: today no client ever receives a `GoldSyncEvent`.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — no engine API involved (server C#).

**Control Manifest Rules (this layer)**:
- Required: one composition root (`ZoneServerComposition`); subscriptions made there, not in constructors of the systems
- Guardrail: no per-tick allocation added (typed pending list per client, as `DamageEvents`)

---

## Decisions (readiness 2026-11-25)

- **D1 Sink.** New `GoldSyncOutbound` (in `src/ServerLogic/ZoneServer/GoldSyncOutbound.cs` — moved from `Currency/` at `/dev-story`: it reads the zone slot pool, a higher layer than the Currency foundation) takes the zone's `ZoneSlotPool` and its `RUBatchOutboundStep`. The composition subscribes its handler to the zone `CurrencySystem.OnGoldSync` once at S5. Per event: `pool.TryFindPlayerByCharacter` → `pool.TryGetPlayer` → the slot's `ClientId` → `RUBatchOutboundStep.EnqueueGoldSyncEvent(clientId, new GoldSyncEvent(charId, NewBalance, Version, Reason))`. A character with no slot in this zone is skipped silently (gold can change for a character mid-transfer; nothing to send). A ghost's client is unknown to the outbox and the R-U step already drops it silently; the session handshake carries the gold seed on reconnect (currency GDD EC-CS-6, character-persistence: no load-time `GoldSyncEvent`).
- **D2 Typed list.** `RUBatchOutboundStep` gains `EnqueueGoldSyncEvent(uint clientId, in GoldSyncEvent)` keeping up to `RU_MAX_PENDING_MESSAGES` events per client in a typed list (as `DamageEvents`), passed as the `goldSyncEvents` argument of `RUBatchWriter.Write` (today `null`). Beyond the bound: dropped with the step's existing once-per-tick warning.
- **D3 No coalescing.** Every successful mutation is one sub-message, in raise order (the GDD says "after every successful balance mutation", and `Reason` drives per-event client feedback). The client discards stale versions (EC-CS-7).
- **D4 Restore sends nothing.** `RestoreCharacter` raises no `OnGoldSync` (Currency Story 005 / Character Persistence); unchanged.
- **D5 MCR-4 forced delivery deferred.** The forced standalone R-OD `GoldSyncEventForcedDelivery` (0xE020) after `GOLD_MAX_CONSECUTIVE_DROP` consecutive overflow drops needs the per-tick eviction outcome of `RUBatchWriter.Write` per client, which it does not report today; `GoldSyncForcedDeliveryTracker` exists but stays unwired. Deferred to a follow-up Currency story (to be written). **Residual risk:** under sustained R-U overflow a client's gold display can lag until a later `GoldSyncEvent` is delivered; shop actions also carry the balance in `BuyResult` / `SellResult`.
- **D6 Threading.** `OnGoldSync` is raised on the tick thread (all mutations run there: request handlers, tick completions); the sink is main-thread only and does not lock.

---

## Acceptance Criteria

- [x] **AC-1 Batch step**: `RUBatchOutboundStep.EnqueueGoldSyncEvent(clientId, in GoldSyncEvent)` queues the event for that client; `Flush` writes it into the client's R-U batch as a `GoldSyncEvent` sub-message (17 bytes) in the wire-protocol priority position; events beyond `RU_MAX_PENDING_MESSAGES` per client per tick are dropped with the existing once-per-tick `BatchFull` warning; a client unknown to the outbox gets nothing, silently.
- [x] **AC-2 Owner delivery**: in the composed zone, an `AddGold` (or `TrySpendGold`) on an admitted player's character puts exactly one `GoldSyncEvent` with that `CharacterID`, the post-mutation balance (absolute), the new `Version` and the `Reason` into that player's next R-U batch.
- [x] **AC-3 Only the owner**: no other client receives it; a mutation of a character with no slot in the zone sends nothing and logs nothing.
- [x] **AC-4 Every mutation**: two mutations of one character in one tick give two sub-messages in raise order with versions V+1 and V+2.
- [x] **AC-5 Restore is silent**: admitting a player (record applied through `ApplyLoadedRecord`) sends no `GoldSyncEvent`.
- [x] **AC-6 Pinned tests**: tests that pin the R-U step or the composition's construction are updated; the full EditMode `-testCategory "!Database"` suite passes.

---

## Implementation Notes

- Follow the `DamageEvents` path in `RUBatchOutboundStep` (typed list per client state, cleared after `Flush`).
- Decode in tests with the existing batch reading used by `PartySystem_EndToEnd_tests.cs` (`MessagesTo`: top-level messages and R-U batch sub-messages).
- Subscribe once in the composition after both `ZoneCurrency` and the R-U step exist; the handler must not throw (catch and log one error).

---

## Out of Scope

- MCR-4 forced R-OD delivery and its anomaly log (D5)
- The session-handshake gold seed (Networking Core / EC-CS-6)
- Client-side display and stale-discard (HUD)

---

## QA Test Cases

- **AC-1**: unit on `RUBatchOutboundStep` with a recording seam: enqueue one event → the flushed batch holds one `GoldSyncEvent` sub-message with the same fields; 130 events → one `BatchFull` warning (the step keeps 128); 30 events flushed → the writer evicts the whole GoldSyncEvent category (512-byte body holds about 29) with its overflow log (corrected at `/code-review`: "128 written" cannot happen); a damage event, a `SkillCastResult` and a gold event are written in wire-protocol order; unknown client → nothing sent.
- **AC-2**: composed rig, admit A, `ZoneCurrency.AddGold(A, 50, MonsterDrop)`, one tick → A's batch has `GoldSyncEvent(A, balance+50, V+1, MonsterDrop)`.
- **AC-3**: same, bystander B receives no `GoldSyncEvent`; `AddGold` for an unregistered-in-zone character → nothing sent, no log.
- **AC-4**: `AddGold` then `TrySpendGold` in one tick → two sub-messages, versions V+1, V+2.
- **AC-5**: admit → first tick's messages to the player hold no `GoldSyncEvent`.
- **AC-6**: full suite count recorded.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/Currency/Currency_GoldSyncOutbound_tests.cs` — must exist and pass

**Status**: [x] Created — 18 tests, pass (full EditMode `-testCategory "!Database"` 9032/9032, 2026-11-25 17:51:06Z)

---

## Dependencies

- Depends on: Currency Story 005 (Complete), Currency Story 007 (Complete)
- Unlocks: NPC Shop Story 010 (end-to-end buy and sell checks `GoldSyncEvent`)

---

## Completion Notes

**Completed**: 2026-11-25
**Criteria**: 6/6 passing, all automated (`tests/EditMode/Currency/Currency_GoldSyncOutbound_tests.cs`, 18 tests); full EditMode `-testCategory "!Database"` 9032/9032 (17:51:06Z).
**Deviations**: Advisory — `GoldSyncOutbound` lives in `src/ServerLogic/ZoneServer/`, not `Currency/` (recorded in D1). D5 MCR-4 forced R-OD delivery deferred as planned: above about 29 GoldSyncEvents for one client in one tick the 512-byte batch body overflows and the writer evicts the whole GoldSyncEvent category — logged as TD-116.
**Test Evidence**: Integration — `tests/EditMode/Currency/Currency_GoldSyncOutbound_tests.cs`.
**Code Review**: Complete (unity-specialist CLEAN + 2 nits; qa-tester GAPS, none blocking). Not applied (user chose to close): log type+message instead of the full exception in `GoldSyncOutbound`; comment or unsubscribe for the never-removed `OnGoldSync` subscription; extra tests — failed `TrySpendGold` sends nothing, composed second tick does not resend, enqueue during flush refused, composed no-slot character, two clients in one step, a log counter instead of `LogAssert.NoUnexpectedReceived()` for the "no warning" checks. Lean mode: QL-TEST-COVERAGE and LP-CODE-REVIEW skipped.
