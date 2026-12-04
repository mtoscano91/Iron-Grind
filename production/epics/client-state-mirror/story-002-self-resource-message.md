# Story 002: Self-Resource Message (HP / MP to the Owning Client)

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (Foundation wire type + ServerLogic sender)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: ~4–6 h (codec + routing entry, stream step, rig test, GDD lines)

## Context

**GDD**: `design/gdd/combat-ui.md` (TR-cui-010; insufficient-mana state), `design/ux/action-bar.md` (MP dimming, full-MP potion refusal)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-004 (NGO unnamed messages, envelope, delivery classes), ADR-010 (server state changes go out as messages)
**ADR Decision Summary**: Server-authoritative state reaches the client as typed messages registered in `MessageRoutingRegistry` with a channel, direction and delivery context.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C# codec and sender; no new engine API.

**Control Manifest Rules (this layer)**:
- Required: every message has a `MessageRoutingEntry` (pillars, channel, direction, delivery context, rationale)
- Required: the message id range matches its delivery class (R-OD ids are `0xE000–0xEFFF`) — check at readiness
- Forbidden: sending another player's MP (this message is for the owning client only)

---

## Acceptance Criteria

*User decision 2026-12-04: the client never receives its own MP today (only `PartyMemberHealthUpdate` for party members and `UseItemResult` after a potion), so this epic adds one message. Stats and leveling stay out.*

- [ ] **Wire type**: a new Foundation message `SelfResourceUpdate` with `CurrentHP`, `MaxHP`, `CurrentMP`, `MaxMP` (4 × int32 = 16-byte body, 20 bytes in the batch; no entity id — owning client only); a codec with round-trip tests; settled at readiness 2026-12-04: `MessageTypeId = 0x030B` (next free in the `0x0301`–`0x030A` combat/HP cluster; R-U, so the R-OD `0xE000` range rule does not apply), R-U batch sub-message, routing entry with pillar `RhythmMastery`, channel `ReliableUnordered`, direction `ServerToOwningClient`, delivery context `ReliableUnorderedBatch`, no MCR-3 exception (rationale: absolute values, self-correcting on the next change).
- [ ] **Batch category**: `RUBatchCategory.SelfResourceUpdate = 11` (appended so existing values stay stable); `RUBatchWriter` write order places it right after `PartyMemberHealthUpdate`; drop order places it after `EntityHealthUpdate` and before `PartyMemberHealthUpdate` (it gates the caster's own skill dimming, story 006, so it outlives other players' HP bars); `CategoryCount` covers the new value. Existing write/drop tests updated.
- [ ] **On change**: the zone server sends it to the owning client in the tick any of the four values changes for that player (damage, cast cost, regeneration, potion, level-up max change, respawn); at most one per player per tick.
- [ ] **On zone entry**: it is sent once after the client's `ZoneEntryAck` (code review 2026-12-04: the client drops non-session messages before it is Entered, story 001), so the client has MP before the first change; the same after a reconnect's new ack.
- [ ] **No send without change**: a tick with no change sends nothing, except the refresh below.
- [ ] **Refresh** (user decision 2026-12-04, code review): unchanged values are re-sent every `SELF_RESOURCE_REFRESH_SECONDS` = 5 s (100 ticks at 20 Hz) per player, so a value lost to R-U overflow is corrected within 5 s even when nothing changes; a change restarts the interval.
- [ ] **End-to-end**: a composed zone rig test (extend the two-client composition rig the Skill System cast tests use; `AutoAttackCombat_InputAndComposition_tests.cs` is a model) shows the owning client receives the update after a skill cast spends MP, and a second client does not.
- [ ] **GDD propagation**: `design/gdd/networking-wire-protocol.md` gains the `SelfResourceUpdate` schema entry (id `0x030B`, category 11, sizes), the new entry in the serialization and overflow lists, an F-NET-1 note, and a Last Updated line; `design/gdd/networking-channel-contract.md` CCR-3 gains its row (R-U, S→owning client).

---

## Implementation Notes

- No per-player dirty flag exists (checked at readiness). Follow `PartyHealthStreamStep` (`src/ServerLogic/PartySystem/`): a new `SelfResourceStreamStep` (ServerLogic) keeps a last-sent record per player in storage pre-sized to zone capacity, reads HP / MP / maxima through `IZoneEntityStatReader` once per tick, and enqueues one `SelfResourceUpdate` through `IRUBatchCollector` when any of the four values differs exactly (no threshold). This covers every change source (damage, cast cost, regen, potion, level-up, respawn) without hooking each one, and gives at most one message per player per tick.
- A player's record is dropped when the player leaves the zone (or is not present in a run); a newly entered player has no record, so the first tick after entry sends the current values — this is the zone-entry AC, with no separate entry hook.
- The step runs once per tick before the zone outbound step, beside the party health stream step in the zone composition. Tick thread only; steady state allocates nothing.
- Delivery class settled at readiness (see Wire type AC); record it in the routing rationale.

## Performance

Worst case 20 bytes per player per tick while regeneration changes MP every tick — the same order as `SelfPositionUpdate` (14 bytes, every tick). Idle players send nothing. Steady state allocates nothing (pre-sized arrays, as in `PartyHealthStreamStep`).

---

## Out of Scope

- Stats, level, experience and free points on the wire (HUD / character screen epics).
- Story 006: the client side (resource mirror).

---

## QA Test Cases

- **AC Wire type**: round-trip encodes/decodes all four fields incl. 0 and `int.MaxValue`; a short body fails `TryRead`; the routing entry exists with the agreed id.
- **AC Batch category**: a batch with all twelve categories writes `SelfResourceUpdate` right after `PartyMemberHealthUpdate`; on overflow it is evicted after `EntityHealthUpdate` and before `PartyMemberHealthUpdate`.
- **AC On change**: Given a player at MP 50, When a cast costs 10, Then one message with MP 40 goes to that player that tick; two changes in one tick → one message with the final values.
- **AC On zone entry**: before the ack → 0 messages; after the ack → exactly one message with the current values; reconnect: nothing before the new ack, then one to the new connection.
- **AC No send**: 10 idle ticks → 0 messages.
- **AC Refresh**: with values unchanged, nothing for 99 ticks, one message on tick 100, then quiet again; a change at tick + 2 moves the next refresh to tick + 102.
- **AC End-to-end**: composed rig with two clients; only the caster receives it.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ClientStateMirror/SelfResourceUpdate_tests.cs` (codec + sender) and the composed-rig test — must exist and pass

**Status**: [x] Created and passing — SelfResourceUpdate_tests.cs (37 cases), SelfResourceUpdate_Composition_tests.cs (4), RUBatch_OutboundStep_tests.cs (+2); suite (!Database) 10021/10021

---

## Dependencies

- Depends on: None
- Unlocks: Story 006

---

## Completion Notes
**Completed**: 2026-12-04
**Criteria**: 8/8 passing (all automated; none deferred)
**Deviations** (advisory, recorded in the ACs and GDDs):
- First send waits for the client's `ZoneEntryAck` (code review: the client drops non-session messages before Entered, story 001); recipients gated on `ZoneEntryReclamation.IsAcked`.
- 5 s refresh of unchanged values added (user decision at code review): `SELF_RESOURCE_REFRESH_SECONDS` = 5 (100 ticks), a code constant like `GOLD_MAX_CONSECUTIVE_DROP`; GDD lists it as a tuning knob (safe range 1–30 s).
- Files outside the story list: `RUBatchOutboundStep.cs` (intake refused category 11), `PartyHealthStreamStep.cs` + new `ResourceWireValue.cs` (shared clamped float→int; fixes +Infinity → int.MinValue), four step-list tests, `AssemblyBoundaryLists.cs`.
**Test Evidence**: Integration — `tests/EditMode/ClientStateMirror/SelfResourceUpdate_tests.cs`, `SelfResourceUpdate_Composition_tests.cs`, `tests/EditMode/Networking/RUBatch_OutboundStep_tests.cs`; suite (!Database) 10021/10021 (2026-12-04 13:12:34Z)
**Code Review**: Complete (2026-12-04, CHANGES REQUIRED → all fixes applied)
