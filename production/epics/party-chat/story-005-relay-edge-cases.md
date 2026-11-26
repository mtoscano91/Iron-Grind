# Story 005: Relay Edge Cases

> **Epic**: Party Chat
> **Status**: Complete
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06
> **Estimate**: 3 h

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

- [ ] **AC-1 Spoof** (step 1): a request whose envelope `SenderEntityID` (`context.SenderEntityId`) does not match the entity the party registry holds for `context.CharacterId` (`TryGetEntity` true, different id) → `ChatSpoofAttempt` logged, no reply, nothing relayed, no slot used. `TryGetEntity` false is not a spoof (falls through to the unknown-party silent return).
- [ ] **AC-2 Solo** (step 3, AC-PC-10 server side): a solo player's valid message → no `PartyChatMessage` (not even an echo), no `PartyChatRejected`, no slot used.
- [ ] **AC-3 Token accounting** (CR-PC-4): solo discards, validation rejections, spoofs, malformed payloads and `SenderNotEligible` use no slot; only a relay does.
- [ ] **AC-4 Missing name** (EC-PC-7): `TryGetCharacterName` false, a null or empty name, or a stored name that `PartyChatMessage.TryWrite` refuses (over the name cap) → `ChatSenderNameMissing` logged, `senderName = "[Unknown]"`, delivery to every eligible member.
- [ ] **AC-5 Send failure isolated** (EC-PC-1, EC-PC-2): client resolution for one recipient returns false (skipped silently) or throws (`ChatRecipientSendFailed` logged) → the other recipients still receive; no rejection to the sender; the slot is still used — also when resolution fails for every recipient, the sender included (decided at readiness 2026-11-26).
- [ ] **AC-6 Disband race** (EC-PC-3): the party id resolves non-solo but the status read returns 0 members, or the sender is not in the returned slots → no message, no rejection, no slot used.
- [ ] **AC-7 No history** (CR-PC-5, TR-pc-005): the service holds no message store; after relaying, a newly resolved recipient (reconnect) receives nothing until the next message.
- [ ] **AC-8 Same tick** (EC-PC-8): a `PartyChatMessage` and a `PartyChatThrottled` due to the same client in one tick are both sent, in order.

---

## Implementation Notes

- Extends `PartyChatService` from Story 004.
- Disband race "returns null or empty" → with the span API, `GetPartyMembersWithStatus` returns 0 for an unknown party; treat 0 as empty. If the sender is no longer in the returned slots, also silent drop.
- **Spoof seam (resolved at readiness):** add `bool TryGetEntity(CharacterID character, out EntityID entity)` to `IPartyChatPartyReader`; `PartyRegistryChatReader` forwards to `PartyRegistry.TryGetEntity`. The check runs first (step 1), before decode. This is defence in depth: `CrossCuttingRpcGuardChain` already rejects an envelope entity the client does not own (`RejectedNotOwner`); the chat check catches a stale or mismatched registry binding. Once checked, use `context.SenderEntityId` (equal to the registry entity) as the message's `senderEntityId`.
- **AC-5 (resolved at readiness):** `IClientMessageOutbox.Enqueue` does not throw (Networking Core Story 039: a refused message is logged and not sent), so only the resolver can fail. Wrap each recipient's resolve + enqueue in `try/catch (Exception)`: `TryGetClient` false → skip silently (EC-PC-1/2 "fails silently"); exception → `Debug.LogWarning` with `ChatRecipientSendFailed` (charId of the recipient, exception type) and continue. Fake both at `IPartyClientResolver`. Update the `HandleRequest` remark (no exception escapes delivery any more). `RecordRelay` runs after the delivery loop whatever the per-recipient outcomes.
- **All resolves fail (resolved at readiness):** the slot is still used — the server relayed; only the sends failed (consistent with AC-5 and EC-PC-1).
- **Missing name (resolved at readiness):** null/empty counts as missing (EC-PC-7 "absent or empty"); if `TryWrite` fails with the stored name (name cap = `EntityState.MaxNameBytes`, so only corrupt data), log `ChatSenderNameMissing` and write again with `"[Unknown]"`. One log per request.
- Logging: `Debug.LogWarning` with the `[PartyChatService]` prefix and the anomaly id first (same pattern as the existing `ChatMalformedPayload`); tests assert with `LogAssert.Expect(LogType.Warning, new Regex("ChatSpoofAttempt"))` etc.
- Anomaly names exactly `ChatSpoofAttempt`, `ChatSenderNameMissing`, `ChatMalformedPayload`, `ChatRecipientSendFailed` (the last one is new at readiness; not in the GDD's named list — add it to the GDD EC-PC-2 text at `/story-done` propagation if the user wants).
- **Placeholders left by Story 004** (`PartyChatService`, code review 2026-11-26), each marked with a Story 005 comment:
  - unknown party (`PartyID.Uninitialized`), solo party and an empty snapshot (`count <= 0`) return silently;
  - a sender missing from its own snapshot gets `EntityID.Invalid` (0) in `PartyChatMessage` via `FindEntity` — Story 005 should drop silently instead (see the disband-race note above);
  - `ResolveName` falls back to `"[Unknown]"` with no `ChatSenderNameMissing` log;
  - `PartyChatMessage.TryWrite` failure (over-long stored name) returns silently;
  - a resolver failure skips that recipient with no log, and `RecordRelay` still runs.
- ~~Open design question (from Story 004 review): all resolves fail → slot used?~~ Resolved at readiness 2026-11-26: yes (see above).
- Outbox exception (Story 004 remark): moot — the outbox does not throw, and delivery is now caught per recipient.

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
- **AC-1 (no spoof)**: `TryGetEntity` false for the sender → no `ChatSpoofAttempt`; silent return (unknown party).
- **AC-4**: lookup returns false → both recipients get `senderName == "[Unknown]"`; log entry present. Rows: lookup false / name `""` / name over the cap → same result, exactly one `ChatSenderNameMissing`.
- **AC-5**: party {A, B, C}; (a) resolver throws for B → A and C get the message, `ChatRecipientSendFailed` logged; (b) resolver returns false for B → A and C get it, no log; both: no rejection, throttle advanced. (c) resolver fails for A, B and C → outbox empty, slot still used (5 such sends → 6th throttled).
- **AC-6**: reader returns 0 members for a non-solo party id → outbox empty, no throttle use. Row: snapshot of {B, C} without the sender A → same.
- **AC-7**: A sends; C joins the resolver map afterwards → C has 0 messages; next A message reaches C.
- **AC-8**: party {A, B}, A has 4 slots used; two `HandleRequest` calls back to back at the same fake clock time → A's outbox: `PartyChatMessage` (echo) then `PartyChatThrottled`; B has exactly 1 message.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_RelayEdge_tests.cs` — must exist and pass

**Status**: [x] Created — 28 tests, passing (2026-11-26)

---

## Dependencies

- Depends on: Story 004
- Unlocks: Story 006

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 8/8 passing (all automated, `tests/EditMode/PartyChat/PartyChat_RelayEdge_tests.cs`, 28 tests)
**Deviations**: Advisory — new anomaly id `ChatRecipientSendFailed` (resolver exception, per-recipient isolation), decided at readiness; GDD EC-PC-2 updated to name it.
**Test Evidence**: Integration: `tests/EditMode/PartyChat/PartyChat_RelayEdge_tests.cs`; suite `-testCategory "!Database"` 9348/9348 (2026-11-26 19:02:08Z)
**Code Review**: Complete — APPROVED WITH SUGGESTIONS; S1 + 10 QA gaps applied; S2 (rate-limited ChatSenderNameMissing) not applied, conflicts with EC-PC-7.
