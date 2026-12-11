# Epic: Entity Display

> **Layer**: Presentation
> **GDD**: none of its own (user decision 2026-12-10: design first, no full GDD). Sources: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md`; `design/gdd/movement-system.md` CR-MOV-3, CR-MOV-6, TR-mov-008/009; `design/gdd/networking-wire-protocol.md` (entity messages); `design/gdd/networking-relevance-filter.md` RFR-1/2/6/7; `design/gdd/mob-spawning.md` and `design/gdd/death-and-respawn.md` (visual hooks)
> **Architecture Module**: Client presentation — entity registry, render-pose seam, entity views (ADR-017); server mob lifecycle broadcast and `EntityHealthUpdate` producer
> **Status**: Complete (2026-12-11)
> **Stories**: 10 stories created 2026-12-10 (001–010) — see Stories below
> **Manifest Version**: 2026-11-27

## Overview

The client has mirrors for HP, skills, party, chat and death, but no model of the entities in the zone and nothing drawn on screen. This epic draws the local player, other players and mobs at their last server position (CR-MOV-6; prediction is the later Client-Side Prediction epic), keeps the camera on the local player (CR-MOV-3), and reacts to joins, leaves, spawns, deaths, respawns and HP changes. On the server it adds the mob lifecycle messages from the 2026-12-10 quick spec (`MobEnteredZone`, `MobLeftZone`, `EntityDied` for mobs) and the missing `EntityHealthUpdate` producer (TD-128). On the client it builds `ClientEntityRegistry`, the U-U position packet receive path, the `IEntityPositionSource` seam, pooled placeholder entity views from a ScriptableObject catalog, camera follow, and the real `MovementIntentMessage` sender, all wired into the ClientBootstrap scene.

## Scope (user decision 2026-12-10)

**In:** server mob lifecycle messages + `EntityHealthUpdate` producer; client entity registry, position receive, position source, views, camera, movement intent sender; ClientBootstrap scene wiring; manual two-client verification.

**Out:** Client-Side Prediction (interpolation CR-CSP-15/16, self-prediction, reconciliation) — separate later epic, plugs into `IEntityPositionSource`; real art, animation, spawn/death VFX and audio (placeholders only; `Added` / `Removed` / `StateChanged` are the hooks); nameplates and the HUD target ring (HUD epic); TD-107 loot wiring; TD-119 / TD-132 ghost and disconnect fixes; Addressables (ADR-017 defers it); `KillEvent` (no schema; kill feed / combat log later); device-only checks ADR-017 Engine Compatibility (1)–(3), which wait for the iOS build like the earlier device rows.

## Governing ADRs

| ADR | Decision Summary | Engine Risk |
|-----|-----------------|-------------|
| ADR-017: Client Entity Rendering | Plain C# `ClientEntityRegistry`; `IEntityPositionSource` seam; pooled runtime `EntityView`s from `EntityVisualCatalog`; LateUpdate order -100 / -50 / +50; entities get 60 of 100 draw calls | HIGH — Unity 6.3; device draw-call and frame-time checks pending |
| ADR-004: Networking — NGO Substrate | Project envelope over custom messages, not `NetworkObject`s; U-U position packet, R-U batch, R-OD priority path | HIGH — NGO 2.13.3 |
| ADR-014: Inbound Request Dispatch and Tick Order | `MovementIntentMessage` is U-U, not held; outbound messages flushed after the simulation that produced them | LOW |
| ADR-012: Server/Client Assembly Boundary | Server code in `IronGrind.ServerLogic`, client in `IronGrind.Client`, codecs in `IronGrind.Foundation`; no client MonoBehaviour in a zone scene | HIGH (build verification items) |
| ADR-009: Scene / Zone-Load Management | Zone scenes shared with the server, so entity views are created at runtime | MEDIUM |
| ADR-005: HUD UI Framework — UI Toolkit | Joystick and auto-run toggle are UI Toolkit elements | MEDIUM |

## GDD Requirements

*Registered in `docs/architecture/tr-registry.yaml` (TR-ent-001 to TR-ent-011) at story 002 readiness, 2026-12-10.*

| TR-ID | Requirement | ADR Coverage |
|-------|-------------|--------------|
| TR-ent-001 | `MobEnteredZone` (0xE1B0, 22-byte body) and `MobLeftZone` (0xE1B1, 4-byte body) codecs and routing entries (R-OD, zone-wide, not cap-exempt); malformed rules; block 0xE1B0–0xE1BF reserved (quick spec R1, R3, R7) | ADR-004 ✅, ADR-014 ✅ |
| TR-ent-002 | Server sends `MobEnteredZone` in the tick `TryAddMob` succeeds after the T-2 fill (none at the fill), `MobLeftZone` on every `RemoveMob` (none at teardown), `EntityDied` for mob deaths after loot resolution; a joiner receives them from the tick its snapshot is built (quick spec R2, R3, R5) | ADR-014 ✅, ADR-009 ✅ |
| TR-ent-003 | `EntityHealthUpdate` producer: each tick, RFR-2's set (self-slot + non-party target slot) into each Entered client's R-U batch, HP from authoritative stats; self-slot kept (quick spec R6, user decision 2026-12-10) | ADR-014 ✅ |
| TR-ent-004 | Client receives the U-U position packet and decodes its `EntityPositionUpdate` sub-messages; handles `SelfPositionUpdate` from the R-U batch. **Server half added at `/create-stories` 2026-12-10:** no server code produces `SelfPositionUpdate` (batch category and writer only), so story 004 adds the producer | ADR-004 ✅, ADR-017 ✅ |
| TR-ent-005 | `ClientEntityRegistry`: snapshot, `PlayerJoinedZone` / `PlayerLeftZone`, `MobEnteredZone` / `MobLeftZone`, `EntityDied` / `EntityRespawned`, positions, `EntityHealthUpdate`; metres; newest tick wins; unknown ids ignored silently (R4); entry-gap buffer or exemption (R5, decided at readiness); zone exit clears; events after commit | ADR-017 ✅ |
| TR-ent-006 | Target mirror clears the hostile target on `EntityDied` or `MobLeftZone` for that mob (TD-128 client half) | ADR-012 ✅ |
| TR-ent-007 | `IEntityPositionSource` + `LastServerPositionSource`; facing from the snapshot / `MobEnteredZone`, then from the last move direction above `FACING_MIN_MOVE_M` (data-driven, default 0.01 m); local facing from `CharacterFacing` | ADR-017 ✅ |
| TR-ent-008 | `EntityViewPool`, `EntityView`, `EntityVisualCatalog`: runtime root, prewarm 50 + 150 over frames (inactive, activate on rent), one LateUpdate with `SetPositionAndRotation`, placeholder capsules with shared materials, dead/alive by `sharedMaterial` swap, fallback prefab with one warning per unknown `mobTypeId`, rebuild after a root is destroyed | ADR-017 ✅ |
| TR-ent-009 | `MovementCameraFollow` follows the local player's view; `[DefaultExecutionOrder]` root -100 → pool -50 → camera +50 | ADR-017 ✅ |
| TR-ent-010 | Real `MovementIntentMessage` sender (U-U, 10-byte body) replacing `LoggingMovementIntentSink`; joystick and camera input wired in the ClientBootstrap scene | ADR-004 ✅, ADR-014 ✅ |
| TR-ent-011 | Manual run in ClientBootstrap with two clients: each sees the other move, mobs spawn / die (dead material) / despawn after the corpse linger, camera follows; try TD-127's open rows (real Warrior Stab on a mob, AC-CUI-21 unlock from a kill's level-up) | ADR-017 ✅ |

## Definition of Done

This epic is complete when:
- All stories are implemented, reviewed, and closed via `/story-done`
- All acceptance criteria of `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` are verified, and every TR-ent requirement above has a closing story
- All Logic and Integration stories have passing test files in `tests/`
- All Visual/Feel and UI stories have evidence docs with sign-off in `production/qa/evidence/`
- TD-128 is resolved in `docs/tech-debt-register.md`; TD-127 is narrowed or closed by what the manual run reaches
- ADR-017 device verifications (1)–(3) are explicitly deferred to the iOS build, not silently dropped

## Stories

Created 2026-12-10 (lean: QL-STORY-READY skipped; QA test cases written from the quick spec and ADR-017). ADR-017 is not yet in the control manifest (v2026-11-27); its rules are embedded in each story.

| # | Story | Type | Estimate | Status | ADR | TR |
|---|-------|------|----------|--------|-----|----|
| 001 | [Mob lifecycle message codecs](story-001-mob-lifecycle-codecs.md) | Logic | S | Complete (2026-12-10) | ADR-004, ADR-014, ADR-012 | TR-ent-001 |
| 002 | [Server mob lifecycle broadcasts](story-002-server-mob-lifecycle-broadcasts.md) | Integration | M | Complete (2026-12-10) | ADR-014, ADR-009 | TR-ent-002 |
| 003 | [Entry gap — joiner receives lifecycle messages](story-003-entry-gap-recipients.md) | Integration | S–M | Complete | ADR-009, ADR-014, ADR-004 | TR-ent-002 (R5) |
| 004 | [EntityHealthUpdate and SelfPositionUpdate producers](story-004-health-and-self-position-producers.md) | Integration | M | Complete | ADR-014, ADR-004 | TR-ent-003, TR-ent-004 (server) |
| 005 | [ClientEntityRegistry — lifecycle and HP](story-005-client-entity-registry.md) | Logic | M | Complete | ADR-017 | TR-ent-005 |
| 006 | [Positions, facing and the position source](story-006-positions-facing-position-source.md) | Logic | M | Complete | ADR-017 | TR-ent-004 (client), TR-ent-007 |
| 007 | [Target clears on mob death or removal](story-007-target-clear-on-mob-death.md) | Logic | XS | Complete | ADR-012, ADR-017 | TR-ent-006 |
| 008 | [Entity views — pool, view, catalog](story-008-entity-view-pool.md) | Integration | M | Complete | ADR-017 | TR-ent-008 |
| 009 | [Composition, camera and movement sender](story-009-composition-camera-movement-sender.md) | Integration | L | Complete (2026-12-11) | ADR-017, ADR-004, ADR-014, ADR-005 | TR-ent-009, TR-ent-010 |
| 010 | [Two-client end-to-end run](story-010-two-client-end-to-end-run.md) | Integration (playtest) | S–M | Complete (2026-12-11) | ADR-017 | TR-ent-011 |

Order: 001 → 002 → 003; 004 independent; client 005 → 006 → 007 → 008 → 009 → 010.

## Next Step

Epic complete (2026-12-11, all 10 stories). Follow-ups: TD-103 (logout message, next per user), TD-136, TD-127 open rows, TD-133, TD-134.
