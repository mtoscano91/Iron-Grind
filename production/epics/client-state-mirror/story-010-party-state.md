# Story 010: Client Party State (OQ-PP-4)

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: M

## Context

**GDD**: `design/gdd/party-system.md` (solo party rules, AC-PS-25); `design/gdd/networking-wire-protocol.md` (`PartyStateUpdate`, CR-NET-7.5); `design/ux/party-panel.md` Gap D / OQ-PP-4, States (Away row, Party ended by the other member), AC-PP-17; `design/ux/invite-banner.md` OQ-IB-9; `design/ux/action-bar.md` (solo → toast, party → chat line)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

> `party-panel.md` Gap D: "one shared client cache: the latest `PartyStateUpdate` (with the stale check) and member HP by `entityId`; the Ghost receipt stamps; the pending invite (id → asked name)."
>
> Away row: "The client stamps the time it **receives** the Ghost status … With no stamp (for example you reconnected yourself), plain 'Away'."

**ADR Governing Implementation**: ADR-012 (one shared client state behind a Foundation view)
**ADR Decision Summary**: One client party cache shared by the action bar, HUD frames, party panel, invite banner and player card.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#. Time comes from the injected `IClientSessionClock`; no `Time` in the logic. HP updates arrive at up to 20 Hz.

**Control Manifest Rules (this layer)**:
- Required: one shared instance; `ILocalPartyView.IsInParty` implemented from it
- Forbidden: per-screen party caches

---

## Design

New `src/Client/Mirrors/ClientPartyStateMirror.cs`: implements `ILocalPartyView` and `IClientZoneExitListener`. Constructor: `IClientSessionClock` (Ghost stamps).

State (Client-only reads; the Foundation view stays `IsInParty` only):
- the cached party: `HasParty`, `PartyId`, `SequenceId`, `IsSoloParty`, `MemberCount`, `LeaderIndex`, `GetMember(i)` (`PartyMemberSlot`, i < `MemberCount`);
- member HP / MP by entity id: `TryGetMemberHealth(entityId, out PartyMemberHealthUpdate)`;
- Ghost stamps: `TryGetGhostStamp(characterId, out double receivedAt)`;
- the latest received invite: `HasReceivedInvite`, `ReceivedInvite` (`PartyInviteReceived`).

Events: `PartyChanged` (roster), `Disbanded` (`uint partyId`), `MemberHealthChanged` (`uint entityId`), `InviteReceived`. *(At `/dev-story`: the disband event is named `Disbanded`, since a member named `PartyDisbanded` would hide the `PartyDisbanded` message struct inside the class; the cached snapshot is read as one `Party` property (`PartyStateUpdate`) plus `HasParty` and `GetMember(i)`.)*

Handlers registered on the dispatcher: `PartyStateUpdate` (0xE170), `PartyDisbanded` (0xE171), `PartyMemberHealthUpdate` (0x0305, R-U batch sub-message), `PartyInviteReceived` (0xE173).

Foundation addition: `BatchSubMessageCodec.TryReadPartyMemberHealthUpdateBody(ReadOnlySpan<byte> body, out PartyMemberHealthUpdate)` — the body-only reader the dispatcher's handlers need (the existing reader expects the 4-byte sub-message header), as `TryReadSelfResourceUpdateBody` (story 002).

---

## Acceptance Criteria

- [x] **State + stale check**: a `PartyStateUpdate` is applied when no party is cached, when its `PartyId` differs from the cached one (each party has its own counter; leaving gives a new solo id, AC-PS-25), or when its `PartyId` matches and `StaleDiscardComparer.IsNewerVersion(cached, incoming)` is true. Otherwise it changes nothing and raises nothing (AC-PP-17). An applied update replaces the cached party and raises `PartyChanged` once.
- [x] **IsInParty**: `IsInParty` = a party is cached, `IsSoloParty` is false and `MemberCount` ≥ 2 (party-system.md: solo parties have exactly 1 member; a real party ends below 2). False before the first snapshot of a zone session (the server only broadcasts on a `SequenceId` change).
- [x] **Disband**: `PartyDisbanded` whose `PartyId` equals the cached one raises `PartyDisbanded(partyId)` **before** the roster is cleared (the panel reads the other member from the cached snapshot, "Party ended by the other member"), then clears the party, its HP entries and Ghost stamps (`IsInParty` false) and raises `PartyChanged`. A `PartyDisbanded` for another `PartyId`, or with no party cached, changes nothing and logs one warning.
- [x] **HP**: `PartyMemberHealthUpdate` whose entity id is a current member's `EntityId` (slots i < `MemberCount`, `CharacterId` ≠ 0, `EntityId` ≠ 0) stores HP / MP by entity id and raises `MemberHealthChanged(entityId)`; for any other entity id it is ignored (no warning: the batch may race a roster change). When an update removes a member, that member's HP entry is dropped.
- [x] **Ghost stamps**: when an applied update shows a member (by `CharacterId`) with status Ghost whom the previously cached snapshot showed with another status, the mirror records `clock.Now` for that character. The first snapshot after zone entry (no cached party) records no stamp ("you reconnected yourself → plain Away"). A stamp is removed when the member's status is no longer Ghost or the member leaves; a member who stays Ghost keeps the first stamp.
- [x] **Received invite**: `PartyInviteReceived` stores the message as `ReceivedInvite` (`HasReceivedInvite` true) and raises `InviteReceived` on every arrival, including the 5 s re-sends. Repeat, replace, expiry and Joining rules belong to the invite banner (`invite-banner.md` States). `ClearReceivedInvite()` sets `HasReceivedInvite` false (the banner calls it when it closes).
- [x] **Zone exit**: `OnZoneExit()` clears the party, HP entries, Ghost stamps and the received invite; `PartyChanged` is raised only if `IsInParty` or `HasParty` was true.
- [x] **Malformed**: a body that fails its codec changes nothing and logs one warning per message type; a `PartyStateUpdate` with an unknown member status (`hadUnknownStatus`) is applied (status read as Online by the codec) and logs one warning.
- [x] **No allocation**: the `PartyStateUpdate`, `PartyDisbanded` and `PartyMemberHealthUpdate` handlers allocate nothing in steady state (`Is.Not.AllocatingGCMemory()`, as in stories 001 / 007 / 009); the HP table holds at most 4 entries in fixed storage. The invite handler is excluded (the codec decodes the inviter name into a string, once per invite).

---

## Implementation Notes

- Stale check: `StaleDiscardComparer.IsNewerVersion(current, candidate)` (CR-NET-7.5, RFC 1982). R-OD is ordered, so the check is defensive; AC-PP-17 still requires it.
- Fixed storage: the snapshot is a `PartyStateUpdate` value; the HP table is 4 slots keyed by entity id; Ghost stamps 4 slots keyed by character id. No dictionaries.
- `PartyMemberSlot.EntityId` may be 0 for a member not in the zone (OutOfZone); such slots get no HP entry.
- The server sends `PartyDisbanded` before the solo `PartyStateUpdate` (`PartyBroadcastStep` remarks), so a disband is always followed by a solo snapshot with a new `PartyId`.
- Story 011 clears its chat buffer from `PartyChanged` when `IsInParty` goes false.
- The Away countdown (295 s) and its constants (party-panel Gap C / OQ-PP-3) are the panel's; this mirror only stores the stamp.

---

## Out of Scope

- **The outgoing invite queue** ("id → asked name", `party-panel.md` "Matching answers to names"): pairing `PartyInviteResult` (0xE177) with the requests the player sent needs party invite request senders (none exist in `src/Client`) and the banner's Joining state (its Routing rule). It moves to the party panel epic, with the senders *(story-readiness decision 2026-12-04)*. This mirror does not handle `PartyInviteResult`.
- Party panel, invite banner, HUD party frames, player card (their own epics). TD-119. Party constants readable by the client (OQ-PP-3). `PartyXpIneligibleNotice`.

---

## QA Test Cases

- **AC State**: seq 5 then seq 4 (same id) → seq 5 kept, no event; seq 5 then seq 5 → no event; new `PartyId` with a lower seq → applied; first update → applied, `PartyChanged` once.
- **AC IsInParty**: new instance → false; solo (1 member) → false; 3 members → true; non-solo with 1 member → false.
- **AC Disband**: party cached → `PartyDisbanded` handler sees the cached roster, then false, members empty, HP and stamps gone, `PartyChanged`; other id → unchanged + one warning (second logs nothing more); no party → unchanged.
- **AC HP**: member update → stored, event; non-member → ignored, no event; member leaves → entry gone; `EntityId` 0 slot → no entry.
- **AC Ghost stamps**: Online → Ghost at clock 10 → stamp 10; still Ghost at 20 → stamp 10; Ghost → Online → no stamp; first snapshot with a Ghost member → no stamp; Ghost member leaves → no stamp.
- **AC Received invite**: received → stored, event; same again → event again; clear → `HasReceivedInvite` false.
- **AC Zone exit**: party → exit → all cleared, `PartyChanged`; exit with nothing cached → no event.
- **AC Malformed**: short body per type → unchanged, one warning per type; unknown status → applied, one warning.
- **AC No allocation**: warm-up then measure the three handlers (1,000 HP updates).
- **Codec**: `TryReadPartyMemberHealthUpdateBody` round-trips with `WritePartyMemberHealthUpdateBody`; short body → false.

---

## Performance

HP handler: O(4) lookup, no allocation, at up to 20 Hz per member. State handler: O(4) per membership change. No per-frame work (no `Tick()`).

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientPartyState_tests.cs` — must exist and pass

**Status**: [x] Created — 45 tests, passing (suite !Database 10303/10303, 2026-12-04)

---

## Files

- Create: `src/Client/Mirrors/ClientPartyStateMirror.cs`, `tests/EditMode/ClientStateMirror/ClientPartyState_tests.cs`
- Modify: `src/Foundation/Networking/WireProtocol/BatchSubMessageCodec.cs` (body-only HP reader)

---

## Dependencies

- Depends on: Story 001 (dispatcher, zone exit listener) — Complete
- Unlocks: Stories 011, 012

---

## Completion Notes
**Completed**: 2026-12-04
**Criteria**: 9/9 passing (all automated, `ClientPartyState_tests.cs` 45 tests, plus 2 for the HP body reader)
**Deviations**: Advisory — the disband event is `Disbanded` (a member named `PartyDisbanded` would hide the message struct); the snapshot is read as one `Party` property plus `HasParty` and `GetMember(i)`. Both noted in Design at `/dev-story`.
**Test Evidence**: Logic: `tests/EditMode/ClientStateMirror/ClientPartyState_tests.cs` (suite !Database 10303/10303)
**Code Review**: Complete (`/code-review` 2026-12-04, APPROVED WITH SUGGESTIONS; all suggestions applied except the `IsInParty` clamp and a `ref readonly` `Party`). QL-TEST-COVERAGE and LP-CODE-REVIEW skipped (lean mode).
