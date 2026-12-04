# Story 002: Self-Resource Message (HP / MP to the Owning Client)

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Foundation wire type + ServerLogic sender)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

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

- [ ] **Wire type**: a new Foundation message (working name `SelfResourceUpdate`) with `CurrentHP`, `MaxHP`, `CurrentMP`, `MaxMP`; a codec with round-trip tests; a routing entry, direction `ServerToOwningClient`; the id and delivery class are settled at readiness and registered.
- [ ] **On change**: the zone server sends it to the owning client in the tick any of the four values changes for that player (damage, cast cost, regeneration, potion, level-up max change, respawn); at most one per player per tick.
- [ ] **On zone entry**: it is sent once after zone entry, so the client has MP before the first change.
- [ ] **No send without change**: a tick with no change sends nothing.
- [ ] **End-to-end**: a composed zone rig test shows the owning client receives the update after a skill cast spends MP, and a second client does not.

---

## Implementation Notes

- Find where the server applies HP / MP changes (`CharacterStats` / skill cost / consumable / regen) and whether a dirty-flag per player already exists for `EntityHealthUpdate`; reuse it.
- Pick the delivery class by the same rule as `EntityHealthUpdate` (self-correcting state) unless readiness decides otherwise; record the choice in the routing rationale.

---

## Out of Scope

- Stats, level, experience and free points on the wire (HUD / character screen epics).
- Story 006: the client side (resource mirror).

---

## QA Test Cases

- **AC Wire type**: round-trip encodes/decodes all four fields incl. 0 and `int.MaxValue`; a short body fails `TryRead`; the routing entry exists with the agreed id.
- **AC On change**: Given a player at MP 50, When a cast costs 10, Then one message with MP 40 goes to that player that tick; two changes in one tick → one message with the final values.
- **AC On zone entry**: after entry → exactly one message with the current values.
- **AC No send**: 10 idle ticks → 0 messages.
- **AC End-to-end**: composed rig with two clients; only the caster receives it.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ClientStateMirror/SelfResourceUpdate_tests.cs` (codec + sender) and the composed-rig test — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: None
- Unlocks: Story 006
