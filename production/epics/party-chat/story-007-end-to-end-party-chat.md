# Story 007: End-to-End Party Chat

> **Epic**: Party Chat
> **Status**: Ready
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06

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

- [ ] **AC-1** (AC-PC-1): admitted A and B in one party, bystander C solo, D + E in another party: A sends → A (echo) and B receive one `PartyChatMessage` with A's name; C, D, E receive nothing.
- [ ] **AC-2** (AC-PC-3a): B Dead (via the death path or `SetCurrentHP(0)` through the real death flow) → B still receives A's message.
- [ ] **AC-3** (AC-PC-13): A's status OutOfZone via the party-system test hook → `PartyChatRejected{SenderNotEligible}` to A, nothing to B.
- [ ] **AC-4** (AC-PC-9 server side, AC-PC-12 server side): A sends 3, reconnects through the real token path (ghost via `Sessions.EvaluateTimeouts`, `GatewayReconnect.Handle`, handshake on the new client); the new client receives no replayed message; A can send exactly 2 more and the 6th → `PartyChatThrottled` (within the window on the held clock). **Stop and report** if the reconnect cannot be reached (TD-119).
- [ ] **AC-5** (AC-PC-11 restated): 4 members each send 5 max-length valid messages (384 bytes) within 10 s on the held clock → total bytes of `PartyChatMessage` R-OD sends (envelope included) ≤ 4 × 852 × 10 = 34,080 bytes, and each member's received bytes ≤ 852 × 10 = 8,520; every member receives exactly 20 messages. Record the measured numbers in the story.
- [ ] **AC-6** Noise: no unexpected error / anomaly log entries; any new expected entries named at `/story-done`.

---

## Implementation Notes

- Copy the Consumable Use Story 007 rig helpers (`ConsumableUse_EndToEnd_tests.cs`): admission with a known token, `RecordingChannel` via `GatewayLinkChannelFactoryOverride`, `AssertQuiet(entries, joinedSkips)`. No shared extract.
- Party formation through the real invite / accept handlers.
- Max names: 384-byte text with a 24-byte name gives the 426-byte F-PC-1 message; the bound in AC-5 holds for shorter names.
- Hold the fake clock across AC-4 and AC-5 segments as Consumable Use did.
- AC-PC-3b / AC-PC-3c in a live zone wait for TD-119 (epic D2); do not attempt them here.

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
- **AC-4**: count on the new client 0 after reconnect; sends 4 and 5 relayed; send 6 throttled.
- **AC-5**: sum of encoded lengths of all `PartyChatMessage` sends; per-recipient sums; asserts as stated.
- **AC-6**: `AssertQuiet`.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_EndToEnd_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 006
- Unlocks: None (epic complete)
