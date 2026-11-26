# Story 007: End-to-End Party Chat

> **Epic**: Party Chat
> **Status**: Complete (2026-11-26)
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06
> **Estimate**: 3 h (set at `/story-readiness` 2026-11-26)

## Context

**GDD**: `design/gdd/party-chat.md` AC-PC-1, 3a, 9 (server side), 11 (restated), 12 (server side), 13; F-PC-1
**Requirement**: `TR-pc-007`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-004: Networking Library (NGO); ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: Admitted clients send requests through the real gateway admission and dispatcher; replies leave on R-OD, one send per recipient.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — EditMode test over the zone rig.

**Control Manifest Rules (this layer)**:
- Required: real admission path (`GatewayAdmit.Handle` with a known token), no validator override
- Forbidden: reaching into service internals to fake delivery

---

## Acceptance Criteria

- [x] **AC-1** (AC-PC-1): admitted A and B in one party, bystander C solo, D + E in another party: A sends → A (echo) and B receive one `PartyChatMessage` with A's name; C, D, E receive nothing.
- [x] **AC-2** (AC-PC-3a): B made Dead through the real kill path (`ZoneCharacterStats.ApplyDamage(b, overkill)`, then ticks; `SetCurrentHP(b, 0)` raises no death — found at `/dev-story`); B's party status asserted Dead before the send → B still receives A's message.
- [x] **AC-3** (AC-PC-13): A's status set OutOfZone with the internal test hook `PartyRegistry.SetMemberStatus(CharacterID, PartyMemberStatus.OutOfZone)` (`PartyPresenceStep` never writes OutOfZone, so the status survives the tick) → `PartyChatRejected{SenderNotEligible}` to A, nothing to B.
- [x] **AC-4** (AC-PC-9 server side, AC-PC-12 server side): A sends 3, then disconnects to a ghost (`Sessions.EvaluateTimeouts`); **while A is disconnected, B sends 1 message** (B's own echo asserted, proving the send happened); A reconnects through the real token path (`GatewayReconnect.Handle`, handshake on the new client); A's new client receives 0 `PartyChatMessage` (no replay of A's 3 or B's 1); A can send exactly 2 more and the 6th → `PartyChatThrottled` (within the window on the held clock). Because of TD-119, A's party status stays Online while disconnected, so B's relay targets A's old client id; any log entry that produces is named at `/story-done` (AC-6). **Stop and report** if the reconnect cannot be reached.
- [x] **AC-5** (AC-PC-11 restated): 4 members with 24-byte names (`EntityState.MaxNameBytes`) each send 5 max-length valid messages — 128 × `あ` (U+3042, 3 UTF-8 bytes) = 384 bytes, 128 codepoints (384 ASCII bytes would fail `MessageTooLong`) — all 20 sends between t and t + 9.5 s on the held clock → each `PartyChatMessage` R-OD send is 426 bytes (10 envelope + 416 body); each member receives exactly 20 messages and ≤ 852 × 10 = 8,520 bytes; total ≤ 4 × 8,520 = 34,080 bytes (both bounds met exactly with these sizes). Record the measured numbers in the story.
- [x] **AC-6** Noise: no unexpected error / anomaly log entries; any new expected entries named at `/story-done`.

---

## Implementation Notes

- Copy the Consumable Use Story 007 rig helpers (`ConsumableUse_EndToEnd_tests.cs`): admission with a known token, `RecordingChannel` via `GatewayLinkChannelFactoryOverride`, `AssertQuiet(entries, joinedSkips)`. No shared extract.
- Party formation through the real invite / accept handlers.
- Max names: 384-byte text with a 24-byte name gives the 426-byte F-PC-1 message; the bound in AC-5 holds for shorter names.
- Hold the fake clock across AC-4 and AC-5 segments as Consumable Use did.
- AC-PC-3b / AC-PC-3c in a live zone wait for TD-119 (epic D2); do not attempt them here.
- Performance: no performance impact — test-only story (Party Chat is event-driven with no tick budget).

---

## Out of Scope

- Client chat panel, pending / confirmed display (AC-PC-2), reconnect line (presentation, D1).
- AC-PC-3c end to end (TD-119).

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: per-client received message lists; exact counts 1, 1, 0, 0, 0.
- **AC-2**: B dead confirmed (`IsDead` or party status Dead) before the send.
- **AC-3**: reason byte 4; B's count unchanged.
- **AC-4**: B's in-disconnect echo received by B; count on A's new client 0 after reconnect; sends 4 and 5 relayed; send 6 throttled.
- **AC-5**: sum of encoded lengths (envelope + body) of all `PartyChatMessage` sends; per-recipient sums; each send 426 bytes; asserts as stated.
- **AC-6**: `AssertQuiet`.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_EndToEnd_tests.cs` — must exist and pass

**Status**: [x] Created and passing (5 [Test], 2026-11-26)

---

## Dependencies

- Depends on: Story 006
- Unlocks: None (epic complete)

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 6/6 passing (all automated, `tests/EditMode/PartyChat/PartyChat_EndToEnd_tests.cs`, 5 [Test]; suite `-testCategory "!Database"` 9380/9380, 22:03:44Z)
**AC-5 measured**: every `PartyChatMessage` send 426 bytes (10 envelope + 416 body); per member 20 messages / 8,520 bytes (x4); total 80 sends / 34,080 bytes; span t .. t + 9.5 s. Both F-PC-1 bounds met exactly.
**Deviations** (advisory):
- AC-2: `SetCurrentHP(b, 0)` raises no death; the test kills through `ZoneCharacterStats.ApplyDamage(b, 1e6)` (as the Death and Respawn composition tests). Story text corrected at `/dev-story`.
- AC-6 noise: every character here has a name, so `ZoneEntityStateSource.TryGetPlayerState` finds state data and no snapshot / PlayerJoinedZone skip is logged (the Consumable Use rig loads nameless records and expects one of each per player). Expected skips here: 0. No new expected log entry.
- AC-4 / TD-119: A's party status stays Online while disconnected, so B's message also goes to A's old client id (pinned: old client 4 messages = A's 3 echoes + B's 1, no growth after the reconnect). This logs nothing.
**Test Evidence**: Integration: `tests/EditMode/PartyChat/PartyChat_EndToEnd_tests.cs`
**Code Review**: Complete (`/code-review` 2026-11-26: APPROVED WITH SUGGESTIONS; all 8 applied)
