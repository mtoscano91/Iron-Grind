# Story 001: Party Chat Wire Messages and `chatText`

> **Epic**: Party Chat
> **Status**: Complete (2026-11-26)
> **Layer**: Feature
> **Type**: Logic
> **Manifest Version**: 2026-11-06
> **Estimate**: 3 h (set at `/story-readiness` 2026-11-26)

## Context

**GDD**: `design/gdd/party-chat.md` CR-PC-1 (wire schemas), EC-PC-10, AC-PC-6a, OQ-PC-1, OQ-PC-2
**Requirement**: `TR-pc-001`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-004: Networking Library (NGO); ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: Messages travel over `CustomMessagingManager` with the 10-byte CR-NET-7.1 envelope; R-OD message ids sit in 0xE000–0xEFFF. `PartyChatRequest` is an R-OD request, not held, with a body of up to 386 bytes (`MAX_INBOUND_MESSAGE_BYTES = 400` already sized for it).

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C# codecs in Foundation (ADR-012).

**Control Manifest Rules (this layer)**:
- Required: codecs live in `src/Foundation/Networking/WireProtocol/`, one file per message, `MessageTypeId` constant; routing rows in `MessageRoutingRegistry`
- Required: R-OD ids in 0xE000–0xEFFF
- Forbidden: allocating or reading beyond the declared or received length while decoding

---

## Acceptance Criteria

- [x] **AC-1 Ids**: `PartyChatRequest` 0xE191, `PartyChatMessage` 0xE192, `PartyChatRejected` 0xE193, `PartyChatThrottled` 0xE194 (confirmed free at readiness 2026-11-26; R-OD range 0xE000–0xEFFF), registered in `MessageRoutingRegistry` with `AddPriority` (not cap-exempt), pillar `DesignPillar.SocialSignals`, directions: Request `ClientToServer`; Message `ServerToParty` (still one send per recipient); Rejected and Throttled `ServerToOwningClient`.
- [x] **AC-2 Round trip**: each message encodes and decodes to equal values; `PartyChatMessage` carries `senderEntityId`, `senderName` (standard string, ≤ 24 bytes UTF-8) and `chatText`; `PartyChatRejected` carries one `PartyChatRejectedReason` byte (InvalidEncoding 0, InvalidContent 1, MessageEmpty 2, MessageTooLong 3, SenderNotEligible 4); `PartyChatThrottled` has an empty body. Encoding a `PartyChatMessage` fails (returns false, nothing written) when the name is over 24 bytes or the text is over 384 bytes; encoding a `PartyChatRequest` fails for text over 384 bytes. The largest `PartyChatMessage` body (4 + 26 + 2 + 384 = 416 bytes) is ≤ `RUBatchWriter.MAX_MESSAGE_BODY_BYTES` (512).
- [x] **AC-3 `chatText`**: ushort byte count + UTF-8 bytes, max `PARTY_CHAT_MAX_BYTES = 384`; a 384-byte body decodes (AC-PC-6a accept half); `textByteCount = 0` decodes (empty is rejected later by validation, AC-PC-5).
- [x] **AC-4 Malformed**: the `PartyChatRequest` decoder fails, without reading past the buffer, when (1) `textByteCount > 384` (AC-PC-6a: 385), (2) `textByteCount` exceeds the remaining bytes (short), (3) `textByteCount` is less than the remaining bytes (padded). The decode result tells the caller "malformed" so the handler (Story 004) can log `ChatMalformedPayload` and discard with no reply. The `PartyChatMessage` decoder (client side) applies the same declared-length checks — name over 24 bytes, text over 384, short or padded body — and fails without reading past the buffer.
- [x] **AC-5 Docs (OQ-PC-1, OQ-PC-2)**: `design/gdd/networking-wire-protocol.md` has a Party Chat Messages section with the four messages and ids, and `chatText` in CR-NET-7.2; `networking-channel-contract.md` CCR-3 has the four rows; `networking-core.md` Dependencies has a Party Chat row; OQ-PC-1 and OQ-PC-2 are closed in `party-chat.md`; ADR-014's `PartyChatRequest` entry names the id.

---

## Implementation Notes

- Mirror the Consumable Use Story 001 codecs (`UseItemRequest` etc.): static `Encode` / `TryDecode` over spans, no per-call allocation for the fixed-size messages.
- Constants `PARTY_CHAT_MAX_BYTES = 384` and `PARTY_CHAT_MAX_CODEPOINTS = 128` go in one Foundation constants class (tuning knobs TK-PC-1, TK-PC-2); keep TK-PC-2 ≥ TK-PC-1 × 3 in a doc comment.
- `textBytes` is not the standard `string` type (255-byte cap); give it its own reader / writer.
- The decoder checks lengths only; UTF-8 validity and content belong to Story 002.
- `MAX_INBOUND_MESSAGE_BYTES = 400` already covers 10 + 4 + 2 + 384; assert it in a test, do not change it.

---

## Performance

Codecs only. No allocation in `Encode` / `TryDecode` for the fixed-size messages; `PartyChatRequest` decodes into a span over the received buffer without copying. No tick impact.

---

## Out of Scope

- Story 002: content validation of the decoded bytes.
- Story 004: the handler that logs `ChatMalformedPayload` and the relay.
- Story 006: dispatcher registration of the request.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: ids equal 0xE191–0xE194, each in [0xE000, 0xEFFF], distinct from every existing id; registry lookup returns R-OD, not cap-exempt, `SocialSignals` and the expected direction.
- **AC-2**: round trip with a 1-byte name and a 24-byte name; each rejection reason 0–4; throttled body length 0. Encode with a 25-byte name → false; with 385 text bytes → false (message and request); destination untouched. Max body 416 ≤ 512 asserted against the constant.
- **AC-3**: 384 bytes of 'a' → decodes, count 384; 128 × 3-byte BMP char (384 bytes) → decodes; count 0 → decodes with empty text.
- **AC-4**: declared 385 with 385 bytes present → malformed; declared 10 with 5 present → malformed; declared 5 with 10 present → malformed; buffer shorter than 2 bytes → malformed. `PartyChatMessage` decode: name length 25, text length 385, short body, padded body → each fails. No exception in any case.
- **AC-5**: document review at `/story-done` (grep for the four names in the three networking docs; OQ-PC-1 / OQ-PC-2 status Closed).

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_Wire_tests.cs` — must exist and pass

**Status**: [x] Created and passing (46/46, 2026-11-26)

---

## Dependencies

- Depends on: None
- Unlocks: Stories 002, 004

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 5/5 passing (AC-1..AC-4 automated; AC-5 doc review)
**Deviations**: Advisory — (1) `PartyChatRequest` / `PartyChatMessage` are static classes (variable-length bodies, span decode), `PartyChatRejected` / `PartyChatThrottled` readonly structs as siblings. (2) ADR-014's request row has no id column; id 0xE191 recorded as an HTML comment in the row, no decision changed. (3) Cap exemption is the outbox `isCapExempt` argument, not a registry field; Story 004 senders must enqueue with `isCapExempt = false`. Extra files (valid): `tests/EditMode/Architecture/AssemblyBoundaryLists.cs` (6 Foundation types), `design/gdd/networking-message-criticality.md` (MCR-2 rows, AC-CCR-09).
**Test Evidence**: Logic: `tests/EditMode/PartyChat/PartyChat_Wire_tests.cs` — 46 cases, 46/46; full EditMode `-testCategory "!Database"` 9219/9219 (17:46:31Z).
**Code Review**: Complete — CHANGES REQUIRED (test-only) → "fix all" applied 2026-11-26.
