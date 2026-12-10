# Quick Design Spec: Mob Lifecycle Messages and EntityHealthUpdate Producer

**Type**: Addition
**System**: Networking Wire Protocol (+ Mob Spawning, Enemy AI, Relevance Filter)
**GDD Reference**: `design/gdd/networking-wire-protocol.md`; `design/gdd/mob-spawning.md` Visual/Audio Requirements; `design/gdd/networking-relevance-filter.md` RFR-1, RFR-2, RFR-5, RFR-6, RFR-7
**Date**: 2026-12-10
**Resolves**: TD-128 (design half). Prerequisite for the Entity Display epic (user decision 2026-12-10: design first, then ADR, then epic).

## Change Summary

Today the client learns about mobs only from the zone-entry snapshot. This spec adds two zone-wide R-OD messages, `MobEnteredZone` and `MobLeftZone`. It also sends the existing `EntityDied` for mob deaths and has the zone actually send `EntityHealthUpdate` each tick, as RFR-2 describes.

## Motivation

Without these, a dead mob stays the client's hostile target, mobs spawned after entry never appear, and the client never sees a mob's HP (TD-128). Displaying entities can't work without them.

## Design Delta

`mob-spawning.md` Visual/Audio Requirements, "Mob Spawn", currently says:

> When `MobSpawned` is published and Enemy AI initializes the entity, the client receives a `ZoneStateSnapshot` update (on zone join) or a `PlayerJoinedZone`-equivalent mob-entity broadcast on subsequent spawns.

This spec replaces that with: "...the client receives the mob in the `ZoneStateSnapshot` (on zone join) or a `MobEnteredZone` broadcast (`networking-wire-protocol.md`) on later spawns. Corpse removal is announced by `MobLeftZone`."

## New Rules / Values

**R1: `MobEnteredZone`** (MessageTypeID `0xE1B0`; R-OD, server → all zone clients, 22-byte body; 32 bytes standalone; priority path, not cap-exempt):

```
MobEnteredZone {
    EntityID entityId;    // 4 bytes — the new mob entity (never reused, TD-109)
    ushort   mobTypeId;   // 2 bytes — mob type registry key, as EntityState.mobTypeId
    short    posX;        // 2 bytes — fixed-point (×100, cm); CR-NET-7.2 guards
    short    posY;        // 2 bytes
    short    posZ;        // 2 bytes
    short    facingAngle; // 2 bytes — angle_degrees × 10, range 0–3599
    int      currentHP;   // 4 bytes
    int      maxHP;       // 4 bytes
}
```

- Sent in the tick `TryAddMob` succeeds, for every spawn after the zone has reached Active: respawns, deferred recovery, and spawns outside the spawn table.
- The T-2 initial fill sends nothing, because no client is connected yet.
- The client creates the mob, or overwrites it if the id is already known (idempotent).
- A body that is not exactly 22 bytes, an `entityId` of 0, or a `facingAngle` above 3599 is malformed: drop it and log one warning per message type.

**R2: Mob death uses the existing `EntityDied` (0xE160).**

- Sent zone-wide in the tick Enemy AI raises `MobEventBus.MobDied`, after loot is resolved (the order in `mob-spawning.md`: loot first, spawn lifecycle second).
- The corpse stays known to the client for `DEATH_LINGER_TICKS`, displayed as dead.
- The client clears its hostile target if that target is this entity.
- RFR-7 is extended to "players and mobs". The ghost-death exclusion stays player-only.

**R3: `MobLeftZone`** (MessageTypeID `0xE1B1`; R-OD, server → all zone clients, 4-byte body; 14 bytes standalone; priority path, not cap-exempt):

```
MobLeftZone {
    EntityID entityId; // 4 bytes — the removed mob entity
}
```

- Sent on every `RemoveMob`: corpse-linger expiry (Mob Spawning transition 4) and any other removal path.
- Not sent at zone teardown: `ZoneSessionEnded` ends every client's view, and Mob Spawning does not call `RemoveMob` while cancelling.
- The client removes the entity. A target pointing at it is cleared too, in case `EntityDied` was missed.
- An unknown id is ignored silently.
- A body that is not exactly 4 bytes, or an `entityId` of 0, is malformed: drop it and log one warning per message type.

**R4: Unknown ids.** The client silently ignores `EntityPositionUpdate`, `EntityHealthUpdate`, `EntityDied` and `MobLeftZone` for an entity it does not know. That is normal after a spawn or despawn race and is not a warning.

**R5: Zone entry gap.**

- From the tick the server builds a joining client's `ZoneStateSnapshot`, that client also receives R1–R3. Any mob that spawns, dies or despawns after the snapshot is therefore announced to it.
- These messages use the same R-OD pipeline as the snapshot fragments, so they arrive after the snapshot.
- The client must apply R1–R3 when they arrive after snapshot reassembly. If its "drop non-session messages before Entered" rule would discard them, the client buffers them until Entered or exempts them from that rule.
- The exact hook (which state, buffer or exemption) is settled at story readiness.

**R6: `EntityHealthUpdate` producer.**

- Each tick, the zone writes RFR-2's set into each Entered client's R-U batch: the self-slot, plus the target slot when the target is not a party member (mob, NPC or non-party player, RFR-6).
- HP is read from the authoritative stats at the network step.
- Overflow behavior is unchanged (R-U drop order position 6).
- The self-slot stays as RFR-5 defines it (user decision 2026-12-10), even though `SelfResourceUpdate` also carries own HP. The client takes its own HP from `SelfResourceUpdate` and ignores a self-slot `EntityHealthUpdate`.

**R7: Message ids.** 0xE1B0–0xE1BF is reserved for mob lifecycle messages. 0xE1B0 (`MobEnteredZone`) and 0xE1B1 (`MobLeftZone`) are assigned now.

## Affected Systems

| System | Impact | Action Required |
|--------|--------|-----------------|
| Networking Wire Protocol | 2 new schemas; `EntityDied` note covers mobs; id block 0xE1B0–0xE1BF | Update GDD + `MessageRoutingRegistry` |
| Relevance Filter | RFR-7 covers mob deaths | Update GDD (one line) |
| Mob Spawning | Visual/Audio names the messages | Update GDD (Mob Spawn paragraph) |
| Enemy AI | Sends `EntityDied` on mob death | Code only |
| Zone Instancing | Sends `MobEnteredZone` / `MobLeftZone` from `TryAddMob` / `RemoveMob`; R5 recipient set | Code only |
| Client State Mirror / Entity Display | Target mirror clears on mob death or removal; R5 buffer or exemption; entity add/remove | Entity Display epic |

## Acceptance Criteria

- [ ] **Codec:** `MobEnteredZone` and `MobLeftZone` round-trip. Wrong body length, `entityId` 0 and `facingAngle` above 3599 are rejected as malformed.
- [ ] **Spawn:** a mob respawned in a live zone produces exactly one `MobEnteredZone` to every zone client in that tick, with the `TryAddMob` id, type, position and HP.
- [ ] **No traffic at fill:** the T-2 initial fill sends no `MobEnteredZone`.
- [ ] **Death:** a mob killed in a live zone produces one `EntityDied(mobId)` to every zone client in the death tick, after `ResolveMobDrop` is called.
- [ ] **Corpse removal:** after `DEATH_LINGER_TICKS`, exactly one `MobLeftZone(mobId)` is sent. Zone teardown sends none.
- [ ] **Entry gap:** a mob that spawns, then a mob that dies, between a joiner's snapshot build and its `ZoneEntryAck` both reach the joiner's mirror (integration test).
- [ ] **Target clear:** a client targeting a mob has its hostile target cleared on `EntityDied` or `MobLeftZone` for that mob.
- [ ] **HP producer:** with client A targeting mob M, A's R-U batch carries `EntityHealthUpdate(M)` every tick and `EntityHealthUpdate(A)` as the self-slot. With no target, only the self-slot is sent. Targeting a party member sends no target-slot update (RFR-1 separation invariant).
- [ ] **No regression:** player `EntityDied` / `EntityRespawned`, `PlayerJoinedZone` / `PlayerLeftZone`, and the R-U drop order are unchanged. The existing EditMode suite stays green.

## GDD Update Required?

Yes:

- `design/gdd/networking-wire-protocol.md`: add the two schemas after `PlayerLeftZone`, note mobs on `EntityDied`, record the id block.
- `design/gdd/networking-relevance-filter.md`: RFR-7 covers mob deaths (one line).
- `design/gdd/mob-spawning.md`: the Mob Spawn paragraph in Visual/Audio Requirements.
- `design/registry/entities.yaml`: if it lists message ids.
