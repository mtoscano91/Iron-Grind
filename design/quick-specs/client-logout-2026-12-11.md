# Quick Design Spec: Client logout message (TD-103)

**Type**: Addition
**System**: Networking Session (zone process + client session)
**GDD Reference**: `design/gdd/networking-session.md` — ST-NET-1 row "Connected → Disconnected_SessionExpired: client sends explicit disconnect", AC-NC-26; `design/gdd/character-persistence.md` — `SaveSession(CleanLogout)`, load/save rule 9; `design/gdd/networking-wire-protocol.md` — zone-entry block `0xE130`–`0xE13F`
**Date**: 2026-12-11
**Estimated Implementation**: ~6 h

## Change Summary

Adds the missing client → server logout message, `LogoutRequest` (`0xE137`, empty body, connection-level). The zone runs the existing clean-logout path (`SessionEndCoordinator.BeginCleanLogout` → `SaveSession(CleanLogout)` → `ConnectionStateMachine.ProcessExplicitDisconnect`) and closes the transport when the save succeeds. The client's `Leave()` sends the request while Entered, waits for the server's close, and closes the transport itself after `LOGOUT_CLOSE_TIMEOUT_SECONDS` (5 s). A player who quits leaves the zone at once (`PlayerLeftZone(Graceful)`) instead of staying a ghost for 10 s + 300 s.

## Motivation

TD-103 (Zone Instancing Story 016, 2026-11-11): a client that quits on purpose looks the same as a dropped one, so its character stays in the zone as a ghost for the full `SESSION_TTL_SECONDS`. Seen in the Entity Display story 010 two-client run (AC-5 passed only after the ghost TTL). It also makes TD-136 (fresh login while a ghost exists duplicates the character) easy to hit.

Facts found 2026-12-11 (code research for this spec):
- `SessionEndCoordinator.BeginCleanLogout(accountId, onResult)` exists and is tested, but nothing calls it in production. It throws when the account is not `Connected` and returns `false` when a session end is already in flight. On a failed save it leaves the session `Connected` and reports the result. On success it calls `ProcessExplicitDisconnect` (entity removed, `PlayerLeftZone(Graceful)`, session released).
- No logout message exists in the wire protocol or `MessageRoutingRegistry`. `0xE137` is unused (the zone-entry block holds `ZoneEntryAck` 0xE134, `PlayerLeftZone` 0xE135, `SessionHandshake` 0xE136).
- `ClientZoneSession.Leave()` only stops the transport. `OnDisconnected` while `Entered` starts a reconnect, so a server-initiated close after a logout would be treated as a drop unless the client knows it is leaving.
- The server closes a transport through `IInboundTransportDisconnector.DisconnectClient` (used by `SessionHandshakeIntake` and `ZoneEntryAdmission`).

## Design Delta

`networking-session.md` ST-NET-1 already defines the transition ("Client sends explicit disconnect — skip TTL; write final state to persistence immediately; release entity and session") and AC-NC-26 its outcome, but no message carries it. This spec names the message and its handling. No existing rule, schema, size or enum changes.

Decisions (user, 2026-12-11):
- **No server reply.** The server's transport close is the success signal. A failed save is not reported: the client's timeout closes the transport, the session ghosts after the heartbeat timeout, and the TTL save retries (character-persistence.md rule 9 allows "the client may retry logout **or** receive an error"; this spec does neither for MVP).
- **Connection-level**, like `HeartbeatMessage`: never held by the session-ready gate, never enters the gameplay inbox, matched by connection, not by `SenderEntityID`.

## New Rules / Values

**Message**
1. `LogoutRequest` — MessageTypeID `0xE137`, client → server, R-OD, empty body. Standalone size: 10 bytes (envelope only; no `SenderEntityID`, like `SessionHandshake` and `HeartbeatMessage`). A non-empty body is malformed: dropped, one warning per connection, connection kept.
2. Routing row: client → zone, connection-level (ADR-014 Decision 1 classification row), not gated, no dedup key (a duplicate is handled by rule 5).

**Zone handling** (on the tick, in the wiring step, after the activity drain and before `EvaluateTimeouts`, so a logout received in the same tick as a heartbeat timeout wins)
3. The receive callback only records the request per connection; the tick drains the records without allocation per tick.
4. For a connection whose player slot's account is `Connected`: call `BeginCleanLogout(accountId, onResult)`. On `Success`, `onResult` calls `DisconnectClient(transportClientId)` for that connection (the entity is already removed and `PlayerLeftZone(Graceful)` sent by the coordinator). On a non-`Success` result: log one warning, keep the connection (the client's timeout ends it; rule 8).
5. `BeginCleanLogout` returns `false` (a session end already in flight — a second `LogoutRequest`, or an eviction): ignored, no log beyond debug.
6. Connection with no player slot, or account not `Connected` (Connecting, entering slot not yet `Connected`, `Disconnected_SessionActive`, `Reconnecting`): ignored, one `UnexpectedLogoutRequest` warning per connection. Never throws into the tick.
7. A request recorded for a connection that closed before the tick drains it is still handled by its slot's account if that account is `Connected` (the transport drop has not ghosted it yet); otherwise rule 6.

**Client**
8. `ClientZoneSession.Leave()`:
   - State `Entered`: send `LogoutRequest`, move to a new `Leaving` state, keep pumping the transport. The session ends (as today's `Leave`) when the transport reports disconnected **or** `LOGOUT_CLOSE_TIMEOUT_SECONDS` = 5 s pass, whichever comes first; the client then stops the transport itself. In `Leaving`, a disconnect never starts a reconnect and no heartbeat or other message is sent.
   - Any other state: unchanged (stop the transport, end the session).
   - `Leave()` while already `Leaving`: ends at once (stop the transport).
9. `LOGOUT_CLOSE_TIMEOUT_SECONDS` = 5, tuning knob (range [1, 15]) in the client session config. 5 s covers a normal save (`SaveSession` is bounded by the tick-queue watchdog `PERSISTENCE_WATCHDOG_TICKS` = 200 = 10 s, but a healthy save is far shorter); a longer save just falls back to the ghost path.

**Out of scope**
- A `LogoutResult` reply and client retry UI.
- TD-136 (fresh login while a ghost exists) — separate item; this change makes it rarer, does not fix it.
- Logging out of a ghost whose transport is still open (TD-103's related note: `RecordInboundActivity` ignores `Disconnected_SessionActive`).
- Combat-logout restrictions (none in any GDD).
- The real client's logout UI; the dev harness Leave buttons use `Leave()`.

## Affected Systems

| System | Impact | Action Required |
|--------|--------|-----------------|
| Foundation wire protocol | New `LogoutRequest` type (id, size, empty-body check) | Code |
| `MessageRoutingRegistry` / ADR-014 classification | New connection-level row | Code |
| Zone wiring (`ZoneInstancingWiring`) | Receive-side record, tick drain, `BeginCleanLogout`, `DisconnectClient` on success | Code |
| `ClientZoneSession` | `Leaving` state, send + wait + timeout, no reconnect while leaving | Code |
| `networking-wire-protocol.md` | New entry beside `SessionHandshake` | GDD edit |
| `design/registry/entities.yaml` | New `LogoutRequest` entry | Registry |
| `docs/tech-debt-register.md` | TD-103 resolved (on completion) | Register |

## Acceptance Criteria

- [ ] AC-1: An Entered client's `Leave()` sends exactly one `LogoutRequest` (`0xE137`, 10 bytes) and moves to `Leaving`.
- [ ] AC-2: Through the real zone wiring, a `Connected` account's `LogoutRequest` gives exactly one `SaveSession(CleanLogout)`; on `Success`, on the save's completion tick: the entity is removed, every other in-zone client gets `PlayerLeftZone` with `DisconnectType.Graceful`, `NotifyZoneExit` is called once, the session is removed without entering `Disconnected_SessionActive`, and `DisconnectClient` is called once for that connection (AC-NC-26). (Corrected 2026-12-11 during implementation: no session end sends the gateway `SessionReleased` — that message is only for reservation release in `AdmittedEntries`; the logout path does what the TTL path does.)
- [ ] AC-3: A save that returns `DatabaseError` (or times out) leaves the session `Connected`, the entity in the zone and the connection open; no `PlayerLeftZone`; one warning.
- [ ] AC-4: A second `LogoutRequest` while the save is in flight starts no second save.
- [ ] AC-5: A `LogoutRequest` from a connection with no slot, or whose account is not `Connected`, changes nothing and logs one `UnexpectedLogoutRequest` warning per connection; a non-empty body is dropped with one warning.
- [ ] AC-6: A `LogoutRequest` and the heartbeat timeout in the same tick give the clean logout (`Graceful`), not a ghost.
- [ ] AC-7: Client in `Leaving`: a transport disconnect ends the session without a reconnect attempt; with no disconnect, the session ends and the transport is stopped at 5 s (not before); no heartbeat is sent while leaving.
- [ ] AC-8: `Leave()` outside `Entered` behaves as before (existing tests unchanged).
- [ ] AC-9: The tick drain allocates nothing per tick when no request is pending.
- [ ] AC-10 (manual): two-client run — B presses Leave; A sees B's entity removed within ~1 s; zone log shows the clean-logout save and `PlayerLeftZone ... Graceful`; no ghost.
- [ ] No regression: existing EditMode suite passes (`!Database`).

## GDD Update Required?

Yes — `design/gdd/networking-wire-protocol.md`: add the `LogoutRequest` entry (rules 1–2, the no-reply decision) next to `SessionHandshake`, and a "Last Updated" line; `design/registry/entities.yaml`: new `LogoutRequest` entry. No other GDD changes: ST-NET-1 and AC-NC-26 already describe the behaviour.
