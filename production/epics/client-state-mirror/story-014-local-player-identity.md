# Story 014: Local Player Identity Message (the client's own entity id)

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (Foundation wire type + ServerLogic sender + Client session)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: S–M (~3–5 h: codec + routing entry, two send sites, session handling, rig test, GDD lines)

## Context

**GDD**: `design/gdd/zone-instancing.md` (CR-ZI-8 entry steps), `design/gdd/networking-wire-protocol.md` (receiver asserts `== localPlayerEntityId`), `design/gdd/combat-ui.md` (TR-cui-010)
**Requirement**: `TR-cui-010` (client prerequisites for the action bar: the request senders of story 004 need the sender entity id). The rules this story serves:
- `zone-instancing.md` CR-ZI-8 step 5: "EntityID minted. Player slot written: `EntityID`, `CharacterID`, `ZoneSessionState = Connected`." Step 6: "`ZoneStateSnapshot` assembled and emitted to joining client (bulk transfer, R-OD …)." The minted id never reaches the client today; this story sends it between steps 5 and 6.
- `zone-instancing.md` CR-ZI-8 dual-gate invariant: "The client must receive both `SessionReady` and a complete `ZoneStateSnapshot` reassembly before rendering or sending RPCs." Every RPC carries the sender `EntityID` in its 14-byte envelope, so the id must be known by then.
- `networking-wire-protocol.md` `SelfDamageEvent`: "The receiving client must assert `attackerEntityId == localPlayerEntityId`"; `DeathStateEntered` / `RespawnConfirmed`: "receiver asserts entityId == localPlayerEntityId". These assume a `localPlayerEntityId` the client has no source for.
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-004 (NGO unnamed messages, envelope, delivery classes), ADR-012 (the client reads its state through Client code fed by messages)
**ADR Decision Summary**: Server state reaches the client as typed messages registered in `MessageRoutingRegistry` with a channel, direction and delivery context.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C# codec, sender and session code; no new engine API.

**Control Manifest Rules (this layer)**:
- Required: every message has a `MessageRoutingEntry` (pillars, channel, direction, delivery context, rationale)
- Required: the message id range matches its delivery class (R-OD ids are `0xE000–0xEFFF`)
- Forbidden: Client code referencing `ServerLogic`

*Why this story (story 004 readiness, 2026-12-04, user decision: a new server story):* every client request is registered with the 14-byte `ClientEntityMessageEnvelope` (`InboundRequestDispatcher` sets `CarriesSenderEntityId = true` for all requests), the guard chain rejects a sender entity the connection does not own (`RegisterEntityOwnership`), and `SkillCastRequest` V-1 checks `casterEntityId == sender`. No message tells the client which entity is its own: the snapshot's `EntityState` has no self flag, `ZoneEntryAck` is client → server, `SelfResourceUpdate` has no id. Stories 004 (senders) and 006 (`ILocalTargetView.LocalPlayerEntityId`, local `EntityState`) need it. Several GDD rules already assume a `localPlayerEntityId` on the client (`SelfDamageEvent`, `DeathStateEvent`, `RespawnConfirmed` receiver asserts).

---

## Acceptance Criteria

- [x] **Wire type**: a new Foundation message `LocalPlayerIdentity` with one field `EntityId` (`EntityID`, uint32 = 4-byte body; 10-byte `ServerMessageEnvelope` + 4 = 14 bytes); `MessageTypeId = 0xE1A2` (next after `ActionBarLayoutMessage` 0xE1A1; free in `src/`, `design/`, `docs/` 2026-12-04; R-OD, so inside `0xE000–0xEFFF`). Codec `WriteBody` / `TryReadBody` (strict: body length must be 4; `EntityID` 0 is refused) with round-trip and malformed-body tests.
- [x] **Routing entry**: `MessageRoutingRegistry` entry added with `AddPriority` (the helper `ZoneStateSnapshotFragment` and `ZoneEntryAck` use): pillar `DesignPillar.Infrastructure`, channel `NetworkChannel.ReliableOrdered`, direction `MessageDirection.ServerToOwningClient`, delivery context `MessageDeliveryContext.PriorityPath`, not an MCR-3 exception; rationale "Client identity for request envelopes and self asserts (CR-ZI-8 between steps 5 and 6); must precede the snapshot on the same ordered channel; enqueued cap-exempt with the snapshot (CR-NET-7.7 connection-phase transfer)."
- [x] **Server send on admission**: `ZoneEntryCompletion.OnPlayerAdmitted` enqueues `LocalPlayerIdentity { entityId }` to the joining client with `isCapExempt: true` **immediately before** `SendSnapshot(clientId)`, so on the ordered channel it arrives before every snapshot fragment.
- [x] **Server send on reconnect**: `ZoneEntryCompletion.OnPlayerReconnected` sends it the same way, before the snapshot, to the new client id.
- [x] **Client session**: `ClientZoneSession` handles `0xE1A2` itself (like the snapshot fragments, not through the dispatcher) while `AwaitingEntry`, and exposes `uint LocalEntityId` (0 until received). It is set before the session reaches `Entered`, so at `Entered` it is never 0. A second identity in the same entry with a different id is logged and the latest kept. The value is cleared to 0 when the session leaves `Entered` (reconnect, end) and is set again by the next entry's message. Outside `AwaitingEntry` the message is ignored.
- [x] **Missing identity**: if the snapshot completes while `LocalEntityId` is 0, the session does not enter: it fails entry with a new `ZoneEntryFailureReason.MissingLocalIdentity` (a protocol error: the server always sends it first on the ordered channel) and logs once. There is no retry within the same session: `FailEntry` ends it, and `Begin` needs `Idle`, so a new attempt is a new session (code review 2026-12-04).
- [x] **End-to-end**: a composed zone rig test (the two-client rig used by story 002 / 003) shows each client receives exactly one `LocalPlayerIdentity` with its own entity id, before its first `ZoneStateSnapshotFragment`; on a token reconnect the new connection receives it again, before the snapshot.
- [x] **GDD propagation**: `design/gdd/networking-wire-protocol.md` gains the `LocalPlayerIdentity` schema entry (id `0xE1A2`, sizes, cap-exempt with the entry snapshot) and its name in the Path 1 priority list, and a Last Updated line; `design/gdd/networking-channel-contract.md` gains its row (R-OD, S → owning client); `design/gdd/zone-instancing.md` CR-ZI-8 step 6 notes the identity message sent before the snapshot.

---

## Implementation Notes

- Send through the same zone outbox the snapshot builder uses, **cap-exempt**; one per entry, no per-tick cost. Ordering checked at readiness 2026-12-04: `ZoneStateSnapshotFragment` is registered with `AddPriority` (`NetworkChannel.ReliableOrdered` / `PriorityPath`), the same channel as this message, and fragments are enqueued cap-exempt. `PriorityPathQueue` sends exempt messages in enqueue order and never defers them, but when the per-tick cap would be exceeded it displaces the *oldest non-exempt* message to the next tick. A non-exempt identity enqueued before a multi-fragment snapshot could therefore be sent after it; cap-exempt keeps it first. The rig test in AC End-to-end checks the order.
- The `EntityID` 0 refusal matches the session's "0 = unknown" meaning.
- Existing session tests that build a snapshot by hand need the identity message first; update them (expected files outside the list: `tests/EditMode/**/ClientZoneSession*` tests, `ZoneEntryCompletion` tests).
- `AssemblyBoundaryLists` / routing-registry count tests may need the new id.

## Performance

One 14-byte reliable message per zone entry (cap-exempt, so it uses no priority-path cap slot); no allocation on the client (the session stores a uint).

---

## Out of Scope

- Story 004: using the id in the request envelopes.
- Story 006: `ILocalTargetView.LocalPlayerEntityId` and picking the local `EntityState` out of the snapshot.
- The existing self asserts (`SelfDamageRecipientGuard` etc.) wiring to this id: the mirror stories that handle those messages.

---

## QA Test Cases

- **AC Wire type**: round trip of `EntityID(42)`; body length 3 or 5 → `TryReadBody` false; id 0 → false.
- **AC Server send**: fake outbox on `ZoneEntryCompletion` → admission enqueues identity (`isCapExempt` true) then fragments (index order); reconnect same order to the new client id. With the real `ClientMessageOutbox`, a snapshot of more fragments than `PRIORITY_PATH_CAP` still flushes the identity first.
- **AC Client session**: fake transport; identity then fragments then complete → `Entered`, `LocalEntityId == 42`; disconnect while Entered → 0; reconnect entry with id 42 again → 42.
- **AC Missing identity**: fragments only → `EntryFailed(MissingLocalIdentity)`, state not `Entered`, one log (`LogAssert`).
- **AC Ignored outside AwaitingEntry**: identity while `Entered` → `LocalEntityId` unchanged, nothing forwarded to the dispatcher.
- **AC End-to-end**: two clients in the composed rig; each one's first R-OD message from the zone is its own identity.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ClientStateMirror/LocalPlayerIdentity_tests.cs` (codec, server send order, session) and the composed-rig test — must exist and pass

**Status**: [x] Created — LocalPlayerIdentity_tests 17, LocalPlayerIdentity_Composition_tests 2, EntryCompletion +2; all passing (suite !Database 10059/10059, 2026-12-04 14:59:07Z)

---

## Dependencies

- Depends on: Story 001 (Complete: session message handling / dispatcher split)
- Unlocks: Story 004, Story 006

---

## Completion Notes
**Completed**: 2026-12-04
**Criteria**: 8/8 passing (all automated; GDD propagation done)
**Deviations** (advisory, accepted):
- The admission / reconnect send-order tests are in `tests/EditMode/Integration/ZoneInstancing/ZoneInstancing_EntryCompletion_tests.cs` (they reuse its fixture), not in `LocalPlayerIdentity_tests.cs`.
- The outbox-cap test uses fragment-typed messages above `PRIORITY_PATH_CAP`, not a real multi-fragment snapshot; the composed-rig test covers the real snapshot order.
- `ClientZoneSession.CompleteEntry` stops the transport and resets the collector before `FailEntry` (idempotent, same as the sibling entry-failure paths).
- Code review: `LocalEntityId` is cleared after `NotifyZoneExit`, so zone exit listeners can read it.
- Files outside the list (expected by the implementation notes): `ClientZoneSession_tests.cs` and `ClientMessageDispatcher_tests.cs` (`Feed` helpers send the identity first), `ZoneInstancing_EntryCompletion_tests.cs` (fake outbox accepts the identity), `AssemblyBoundaryLists.cs` (+2 types).
**Test Evidence**: Integration: `tests/EditMode/ClientStateMirror/LocalPlayerIdentity_tests.cs` (17), `LocalPlayerIdentity_Composition_tests.cs` (2), `ZoneInstancing_EntryCompletion_tests.cs` (+2)
**Code Review**: Complete (unity-specialist ISSUES 1 should-fix + 3 nits; qa-tester GAPS; all fixed or answered)
