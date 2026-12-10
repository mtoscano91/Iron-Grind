# Story 001: Mob Lifecycle Message Codecs

> **Epic**: Entity Display
> **Status**: Ready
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

- [ ] `MobEnteredZone` (`MessageTypeId` 0xE1B0): `EntityID entityId`, `ushort mobTypeId`, `short posX/posY/posZ` (×100 cm), `short facingAngle` (×10, 0–3599), `int currentHP`, `int maxHP` — 22-byte body; encode and decode round-trip every field (little-endian, as the other codecs).
- [ ] `MobLeftZone` (`MessageTypeId` 0xE1B1): `EntityID entityId` — 4-byte body; round-trip.
- [ ] Decode rejects (returns false): a body length other than 22 / 4; `entityId` 0; `MobEnteredZone.facingAngle` above 3599 (or negative).
- [ ] `MessageRoutingRegistry` has both: R-OD priority path, direction `ServerToAllZoneClients`, not cap-exempt, with a short purpose text; the existing registry tests (unique ids, R-OD range 0xE000–0xEFFF) pass with them.
- [ ] The block 0xE1B0–0xE1BF is noted as reserved for mob lifecycle messages in the registry comment.
- [ ] Encode and decode allocate nothing (GC alloc measured 0 B over 1 000 calls).

---

## Implementation Notes

- Follow `PlayerLeftZone` / `EntityDied` / `LocalPlayerIdentity` (`src/Foundation/Networking/WireProtocol/`) for struct + codec shape and `TryRead…` naming.
- Position fields are the raw wire `short`s; the metres conversion belongs to the client registry (story 006).
- No sender and no client handler in this story.

---

## Out of Scope

- Story 002: the server sends.
- Story 005: the client handlers.

---

## QA Test Cases

- **AC-1**: round-trip `MobEnteredZone`
  - Given: values at the edges (id 1 and uint.MaxValue, mobTypeId 0 and 65535, pos ±32767, facing 0 and 3599, HP 0 and int.MaxValue)
  - When: encoded then decoded
  - Then: every field equal; written length 22
- **AC-2**: round-trip `MobLeftZone` — id 1 and uint.MaxValue; length 4
- **AC-3**: malformed rejected
  - Given: bodies of 21, 23, 0 bytes (`MobEnteredZone`); 3, 5 (`MobLeftZone`); id 0 in each; facing 3600 and −1
  - Then: decode returns false
- **AC-4**: routing entries
  - Given: `MessageRoutingRegistry`
  - Then: 0xE1B0 and 0xE1B1 resolve to their names, R-OD priority path, `ServerToAllZoneClients`, not cap-exempt
- **AC-6**: no allocation — 1 000 encode + decode pairs, GC alloc 0 B

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/EntityDisplay/MobLifecycleCodec_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: None
- Unlocks: Story 002, Story 003, Story 005
