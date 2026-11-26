# Story 001: UseItem Wire Messages

> **Epic**: Consumable Use
> **Status**: Ready
> **Layer**: Feature
> **Type**: Logic
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/consumable-use-system.md` Interactions table (Networking Wire Protocol row); `design/gdd/networking-wire-protocol.md` §Consumable Use System Messages
**Requirement**: `TR-cus-005`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order; ADR-001 Amendment A1
**ADR Decision Summary**: `UseItemRequest` is an R-OD client request handled on the tick through the dispatcher and held while an irreversible write is in flight (ADR-014 row 9). Its dedup key includes the envelope `messageType` (A1), so the type id must be a stable constant on the message.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C# codecs in `IronGrind.Foundation`, no engine API.

**Control Manifest Rules (this layer)**:
- Required: R-OD priority path IDs in `0xE000–0xEFFF`; codecs in Foundation, logic in ServerLogic (ADR-012)
- Required: every R-OD message carrying `requestId` is deduplicated on `(charId, messageType, requestId)` (A1)
- Forbidden: hardcoding message ids outside the message type's `MessageTypeId` constant

---

## Acceptance Criteria

*From the wire GDD schemas, scoped to this story:*

- [ ] **AC-1 Request**: `UseItemRequest` codec — 9-byte body `{ uint requestId, uint itemId, byte quantity }`; round-trips; a body of any other length is malformed (decode fails, no exception).
- [ ] **AC-2 Result**: `UseItemResult` codec — 16-byte body `{ uint requestId, uint itemId, int newResourceValue, int newInventoryQuantity }`; round-trips, including negative-free boundary values (`0`, `int.MaxValue`).
- [ ] **AC-3 Rejected**: `UseItemRejected` codec — 5-byte body `{ uint requestId, byte reason }`; `UseItemRejectedReason : byte` holds every reason the GDD uses (`CharacterDead = 0`, `RejectedOnCooldown = 1`, `RejectedNoItem = 2`, `RejectedInvalidTarget`, an invalid-item code for Step 4(d) — values decided at readiness, see Notes — and `ServerError = 255`); an undefined reason byte decodes as malformed.
- [ ] **AC-4 IDs and routing**: three `MessageTypeId` constants in the free block from `0xE18E`, each inside the R-OD range; `MessageRoutingRegistry` entries (request C→S; result and rejection S→C to the owning client); no id collides with an existing type (registry test).
- [ ] **AC-5 Docs**: the IDs, the final reason enum and the epic D3 note (no `lastSeenUseItemRequestId`) recorded in `networking-wire-protocol.md`; the ADR-014 classification row for `UseItemRequest` names the type id.

---

## Implementation Notes

- Follow the NPC Shop Story 003 codecs (`BuyRequest`, `BuyResult`, `RejectedSlotLocked` …) in `src/Foundation/Networking/WireProtocol/`: readonly struct + static codec, `MessageTypeId` const, span-based encode/decode, no allocation.
- **Reason enum amendment (decide at `/story-readiness`)**: the wire GDD enum lacks `RejectedInvalidTarget` (GDD Step 4e, EC-14, AC-CUS-27) and any code for a Step 4(d) failure (null `ConsumableData` — a scroll — wrong EffectType, `EffectMagnitude ≤ 0`). Propose values to the user; amend both `networking-wire-protocol.md` and `consumable-use-system.md`.
- **`quantity ≠ 1`**: the wire GDD says the server rejects it with `UseItemRejected`; confirm the reason code at readiness (handled in Story 004).
- **GDD housekeeping (epic open item 6)**: verify the GDD's 6 bidirectionality rows against the six dependency GDDs and correct the GDD header status (`Designed — In Review` → Approved, as `systems-index.md` says). Doc-only; part of this story's readiness / completion.

---

## Out of Scope

- Story 003 / 004: the handler that decodes the request and sends the replies.
- Story 006: registering the request with the zone's inbound dispatcher.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: encode `{7, 29, 1}` → 9 bytes, decode equal; bodies of 8 and 10 bytes → malformed.
- **AC-2**: round-trip `{7, 29, 530, 4}` and `{uint.MaxValue, 0, 0, 0}`; wrong length → malformed.
- **AC-3**: round-trip each defined reason; reason byte not in the enum → malformed.
- **AC-4**: each id in `0xE000–0xEFFF`; registry lookup returns the right direction and channel; full registry has no duplicate id.
- **AC-5**: doc check at `/story-done`.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_WireMessages_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: None
- Unlocks: Stories 003, 004
