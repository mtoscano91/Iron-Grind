# Story 002: Server Mob Lifecycle Broadcasts

> **Epic**: Entity Display
> **Status**: Complete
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

- [ ] **Spawn**: for every `MobEventBus.OnMobSpawned` raised after the emitter is armed (respawn, deferred recovery, any other producer that raises the event), exactly one `MobEnteredZone` is enqueued to all zone clients in that tick, carrying: the event's EntityID and `MobTypeID`; its `SpawnPosition` as a `Vector3` in metres (the story 001 codec does the ×100 encode and the CR-NET-7.2 guard); `MobRuntimeEntry.FacingAngle` from `MobRuntimeStore` (tenths of a degree, 0 at spawn); current HP `Mathf.FloorToInt(stats.GetCurrentHP(id))` and max HP `stats.GetEffectiveStat(id, StatID.MaxHP)` — the same conversion as `ZoneEntityStateSource` (snapshot). HP and facing are read after `MobRuntimeStore` has seeded the mob (see Implementation Notes, subscriber order). A mob with no `MobRuntimeStore` entry (unknown type, not seeded) is not announced: one warning per mob, nothing enqueued.
- [ ] **Armed after the fill**: the emitter starts disarmed; `ZoneServerComposition` arms it right after `PopulateMobSpawner()` returns in `StartupSubscribeTick`. The T-2 initial fill therefore enqueues no `MobEnteredZone` (the zone is already Active during the fill, so the zone state cannot be the gate).
- [ ] **Death**: when a mob dies (`MobEventBus.OnMobDied`), one `EntityDied(mobId)` is enqueued zone-wide in that tick. Enemy AI's death routine (`EnemyAISystem.RunDeathRoutine`) already calls `ResolveMobDrop` before raising the event, so the order needs no new code; player deaths are unchanged (`DeathMessageEmitter` sends for players only).
- [ ] **Corpse removal**: every `RemoveMob` of a mob the roster holds (today only `MobSpawningService.TickDying`, at corpse-linger expiry; any future caller is covered) enqueues exactly one `MobLeftZone(mobId)` zone-wide in that tick. A `RemoveMob` for an unknown or already removed id, or a foreign zone, enqueues nothing.
- [ ] **Teardown**: zone teardown and `CancelAllSpawnTimers` enqueue no `MobLeftZone` (Mob Spawning does not call `RemoveMob` while cancelling; Zone Instancing clears the slots at step 7 without it).
- [ ] **Failed spawn**: a `TryAddMob` that returns `EntityID.Invalid` (cap full, foreign zone, spent EntityID counter) raises no `MobSpawned` and enqueues nothing. (The GDD's Draining refusal is not implemented in the roster: TD-133, out of scope.)
- [ ] No regression: existing Mob Spawning, Enemy AI, Death & Respawn and zone composition tests pass; the existing EditMode suite stays green.

---

## Implementation Notes

*Decided at readiness 2026-12-10 (user "fix all").*

- **One emitter**: `MobLifecycleMessageEmitter` (`src/ServerLogic/EntityDisplay/` or next to `DeathMessageEmitter`), built in `ZoneServerComposition`, sending through `IZoneClientBroadcastSink.EnqueueToAllClients(…, isCapExempt: false)` with stack buffers (no per-send allocation), like `DeathMessageEmitter`. `Arm()` sets the gate; a send fault is logged once, never thrown.
- **Spawn hook — the bus, not the roster**: subscribe to `MobEventBus.OnMobSpawned`. `MobSpawningService.TrySpawn` raises it straight after every successful `TryAddMob` (line ~381), and a failed add raises nothing. The roster cannot be the hook: at `TryAddMob` return the mob's HP is not seeded yet.
- **Subscriber order**: `MobEventBus` calls handlers in subscription order. `MobRuntimeStore` seeds stats and the runtime entry in its `OnMobSpawned` handler (`MobSpawnSeeder.Seed`), so the emitter must subscribe **after** `MobRuntimeStore` is built (`ZoneServerComposition` ~line 2558). Add a test that fails if the order is reversed (HP 0 / no entry).
- **Removal hook — a roster decorator**: nothing announces a `RemoveMob`. Wrap the roster in a small `IZoneMobRoster` decorator (e.g. `AnnouncingZoneMobRoster`) built in `ZoneInstancingWiring` (where `new ZoneMobRoster(_pool, ticks)` is, ~line 488) and handed to `MobSpawningService`. Its `RemoveMob` checks `TryGetMob(id, …)` on the inner roster, calls the inner `RemoveMob`, and only if the mob was known (and the zone matches) tells the emitter to send `MobLeftZone`. The other members forward unchanged. The emitter only sends when armed; a teardown never calls `RemoveMob`, so AC-5 needs no flag.
- **Death hook**: subscribe to `MobEventBus.OnMobDied`; build `EntityDied` with the existing codec. `AutoAttackCombatSystem.RaiseMobDied` is Combat's own event, which Enemy AI bridges to the bus — do not subscribe to it as well (that would double-send).
- **Spawns outside the spawn table**: none exist today (the only other `RaiseMobSpawned` caller is the dev tool `NavFrameRateProbe`). Any future producer that raises `OnMobSpawned` is covered because the emitter listens to the event; the test raises the event directly.
- The recipient set is the outbox's all-zone-clients set; who is in it during zone entry is story 003.

---

## Out of Scope

- Story 003: the entry gap (joiner recipients).
- Story 004: `EntityHealthUpdate` producer.
- TD-133: the roster refusing `TryAddMob` while the zone is Draining (GDD edge case, not implemented).

---

## QA Test Cases

- **AC-1**: spawn broadcast
  - Given: a recording broadcast sink, a bus with `MobRuntimeStore` subscribed first, an armed emitter, a spawn point in `Respawning`
  - When: its timer fires and `TryAddMob` returns id M
  - Then: one `MobEnteredZone` enqueued (zone-wide, not cap-exempt) decoding to M, the type, the spawn position in metres, facing 0, HP = seeded current / max (`Mathf.FloorToInt`); nothing else new for M
  - Edge cases: `OnMobSpawned` raised directly (no spawn table) also sends; position at ±327.67 m clamps with the guard log; emitter subscribed before `MobRuntimeStore` → test shows the failure (documents the order); unknown mob type (not seeded) → one warning, nothing enqueued
- **AC-2**: armed after the fill — `PopulateOnActive` with the emitter not yet armed: zero `MobEnteredZone`; arm, then a respawn: one. Composition check: `Arm()` is called after `PopulateMobSpawner()` (composition test or a recorded call order)
- **AC-3**: death broadcast
  - Given: mob M alive, armed emitter
  - When: Enemy AI kills M in tick T
  - Then: one `EntityDied(M)` in T; the loot stand-in was called before it (call-order recorder over loot and sink)
- **AC-4**: corpse removal — after `DEATH_LINGER_TICKS`: one `MobLeftZone(M)` in the `RemoveMob` tick; a second `RemoveMob(M)` and a `RemoveMob` for a foreign zone: nothing more
- **AC-5**: teardown silence — live and Dying mobs, then `CancelAllSpawnTimers` and further ticks: zero `MobLeftZone`
- **AC-6**: failed spawn silence — `TryAddMob` refused (cap reached): zero sends
- **AC-7**: regression — full EditMode suite green

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/EntityDisplay/MobLifecycleBroadcast_tests.cs` — must exist and pass

**Status**: [x] Created — 39 tests in 4 fixtures (`MobLifecycleBroadcast_Tests` 23, `…_EmitterBranch_Tests` 14, `…_DeathOrder_Tests` 1, `…_Composition_Tests` 1); all pass (2026-12-10, after code-review fixes)

---

## Dependencies

- Depends on: Story 001
- Unlocks: Story 003, Story 010

---

## Completion Notes
**Completed**: 2026-12-10
**Criteria**: 7/7 passing (all automated; none deferred)
**Deviations**: (advisory) the roster wrapper (`AnnouncingZoneMobRoster`) is built in `ZoneServerComposition.TryBuildMobSpawner` and handed to the spawner, not in `ZoneInstancingWiring` — a future `RemoveMob` caller must also go through it; the emitter is not on the composition's construction observer list (keeps `ZoneServer_CompositionWiring_tests` CONSTRUCTION_ORDER unchanged); the Draining refusal was dropped from AC-6 at readiness (TD-133). Code review added `IMobFacingSource` (implemented by `MobRuntimeStore`).
**Test Evidence**: Integration: `tests/EditMode/EntityDisplay/MobLifecycleBroadcast_tests.cs` — 39 tests in 4 fixtures, all pass; suite (!Database) 10538/10539 at 13:42Z, the one failure TD-117 (flaky crit, unrelated).
**Code Review**: Complete — APPROVED WITH SUGGESTIONS (unity-specialist no blockers; qa-tester GAPS, no blockers); all suggestions applied ("fix all").
