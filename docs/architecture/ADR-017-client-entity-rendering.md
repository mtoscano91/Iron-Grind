# ADR-017: Client Entity Rendering

## Status
Accepted (2026-12-10, user)

## Date
2026-12-10

## Engine Compatibility

| Field | Value |
|-------|-------|
| **Engine** | Unity 6.3 LTS (6000.3), URP 17.3.0 |
| **Domain** | Rendering + Core (client presentation) |
| **Knowledge Risk** | HIGH — Unity 6.x is past the LLM training data (VERSION.md) |
| **References Consulted** | `docs/engine-reference/unity/VERSION.md`, `modules/rendering.md`, `current-best-practices.md`, `breaking-changes.md`, `deprecated-apis.md`; `Assets/Settings/Mobile_RPAsset.asset` (SRP Batcher on, GPU Resident Drawer off), `Mobile_Renderer.asset` (Forward) |
| **Post-Cutoff APIs Used** | None required. Plain `GameObject` / `Transform` / `MeshRenderer`, `Object.Instantiate`, `ScriptableObject`; no custom URP pass (so no render graph work), no `FindObjectsOfType` |
| **Verification Required** | (1) On an iOS reference device at combat camera distance (8–12 units, art bible), measure the visible entity count and the entity draw calls (Frame Debugger draw-call count, one per renderer; SetPass calls recorded separately) in a crowd test (50 players + 150 mobs in the zone); entities must stay within their 60-draw-call share (Decision 8). (2) The view layer's `LateUpdate` costs ≤ 0.5 ms and 0 B GC per frame at 200 entities (Profiler, device). (3) The pool prewarm at zone entry does not stall the first frame beyond the loading overlay. |

## ADR Dependencies

| Field | Value |
|-------|-------|
| **Depends On** | ADR-004 (NGO substrate, custom messages — Accepted), ADR-009 (zone scene loading — Accepted), ADR-012 (assembly boundary — Accepted), ADR-005 (UI Toolkit for the HUD; the joystick and the auto-run toggle — Accepted) |
| **Enables** | Client-Side Prediction epic (swaps the position source, CR-CSP-15/16); HUD nameplates / target ring; Death & Respawn and Mob Spawning client visuals; tap-to-target |
| **Blocks** | Entity Display epic (`/create-epics` after this ADR is Accepted) |
| **Ordering Note** | Depends on the mob lifecycle messages (`design/quick-specs/mob-lifecycle-messages-2026-12-10.md`) for mob add/remove after entry. Addressables is not installed; adopting it later changes only the catalog's loading, not the registry or the views. |

## Context

### Problem Statement
The client has mirrors for HP, skills, party, chat and death, but no model of the entities in the zone and nothing on screen: the ClientBootstrap scene is a dev harness. The Entity Display epic must draw the local player, other players and mobs at the last server position (`movement-system.md` CR-MOV-6; prediction is a later epic), keep the camera on the local player (CR-MOV-3), and react to joins, leaves, spawns, deaths and respawns. Without a decision, the epic's stories would each invent where entity state lives, how views are created, and how a later interpolation layer plugs in.

### Constraints
- Server-authoritative: the client never moves an entity on its own at MVP (CR-MOV-6).
- ADR-012: client presentation code is in `IronGrind.Client`; no `IronGrind.Client` MonoBehaviour may sit in a zone scene the server loads (ADR-009), so entity views are created at runtime.
- ADR-004: entities arrive as project-envelope custom messages, not NGO `NetworkObject`s.
- iOS: 60 fps, ≤ 100 draw calls, 1.5 GB memory (technical-preferences). Zone caps: 50 players (`MAX_PLAYERS_PER_ZONE`), 150 mobs (`MAX_MOBS_PER_ZONE`).
- No art exists yet; placeholders must be swappable without code changes.
- Addressables is not in `Packages/manifest.json`.

### Requirements
- One registry of zone entities, filled by: the entry snapshot (`EntityState`), `PlayerJoinedZone` / `PlayerLeftZone`, `MobEnteredZone` / `MobLeftZone`, `EntityDied` / `EntityRespawned`, `EntityPositionUpdate` (U-U position packet), `SelfPositionUpdate`, `EntityHealthUpdate`. Unknown ids ignored silently (quick spec R4); cleared on zone exit.
- Testable in EditMode without a scene.
- A position seam so Client-Side Prediction replaces "last server position" with interpolated / predicted positions without touching the views.
- Zero GC per frame in the steady state; entity creation may allocate only during pool growth.

## Decision

Split entity display into a **plain C# model** and a **MonoBehaviour view layer**, both in `IronGrind.Client` (namespace `IronGrind.Client.Entities`).

1. **`ClientEntityRegistry`** (plain C#, no `UnityEngine.Object` use): the single client-side store of zone entities. It registers its handlers on the existing `ClientMessageDispatcher` and `session.SnapshotAssembled`, implements `IClientZoneExitListener`, and raises `Added`, `Removed` and `StateChanged` after each committed change. Positions are stored in metres (wire ×100 cm ÷ 100) with the server tick they came from. It is the only writer of entity state on the client; other mirrors keep their own concerns (the target mirror keeps the target).
2. **Position packet receive**: the client session decodes the U-U position packet's `EntityPositionUpdate` sub-messages (batch framing, `BatchSubMessageCodec`) and hands each to the registry. A missing entry (overflow drops highest ids first) keeps the last position.
3. **Facing**: `EntityPositionUpdate` carries no facing. A remote entity's facing comes from the snapshot / `MobEnteredZone` value, then from the direction of its last position change when that change exceeds `FACING_MIN_MOVE_M` (data-driven, default 0.01 m). The local player's facing comes from the client's `CharacterFacing` (input).
4. **`IEntityPositionSource`**: the views read render poses only through this interface. MVP implementation `LastServerPositionSource` returns the registry's last server position (snap). The Client-Side Prediction epic adds an interpolating / predicting source and swaps it in at composition.
5. **`EntityViewPool` + `EntityView`** (MonoBehaviours, created at runtime by the client composition root, parented under one runtime root object): one pooled GameObject per entity, grown on demand. Prewarm (default 50 player + 150 mob views, data-driven) is spread over several frames while the zone-entry overlay shows, instantiating inactive objects that are activated on rent. `Added` takes a view from the pool for the entity's visual key; `Removed` returns it. Views apply poses in one `LateUpdate` pass on the pool (not one `Update` per view) with `Transform.SetPositionAndRotation`. Views are checked with Unity's `== null` (destroyed objects); if a scene unload destroys the pool root, the pool rebuilds from the registry, which outlives it.
6. **`EntityVisualCatalog`** (ScriptableObject): maps visual keys (local player, remote player, mob by `mobTypeId`, fallback) to prefabs referenced directly (the references keep the prefabs in the build; nothing is found by reflection, and any type that ever is gets `[Preserve]`). Placeholders: primitive capsules with a few shared URP Lit materials (local, remote, mob, elite mob, dead). Dead / alive swaps `Renderer.sharedMaterial` (never `Renderer.material`, which clones a material per entity; no `MaterialPropertyBlock`, which makes a URP renderer SRP Batcher incompatible). An unknown `mobTypeId` uses the fallback prefab with one warning per type.
7. **Camera and order**: `MovementCameraFollow` follows the local player's view transform (render pose from `IEntityPositionSource`), so it moves with the source when prediction arrives. Execution order is fixed with `[DefaultExecutionOrder]`: `ClientCompositionRoot` (-100, its `Update` drains messages) → `EntityViewPool` (`LateUpdate`, order -50) → `MovementCameraFollow` (`LateUpdate`, order +50), so the camera never reads a pose one frame old.
8. **Draw-call budget** (user decision 2026-12-10): each visible entity costs about one draw call; the SRP Batcher (already on) and shared materials lower the CPU and SetPass cost per draw but not the draw-call count. Entities get **60 of the 100** draw calls; the scene, terrain and UI get the other 40. Entity placeholders cast no shadows; the camera frustum culls. At combat camera distance (8–12 units, art bible) the usual visible set is well under 60. Above budget, in this order: (a) the art bible's character LODs (LOD3 `BillboardRenderer`) once art exists; (b) GPU-instanced mobs (`Graphics.RenderMeshInstanced`, one call per mob type and material; Alternative 3) for mob crowds. GPU Resident Drawer stays off: it needs Forward+ (the mobile renderer is Forward), BatchRendererGroup shader variants and no skinned meshes, so it would not cover animated characters.

### Architecture Diagram

```
 ClientZoneSession ──► ClientMessageDispatcher ──► ClientEntityRegistry (plain C#)
   │  SnapshotAssembled ───────────────────────────►   ▲ handlers: snapshot, joins/leaves,
   │  U-U position packet ─► EntityPositionUpdate ──►  │ mob enter/left, died/respawned,
   │  R-U batch ─► SelfPositionUpdate, EntityHealthUpd►│ positions, HP; zone exit clears
                                                       │
                               Added / Removed / StateChanged
                                                       ▼
 IEntityPositionSource ◄── LastServerPositionSource (MVP)   [CSP source later]
        │
        ▼
 EntityViewPool (MonoBehaviour, runtime root) ── LateUpdate: pose → Transform
        │  rents EntityView per entity, prefab from EntityVisualCatalog (ScriptableObject)
        ▼
 MovementCameraFollow ── follows local player's EntityView
```

### Key Interfaces

```csharp
namespace IronGrind.Client.Entities
{
    public enum ClientEntityKind : byte { LocalPlayer, RemotePlayer, Mob }

    public readonly struct ClientEntity
    {
        public readonly uint EntityId;
        public readonly ClientEntityKind Kind;
        public readonly ushort MobTypeId;      // 0 for players
        public readonly Vector3 Position;      // metres, last server value
        public readonly float FacingDegrees;
        public readonly uint PositionTick;     // server tick of Position
        public readonly int CurrentHP, MaxHP;
        public readonly bool IsDead;
    }

    public interface IClientEntityRegistry
    {
        int Count { get; }
        bool TryGet(uint entityId, out ClientEntity entity);
        string GetName(uint entityId);         // players only; null for mobs
        void CopyIds(List<uint> into);         // caller-owned list, no allocation
        event Action<uint> Added;
        event Action<uint> Removed;
        event Action<uint> StateChanged;       // dead / alive / HP / name / level
    }

    public interface IEntityPositionSource
    {
        bool TryGetRenderPose(uint entityId, out Vector3 position, out float facingDegrees);
    }
}
```

## Alternatives Considered

### Alternative 1: Addressables for entity prefabs
- **Description**: Same model and views; `EntityVisualCatalog` holds `AssetReference`s loaded asynchronously at zone entry.
- **Pros**: Matches the planned asset pipeline; memory control and remote content later.
- **Cons**: The package is not installed; async loading, handle release and catalog builds add work and risk before any art exists; placeholders gain nothing from it.
- **Rejection Reason**: Deferred, not rejected: the catalog is the only place that changes when Addressables is adopted (with TD-129's icons).

### Alternative 2: NGO `NetworkObject` spawning with `NetworkTransform`
- **Description**: The server spawns a `NetworkObject` per entity; NGO replicates transforms.
- **Pros**: Built-in spawn/despawn and transform sync.
- **Cons**: Contradicts ADR-004 (project envelope over custom messages, own relevance filter, own tick and position encoding); doubles bandwidth paths; `NetworkObject`s would have to exist in the server build's scenes.
- **Rejection Reason**: Conflicts with an Accepted ADR.

### Alternative 3: No GameObjects — `Graphics.RenderMeshInstanced` from the registry
- **Description**: Draw every entity of a kind in one instanced call from a matrix array.
- **Pros**: Fewest draw calls; no per-entity objects.
- **Cons**: No Animator, colliders (tap-to-target), child VFX, nameplate anchors or per-entity components; would be rebuilt once art and animation arrive.
- **Rejection Reason**: Wrong fit for animated characters; kept as an optimisation if verification (1) fails for mobs.

## Consequences

### Positive
- Entity state lives in one testable class; the stories can cover all message handling in EditMode.
- Client-Side Prediction plugs in by replacing one interface implementation.
- Art can replace placeholders by editing the catalog asset only.

### Negative
- Movement looks stepped at 20 Hz until the Client-Side Prediction epic (accepted: CR-MOV-6 MVP).
- Prewarming 200 views costs memory and entry time even in an empty zone.
- A second source of "who is in the zone" exists next to `ClientTargetMirror`'s known-player ids; the registry becomes the authority and the target mirror may later read it.

### Risks
- **A crowd in view exceeds the entities' 60 draw calls** (each entity ≈ one draw call; the SRP Batcher does not merge draws) — mitigation: combat camera distance keeps the visible set small; verification (1) measures it; above budget, art-bible LODs, then instanced mobs (Decision 8).
- **Transform cost grows** once animators and nameplates exist — 200 `SetPositionAndRotation` calls are far below 0.5 ms on iOS; `TransformAccessArray` with a job is the later option.
- **IL2CPP stripping** — managed stripping can remove types or fields reached only by reflection; the design uses none, and any later reflective lookup must add `[Preserve]` or a `link.xml` entry.
- **Position packet and R-U batch arrive in either order** — the registry keeps the newest tick per entity and ignores older ticks.
- **Entry gap** (quick spec R5): lifecycle messages after the snapshot but before Entered must not be dropped — the registry story settles the buffer or exemption. *Note 2026-12-10 (Entity Display Story 003):* the server sends `MobEnteredZone`, `MobLeftZone` and mob `EntityDied` only to clients whose snapshot was sent (`SnapshotGatedZoneBroadcastSink`), after their last fragment on the one ordered priority pipeline, so the client needs no reorder buffer, only acceptance before Entered; a snapshot replaces the client's entity view (a re-request may repeat a live-announced mob). *Note 2026-12-10 (Story 005 readiness):* no exemption is needed either: `ClientZoneSession` sets Entered in the same call that handles the last fragment (snapshot event, ack, Entered), so every lifecycle message sent after that fragment arrives Entered; the pre-Entered drop is unchanged.
- **Instantiate spikes** when the pool grows mid-play — mitigation: prewarm to the zone caps, spread over frames behind the entry overlay.

## GDD Requirements Addressed

| GDD System | Requirement | How This ADR Addresses It |
|------------|-------------|--------------------------|
| movement-system.md | CR-MOV-6: the client renders the last server position at MVP | `LastServerPositionSource` snaps views to the registry's last server position |
| movement-system.md | CR-MOV-3: camera follows the local character | `MovementCameraFollow` follows the local player's view |
| client-side-prediction.md | CR-CSP-15/16: interpolate remote entities at `server_time − INTERP_DELAY_MS`; self-prediction for the local player | `IEntityPositionSource` seam; registry keeps position + tick per entity |
| networking-wire-protocol.md | `EntityState` snapshot, `PlayerJoinedZone` / `PlayerLeftZone`, `EntityPositionUpdate`, `SelfPositionUpdate`, `EntityHealthUpdate`, `EntityDied` / `EntityRespawned`; ×100 fixed-point positions | Registry handlers for each, metres conversion |
| mob-lifecycle-messages-2026-12-10 (quick spec) | `MobEnteredZone` / `MobLeftZone`, unknown ids ignored, entry gap | Registry handlers; R4 silence; R5 noted as a story decision |
| mob-spawning.md | Spawn and corpse despawn visuals | `Added` / `Removed` events are the hooks for the fade effects (art later) |
| death-and-respawn.md | Dead entities shown greyscale; restored on respawn | `IsDead` + `StateChanged`; dead material swap |

## Performance Implications
- **CPU**: one `LateUpdate` over ≤ 200 views calling `SetPositionAndRotation`; registry handlers O(1) per message (dictionary by id). Target ≤ 0.5 ms on device.
- **GPU / draw calls**: ≤ 60 entity draw calls of the 100-call frame budget (Decision 8).
- **Memory**: ~200 pooled GameObjects with placeholder meshes and shared materials — well under 10 MB.
- **Load Time**: pool prewarm at zone entry, behind the existing entry flow.
- **Network**: none added by this ADR (messages already defined).

## Migration Plan
New code only. `ClientComposition` constructs the registry and the position source and registers the registry's handlers; `ClientCompositionRoot` creates the view pool and wires the camera. The ClientBootstrap dev scene gains the view root and the real movement intent sink (replacing `LoggingMovementIntentSink`). `ClientTargetMirror` is unchanged in this ADR.

## Validation Criteria
- EditMode: every registry handler (add, remove, dead/alive, position tick ordering, unknown id silence, malformed drop, zone-exit clear) and the position source.
- Manual (ClientBootstrap scene): two clients see each other move; mobs appear, die (dead material) and disappear after the corpse linger; camera follows the local player.
- Device verifications (1)–(3) in Engine Compatibility.

## Related Decisions
- ADR-004, ADR-005, ADR-009, ADR-012
- `design/quick-specs/mob-lifecycle-messages-2026-12-10.md`
- `design/gdd/movement-system.md`, `design/gdd/client-side-prediction.md`
