# Story 001: Mob Lifecycle Message Codecs

> **Epic**: Entity Display
> **Status**: Complete (2026-12-10)
> **Layer**: Foundation (wire schemas)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: S

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` R1, R3, R7; `design/gdd/networking-wire-protocol.md` (`MobEnteredZone`, `MobLeftZone` after `PlayerLeftZone`)
**Requirement**: `TR-ent-001`
*(Placeholder TR-ID; epic table in `production/epics/entity-display/EPIC.md` — the TR registry has no entries yet)*

**ADR Governing Implementation**: ADR-004 (project envelope, custom messages); ADR-014 (routing registry entries); ADR-012 (schemas and codecs in Foundation)
**ADR Decision Summary**: Messages are project-envelope bodies with a `MessageRoutingRegistry` entry; schemas and the code that reads and writes them live in `IronGrind.Foundation`.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: No engine API. Span-based encode/decode, no allocation.

**Control Manifest Rules (this layer)**:
- Required: wire schemas and their codecs are `Foundation` (ADR-012); R-OD priority path ids are 0xE000–0xEFFF
- Forbidden: a rule, formula or constant in message-handling code in `Foundation`

---

## Acceptance Criteria

- [x] `MobEnteredZone` (`MessageTypeId` 0xE1B0): `EntityID entityId`, `ushort mobTypeId`, position (`short posX/posY/posZ` ×100 cm on the wire), `short facingAngle` (×10, 0–3599), `int currentHP`, `int maxHP` — 22-byte body; encode and decode round-trip every field (little-endian, as the other codecs). The codec API takes and returns the position as a `Vector3` in metres through `WireFixedPointCodec.EncodePosition` / `DecodePosition` (which applies the CR-NET-7.2 overflow guard), like `EntityRespawnedCodec`.
- [x] `MobLeftZone` (`MessageTypeId` 0xE1B1): `EntityID entityId` — 4-byte body; round-trip.
- [x] Decode rejects (returns false, outputs zeroed): a body length other than 22 / 4; `entityId` 0; `MobEnteredZone.facingAngle` above 3599 or negative. (The id-0 rejection is new behaviour: `EntityRespawnedCodec` does not reject id 0.)
- [x] `MessageRoutingRegistry` has both, added with `AddPriority` (R-OD priority path), direction `ServerToAllZoneClients`, pillar `DesignPillar.SocialSignals` (as `EntityDied` / `EntityRespawned`), with a short rationale text; the existing registry tests (unique ids, R-OD range 0xE000–0xEFFF) pass with them. Cap exemption is not a registry property; senders pass `isCapExempt: false` (story 002).
- [x] The block 0xE1B0–0xE1BF is noted as reserved for mob lifecycle messages in the registry comment.
- [x] Encode and decode allocate nothing (GC alloc measured 0 B over 1 000 calls).

---

## Implementation Notes

- Files, next to `EntityRespawned*` in `src/Foundation/Networking/WireProtocol/`: `MobEnteredZone.cs` / `MobLeftZone.cs` (struct with `public const ushort MessageTypeId` and `public const int BodySize`) and `MobEnteredZoneCodec.cs` / `MobLeftZoneCodec.cs` (static classes).
- API, following `EntityRespawnedCodec`: `MobEnteredZoneCodec.WriteBody(Span<byte> destination, uint entityId, ushort mobTypeId, Vector3 position, short facingAngle, int currentHP, int maxHP)` → 22, `TryReadBody(ReadOnlySpan<byte> body, out uint entityId, out ushort mobTypeId, out Vector3 position, out short facingAngle, out int currentHP, out int maxHP)`; `MobLeftZoneCodec.WriteBody(Span<byte>, uint entityId)` → 4, `TryReadBody(ReadOnlySpan<byte>, out uint entityId)`. `WriteBody` throws `ArgumentOutOfRangeException` for a too-short destination, like the existing codecs.
- Position: `WireFixedPointCodec.EncodePosition` / `DecodePosition` (metres ↔ ×100 cm, overflow guard); the client registry receives metres.
- ADR-012 boundary test: add the four new Foundation types to `tests/EditMode/Architecture/AssemblyBoundaryLists.cs` `SharedAllowList` with their client consumer named ("consumer (planned): ClientEntityRegistry (wire schema / codec; Entity Display Story 005)"), or `AssemblyBoundary_Tests` fails.
- No sender and no client handler in this story.

---

## Out of Scope

- Story 002: the server sends.
- Story 005: the client handlers.

---

## QA Test Cases

- **AC-1**: round-trip `MobEnteredZone`
  - Given: values at the edges (id 1 and uint.MaxValue, mobTypeId 0 and 65535, position (±327.67, 0, ±327.67) m and (12.75, 1.5, −85.23) m, facing 0 and 3599, HP 0 and int.MaxValue)
  - When: encoded then decoded
  - Then: every field equal (position within 0.005 m, centimetre precision); written length 22
  - Edge cases: a position beyond ±327.67 m is clamped by `WireFixedPointCodec` (its existing guard and log; assert the clamped value and the expected log)
- **AC-2**: round-trip `MobLeftZone` — id 1 and uint.MaxValue; length 4
- **AC-3**: malformed rejected
  - Given: bodies of 21, 23, 0 bytes (`MobEnteredZone`); 3, 5 (`MobLeftZone`); id 0 in each; facing 3600 and −1
  - Then: decode returns false
- **AC-4**: routing entries
  - Given: `MessageRoutingRegistry`
  - Then: 0xE1B0 and 0xE1B1 resolve to their names, channel `ReliableOrdered`, delivery context `PriorityPath`, direction `ServerToAllZoneClients`, pillar `SocialSignals`
- **AC-6**: no allocation — 1 000 encode + decode pairs, GC alloc 0 B

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/EntityDisplay/MobLifecycleCodec_tests.cs` — must exist and pass

**Status**: [x] Created — 33 cases, passing (suite !Database 10500/10500, 2026-12-10 13:20Z)

---

## Dependencies

- Depends on: None
- Unlocks: Story 002, Story 003, Story 005

---

## Completion Notes

**Completed**: 2026-12-10
**Criteria**: 6/6 passing (all automated)
**Deviations** (advisory): `WriteBody` checks the destination length explicitly and throws (`EntityRespawnedCodec` relies on `Slice`; reviewer judged the explicit check better); routing rationale text not asserted (`MessageRoutingEntry` does not expose it); the reserved-block test is updated by the story that adds the next 0xE1Bx message (comment in the test).
**Test Evidence**: Logic — `tests/EditMode/EntityDisplay/MobLifecycleCodec_tests.cs` (33 cases)
**Code Review**: Complete — `/code-review` 2026-12-10 APPROVED WITH SUGGESTIONS (unity-specialist CLEAN, nits; qa-tester TESTABLE, 7 non-blocking gaps → user "fix all": mixed-extreme rows, HP pass-through test, clamped decode-back, BinaryPrimitives reads, reserved-block comment, AAA comments). Lean: QL-TEST-COVERAGE and LP-CODE-REVIEW skipped.
