# Story 001: Action Bar Layout Types, Codec and Message IDs

> **Epic**: Combat UI (Action Bar)
> **Status**: Ready
> **Layer**: Presentation (Foundation code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27

## Context

**GDD**: `design/quick-specs/action-bar-layout-save-2026-11-30.md` rules 1, 4, 5; `design/gdd/networking-wire-protocol.md` "Action Bar Messages"; `design/gdd/combat-ui.md` CR-CUI-15
**Requirement**: `TR-cui-007`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-004: Networking Library (NGO); ADR-014: Inbound Request Dispatch and Tick Order; ADR-008 Amendment A1 item 4
**ADR Decision Summary**: Messages travel with the 10-byte CR-NET-7.1 envelope; R-OD ids sit in 0xE000–0xEFFF. `SetActionBarLayout` is an R-OD request, full-state replace, no dedup.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C# codecs in Foundation (ADR-012).

**Control Manifest Rules (this layer)**:
- Required: codecs in `src/Foundation/Networking/WireProtocol/`, one file per message, `MessageTypeId` constant; routing rows in `MessageRoutingRegistry`
- Required: R-OD ids in 0xE000–0xEFFF (confirm the proposed 0xE1A0 / 0xE1A1 are free and fit the delivery class at `/story-readiness`)
- Forbidden: reading beyond the declared or received length while decoding

---

## Acceptance Criteria

- [ ] `ActionSlotKind` (Empty 0, Skill 1, Potion 2), `ActionSlot { Kind, Id }` and `ActionBarLayout` (8 slots + `BarIsExpanded`) value types exist in Foundation; slot 0–3 = S1–S4, 4–7 = S5–S8.
- [ ] A codec encodes / decodes the 41-byte body (8 × {kind byte, id uint} + flag byte); round trip is exact for every kind and both flag values.
- [ ] Decode rejects (returns malformed, reads nothing past the buffer) a body whose length ≠ 41.
- [ ] A structural check reports per slot: `kind` > 2, Empty with id ≠ 0; and flag > 1 — without consulting any registry (registry checks are story 002/003).
- [ ] `SetActionBarLayout` (C→S) and `ActionBarLayout` (S→C) have `MessageTypeId` constants and `MessageRoutingRegistry` rows (R-OD); standalone sizes 55 / 51 bytes.

---

## Implementation Notes

- Follow the `UseItemRequest` / `PartyChatRequest` codec files for layout and naming.
- The structural check returns which slots fail so the server can blank exactly those (quick spec rule 4); the 41-byte length check is the only whole-message reject.
- Use the same type for the record column bytes (story 002) — one encoding everywhere.

---

## Out of Scope

- Story 002: DB column, load step, save.
- Story 003: server handler, rate limit, push.
- Client sending (story 006 debounce; client wiring belongs to the Client State Mirror epic).

---

## QA Test Cases

- **AC-1/2 Round trip**: Given a layout [Skill 7, Potion 1001, Empty 0, Skill 7, Potion 1002, Empty, Empty, Skill 3] + expanded = 1; When encoded then decoded; Then all 8 slots and the flag are equal. Edge: all Empty + 0; id = uint.MaxValue.
- **AC-3 Length**: Given buffers of 0, 40, 42 bytes; When decoded; Then malformed, no exception.
- **AC-4 Structure**: Given kind = 3 in slot 2, Empty with id 5 in slot 4, flag = 2; When checked; Then slots 2 and 4 and the flag are reported, the others are not.
- **AC-5 Registry**: Given `MessageRoutingRegistry`; Then both ids resolve to R-OD with the right direction; no other message uses them.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/CombatUI/ActionBarLayout_Wire_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: None
- Unlocks: Story 002, Story 003, Story 006
