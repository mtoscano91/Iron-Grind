# Story 002: Server Mob Lifecycle Broadcasts

> **Epic**: Entity Display
> **Status**: Ready
> **Layer**: Feature (server)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: M

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` R1, R2, R3; `design/gdd/mob-spawning.md` transitions 3–5, 8 and Visual/Audio; `design/gdd/networking-relevance-filter.md` RFR-7 (mob deaths)
**Requirement**: `TR-ent-002`

**ADR Governing Implementation**: ADR-014 (outbound messages flushed after the simulation that produced them); ADR-009 (zone lifecycle: Active, Draining, teardown)
**ADR Decision Summary**: Systems enqueue client messages through the zone outbox during the tick; the network step flushes them. Zone-wide sends use `EnqueueToAllClients(…, isCapExempt: false)`.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: No engine API beyond `Vector3` (position encode with the CR-NET-7.2 guard).

**Control Manifest Rules (this layer)**:
- Required: server code in `IronGrind.ServerLogic`; composition only in `ZoneServerComposition`
- Forbidden: a system building its own send path around the outbox

---

## Acceptance Criteria

- [ ] **Spawn**: when `TryAddMob` succeeds while the zone is Active (respawn, deferred recovery, a spawn outside the spawn table), exactly one `MobEnteredZone` is enqueued to all zone clients in that tick, carrying the new EntityID, `MobTypeID`, spawn position (×100, CR-NET-7.2 guard), facing (×10), current and max HP from the mob's runtime state.
- [ ] **No traffic at fill**: the T-2 initial fill enqueues no `MobEnteredZone`.
- [ ] **Death**: when a mob dies (`MobEventBus` `MobDied`), one `EntityDied(mobId)` is enqueued zone-wide in that tick, after `ResolveMobDrop` is called for it; player deaths are unchanged (`DeathMessageEmitter`).
- [ ] **Corpse removal**: when `RemoveMob` runs (corpse-linger expiry, any other path), exactly one `MobLeftZone(mobId)` is enqueued zone-wide in that tick.
- [ ] **Teardown**: zone teardown and `CancelAllSpawnTimers` enqueue no `MobLeftZone`.
- [ ] A failed `TryAddMob` (EntityID.Invalid, Draining, cap) enqueues nothing.
- [ ] No regression: existing Mob Spawning, Enemy AI, Death & Respawn and zone composition tests pass; the existing EditMode suite stays green.

---

## Implementation Notes

- Hooks: `ZoneMobRoster.TryAddMob` / `RemoveMob` (`src/ServerLogic/ZoneInstancing/`); the mob death path in `EnemyAISystem` (`_bus.RaiseMobDied`, line ~302) — the loot-first order is already Enemy AI's; send `EntityDied` from a `MobDied` subscriber or emitter after it. Prefer one small emitter (e.g. `MobLifecycleMessageEmitter`) subscribed to the bus / roster, built in `ZoneServerComposition`, over sends scattered in three systems. Settle at readiness whether the roster raises an event or the emitter wraps it.
- "Active" gate: the T-2 fill happens before the zone accepts clients; check how the roster knows (zone state owner) and do not send when not Active.
- The recipient set is the outbox's all-zone-clients set; who is in it during zone entry is story 003.

---

## Out of Scope

- Story 003: the entry gap (joiner recipients).
- Story 004: `EntityHealthUpdate` producer.

---

## QA Test Cases

- **AC-1**: spawn broadcast
  - Given: a composed zone (test outbox recording sends), Active, two connected clients, a spawn point in `Respawning`
  - When: its timer fires and `TryAddMob` returns id M
  - Then: each client got one `MobEnteredZone` decoding to M, the type, position, facing, HP; nothing else new for M
  - Edge cases: spawn outside the spawn table also sends; position at ±327.67 clamps with the guard log
- **AC-2**: no traffic at fill — composition through T-2 with a recording outbox: zero `MobEnteredZone`
- **AC-3**: death broadcast
  - Given: mob M alive, two clients
  - When: M is killed in tick T
  - Then: one `EntityDied(M)` per client in T; the loot stand-in was called before it (call-order recorder)
- **AC-4**: corpse removal — after `DEATH_LINGER_TICKS`: one `MobLeftZone(M)` per client, in the `RemoveMob` tick
- **AC-5**: teardown silence — zone with live and dying mobs torn down: zero `MobLeftZone`
- **AC-6**: failed spawn silence — `TryAddMob` refused (cap reached): zero sends
- **AC-7**: regression — full EditMode suite green

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/EntityDisplay/MobLifecycleBroadcast_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001
- Unlocks: Story 003, Story 010
