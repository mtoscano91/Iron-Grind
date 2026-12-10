# Story 003: Entry Gap — Joiner Receives Lifecycle Messages

> **Epic**: Entity Display
> **Status**: Complete
> **Layer**: Feature (server)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: S–M

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` R5; `design/gdd/zone-instancing.md` CR-ZI-8 (zone entry steps 5–11); `design/gdd/networking-wire-protocol.md` `MobEnteredZone` note (entry gap)
**Requirement**: `TR-ent-002` (R5, server half)

**ADR Governing Implementation**: ADR-009 (zone entry sequence); ADR-014 (send order); ADR-004 (one R-OD pipeline per client, in order)
**ADR Decision Summary**: A joining client is sent `LocalPlayerIdentity` and the snapshot fragments on the R-OD priority path; messages enqueued later for that client follow them in order.

**Engine**: Unity 6.3 LTS | **Risk**: LOW (ordering settled at readiness, see below)
**Engine Notes**: Settled at readiness (2026-12-10): `ZoneStateSnapshotFragment`, `LocalPlayerIdentity`, `MobEnteredZone`, `MobLeftZone` and `EntityDied` are all `AddPriority` rows (`MessageRoutingRegistry.cs:243`, channel `ReliableOrdered` → NGO `ReliableSequenced` in `NgoClientMessageSender`), and each client has one outbox queue and one sequence counter (`ClientMessageOutbox.FlushClient`). One ordered pipeline per client: story 005 needs no reorder buffer, only acceptance before Entered.

**Control Manifest Rules (this layer)**:
- Required: composition in `ZoneServerComposition`; sends through the outbox only

---

## Readiness Findings (2026-12-10)

- **The joiner is not added late; it is added early.** `ClientMessageOutbox.EnqueueToAllClients` sends to every client in the outbox, and the transport adds a client at connect (`AddClient`), before its snapshot, while it is still loading (ADR-015 Decision 1). So nothing after the build is missed today (AC-1, AC-3 already hold), but a mob spawn or death between connect and the snapshot build reaches the joiner **before** its `LocalPlayerIdentity` and fragments (breaks AC-2), and a spawn in that window, or earlier in the build tick, is also in the snapshot (duplicate, breaks AC-4).
- **In-tick order:** identity and fragments are enqueued cap-exempt (`ZoneEntryCompletion.cs` `SendLocalPlayerIdentity`, `ZoneSnapshotBuilder.SendFragments`); exempt messages go first in a flush and lifecycle messages are not exempt, so anything enqueued for the joiner after the build in the same tick is sent after the last fragment.
- **Decision (user, 2026-12-10): server-side snapshot gate** for the three lifecycle messages only; the client-side drop alternative was rejected (splits the rule across two stories).

---

## Acceptance Criteria

- [x] From the moment the server builds a joining client's `ZoneStateSnapshot` (the `SendSnapshot` call, entry and token-path reconnect alike), that client is in the recipient set of `MobEnteredZone`, `MobLeftZone` and mob `EntityDied`, and it never misses a lifecycle change that the snapshot did not include.
- [x] Before that moment the client receives none of the three messages: a mob spawn, removal or death between connect and the snapshot build sends nothing to the joiner.
- [x] A lifecycle message for the joiner is never sent before that joiner's last snapshot fragment (recorded send order).
- [x] A mob that spawns and a mob that dies after the joiner's snapshot build, before it is Entered, each produce exactly one message to the joiner (integration test).
- [x] A mob already in the snapshot is not also announced by `MobEnteredZone` to that joiner (no duplicate), whether it spawned before connect, between connect and the build, or earlier in the build tick; a later spawn with a new id is announced.
- [x] A disconnected client leaves the gated set; a reconnect under a new connection id enters it at its own `SendSnapshot`.
- [x] Ordering assumption recorded: fragments and priority messages share one ordered pipeline per client (code references in Engine Notes; restated in the completion notes).

---

## Implementation Notes

- New `SnapshotGatedZoneBroadcastSink` (ZoneServer or ZoneInstancing; name may change) implementing `IZoneClientBroadcastSink` over the outbox: holds the set of client ids whose snapshot was sent; `EnqueueToAllClients` calls `IClientMessageOutbox.Enqueue` per gated client, in the order they were added. Allocates nothing per send.
- `ZoneSnapshotBuilder.SendSnapshot(clientId)` adds the client to the set **after** enqueuing its fragments (both `OnPlayerEntered` and `OnPlayerReconnected` go through it). Add through a narrow seam (e.g. `ISnapshotRecipientListener`) so the builder does not depend on the sink type.
- Removal: the sink implements `IClientConnectionListener` and is added to the `ClientConnectionListenerFanOut` in composition; `RemoveClient` drops the id.
- `MobLifecycleMessageEmitter` is constructed with the gated sink instead of the outbox; its own code does not change.
- Do **not** change other zone-wide messages (player `EntityDied`, `EntityRespawned`, `AppearanceChanged`, chat relay, `PlayerJoinedZone`): they share the early-delivery behaviour, accepted by ADR-015 Decision 1. Note it in the completion notes; no TD unless the user asks.
- Keep `CONSTRUCTION_ORDER` and the composition tests green; build the sink before the emitter and the snapshot builder.

---

## Out of Scope

- Story 005: the client side (accepting these messages before Entered).
- Gating any other zone-wide message.

---

## QA Test Cases

- **AC-4** (after the build): gap covered
  - Given: zone Active, client A Entered, client B connected; B's snapshot built at tick T (mob M1 alive, mob M2 alive)
  - When: in T+1 M3 spawns, in T+2 M2 dies; B is still not Entered
  - Then: B's recorded sends, in order: `LocalPlayerIdentity`, fragments (then the other entry messages: `SessionReady`, cooldown snapshot), `MobEnteredZone(M3)`, `EntityDied(M2)`; A also got both
- **AC-2** (before the build): B connected at T-3; at T-2 M4 spawns, at T-1 M5 dies → no `MobEnteredZone`/`EntityDied` to B; A got both; B's snapshot contains M4
- **AC-5** (same tick): spawn in the build tick before `SendSnapshot` → in the snapshot, not sent to B; after it → sent once, after B's last fragment
- **AC-5** (no duplicate): M1 (in snapshot) produces no `MobEnteredZone` to B
- **AC-3** (order): no lifecycle message to B precedes B's last fragment in the recorded send order
- **AC-6** (disconnect/reconnect): B disconnects → later spawns send nothing to B's old id and log no `UnknownClient` warning; reconnect under id B' → gated from B''s `SendSnapshot` on
- **AC-7**: ordering assumption documented (code references in the completion notes)

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/EntityDisplay/MobLifecycleEntryGap_tests.cs` — must exist and pass

**Status**: [x] Created and passing (18 tests, 2026-12-10)

---

## Dependencies

- Depends on: Story 001, Story 002 (both Complete)
- Unlocks: Story 005 (no reorder buffer needed; accept before Entered), Story 010

---

## Completion Notes
**Completed**: 2026-12-10
**Criteria**: 7/7 passing (all automated; suite !Database 10557/10557, 14:04Z)
**Deviations**:
- ADR-015 Decision 1 exception: the three lifecycle messages reach a client only after its snapshot (`SnapshotGatedZoneBroadcastSink`), not from connect; noted in ADR-015 and ADR-017 (user decision at readiness).
- Snapshot re-request (`ZoneSnapshotRequestService`) keeps the client gated, so a mob announced live can reappear in the re-sent snapshot; story 005 AC updated (a snapshot replaces the registry); pinned by a test.
- TD-134 logged: the priority-path cap counts exempt messages and defers the OLDEST non-exempt ones, so in theory a same-tick spawn + death under cap pressure sends `EntityDied` before `MobEnteredZone` (pre-existing outbox behaviour).
- Not applied (code review #7, reviewer advised leaving it): `OnSnapshotSent` fires even when the outbox refused the fragments; an unknown id stays gated (refusal logs) until its disconnect.
- Other zone-wide messages (player `EntityDied`, `EntityRespawned`, `AppearanceChanged`, relay, `PlayerJoinedZone`) keep the connect-time audience, by design (ADR-015 D1); no TD.
**AC-7 ordering**: one ordered pipeline per client — every `AddPriority` row is `ReliableOrdered` (`MessageRoutingRegistry.cs` `AddPriority`, NGO `ReliableSequenced` in `NgoClientMessageSender`), one queue and one sequence counter per client (`ClientMessageOutbox.FlushClient`), exempt messages (identity, fragments) first in their flush.
**Files**: new `src/ServerLogic/ZoneInstancing/IZoneSnapshotRecipientListener.cs`, `src/ServerLogic/ZoneServer/SnapshotGatedZoneBroadcastSink.cs`; modified `ZoneSnapshotBuilder.cs` (`SetRecipientListener`), `ZoneServerComposition.cs` (sink before the emitter, `MobLifecycleRecipients`, 5th fan-out listener), `IZoneClientBroadcastSink.cs` (doc); tests updated: `ZoneServer_CompositionWiring_tests.cs`, `MobLifecycleBroadcast_tests.cs`.
**Test Evidence**: Integration — `tests/EditMode/EntityDisplay/MobLifecycleEntryGap_tests.cs` (18 tests, 3 fixtures)
**Code Review**: Complete (`/code-review` APPROVED WITH SUGGESTIONS, "fix all" applied; QL-TEST-COVERAGE and LP-CODE-REVIEW skipped, lean)
