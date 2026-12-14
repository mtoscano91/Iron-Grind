# Quick Design Spec: Ghost entry on disconnect (TD-119, TD-132, TD-105)

**Type**: Addition
**System**: Networking Session (zone process) / Zone Instancing
**GDD Reference**: `design/gdd/networking-session.md` — ST-NET-1, CR-NET-6.1, EC-NET-1; `design/gdd/networking-ghost-session.md` — CR-GH-3, CR-GH-5, CR-GH-6; `design/gdd/enemy-ai.md` — CR-AI-10; `design/gdd/zone-instancing.md` — CR-ZI-17
**Date**: 2026-12-14
**Estimated Implementation**: ~6 h

## Change Summary

A closed connection makes an entered character a ghost on the next tick instead of after the 10 s heartbeat timeout, and the zone slot is marked as a ghost whenever the session is one.

## Motivation

- TD-132: after a drop, the gateway refuses the token reconnect while the session is still `Connected`, so the player waits 10-15 s.
- TD-119 / TD-105: after a drop the session machine moves to `Disconnected_SessionActive`, but the `ZoneSlotPool` slot stays `Connected`. The snapshot ghost flag, the zone close steps and the ghost-death check (`ZoneSlotGhostStatusSource`) therefore never see a ghost created by a drop.

TD-136 (login while a ghost exists duplicates the character) is **not** part of this spec: it is not a bug. The gateway evicts the old session before it admits a password login, and client A's log of the 2026-12-11 run shows `entity removed id=50` at 18:14:47.574 before `entity added id=63` at 18:14:48.207. AC-9 adds the regression test.

## Design Delta

`networking-session.md` ST-NET-1 said: "a closed transport adds no transition — the client stops producing activity". **Changed** (user decision 2026-12-14, reverses 2026-11-11): a closed transport of an entered client is a second trigger of the same transition.

`enemy-ai.md` CR-AI-10 listed "Disconnected" as a standard target invalidation, against CR-NET-6.1, CR-GH-3 and CR-GH-5 (a ghost keeps taking damage and mobs may keep attacking it). **Changed** (user decision 2026-12-14): a ghost stays a valid target; otherwise closing the connection would be an instant escape from a fight.

## New Rules / Values

1. **Close input.** The transport's removal callback only records the connection id. On the tick, after the logout drain and before `EvaluateTimeouts`, each record is applied: if a player slot holds that connection and its session is `Connected`, the session moves to `Disconnected_SessionActive` with `SessionExpiryTick = currentTick + SESSION_TTL_SECONDS × TICK_RATE_HZ` (the same expiry rule as the heartbeat path).
2. **Heartbeat path unchanged.** A client that goes silent without closing is ghosted after `HEARTBEAT_TIMEOUT_SECONDS` (10 s).
3. **Session end in flight.** If a session end of the account is in flight when the record is applied (for example a clean-logout save), the record is kept and checked again each tick. When the session is gone, the record is dropped; when it is still `Connected` (the save failed), rule 1 runs then.
4. **Matched by connection.** A record whose connection holds no player slot is dropped: the slot was released, or a reconnect already bound it to a newer connection. An entering slot (no `ZoneEntryAck`) keeps CR-ZI-17 case (c). A session that is not `Connected` is left as it is.
5. **Slot follows the session.** Each tick, after `EvaluateTimeouts` and before the ghost TTL loop, the slot of every `Disconnected_SessionActive` session is set to `ZoneSessionState.Disconnected_SessionActive`, whichever path ghosted it. `RebindClient` sets it back to `Connected` on a reconnect, as today.
6. **Mobs and ghosts.** `ZoneAggroCandidateSource` accepts ghost slots, both for new aggro and for keeping a target. Dead players stay excluded.
7. **Failed reconnect.** `ZoneEntryAdmission` keeps its record that the ghost's old connection is gone until a reconnect succeeds, so a later attempt does not close that connection again (TD-105).

8. **Zone close keeps saving dropped players** (added during implementation, 2026-12-14). The zone close steps hand ghost slots to `IZoneTeardownSessionSink`, whose production default only logged (TD-079). Dropped players were saved at zone close only because their slots were wrongly `Connected`. The default sink now saves a ghost with its live state (`SaveSession(ZoneClosed)`), as before rule 5. The pre-disconnect snapshot (CGS-3) stays open in TD-079.

No new tuning knobs, messages or wire changes.

**Consequence of rule 5:** a ghost that is killed now takes the existing ghost-death path (CR-GH-6): the session ends and the normal death and respawn flow does not start.

**Out of scope**
- Telling clients already in the zone that a player became a ghost (`IsGhost` broadcast, CR-GH-3 / AC-GH-1); the flag only travels in the entry snapshot today.
- `GHOST_COMBAT_TTL_MINUTES`.
- TD-137 (closing the client does not deliver the logout).
- Lowering the client's reconnect retries: still needed when the client notices the drop before the server does.

## Affected Systems

| System | Impact | Action Required |
|--------|--------|-----------------|
| `ConnectionStateMachine` | New transition input for a closed transport | Code |
| `ZoneInstancingWiring` | Record and drain closes; slot sync each tick | Code |
| `ZoneEntryAdmission` | Rule 7 | Code |
| `ZoneAggroCandidateSource` | Rule 6 | Code |
| Zone close steps | Ghosts reach step 3 of the close, which did not save | Code (rule 8) |
| Death & Respawn, entry snapshot, self resource stream | Read the slot state, so they now see drop ghosts | Tests, no code expected |
| `networking-session.md`, `enemy-ai.md` | Rules above | GDD edit (applied with this spec) |
| `docs/tech-debt-register.md` | TD-119, TD-132, TD-105 resolved on completion; TD-136 closed, not a bug | Register |

## Acceptance Criteria

- [x] AC-1: A closed connection of an entered `Connected` client makes the session `Disconnected_SessionActive` on the next tick, with expiry = that tick + 6000. The entity and slot stay; no save, no `PlayerLeftZone`.
- [x] AC-2: A token reconnect after that tick succeeds on the first attempt and keeps the EntityID.
- [x] AC-3: A silent but open connection is still ghosted at tick 200, not 199.
- [x] AC-4: A close during a clean-logout save gives a clean logout (`Graceful`, no ghost) when the save succeeds, and a ghost when it fails. A logout and a close in the same tick behave the same way.
- [x] AC-5: A close of the old connection reported after a reconnect changes nothing.
- [x] AC-6: On both paths the slot state and the snapshot ghost flag show the ghost; after a reconnect both show a connected player.
- [x] AC-7: A mob keeps attacking a target that becomes a ghost. Killing the ghost runs the ghost-death path once and never enters `DEAD`. (Tested in parts: target selection keeps ghosts, the slot reads as a ghost after a close, and the existing ghost-death tests; no single test runs a whole fight.)
- [x] AC-8: After a failed reconnect, the next reconnect does not call `DisconnectClient` on the old connection and logs no error.
- [x] AC-9: A password login while a ghost exists sends the other clients `PlayerLeftZone` for the old entity before `PlayerJoinedZone` for the new one; the character holds one slot (TD-136 regression).
- [x] AC-10: With no close pending, the per-tick work (close drain and slot sync) allocates nothing.
- [x] AC-12: A zone that closes while a dropped player is a ghost saves that player once (rule 8).
- [x] AC-11 (manual): two-client run — "Drop connection" recovers in about 2 s instead of 10-15 s. PASS 2026-12-14: 1.64 s and 1.39 s; `production/qa/evidence/ghost-entry-on-disconnect-evidence.md`.
- [x] No regression: the existing EditMode suite passes (`!Database`): 10814 passed / 0 failed, 2026-12-14. `test_transport_close_changes_nothing_and_the_client_is_ghosted_ten_seconds_after_its_last_activity` is replaced by AC-1.

## GDD Update Required?

Yes, applied 2026-12-14: `networking-session.md` (ST-NET-1) and `enemy-ai.md` (CR-AI-10, EC-AI-2, AC-AI-23) and `networking-ghost-session.md` (CR-GH-1).
