# Story 001: Client Message Dispatch

> **Epic**: Client State Mirror
> **Status**: Complete
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: 6 h (set at `/story-readiness` 2026-12-04: dispatcher, batch unpacking, session changes, three constants moved, ~8 test groups)

## Context

**GDD**: `design/gdd/combat-ui.md` (TR-cui-010); `design/ux/action-bar.md` OQ-AB-4
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-004 (NGO, unnamed custom messages), ADR-008 (handlers enqueue, consumers drain in `Update`), ADR-015 (zone-wide messages before `SessionReady`)
**ADR Decision Summary**: Server messages reach the client as enveloped NGO unnamed messages, some packed in R-U batches. Network callbacks never touch UI state directly: they enqueue, and the main thread drains. A client handler for a zone-wide message tolerates its arrival before `SessionReady`.

**Engine**: Unity 6.3 LTS | **Risk**: MEDIUM (NGO custom messaging callbacks; the dispatch itself is plain C#)
**Engine Notes**: Keep the dispatcher pure C# (no `MonoBehaviour`, no `Time`) so it runs in EditMode tests; the transport (`NgoZoneClientTransport`) stays the only NGO-facing class.

**Control Manifest Rules (this layer)**:
- Required: Client code references `Foundation` only (ADR-012); decode with the existing Foundation codecs (`MessageEnvelopeCodec`, `BatchHeaderCodec`, `BatchSubMessageCodec`, per-message codecs)
- Required: zone-wide message handlers tolerate arrival before `SessionReady` — drop or hold (ADR-015)
- Forbidden: UI or mirror state changed from inside the transport callback (ADR-008: enqueue, drain in `Update`)

---

## Acceptance Criteria

- [x] **Routing**: `ClientZoneSession.OnMessageReceived` keeps handling `ZoneStateSnapshotFragment`, `ZoneFullResponse` and `ZoneSessionEnded` itself and hands every other well-formed envelope to `ClientMessageDispatcher` (`src/Client/Session/`) with its message type id, server tick and body.
- [x] **Registration**: a consumer registers one handler per message type id; a second registration for the same id throws `InvalidOperationException`; a message with no handler is dropped and counted (one debug log per type id, not per message).
- [x] **Batch ids in Foundation**: `TICK_BATCH_RU` (0x0101), `TICK_BATCH_UU` (0x0102) and `TICK_BATCH_UU_CYCLE` (0x0103) move from `RUBatchWriter`, `PositionPacketWriter` and `CycleBroadcastPacketWriter` (ServerLogic) to one Foundation class; the server writers reference it (one copy, ADR-012). Suite still green.
- [x] **Batches**: every envelope whose type id is in `0x0100–0x01FF` (CR-NET-7.7) is a batch: 12-byte `BatchHeaderCodec` header (envelope + `uint16` count), then `count` sub-messages framed `[uint16 length][uint16 typeId][payload]` (`BatchSubMessageFraming`; `length` = typeId + payload bytes). Each sub-message is dispatched as if it had arrived alone, with the batch's server tick, in batch order. A batch whose framing runs past the end or whose count does not match is dropped from the bad sub-message on and counted, without throwing.
- [x] **Unknown sub-messages**: a sub-message type with no handler is skipped by its length prefix; the rest of the batch is still dispatched; the skip is counted (forward compatibility, the decode-side step `BatchSubMessageFraming` leaves to this story).
- [x] **Queue and drain**: handlers do not run inside the transport callback; messages are queued and run by `Drain()` on the main thread, in arrival order. A handler that throws is logged and does not stop the rest of the drain.
- [x] **Before entry: drop**: every non-session message (single or batch) that arrives while the session is not `Entered` is dropped and counted. *Why: `CompleteEntry` runs the snapshot subscribers, sends the ack, then sets `Entered`; the server sends per-player state (skill snapshot, layout, inventory) only after `SessionReady`, which follows the ack; earlier zone traffic is covered by the snapshot. ADR-015 allows drop.*
- [x] **Leaving entry**: when the session leaves `Entered` (reconnect begins or the session ends), queued messages are cleared and every registered consumer's `OnZoneExit()` runs once. On the next entry consumers rebuild from `SnapshotAssembled` and the messages that follow.
- [x] **No allocation per message**: an EditMode test dispatches and drains 1,000 messages (incl. batch sub-messages) after a warm-up and asserts `GC.GetAllocatedBytesForCurrentThread()` did not grow.

---

## Implementation Notes

- Today `ClientZoneSession` (`src/Client/Session/ClientZoneSession.cs`) switches on three type ids and drops the rest; `_lastServerTick` is already tracked from the envelope.
- Batched today: R-U `0x0101` (`EntityHealthUpdate`, `PartyMemberHealthUpdate`, `DamageEvent`, `HitCheckResult`, `AutoFaceEvent`, `GoldSyncEvent`, …), U-U positions `0x0102` (`EntityPositionUpdate`), U-U cycle `0x0103` (`CycleTimerBroadcast`). `BatchSubMessageCodec.TryRead*` reads a whole framed sub-message; the dispatcher only needs the framing to split and route — the consumer decodes the body.
- The handler gets the sub-message body (after the 4-byte framing) so it can use the per-type body readers.
- `OnZoneExit()` is part of a small consumer interface (name at `/dev-story`); consumers that need entry data subscribe to `SnapshotAssembled` themselves.
- The consumers (stories 006–011) register handlers; this story ships the dispatcher plus a test consumer.

---

## Out of Scope

- Story 004: sending client messages.
- Stories 006–011: the mirrors and what they do with each message.

---

## QA Test Cases

- **AC Routing**: Given an entered session with a dispatcher, When a `SkillCooldownUpdate` envelope arrives, Then the dispatcher queues one item with that type id, the tick and the body; the three session messages never reach the dispatcher. Edge: truncated envelope → ignored, no throw.
- **AC Registration**: duplicate registration throws; unregistered type id → dropped, counter 1, one log for two such messages.
- **AC Batch ids**: the three server writers compile against the Foundation constants; values unchanged (0x0101, 0x0102, 0x0103).
- **AC Batches**: an R-U batch of 3 sub-messages → 3 handler calls in order, each with the batch tick; a U-U cycle batch → cycle handler called per entry; a sub-message whose length runs past the end → the ones before it dispatched, the rest dropped, counter +1; count 3 but 2 present → 2 dispatched, counter +1. Edge: count 0 → nothing, no error; envelope id 0x01FF with no known writer → still parsed as a batch.
- **AC Unknown sub-messages**: batch [known, unknown, known] → 2 calls, skip counter 1.
- **AC Queue and drain**: handler not called before `Drain()`; order kept; a throwing handler between two others → the other two still run, one error logged (`LogAssert`).
- **AC Before entry**: in `AwaitingEntry`, a single message and a batch → nothing queued, drop counter 2; after `Entered` the same messages are queued.
- **AC Leaving entry**: 3 queued, reconnect begins → queue empty, `OnZoneExit` once per consumer; session end → same; `Drain()` afterwards runs nothing.
- **AC No allocation**: 1,000 messages after warm-up → allocated bytes unchanged.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientMessageDispatcher_tests.cs` — must exist and pass

**Status**: [x] Created — 44 tests, all passing (suite 9978/9978, 2026-12-04)

---

## Dependencies

- Depends on: None
- Unlocks: Stories 004, 006, 007, 008, 009, 010, 011

---

## Completion Notes

**Completed**: 2026-12-04
**Criteria**: 9/9 passing (all automated)
**Deviations** (advisory, accepted):
- Allocation AC checked with Unity's `Is.Not.AllocatingGCMemory()` instead of `GC.GetAllocatedBytesForCurrentThread()` (reads 0 on Unity's Mono — PotionClientCooldown_tests 2026-11-30).
- Added at `/code-review` (beyond the ACs): queue cap `MAX_QUEUE_BYTES` 1 MB / `MAX_QUEUE_ENTRIES` 8192 per drain → `QueueOverflowCount`; trailing bytes after the declared count are counted as malformed; `ClientZoneSession` sets the new state before `OnZoneExit` so a listener calling `Leave()` cannot double-exit.
- `BatchSubMessageFraming.TryReadHeader` (Foundation) now returns false for a length field below 2 (was rejected only by the size check after wrap-around); +3 tests in `WireProtocol_BatchFraming_tests.cs`.
**Files**: new `src/Foundation/Networking/WireProtocol/BatchMessageTypeIds.cs`, `src/Client/Session/ClientMessageDispatcher.cs` (+ `IClientZoneExitListener`, `ClientMessageHandler`); modified `ClientZoneSession.cs` (`SetMessageDispatcher`), `RUBatchWriter.cs` / `PositionPacketWriter.cs` / `CycleBroadcastPacketWriter.cs` (constants alias Foundation), `BatchSubMessageFraming.cs`, `tests/EditMode/Architecture/AssemblyBoundaryLists.cs`.
**Test Evidence**: Logic — `tests/EditMode/ClientStateMirror/ClientMessageDispatcher_tests.cs` (44 tests).
**Code Review**: Complete (2026-12-04, unity-specialist ISSUES + qa-tester GAPS → all fixed). Lean: QL-TEST-COVERAGE and LP-CODE-REVIEW skipped.
**Note**: `TickLoop_CommitBeforeBroadcast_Tests.Execute_PersistenceWriteTakes500ms_…` failed once (wall-clock timing) and passed on the next three runs; not related to this story.
