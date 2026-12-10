# Story 003: Entry Gap — Joiner Receives Lifecycle Messages

> **Epic**: Entity Display
> **Status**: Ready
> **Layer**: Feature (server)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: S–M

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` R5; `design/gdd/zone-instancing.md` CR-ZI-8 (zone entry steps 5–11); `design/gdd/networking-wire-protocol.md` `MobEnteredZone` note (entry gap)
**Requirement**: `TR-ent-002` (R5, server half)

**ADR Governing Implementation**: ADR-009 (zone entry sequence); ADR-014 (send order); ADR-004 (one R-OD pipeline per client, in order)
**ADR Decision Summary**: A joining client is sent `LocalPlayerIdentity` and the snapshot fragments on the R-OD priority path; messages enqueued later for that client follow them in order.

**Engine**: Unity 6.3 LTS | **Risk**: MEDIUM (NGO reliable-sequenced ordering across the priority path and the fragments)
**Engine Notes**: Confirm that snapshot fragments (bulk range 0xF000) and R-OD priority messages share one ordered pipeline per client; if not, the client buffer (story 005) must cover the reorder.

**Control Manifest Rules (this layer)**:
- Required: composition in `ZoneServerComposition`; sends through the outbox only

---

## Acceptance Criteria

- [ ] From the tick the server builds a joining client's `ZoneStateSnapshot`, that client is in the recipient set of `MobEnteredZone`, `MobLeftZone` and mob `EntityDied`, and it never misses a lifecycle change that the snapshot did not include.
- [ ] A lifecycle message for the joiner is never sent before that joiner's last snapshot fragment.
- [ ] A mob that spawns and a mob that dies between the joiner's snapshot build and its `ZoneEntryAck` both produce one message each to the joiner (integration test).
- [ ] A mob already in the snapshot is not also announced by `MobEnteredZone` to that joiner (no duplicate), unless it is a later spawn with a new id.
- [ ] Ordering assumption recorded: whether fragments and priority messages share one ordered pipeline (code reference or test); if they do not, story 005's buffer is extended to cover it and the story notes say so.

---

## Implementation Notes

- Find where the zone-wide recipient set (`EnqueueToAllClients`) adds a client today (connect? `ZoneEntryAck`? `SessionReady`?). If it adds at `ZoneEntryAck`, the gap is real: add the joiner at its snapshot-build tick for these three message types, or replay the changes since the build tick on ack. Prefer the smallest change that keeps one recipient rule; settle at readiness.
- Do not change when other zone-wide messages (`PlayerJoinedZone`, chat, appearance) reach a joiner unless the same gap applies and the change is free; note it otherwise.

---

## Out of Scope

- Story 005: the client side (accepting these messages before Entered).

---

## QA Test Cases

- **AC-3**: gap covered
  - Given: zone Active, client A Entered, client B joining; B's snapshot built at tick T (mob M1 alive, mob M2 alive)
  - When: in T+1 M3 spawns, in T+2 M2 dies; B acks at T+3
  - Then: B's recorded sends, in order: identity, fragments, `MobEnteredZone(M3)`, `EntityDied(M2)`; A also got both
  - Edge cases: spawn in the same tick as the build (after it) → sent; before it → in the snapshot, not sent
- **AC-4**: no duplicate — M1 (in snapshot) produces no `MobEnteredZone` to B
- **AC-2**: order — no lifecycle message to B precedes B's last fragment in the recorded send order
- **AC-5**: ordering assumption documented (code reference in the story's completion notes)

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/EntityDisplay/MobLifecycleEntryGap_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001, Story 002
- Unlocks: Story 005 (client buffer decision), Story 010
