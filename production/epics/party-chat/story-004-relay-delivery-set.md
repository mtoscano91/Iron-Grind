# Story 004: Relay — Normal Path and Delivery Set

> **Epic**: Party Chat
> **Status**: Complete
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06
> **Estimate**: 3 h

## Context

**GDD**: `design/gdd/party-chat.md` CR-PC-1 steps 1–7, CR-PC-2, EC-PC-4, AC-PC-1, 3a, 3c (component level), 4, 13
**Requirement**: `TR-pc-004`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-004: Networking Library (NGO); ADR-010: Event Messaging Architecture
**ADR Decision Summary**: One R-OD send per recipient through the outbox; parties are zone-local at MVP, so OutOfZone comes from the Party System's member status.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C#; sends go through the existing R-OD outbox seam, not NGO directly.

**Control Manifest Rules (this layer)**:
- Required: sender identity from the authenticated connection (`InboundRequestContext`), never the payload
- Required: dependencies by interface (party reader, name lookup, client resolver, outbox) for unit testing
- Forbidden: client-supplied names; caching recipient clientIds across requests

---

## Acceptance Criteria

- [x] **AC-1 Pipeline order**: decode (malformed → `ChatMalformedPayload` log, no reply) → validate (Story 002; failure → `PartyChatRejected{reason}`) → solo check → throttle (`PartyChatThrottled`) → sender status → delivery → `RecordRelay`.
- [x] **AC-2 Delivery** (AC-PC-1): two Online members of one party: A sends → one `PartyChatMessage` to A (echo) and one to B, both with A's `senderEntityId`, A's server-side name and the exact validated bytes; a member of another party and a non-party player get nothing.
- [x] **AC-3 Dead receives** (AC-PC-3a): B is Dead → B gets the message. A Dead sender may also send.
- [x] **AC-4 Ghost / OutOfZone excluded** (AC-PC-3c component level, CR-PC-2): with B set Ghost and C OutOfZone in the registry, A's message goes to A only; no send is attempted for B or C (outbox records no entry for their clients).
- [x] **AC-5 Singleton echo** (AC-PC-4, EC-PC-4): all others ineligible → echo only, and a throttle slot is used.
- [x] **AC-6 Ineligible sender** (AC-PC-13): sender OutOfZone (or Ghost) → `PartyChatRejected{SenderNotEligible}`; no `PartyChatMessage` to anyone; no slot used.
- [x] **AC-7 Rejections**: a validation failure answers `PartyChatRejected` with the Story 002 reason and uses no slot; over the limit → `PartyChatThrottled`, nothing relayed.

---

## Implementation Notes

- New `src/ServerLogic/PartyChat/PartyChatService.cs` with a `HandleRequest(in InboundRequestContext, ReadOnlySpan<byte> body)` shaped like `ConsumableUseService` / `NpcShopService`.
- **Party reads**: use `PartyRegistry.GetPartyID`, `IsSoloParty` (via the party state) and `GetPartyMembersWithStatus(PartyID, Span<PartyMemberStatusEntry>)` — it already exists (epic open item 3 closed). Put them behind a narrow reader interface so tests can set statuses without driving presence; a stack-allocated `MAX_PARTY_SIZE` span, no allocation.
- **Sender** (confirmed at readiness 2026-11-26): `context.CharacterId` is the session's character (resolved through `IConnectionCharacterDirectory`) and is the sender for every lookup (party, status, name, throttle key). `context.SenderEntityId` is the envelope's `SenderEntityID` (already accepted by the guard chain). Story 005's spoof check compares it with `PartyRegistry.TryGetEntity(context.CharacterId)`.
- **Solo check**: `TryGetParty(GetPartyID(sender), out PartyState p) && p.IsSoloParty`; Story 004 only places the check in the pipeline (Story 005 owns the discard behaviour and logging).
- **Sender eligibility**: `GetMemberStatus(sender)` is `Online` or `Dead` → eligible; `Ghost` / `OutOfZone` → `PartyChatRejected{SenderNotEligible}`.
- **Recipient eligibility**: per `PartyMemberStatusEntry`, same test (`Online` or `Dead`); skip empty slots (`CharacterID.Invalid`). The sender is included (echo).
- **Outbox**: every send (`PartyChatMessage`, `PartyChatRejected`, `PartyChatThrottled`) uses `Enqueue(..., isCapExempt: false)` (Story 001 close-out). Do not copy `ConsumableUseService`, which passes `true`.
- **Throttle**: `IsThrottled(sender)` before the sender-status check; `RecordRelay(sender)` only after a relay (including echo-only); it does not enforce the limit (Story 003).
- **Name**: `ICharacterNameLookup.TryGetCharacterName` (CharacterPersistence) is the session-registry name source. Story 005 covers the missing-name path.
- **Recipient clients**: resolve per recipient at dispatch with `IPartyClientResolver` (not cached from the status snapshot).
- Build the `PartyChatMessage` body once into a reused buffer and send it to each recipient.
- Throttle, validator and codecs come from Stories 001–003.

---

## Performance

Event-driven, no tick budget (GDD Overview). Budget: no per-request heap allocation on the relay path except what the outbox already does per send.

---

## Out of Scope

- Story 005: spoof check, solo discard, missing name, per-recipient send failure, disband race, no-history check.
- Story 006: dispatcher registration and zone composition.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.* Fakes: party reader with settable statuses, name lookup, client resolver (CharacterID → clientId), recording outbox, fake clock.

- **AC-1**: rejection cases short-circuit (recording fakes): malformed → validator, throttle, party reader and outbox untouched; validation failure → throttle and party reader untouched; throttled → no member-status read (the solo check before it may read the party), no name lookup, no client resolve; every rejection → `RecordRelay` never called.
- **AC-2**: party {A, B} + party {C, D} + solo E: A sends "hi" → outbox has exactly 2 `PartyChatMessage` (to A, B); decoded fields match; C, D, E nothing.
- **AC-3**: B Dead → 2 sends; A Dead, B Online → 2 sends.
- **AC-4**: party {A, B Ghost, C OutOfZone} → 1 send to A.
- **AC-5**: as AC-4; then 4 more sends allowed and the 6th throttled (slot used by the echo-only relay).
- **AC-6**: A OutOfZone → 1 `PartyChatRejected` byte 4 to A; zero `PartyChatMessage`.
- **AC-7**: 129 chars → `PartyChatRejected(3)`, 5 valid sends follow without throttle; 6th valid → `PartyChatThrottled` (empty body).

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_Relay_tests.cs` — must exist and pass

**Status**: [x] Created 2026-11-26 — 22 cases (Relay 18 + RegistryReader 4), all pass (suite 9319/9319, 18:29:57Z)

---

## Dependencies

- Depends on: Stories 001, 002, 003
- Unlocks: Stories 005, 006

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 7/7 passing (all automated; AC-4 at component level per CR-PC-2, end to end waits for TD-119)
**Deviations**: None. Reader seam `IPartyChatPartyReader` + `PartyRegistryChatReader` closes epic open item 3. Story 004 placeholders (silent returns, `EntityID.Invalid` fallback, `"[Unknown]"` without log) are recorded in Story 005's Implementation Notes, with the open question on a slot used when every client resolve fails.
**Test Evidence**: Integration: `tests/EditMode/PartyChat/PartyChat_Relay_tests.cs` — 22 cases (PartyChat_Relay_Tests 18, PartyChat_RegistryReader_Tests 4); suite 9319/9319 (2026-11-26 18:29:57Z)
**Code Review**: Complete (CHANGES REQUIRED → fixed: HandleRequest split, test gaps G1–G10)
