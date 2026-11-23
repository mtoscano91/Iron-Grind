# Story 003: Shop Wire Messages

> **Epic**: NPC Shop
> **Status**: Complete
> **Layer**: Feature
> **Type**: Logic
> **Estimate**: 3 h
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/networking-wire-protocol.md` §NPC Shop System Messages; `networking-message-criticality.md` MCR-2; `networking-channel-contract.md` CCR-3; `npc-shop.md` OQ-NS-7
**Requirement**: `TR-shop-006`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order; ADR-001 Amendment A1 (dedup key)
**ADR Decision Summary**: R-OD requests carry `requestId`; the type id comes from the envelope; codecs live in Foundation (ADR-012).

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C# codecs.

**Control Manifest Rules (this layer)**:
- Required: R-OD IDs in 0xE000–0xEFFF; codecs allocation-free (Span-based)
- Forbidden: hardcoded type IDs in the dedup layer (A1)

---

## Acceptance Criteria

- [x] **AC-1 IDs**: 14 new MessageTypeIds, one contiguous block 0xE180–0xE18D (R-OD range 0xE000–0xEFFF; block verified free 2026-11-20; 0xE114–0xE11F stays free for later shop messages): `BuyRequest` 0xE180, `BuyResult` 0xE181, `SellRequest` 0xE182, `SellResult` 0xE183, `RejectedNoNPCSession` 0xE184, `RejectedInvalidQuantity` 0xE185, `RejectedItemNotInCatalog` 0xE186, `RejectedInsufficientFunds` 0xE187, `RejectedInventoryFull` 0xE188, `RejectedRateLimited` 0xE189, `RejectedInvalidSlot` 0xE18A, `RejectedItemMismatch` 0xE18B, `RejectedSlotLocked` 0xE18C, `RejectedUnsellable` 0xE18D (the 10 rejections are the wire GDD's shared-schema list, checked at readiness).
- [x] **AC-2 Codecs**: each message has a struct + codec with `BodySize` matching the wire GDD (BuyRequest 9 B, BuyResult 13 B, SellRequest 10 B, SellResult 17 B, rejections 4 B `requestId`); round-trip tests for every field, including `uint` maxima.
- [x] **AC-3 Malformed**: `TryRead` on a body shorter than `BodySize` returns false for every message. Decoders check length only, with no range checks: `BuyRequest` quantity 0, `SellRequest` slotIndex 20 and quantity 0, and `BuyResult` / `SellResult` quantity 0 all decode and round-trip unchanged. The handlers do the range checks (Stories 005 / 006); a decoder that dropped quantity 0 would make `RejectedInvalidQuantity` (AC-NS-10) and `RejectedInvalidSlot` unreachable.
- [x] **AC-4 Routing**: all 14 registered in `MessageRoutingRegistry` with the R-OD priority path. Direction: `BuyRequest` / `SellRequest` `ClientToServer`, the other 12 `ServerToOwningClient`. Pillar per MCR-2: `RejectedRateLimited` → `DesignPillar.Infrastructure`, the other 13 → `DesignPillar.EarnedPower` (Pillar 1). The registry's own consistency tests pass.
- [x] **AC-5 Wire GDD**: the NPC Shop section records each id beside its message, and the section intro (`networking-wire-protocol.md:1148`) states the dedup key `(charId, messageType, requestId)` per A1 (epic open item 2), replacing `(SenderEntityID, requestId)`.

---

## Implementation Notes

- Follow `PartyInviteRequest` / `PartyInviteResult` (Party Story 006) and the existing `OpenNPCInteraction*` files in `src/Foundation/Networking/WireProtocol/` for struct + codec shape and the registry calls.
- Read the field order and widths from the wire GDD (BuyRequest: `requestId uint, itemId uint, quantity byte`; SellRequest: `requestId uint, slotIndex byte, itemId uint, quantity byte`). `quantity` is a byte: it caps at 255 and the 99 cap is server validation.
- AC-NS-37 (negative quantity), recorded at readiness 2026-11-20: a byte cannot hold a negative value, so AC-NS-37 is met by the wire type plus Story 006's `quantity < 1` check. No codec test is needed.
- Memory rule: check each id against the R-OD range before writing.

---

## Out of Scope

- Stories 005 / 006: handlers, including range checks on decoded fields; Story 009: dispatcher registration in the zone
- `GoldSyncEvent` after a successful buy / sell (the other half of TR-shop-006): Stories 005 / 006

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-19; refine at `/story-readiness`.*

- **AC-1**: a test checks each of the 14 constants against its AC-1 value; all distinct, all in [0xE000, 0xEFFF], none equal to any other registered id.
- **AC-2**: round-trip each message with typical and max values; `BodySize` constants equal the GDD numbers.
- **AC-3**: each `TryRead` with `BodySize − 1` bytes → false; `BuyRequest` quantity 0, `SellRequest` slotIndex 20 / quantity 0, `BuyResult` / `SellResult` quantity 0 → true and the values come back unchanged.
- **AC-4**: registry lookups for each id → R-OD, the AC-4 direction, and the AC-4 pillar (`RejectedRateLimited` Infrastructure, the rest EarnedPower).
- **AC-5**: doc check at review.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/NpcShop/NpcShop_WireMessages_tests.cs` — must exist and pass

**Status**: [x] Created — 73/73 passing (dev-story + review fixes 2026-11-23)

---

## Dependencies

- Depends on: None
- Unlocks: Stories 004, 005, 006

---

## Completion Notes

**Completed**: 2026-11-23
**Criteria**: 5/5 passing (AC-1 to AC-4 automated; AC-5 doc check of `networking-wire-protocol.md`: section intro dedup key `(charId, messageType, requestId)`, id beside each message and in the rejection block)
**Deviations**: Advisory only. Written directly, without a programmer agent (copies the Party Story 006 struct shape). Also touched `tests/EditMode/Architecture/AssemblyBoundaryLists.cs` (14 new Foundation types on the shared allow-list, ADR-012). The `GoldSyncEvent` half of TR-shop-006 stays with Stories 005 / 006.
**Test Evidence**: Logic: `tests/EditMode/NpcShop/NpcShop_WireMessages_tests.cs` 73/73; full EditMode `-testCategory "!Database"` 8721/8722, the only failure the known flaky `TickLoop_CommitBeforeBroadcast_Tests…200ms` (TD-050 / TD-083 / TD-097), class rerun 14/14.
**Code Review**: Complete (`/code-review` 2026-11-23: APPROVED WITH SUGGESTIONS, all applied). Lean mode: QL-TEST-COVERAGE and LP-CODE-REVIEW skipped.
