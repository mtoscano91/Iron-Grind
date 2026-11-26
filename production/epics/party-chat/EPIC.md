# Epic: Party Chat

> **Layer**: Feature
> **GDD**: design/gdd/party-chat.md
> **Architecture Module**: Party Chat (`architecture.md` layer map, Feature), `src/ServerLogic/` (ADR-012)
> **Status**: Complete (2026-11-26)
> **Stories**: 7 created 2026-11-26 (see Stories)
> **Manifest Version**: 2026-11-06

## Overview

Party Chat is the server-authoritative text relay between members of one party. A client sends `PartyChatRequest { textByteCount, textBytes }` (UTF-8, at most 384 bytes); the server resolves the sender from the authenticated connection (a mismatched `SenderEntityID` is a `ChatSpoofAttempt`, discarded silently), validates the content in a fixed order (encoding, control characters, empty, at most 128 codepoints), silently discards a solo player's message, applies a per-character true sliding-window throttle (5 messages per 10 s), checks that the sender is Online or Dead, and then sends `PartyChatMessage { senderEntityId, senderName, text }` on R-OD to every Online and Dead member, the sender's own echo included. Ghost, OutOfZone and empty slots get nothing. The sender name comes from the server, never the client. A failed send to one recipient does not stop the others. The server keeps no history and replays nothing on reconnect. Party Chat is event-driven and has no tick budget. World chat is Vertical Slice.

## Scope (user decisions 2026-11-26, `/create-epics`)

**Server only**, as with Party System, NPC Shop and Consumable Use.

**D1 — Client chat goes to presentation.** The chat panel, the compose button, keyboard layout, the client pending / confirmed / failed display (CR-PC-1 client part, AC-PC-2), client input limits and counter (EC-PC-10 client part), the disband line and panel close (EC-PC-11), the "Reconnected to party chat." line, combat opacity, and the GDD's Visual/Audio cues are built in the presentation epics after `/ux-design` for `design/ux/party-chat-panel.md` (GDD UX flag).

**D2 — TD-119 stays in the backlog.** A zone slot never becomes a ghost in a live zone (TD-119), so `PartyPresenceStep` probably never marks a disconnected member Ghost there. This epic tests Ghost exclusion at component level by setting the status on the party registry. AC-PC-3c end to end (and AC-PC-3b / AC-PC-12 reconnect timing in a live zone) waits for TD-119.

What already exists (built by earlier epics):

| Piece | Where |
|-------|-------|
| Party registry, `GetPartyID`, `GetMemberStatus` (Online / Dead / Ghost / OutOfZone), `IsSoloParty`, grace and Ghost transitions | `src/ServerLogic/PartySystem/` (`PartyRegistry`, `PartyPresenceStep`, `PartyMemberStatusSink`) |
| Party member → NGO client resolution | `IPartyClientResolver`, `PoolPartyClientResolver` |
| Character name lookup from the session | `ICharacterNameLookup` (`src/ServerLogic/CharacterPersistence/`) |
| Inbound dispatcher with the `PartyChatRequest` row (R-OD, request, not held, 386-byte body) and `MAX_INBOUND_MESSAGE_BYTES = 400` sized for it | ADR-014, `src/ServerLogic/Networking/InboundDispatch/` |
| RPC guard chain (session-ready → rate limit → ownership), R-OD outbox | `src/ServerLogic/Networking/` |

Gaps this epic closes: no chat message exists on the wire (the wire GDD has no Party Chat section, OQ-PC-1); there is no validator, throttle or relay; nothing is composed in the zone.

Moved out:

| Item | Owner |
|------|-------|
| Chat panel, compose button, client pending / confirmed / failed, input limits and counter, disband line, reconnect line, opacity (CR-PC-1 client part, EC-PC-11, UI Requirements; AC-PC-2) | Presentation epics, after `/ux-design` (D1) |
| Notification sound, flash, throttle shake and toast, rejection strings (Visual/Audio) | Presentation / audio epics (D1) |
| AC-PC-3c end to end in a live zone | After TD-119 (D2) |
| `CHAT_HISTORY_DISPLAY_COUNT` (OQ-PC-4), emoji cap (OQ-PC-3) | HUD / UX spec; playtesting |

## Governing ADRs

| ADR | Decision Summary | Engine Risk |
|-----|-----------------|-------------|
| ADR-004: Networking Library (NGO) | Messages over `CustomMessagingManager`, R-OD delivery, one send per recipient | LOW |
| ADR-010: Event Messaging Architecture | Parties are zone-local at MVP (note 2026-11-18); OutOfZone comes from the Party System's status | LOW |
| ADR-012: Server/Client Assembly Boundary | Relay, validator and throttle in `IronGrind.ServerLogic`; codecs in Foundation | LOW |
| ADR-014: Inbound Request Dispatch and Tick Order | `PartyChatRequest` is an R-OD request, not held, body up to 386 bytes; per-connection inbox bounds sized for chat | LOW |

## GDD Requirements

TR-IDs below are registered in `docs/architecture/tr-registry.yaml` (2026-11-26). No requirement needs a new ADR.

| TR-ID | Requirement | ADR Coverage |
|-------|-------------|--------------|
| TR-pc-001 | Wire: codecs and R-OD IDs for `PartyChatRequest`, `PartyChatMessage`, `PartyChatRejected` (+ `PartyChatRejectedReason`), `PartyChatThrottled`; `chatText` type (ushort byte count + UTF-8, max 384); declared length over 384, short or padded payload → `ChatMalformedPayload` log and silent discard (EC-PC-10, AC-PC-6a); wire GDD, channel contract and ADR-014 entries (OQ-PC-1) | ADR-004, ADR-014 ✅ |
| TR-pc-002 | Content validation in order, first failure wins: `InvalidEncoding`, `InvalidContent`, `MessageEmpty`, `MessageTooLong` (> 128 codepoints); no truncation, no semantic filter (CR-PC-3, CR-PC-6; AC-PC-5, 6b, 7) | ADR-014 ✅ |
| TR-pc-003 | Per-character true sliding window, 5 per 10 s, injected clock; only a relayed message uses a slot; survives Ghost / reconnect; over the limit → `PartyChatThrottled`; same-tick requests in arrival order (CR-PC-4, EC-PC-5; AC-PC-8, 12) | ADR-014 ✅ |
| TR-pc-004 | Relay: sender from the connection, spoof → `ChatSpoofAttempt` discard; solo → silent discard; sender not Online / Dead → `SenderNotEligible`; delivery set Online + Dead incl. echo; server-side name, missing → `ChatSenderNameMissing` + `"[Unknown]"`; clientId resolved at dispatch; per-recipient send failure isolated; disband race → silent drop (CR-PC-1, CR-PC-2, EC-PC-1 to 4, 6, 7; AC-PC-3c component level, 4, 10, 13) | ADR-004, ADR-010 ✅ |
| TR-pc-005 | No server-side history, no replay on reconnect (CR-PC-5, EC-PC-9; AC-PC-9 server side) | ADR-014 ✅ |
| TR-pc-006 | Zone wiring: `PartyChatRequest` registered with the dispatcher, chat service and throttle composed in the zone server, no tick budget | ADR-014 ✅ |
| TR-pc-007 | End to end: admitted party members exchange messages (echo, delivery, Dead member receives, bystander and other party get nothing, OutOfZone sender rejected); worst-case egress within F-PC-1 (AC-PC-1, 3a, 11, 13) | ADR-004, ADR-014 ✅ |

## Open Items for Story Readiness

1. **Message IDs.** Four new R-OD messages; `0xE191` upward looks free in `src/Foundation/Networking/WireProtocol/` (Consumable Use took 0xE18E–0xE190). Check every ID against the R-OD range 0xE000–0xEFFF and record them in `networking-wire-protocol.md`.
2. **OQ-PC-1 (GDD implementation blocker).** Add the Party Chat Messages section and the `chatText` type to `networking-wire-protocol.md` (CR-NET-7.2), and the four rows to the `networking-channel-contract.md` CCR-3 routing table, in the codec story. Close OQ-PC-1 and OQ-PC-2 (Party Chat row in `networking-core.md` Dependencies) in the GDD there.
3. **`GetPartyMembersWithStatus`.** *Closed 2026-11-26 (Story 004): narrow `IPartyChatPartyReader` over `PartyRegistry` (`PartyRegistryChatReader`).* The GDD names `IPartySystem.GetPartyMembersWithStatus(PartyID) → PartyMemberSlot[]`; the code has `PartyRegistry` with `GetPartyID` / `GetMemberStatus` and no `IPartySystem`. Decide at the relay story whether to read the registry directly or add a narrow reader interface.
4. **Session mapping.** Step 1 resolves the sender from the connection's `clientId`; confirm which existing seam gives `clientId → (EntityID, CharacterID)` (guard chain ownership check) and that `ICharacterNameLookup` is the "session registry" name source.
5. **Throttle clock.** Use an injected `Func<double>` wall clock, as Consumable Use did for cooldowns.
6. **Rate limit overlap.** *Closed 2026-11-26 (Story 006 readiness): new `RpcTypeTag.PartyChatRequest` is unlimited (gap 0); `PartyChatThrottle` owns the limit.* The guard chain's per-connection rate limit also applies to `PartyChatRequest`. Check its value does not reject legitimate chat below CR-PC-4's limit.
7. **AC-PC-11.** A load test is not practical in EditMode; restate it as a byte count of the R-OD sends for 4 members × 5 max-length messages over the window, compared with F-PC-1.
8. **Throttle storage growth.** The per-character buffers must be removed at session end, or bounded, so they don't grow with zone uptime.

## Definition of Done

This epic is complete when:
- All stories are implemented, reviewed, and closed via `/story-done`
- The in-scope acceptance criteria from `design/gdd/party-chat.md` are verified (AC-PC-1, 3a, 3b server side, 3c component level, 4, 5, 6a, 6b, 7, 8, 9 server side, 10 server side, 11 as restated, 12 server side, 13); the moved-out criteria are listed above
- OQ-PC-1 and OQ-PC-2 are closed in the GDD
- All Logic and Integration stories have passing test files in `tests/`

## Stories

| # | Story | Type | Status | ADR |
|---|-------|------|--------|-----|
| 001 | Party Chat wire messages and `chatText` | Logic | Complete | ADR-004, ADR-014 |
| 002 | Content validator | Logic | Complete | ADR-014, ADR-012 |
| 003 | Sliding-window throttle | Logic | Complete | ADR-014 |
| 004 | Relay — normal path and delivery set | Integration | Complete | ADR-004, ADR-010 |
| 005 | Relay edge cases | Integration | Complete | ADR-004, ADR-014 |
| 006 | Zone composition wiring | Integration | Complete | ADR-014 |
| 007 | End-to-end Party Chat | Integration | Complete | ADR-004, ADR-014 |

## Next Step

Epic complete (7/7, 2026-11-26). Moved out: client chat panel and display (D1, presentation after `/ux-design`), AC-PC-3c end to end (D2, after TD-119).
