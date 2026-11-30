# Story 001: Action Bar Layout Types, Codec and Message IDs

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete
> **Layer**: Presentation (Foundation code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: 2–3 h (set at `/story-readiness` 2026-11-30)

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
- Required: R-OD ids in 0xE000–0xEFFF — **0xE1A0 / 0xE1A1 confirmed free 2026-11-30** (`/story-readiness`: highest id in use 0xE194; R-OD range fits the delivery class)
- Forbidden: reading beyond the declared or received length while decoding

---

## Acceptance Criteria

- [x] `ActionSlotKind` (Empty 0, Skill 1, Potion 2), `ActionSlot { Kind, Id }` and `ActionBarLayout` (8 slots + `BarIsExpanded`) value types exist in Foundation; slot 0–3 = S1–S4, 4–7 = S5–S8.
- [x] A codec encodes / decodes the 41-byte body (8 × {kind byte, id uint} + flag byte); round trip is exact for every kind and both flag values.
- [x] Decode rejects (returns malformed, reads nothing past the buffer) a body whose length ≠ 41.
- [x] A structural check reports per slot: `kind` > 2, Empty with id ≠ 0; and flag > 1 — without consulting any registry (registry checks are story 002/003).
- [x] `SetActionBarLayout` (C→S, 0xE1A0) and `ActionBarLayout` (S→C owning client, 0xE1A1) have `MessageTypeId` constants and `MessageRoutingRegistry` priority rows tagged `DesignPillar.Infrastructure` (as `SetAutoAttack`); standalone sizes 55 / 51 bytes. Both get MCR-2 rows in `design/gdd/networking-message-criticality.md` (Infrastructure, Guaranteed delivery, R-OD — a lost layout message leaves server and client disagreeing) plus its Downstream row, and the wire-protocol / channel-contract "proposed" notes become "confirmed".

---

## Implementation Notes

- Follow the `UseItemRequest` / `PartyChatRequest` codec files for layout and naming.
- The structural check returns which slots fail so the server can blank exactly those (quick spec rule 4); the 41-byte length check is the only whole-message reject.
- Use the same type for the record column bytes (story 002) — one encoding everywhere.

---

## Performance

No impact expected — 41-byte body, sent at most once per 300 ms per client (debounce) and once per zone entry / correction from the server.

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
- **AC-5 Registry**: Given `MessageRoutingRegistry`; Then both ids resolve to R-OD priority rows with the right direction and `DesignPillar.Infrastructure`; no other message uses them; the existing registry-wide tests (unique ids, range per class) pass.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/CombatUI/ActionBarLayout_Wire_tests.cs` — must exist and pass

**Status**: [x] Created and passing (37/37, 2026-11-30)

---

## Dependencies

- Depends on: None
- Unlocks: Story 002, Story 003, Story 006

---

## Completion Notes
**Completed**: 2026-11-30
**Criteria**: 5/5 passing (none deferred)
**Deviations**: None. Design note: decode is strict on length only (41 bytes); an out-of-range `kind` is kept raw in `ActionSlot.Kind` so `ActionBarStructuralCheck` can report it (`InvalidSlotMask` + `FlagInvalid`) — story 003 blanks the masked slots, story 002 reuses `ActionBarLayoutBodyCodec` for the record column.
**Test Evidence**: Logic — `tests/EditMode/CombatUI/ActionBarLayout_Wire_tests.cs` (37 cases, all pass). Full EditMode suite: 9546 total, 9417 passed, 0 failed, 129 skipped.
**Code Review**: Complete — `/code-review` 2026-11-30 CHANGES REQUIRED → fixed (body Write throws on a short destination; `ActionBarStructuralCheck` in its own file; +7 test cases). LP-CODE-REVIEW / QL-TEST-COVERAGE gates skipped (lean).
**Extra file**: `tests/EditMode/Architecture/AssemblyBoundaryLists.cs` (new public Foundation types registered — expected).
