# Story 008: Entity Views — Pool, View, Catalog

> **Epic**: Entity Display
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: M

## Context

**GDD**: `design/gdd/movement-system.md` CR-MOV-6; `design/gdd/death-and-respawn.md` (dead entities greyscale, restored on respawn); `design/gdd/mob-spawning.md` Visual/Audio (spawn and corpse despawn hooks)
**Requirement**: `TR-ent-008`

**ADR Governing Implementation**: ADR-017, Decisions 5, 6, 8
**ADR Decision Summary**: One pooled GameObject per entity, created at runtime under one root (never in a zone scene, ADR-012), prewarmed over frames, rented on `Added` and returned on `Removed`; poses applied in one `LateUpdate` with `SetPositionAndRotation`; prefabs from the `EntityVisualCatalog` ScriptableObject; dead/alive swaps `Renderer.sharedMaterial`.

**Engine**: Unity 6.3 LTS | **Risk**: HIGH (post-cutoff engine; device budgets pending)
**Engine Notes**: No custom URP pass. Entity placeholders cast no shadows. Device verifications ADR-017 (1)–(3) are deferred to the iOS build.

**Control Manifest Rules (this layer)**:
- Required: `client_entity_views` API decision; budgets `client_entity_views` 0.5 ms, `client_entity_draw_calls` 60 of 100
- Forbidden: `entity_view_material_clone` (no `Renderer.material`, no `MaterialPropertyBlock`); entity views in zone scenes; NGO `NetworkObject`s for entities

---

## Acceptance Criteria

- [ ] `EntityVisualCatalog` ScriptableObject: entries for local player, remote player, mob by `mobTypeId`, fallback; alive and dead shared materials per key. A placeholder asset under `Assets/` with capsule prefabs (local, remote, mob, elite mob) and shared URP Lit materials.
- [ ] `EntityViewPool` (MonoBehaviour, `[DefaultExecutionOrder(-50)]`): creates one runtime root; prewarm counts from config (default 50 player + 150 mob), spread over frames (configurable per-frame count), instantiated inactive; `Added` rents a view of the entity's key and activates it; `Removed` deactivates and returns it; the pool grows on demand when empty.
- [ ] One `LateUpdate` pass applies `IEntityPositionSource.TryGetRenderPose` to every active view with `Transform.SetPositionAndRotation` (facing → Y rotation).
- [ ] `StateChanged` with `IsDead` swaps every renderer of the view to the dead shared material, and back on respawn — via `sharedMaterial` only.
- [ ] Unknown `mobTypeId` → fallback prefab, one warning per type.
- [ ] If the root is destroyed (scene unload), the pool detects it (`== null`), rebuilds the root and re-rents views for every entity in the registry.
- [ ] `Dispose` / `OnDestroy` unsubscribes from the registry and destroys the root.
- [ ] Steady-state `LateUpdate` allocates nothing (EditMode/PlayMode GC check over 100 frames with 50 views).

---

## Implementation Notes

- Views are plain components (`EntityView`) holding the entity id and renderer array; no per-view `Update`.
- Material swap: cache the renderers' alive materials per key from the catalog, never read `renderer.material`.
- Tests: EditMode can create GameObjects and call the pool's apply method directly (expose an internal `ApplyPoses()` called from `LateUpdate`); prewarm over frames is tested by calling the step method N times.
- From story 006 (2026-12-10): remote facing is derived from 1 cm-quantised server positions, so a slow diagonal mover can jitter up to about ±11° between updates. If story 010 shows it, smooth the yaw in the view (turn-rate limit), not in the registry. `EntityDisplayConfig` (story 006) is where the prewarm counts go. Views must read `IsDead`, never infer death from HP (story 005).
- From story 007 code review (2026-12-10): decide whether a dead mob's view is tappable as a target during the death linger. If it is, a tap re-targets the corpse (the server ignores it) and the hostile slot shows it until `MobLeftZone` clears it (tested in story 007). If not, the tap targeting path should skip entities with `IsDead`, which belongs to the tap-to-target owner, not the pool. Record the decision in this story.

---

## Out of Scope

- Story 009: composition, camera, scene.
- Art, animation, spawn/death VFX (hooks only: `Added` / `Removed` / `StateChanged`).

---

## QA Test Cases

- **AC-2**: rent/return — registry adds 3 entities → 3 active views with the right prefabs; remove 1 → inactive and back in the pool; add again → reused (same instance)
- **AC-2 (prewarm)**: prewarm 10 at 4 per step → 3 steps, all inactive; pool empty + `Added` → grows by one
- **AC-3**: poses — source returns (1, 0, 2) facing 90 → view at (1, 0, 2), Y rotation 90
- **AC-4**: dead swap — `IsDead` → renderers' `sharedMaterial` = dead material; respawn → alive; no `Renderer.material` access (code search in the test or review)
- **AC-5**: unknown type → fallback prefab, one warning for 3 entities of that type
- **AC-6**: root destroyed → next apply rebuilds root, views for all registry entities
- **AC-7**: dispose → no handler calls after (raise registry events, no exception, no view)
- **AC-8**: allocation — 100 apply passes, 50 views: GC 0 B

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/EntityDisplay/EntityViewPool_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 005, Story 006
- Unlocks: Story 009
