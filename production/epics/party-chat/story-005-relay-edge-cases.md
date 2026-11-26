# Story 005: Relay Edge Cases

> **Epic**: Party Chat
> **Status**: Ready
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/party-chat.md` CR-PC-1 steps 1, 3, 7; CR-PC-4 token accounting; CR-PC-5; EC-PC-1, 2, 3, 7, 8, 10; AC-PC-10 (server side)
**Requirement**: `TR-pc-004`, `TR-pc-005`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-004: Networking Library (NGO); ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: Each `CustomMessagingManager.Send` is independent; the server keeps no message log; anomalies are logged and the request discarded without a reply.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C#.

**Control Manifest Rules (this layer)**:
- Required: anomaly logs through the project's server log seam (named anomaly ids)
- Forbidden: one recipient's failure aborting the others; server-side message history

---

## Acceptance Criteria

- [ ] **AC-1 Spoof** (step 1): a request whose payload `SenderEntityID` does not match the connection's entity → `ChatSpoofAttempt` logged, no reply, nothing relayed, no slot used.
- [ ] **AC-2 Solo** (step 3, AC-PC-10 server side): a solo player's valid message → no `PartyChatMessage` (not even an echo), no `PartyChatRejected`, no slot used.
- [ ] **AC-3 Token accounting** (CR-PC-4): solo discards, validation rejections, spoofs, malformed payloads and `SenderNotEligible` use no slot; only a relay does.
- [ ] **AC-4 Missing name** (EC-PC-7): `TryGetCharacterName` false → `ChatSenderNameMissing` logged, `senderName = "[Unknown]"`, delivery to every eligible member.
- [ ] **AC-5 Send failure isolated** (EC-PC-1, EC-PC-2): when the send (or client resolution) for one recipient fails / throws, the other recipients still receive; no rejection to the sender; the slot is still used.
- [ ] **AC-6 Disband race** (EC-PC-3): the party id resolves non-solo but the status read returns 0 members → no message, no rejection, no slot used.
- [ ] **AC-7 No history** (CR-PC-5, TR-pc-005): the service holds no message store; after relaying, a newly resolved recipient (reconnect) receives nothing until the next message.
- [ ] **AC-8 Same tick** (EC-PC-8): a `PartyChatMessage` and a `PartyChatThrottled` due to the same client in one tick are both sent, in order.

---

## Implementation Notes

- Extends `PartyChatService` from Story 004.
- Disband race "returns null or empty" → with the span API, `GetPartyMembersWithStatus` returns 0 for an unknown party; treat 0 as empty. If the sender is no longer in the returned slots, also silent drop.
- AC-5: wrap each per-recipient resolve + send so an exception is caught and logged (rule: per-recipient isolation); confirm at readiness whether the outbox can fail or only enqueue, and fake the failure at the seam that can.
- Anomaly names exactly `ChatSpoofAttempt`, `ChatSenderNameMissing`, `ChatMalformedPayload`.
- **Placeholders left by Story 004** (`PartyChatService`, code review 2026-11-26), each marked with a Story 005 comment:
  - unknown party (`PartyID.Uninitialized`), solo party and an empty snapshot (`count <= 0`) return silently;
  - a sender missing from its own snapshot gets `EntityID.Invalid` (0) in `PartyChatMessage` via `FindEntity` — Story 005 should drop silently instead (see the disband-race note above);
  - `ResolveName` falls back to `"[Unknown]"` with no `ChatSenderNameMissing` log;
  - `PartyChatMessage.TryWrite` failure (over-long stored name) returns silently;
  - a resolver failure skips that recipient with no log, and `RecordRelay` still runs.
- **Open design question (from Story 004 review):** if client resolution fails for every recipient, the sender included, a throttle slot is still used. Decide at readiness whether that is intended (GDD CR-PC-1 step 7 / AC-PC-10).
- Outbox exception today: propagates out of `HandleRequest`, recipients already enqueued keep the message, no slot used (documented in a remark on `HandleRequest`).

---

## Out of Scope

- Story 006: wiring; Story 007: real reconnect (AC-PC-9 end to end).
- Client display of any of this (presentation, D1).

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.* Same fakes as Story 004 plus a log capture and a failing outbox / resolver.

- **AC-1**: payload entity 99, connection entity 7 → log contains `ChatSpoofAttempt`, outbox empty; then 5 valid sends relay, 6th throttled.
- **AC-2**: solo A → outbox empty.
- **AC-3**: 1 each of solo, 129 chars, spoof, malformed, OutOfZone sender; then 5 valid relays succeed and the 6th is throttled.
- **AC-4**: lookup returns false → both recipients get `senderName == "[Unknown]"`; log entry present.
- **AC-5**: party {A, B, C}, resolver throws for B → A and C get the message; no rejection; throttle advanced.
- **AC-6**: reader returns 0 members for a non-solo party id → outbox empty, no throttle use.
- **AC-7**: A sends; C joins the resolver map afterwards → C has 0 messages; next A message reaches C.
- **AC-8**: two requests same tick with 4 slots used in a 2-member party where B is the target → order in outbox for A: message (echo), throttled.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_RelayEdge_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 004
- Unlocks: Story 006
