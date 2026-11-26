# Story 001: UseItem Wire Messages

> **Epic**: Consumable Use
> **Status**: Complete
> **Layer**: Feature
> **Type**: Logic
> **Estimate**: 3 h (set at `/story-readiness` 2026-11-26)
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
- Guardrail: no per-message allocation (span codecs); no tick-loop impact

---

## Acceptance Criteria

*From the wire GDD schemas, scoped to this story:*

- [x] **AC-1 Request**: `UseItemRequest` codec — 9-byte body `{ uint requestId, uint itemId, byte quantity }`; round-trips; a body of any other length is malformed (decode fails, no exception).
- [x] **AC-2 Result**: `UseItemResult` codec — 16-byte body `{ uint requestId, uint itemId, int newResourceValue, int newInventoryQuantity }`; round-trips, with `0` and `int.MaxValue` for both int fields; a body of any other length is malformed.
- [x] **AC-3 Rejected**: `UseItemRejected` codec — 5-byte body `{ uint requestId, byte reason }`; `UseItemRejectedReason : byte` is exactly: `CharacterDead = 0` (Step 4a), `RejectedOnCooldown = 1` (4c), `RejectedNoItem = 2` (4b), `RejectedInvalidTarget = 3` (4e: MaxHP / MaxMP = 0), `RejectedInvalidItem = 4` (4d: null `ConsumableData` — a scroll — non-consumable, EffectType not RestoreHP / RestoreMP, or `EffectMagnitude ≤ 0`), `RejectedRateLimited = 5` (11th new request within 1 s, ADR-001), `ServerError = 255` (unexpected fault, and `quantity ≠ 1` as the wire GDD states). User decision 2026-11-26. An undefined reason byte decodes as malformed.
- [x] **AC-4 IDs and routing**: three `MessageTypeId` constants in the free block from `0xE18E`, each inside the R-OD range; `MessageRoutingRegistry` entries (request C→S; result and rejection S→C to the owning client); no id collides with an existing type (registry test).
- [x] **AC-5 Docs**: in `networking-wire-protocol.md` §Consumable Use System Messages: the three IDs; the reason enum of AC-3 (with codes 3, 4 and 5 added); `newInventoryQuantity` comment corrected to "total count of the item across all bag slots" (CUS GDD Rule 3 Step 6 owns this; the wire comment said "remaining stack count"); the footnote's pre-A1 key `(SenderEntityID, requestId)` corrected to `(SenderEntityID, messageType, requestId)`; the `lastSeenUseItemRequestId` seeding text annotated with epic D3 (dedup cleared on zone entry; seeding waits for the `SessionReady` schema); the stale "CUS Interactions table must be updated to `int`" note removed (it already says `int`). In `consumable-use-system.md`: `RejectedInvalidItem` named at Step 4(d), `RejectedRateLimited` noted, AC-CUS-27's reason unchanged. The ADR-014 classification row for `UseItemRequest` is unchanged (it has no type-id column).

---

## Implementation Notes

- Follow the NPC Shop Story 003 codecs (`BuyRequest`, `BuyResult`, `RejectedSlotLocked` …) in `src/Foundation/Networking/WireProtocol/`: readonly struct + static codec, `MessageTypeId` const, span-based encode/decode, no allocation.
- **Reason enum (decided at `/story-readiness` 2026-11-26)**: codes 3, 4, 5 added as in AC-3. Every rejection is a `UseItemRejected`, so the client always clears its predict state (the shop's separate `RejectedRateLimited` message is not reused).
- **`quantity ≠ 1`**: `ServerError` (wire GDD as written; user kept it). Handled in Story 004.
- IDs: `UseItemRequest` `0xE18E`, `UseItemResult` `0xE18F`, `UseItemRejected` `0xE190` (free; NPC Shop ends at `0xE18D`). Add the three `AddPriority` entries after the NPC Shop block in `MessageRoutingRegistry` (request `ClientToServer`, the other two `ServerToOwningClient`; pillar EarnedPower / Infrastructure as the shop rows).
- **GDD housekeeping (epic open item 6)**: verify the GDD's 6 bidirectionality rows against the six dependency GDDs and correct the GDD header status (`Designed — In Review` → Approved, as `systems-index.md` says). Doc-only; part of this story's readiness / completion.

---

## Out of Scope

- Story 003 / 004: the handler that decodes the request and sends the replies.
- Story 006: registering the request with the zone's inbound dispatcher.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: encode `{7, 29, 1}` → 9 bytes, decode equal; bodies of 8 and 10 bytes → malformed.
- **AC-2**: round-trip `{7, 29, 530, 4}`, `{uint.MaxValue, 0, 0, 0}` and `{1, 1, int.MaxValue, int.MaxValue}`; wrong length → malformed.
- **AC-3**: round-trip each of the 7 reasons (0–5, 255); reason bytes 6 and 254 → malformed.
- **AC-4**: each id in `0xE000–0xEFFF`; registry lookup returns the right direction and channel; full registry has no duplicate id.
- **AC-5**: doc check at `/story-done`.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_WireMessages_tests.cs` — must exist and pass

**Status**: [x] Created — 24 test methods/cases, all passing (full EditMode `!Database` 9069/9069, 2026-11-26)

---

## Dependencies

- Depends on: None
- Unlocks: Stories 003, 004

---

## Completion Notes

**Completed**: 2026-11-26
**Criteria**: 5/5 passing (AC-1 to AC-4 automated; AC-5 doc check)
**Deviations**: None. Out of the listed files: `tests/EditMode/Architecture/AssemblyBoundaryLists.cs` (+4 planned-consumer lines; ADR-012 allow-list test requires every new Foundation type).
**Test Evidence**: Logic — `tests/EditMode/ConsumableUse/ConsumableUse_WireMessages_tests.cs`, 24 test methods/cases
**Code Review**: Complete (`/code-review` 2026-11-26: APPROVED WITH SUGGESTIONS → user "fix all", 7 test/doc nits applied); lean mode, QL-TEST-COVERAGE and LP-CODE-REVIEW skipped
**Docs (AC-5)**: wire GDD, CUS GDD (header Approved, bidirectionality verified), user-approved rows in character-stats / death-and-respawn / zone-instancing / character-persistence, `entities.yaml`.
**Follow-up**: Story 006 must register `UseItemRequest` with `MaxBodyBytes = 9` (noted there).
