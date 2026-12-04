# Zone Instancing

> **Status**: Approved 2026-11-06 (lean verify of the 2026-11-06 fixes: NEEDS REVISION, 2 blocking — fixed and accepted by user, no further pass; before that, lean re-review of the ADR-016 revision: NEEDS REVISION, 3 blocking — fixed; see Last Updated). Before: Revised 2026-11-04 for ADR-016 (routing in the gateway; CR-ZI-6, CR-ZI-8 step 1, EC-ZI-1, OQ-ZI-9). Before: Approved 2026-10-23 (`ZoneEntryAck` revision: lean re-review NEEDS REVISION, 1 blocking — fixed; lean verify NEEDS REVISION, 1 blocking — case (b) token entry — fixed and accepted by user, no third pass). Before: Approved 2026-10-22 (lean re-review #2 fixes accepted by user, no third pass; history: revised 2026-10-22: lifecycle reconciliation with `networking-session.md` ST-NET-2; lean re-review 2026-10-22 NEEDS REVISION — ghost teardown save, empty drain, Draining entry check, ACs 25–27 — fixed the same day; lean re-review #2 2026-10-22 NEEDS REVISION — teardown ghost no longer told `GhostDeath`, step 4/5 ordering, fragment count — fixed the same day; AC-ZI-17 arithmetic corrected 2026-10-22 at Story 003 readiness, no rule change; 2026-10-23 at Story 005 completion: AC-ZI-9 allocation measure replaced, CR-ZI-11 authored-point validity and zone-process scope clarified (user-approved, implementation-driven); previously Approved, lean re-review 2026-05-30)
> **Author**: Manuel Toscano + agents
> **Last Updated**: 2026-12-04 (CR-ZI-8 step 6 note: `LocalPlayerIdentity` sent before the snapshot on entry and token reconnect — Client State Mirror Story 014; no rule, state or AC changed). Previous: 2026-11-06, lean verify (accepted `Admit` cancels the T-7 idle timer and admitted entries count as sessions for T-7 — T-7, States table, knob, AC-ZI-21; user decision: on leaving Active the zone keeps a dropped admitted entry's token until `CONNECTING_TIMEOUT_SECONDS`, so a late handshake is validated and answered `ZoneDoesNotExist` without `LoadCharacter` — CR-ZI-3, step 3, T-4, EC-ZI-1, new AC-ZI-35; drafted: warm-spare count excludes an emptied instance, rule 3 tie-break — CR-ZI-6, AC-ZI-33(e)(f); Overview ZoneID wording; CR-ZI-12 step 8 is gateway-side; F-ZI-1 avg-name note). Earlier 2026-11-06 (lean re-review fixes, user decisions: ZoneID from PostgreSQL `zone_id_seq`, allocated by the gateway, never reused across runs — CR-ZI-1, T-1, AC-ZI-16; warm spare + `ServerStarting` instead of holding logins while a zone loads — CR-ZI-6 rule 4 / coalescing rewritten, T-1/T-2/T-3, EC-ZI-8/9, knobs, AC-ZI-1/3/19, new AC-ZI-33/34; T-7 idle timer only after the zone has held a player — AC-ZI-21/25. Drafted: admitted entries reserve capacity in the `Admit` check and `PlayerCount` — CR-ZI-3, CR-ZI-6, CR-ZI-7 backstop, step 1, new AC-ZI-32; step 3 → CR-TOK-9 with close-on-mismatch; EC-ZI-1 reworded; F-ZI-1 range [16, 19] + AC-ZI-8 24-byte ceiling; AC-ZI-22/26 stale re-route/flag wording.) Previously 2026-11-04 (ADR-016: fill-first routing runs in the gateway from `RegisterZone` / `PlayerCount` / `ZoneDraining`; rule 1 party co-location deferred at MVP (OQ-ZI-9); `RoutingRedirectMessage` retired). Previously 2026-10-28 (Status Effects Story 008 readiness: CR-ZI-4 before-release hook `IZoneSlotReleaseListener`, Status Effects rows in Interactions and Dependencies). Previously 2026-10-23 (Story 011 readiness, user decisions: `ZoneEntryAck` added — CR-ZI-8 step 11, CR-ZI-17 rewritten (stall timer / duplicate handshake / transport drop; leave path; no save), stall-timeout knob reworded, AC-ZI-14 revised, AC-ZI-28–30 and EC-ZI-13–15 added. Lean re-review 2026-10-23: NEEDS REVISION (1 blocking) — fixed the same day, user decisions: case (a) closes the connection; reclamation expires the session with no write and deletes the token (fresh connect); case (b) reclaims at token validation, before `LoadCharacter`, and only on the same instance; teardown does not save an entering slot; client handles a `ZoneFullResponse(Other)` after its gate opened; reclamation is the fourth exit cause (CR-ZI-14, AC-ZI-13); AC-ZI-14/28/30 revised, AC-ZI-31 added.)
> **Implements Pillar**: Social Gravity (primary — instanced shared zones are the social world), Earned Power (zone tiers gate content progression)

## Overview

Zone Instancing is the server-side runtime that manages the lifecycle of instanced zone sessions for Project Iron Grind. It owns zone creation and initialization, player routing and entry (assigning characters to the correct zone instance on login or reconnect), the authoritative entity roster for each active zone (players and mobs), and zone teardown. It exposes the `GetTownRespawnPoint(ZoneID) : Vector3` API consumed by Death & Respawn, notifies the Party System when members transition between zones, and sends the `ZoneStateSnapshot` bulk packet to clients on zone entry. Zone Instancing is the organizational boundary for all real-time gameplay: the server-authoritative combat tick, loot distribution, relevance filtering, ghost sessions, and position encoding all operate within the zone as their unit of scope.

At MVP, Iron Grind ships with one authored zone. Zone Instancing is designed to support N zones from the start — the zone count is a content decision, not a system constraint. Zone instances are identified by `ZoneID` (a `uint`, `0` = Invalid, never reused — across server runs too, CR-ZI-1). All zone-aware systems — Networking Core, Auto-Attack Combat, Death & Respawn, Party System, Loot Table, Movement, Character Persistence — hold references to a `ZoneID` and depend on the contracts defined here.

## Player Fantasy

None — directly. Zone Instancing is infrastructure; the player never sees it. What they feel is *arrival into a world that didn't wait for them.* You log in and the field is already alive: a dozen players grinding the same spawns, a party pulling a pack three screens over, someone's +8 weapon glinting across the zone. Nobody pauses to greet you. The grind was happening before you arrived and will continue after you log off. That indifference is the fantasy — Iron Grind is a place, not a level loaded for your benefit. When Zone Instancing fails, the spell breaks instantly: empty fields, a world that feels switched on just for you, the lie that you matter more than you've earned.

The mechanical delivery of this fantasy depends on **fill-first routing** (CR-ZI-6): zones fill toward social density before new instances are created. A world with 40 players spread across 10 instances of 4 each is a world of empty fields. Zone Instancing's routing policy is the single most important design lever for whether the stated fantasy is real.

## Detailed Design

### Runtime Model

Zone Instancing runs as a **Unity headless server build** (Unity 6.3 LTS, IL2CPP). All zone management logic — slot allocation, routing, snapshot assembly, lifecycle transitions — executes on the Unity main thread. Atomicity guarantees throughout this document (e.g., CR-ZI-3's capacity-check-and-allocate, EC-ZI-9's loading-in-progress coalescing) are satisfied by single-threaded main-loop execution. Async I/O operations (e.g., character load in CR-ZI-8 step 3) use Unity coroutines; all zone-state mutations are deferred to the main thread via coroutine continuations. The zone server does not use `Thread` objects or `Task.ConfigureAwait(false)` patterns that could introduce concurrent access to zone state.

**Implications:** No `Interlocked` primitives or `ConcurrentQueue` are required for slot management. `[SerializeField]` rules apply — fields only, no properties. `UnityEngine.Vector3` is the coordinate type. Unity Test Framework (NUnit + headless mode) is used for all ACs.

---

### Core Rules

**CR-ZI-1 — Zone Identifiers**

Zone Instancing distinguishes two zone identifier types:

- **`ZoneTemplateID`** (`enum ZoneTemplateID : byte`): identifies an authored zone *definition* — terrain, mob spawn tables, respawn point, and walkable bounds. Stable across server runs. MVP defines one value: `StartingZone = 0`. All content systems reference templates; the template ID is never transmitted as a live session identifier.
- **`ZoneID`** (`uint`, `0` = Invalid): identifies a live zone *instance*. **Never reused, across all runs.** The gateway allocates it when it starts a zone process — `nextval('zone_id_seq')` in PostgreSQL (`BIGINT`, `START 1 MINVALUE 1 MAXVALUE 4294967295 NO CYCLE`, so `0` is never issued) — and passes it as the process's `-zoneId` launch argument (ADR-009 S0, ADR-016). The zone process does not allocate its own ID. *(User decision 2026-11-06, lean re-review: an in-memory counter would restart at 1 after a gateway restart and hand a running zone's ID to a new instance — whose `RegisterZone` would replace the running zone's link, ADR-016.)* **Cross-run note:** Character Persistence saves `LastZoneID`. Because IDs are never reused, a `LastZoneID` from a closed or prior-run instance never matches a new instance, and CR-ZI-6 rule 2 falls through to same-template routing.

---

**CR-ZI-2 — Zone Lifecycle**

Zone instances transition through four states: Loading → Active → Draining → Closed (terminal). See States and Transitions table for full trigger and side-effect specification.

**This is the only zone state machine.** `networking-session.md` ST-NET-2 (Zone Occupancy Rules) defines no zone states of its own: it lists the player session events (join, disconnect, ghost TTL expiry, reconnect) and which CR-ZI-2 transition or timer each one drives. A zone whose only remaining sessions are ghosts (`Disconnected_SessionActive`) stays **Active** — the tick loop runs in Active either way. **Draining** means only an operator drain or a process quit request (T-4); it never returns to Active. One zone process hosts one zone instance (ADR-007, ADR-009), so Closed is terminal and the process exits after teardown. *(Reconciled 2026-10-22, user decisions: CR-ZI-2 owns the lifecycle; empty zones close after `ZONE_IDLE_CLOSE_SECONDS`; one grace constant `ZONE_DRAIN_GRACE_SECONDS`; a quit request starts T-4.)*

---

**CR-ZI-3 — Player Capacity**

Each zone instance holds at most `MAX_PLAYERS_PER_ZONE` = 50 concurrent player sessions. The count includes `Connected`, `Disconnected_SessionActive`, `Dead`, and `Respawning` sessions — any session holding a player slot counts toward capacity. **Admitted entries** (accepted `Admit`, client not yet arrived — CR-ZI-8 step 1) also count, as reservations: the `Admit` capacity check is `occupied + admitted < MAX_PLAYERS_PER_ZONE`, and `PlayerCount` reports `occupied + admitted`. A reservation ends when its handshake allocates the slot (step 4 — the count does not change) or when the entry is dropped (`CONNECTING_TIMEOUT_SECONDS`, or the zone leaving Active — T-4 keeps the dropped entry's token, without a reservation, until its `CONNECTING_TIMEOUT_SECONDS` runs out, so a late handshake can be answered, CR-ZI-8 step 3). The step 4 check remains as a backstop. The capacity check is **atomic with slot allocation** by virtue of single-threaded main-loop execution (see Runtime Model): only one coroutine continuation executes at a time, so no two join handlers can interleave between a count-check and a slot-write. The byte-index slot pool supports up to 255 slots maximum — the `MAX_PLAYERS_PER_ZONE` safe range [10, 100] is well within this; the byte index type is the practical capacity ceiling.

---

**CR-ZI-4 — Entity Slot Pools**

Each zone instance maintains two fixed-size slot arrays:

| Pool | Size | Index type | Slot range |
|------|------|-----------|------------|
| Player slots | `MAX_PLAYERS_PER_ZONE` = 50 | `byte` | [0, 49] |
| Mob slots | `MAX_MOBS_PER_ZONE` = 150 | `ushort` | [0, 149] |

Slot indices are **stable** for the lifetime of an entity's presence in the zone — a slot is not reassigned while the entity is alive. This is required because the OWL compensation array (`LastBeatServerTick[]` in `networking-owl-compensation.md` CR-OWL-4) is indexed directly by entity slot index. The array has size `MAX_PLAYERS_PER_ZONE + MAX_MOBS_PER_ZONE` = 200 entries; player slots occupy [0, 49], mob slots occupy [50, 199].

Slot allocation uses a free-list per pool. Slots are returned to the free-list on entity removal.

**Before-release hook** *(added 2026-10-28, Status Effects Story 008 readiness — resolves OQ-SE-2)*: the slot pool calls one registered `IZoneSlotReleaseListener.BeforeRelease(EntityID)` at the start of every successful player or mob release — after the EntityID is confirmed as held, before any slot field changes — so the entity still resolves to its slot during the call. It runs on every release path (voluntary logout, session expiry, teardown steps 6 and 7, entry-stall reclamation, admission rollback, mob removal). The listener is registered once (`SetReleaseListener`, set-once; a second call throws); with no listener the release behaves as before. The listener must not throw and must not call back into the pool; the pool also catches and logs a listener exception and completes the release anyway. Status Effects is the listener (CR-SE-11).

---

**CR-ZI-5 — EntityID Allocation**

Zone Instancing mints `EntityID` (`uint`, `0` = Invalid) for all entities entering a zone — both players and mobs. EntityIDs are allocated from a per-zone-instance monotonic counter starting at 1. They are unique within a zone instance but **not** globally unique across zones. A player's EntityID changes when they enter a different zone instance. EntityID `0` must never be issued; the allocator asserts `nextId != 0` before assignment.

---

**CR-ZI-6 — Zone Assignment on Login**

The **gateway** assigns a `ZoneID` during login, before the client sends `SessionHandshake` (ADR-016). It sends `Admit` to that zone and, once accepted, returns the ZoneID and the zone's UDP port in `LoginResponse` (`auth-wire-messages.md`).

**Where routing runs (ADR-016):** the routing table lives in the gateway, built from the zone link: `RegisterZone { zoneId, templateId, udpPort, capacity, liveAccounts[] }` at zone startup S10 and on every link reconnect, `PlayerCount` on change, and `ZoneDraining` when a zone leaves Active (no further routing to it). A zone with no live link is unroutable. Zone servers do not route. The rules below are implemented and unit-tested in the gateway (`gateway/IronGrind.Gateway.Tests/`); AC-ZI-1, 2, 3, 19 and 20 are gateway tests.

**`AdmitResult` rejection:** a zone rejects `Admit` when it is full (`occupied + admitted ≥ MAX_PLAYERS_PER_ZONE`, CR-ZI-3) or not Active. The gateway then re-routes once; if that also fails, the login returns `ServerError` (`authentication.md` CR-AUTH-11).

**Warm spare (user decision 2026-11-06):** the gateway never makes a login wait for a zone process to start (`ZONE_LOAD_TIMEOUT_SECONDS` can exceed the client's `LOGIN_HTTP_TIMEOUT_SECONDS`). Instead it keeps, per template, at least one instance — Active or Loading — with `PlayerCount < ZONE_OPEN_THRESHOLD`:
- At gateway start, once zone links have had `GATEWAY_LINK_RETRY_SECONDS × 2` to re-register, it starts one instance for each template that has none below the threshold.
- Whenever a `PlayerCount`, `ZoneDraining` or lost link leaves a template with no instance below the threshold, it starts one at once (T-1). An instance whose `PlayerCount` has fallen to 0 after being > 0 does **not** count as the spare — its idle timer is running (T-7) — so the replacement loads while it idles and no `ServerStarting` window opens when it closes. *(Drafted 2026-11-06, lean verify.)*
- A start that fails (T-3) is retried, at most once per `ZONE_LOAD_TIMEOUT_SECONDS`, with a `ZoneDefinitionLoadFailed` critical alert each time.

The spare takes no players while another instance is below the threshold (rule 3 picks the highest count), so fill-first density is unchanged; it is the rule 4 instance, started before it is needed.

**Fill-First Routing Invariant (Social Gravity):** A new zone instance is only created when ALL existing Active instances of the same template have ≥ `ZONE_OPEN_THRESHOLD` players. Routing fills existing instances to density before sharding. This is the primary mechanical delivery of the "world that didn't wait for you" Player Fantasy.

**Party Co-Location Priority:** If the logging-in character is a party member and any party member's slot is in a specific Active zone instance, that instance is the preferred assignment — regardless of its current player count — unless it is at `MAX_PLAYERS_PER_ZONE` hard cap.

**Zone selection rules (evaluated in order):**

1. **Party co-location check:** If the character is in a party with members currently in an Active instance of the appropriate template: route to that instance. If at hard cap: fall through to rule 2. **Deferred at MVP (OQ-ZI-9):** the gateway has no party membership data, so it skips this rule and starts at rule 2.
2. **Returning character (`LastZoneID != 0`):** The gateway reads `character_records.last_zone_id` (ADR-016 Decision 5 grants it `SELECT` on that column). Find the Active instance matching that exact `ZoneID`. If found and below hard cap: route to it. If not found (zone retired, or prior server run) or at hard cap: fall through to rule 3.
3. **Fill-first fallback:** Find all Active instances of the same template with player count **< `ZONE_OPEN_THRESHOLD`** (below density threshold, below hard cap). Route to the one with the **highest** current player count; on a tie, prefer an instance that has held players (routing to it cancels its idle timer, T-7), then the lowest `ZoneID`. If none found: yield no result (fall to rule 4).
4. **Overflow while the spare loads:** if rule 3 finds nothing (every Active instance is at or above the threshold — the warm spare is still Loading or failed), route to the Active instance with the **lowest** `PlayerCount` below hard cap. If every Active instance is at hard cap, or none exists, reply `LoginResponse(ServerStarting)` at once (`auth-wire-messages.md`) — no `Admit`, no session change; the client retries automatically. The request is never held open while a zone loads.
5. **New character (`LastZoneID = 0`):** Apply rules 1, 3, and 4 targeting `ZoneTemplateID.StartingZone`.

**Coalescing rule:** The gateway's routing table keeps a per-template `loadingInProgress` flag (set when it starts a zone process, cleared on that zone's `RegisterZone` or on its start failing) so the warm-spare rule never starts a second instance of a template while one is Loading. Logins never wait on the flag: they use rules 3–4.

**Template lookup on restore:** Character Persistence saves `LastZoneID`. On restore, the gateway maps the instance to its template via its routing table. If the ZoneID is unrecognised (zone closed or prior run — IDs are never reused, CR-ZI-1), rule 2 falls through transparently. The routing table is in the gateway's memory. After a gateway restart it is rebuilt from the zones' `RegisterZone` messages (with `liveAccounts`) as their links reconnect.

---

**CR-ZI-7 — Zone Capacity Rejection**

A full zone normally rejects the gateway's `Admit` (CR-ZI-3, CR-ZI-6), so the client is never sent there. `ZoneFullResponse(ZoneFull)` is the backstop for a handshake that still finds no free slot. If the target zone instance is at `MAX_PLAYERS_PER_ZONE` when a player's handshake reaches step 4:
1. Server emits `ZoneFullResponse` (R-OD, server → client) carrying `ZoneID zoneId` and `JoinRejectedReason reason`.
2. No entity slot is allocated. No `SessionHandshake` response is sent. No character data is loaded.
3. The client is responsible for displaying a retry prompt. The server does not queue the player.

`JoinRejectedReason : byte` enum: `ZoneFull = 0`, `ZoneDoesNotExist = 1`, `LoadCharacterFailed = 2`, `Other = 255` (authoritative in `networking-wire-protocol.md`).

`ZoneFullResponse` also carries a `retryAfterSeconds : byte` field — the server's advisory backoff recommendation before the client retries (proposed value: 30s). This is advisory; the client must not treat it as an automatic redirect. The client is responsible for displaying an appropriate prompt; the server does not queue the player.

*(`ZoneFullResponse` schema defined in `networking-wire-protocol.md` — OQ-ZI-1 resolved 2026-05-29. Fields: `ZoneID zoneId`, `JoinRejectedReason reason`, `byte retryAfterSeconds`.)*

---

**CR-ZI-8 — Player Entry Sequence**

The following steps execute in order. Steps 1–9 are connection-driven (outside the tick loop); step 10 adds the entity to the tick loop; step 11 is client-driven and ends the entering phase.

| Step | Action | Owner |
|------|--------|-------|
| 1 | Authentication completes in the gateway. The gateway sends `Admit (AccountID, CharacterID, token)` to this zone, which stores the token (`networking-session-token.md` CR-TOK-8) and starts the `CONNECTING_TIMEOUT_SECONDS` arrival clock; the admitted entry counts toward capacity from here (CR-ZI-3); on `AdmitResult.accepted` the gateway sends `LoginResponse` to the client with the token, `CharacterID`, `ZoneID` and port. An admitted entry the client does not use in time is dropped and `SessionReleased` is sent. | Authentication (gateway) |
| 2 | Client sends `SessionHandshake` targeting the assigned `ZoneID`. | Client |
| 3 | Server validates session token (`networking-session-token.md` CR-TOK-9: `CharacterID` → `AccountID` through the admitted entry, or the ghost session on a token-path reconnect; `FixedTimeEquals`). On mismatch or no record: the connection is closed with no message — no `ZoneFullResponse`, no state change. On a match while the zone is not Active (an entry kept by T-4): send `ZoneFullResponse(ZoneDoesNotExist)`, close, and skip `LoadCharacter`. `LoadCharacter` called (Character Persistence). If `LoadCharacterCode != Success`: send `ZoneFullResponse(LoadCharacterFailed)` and abort. | Character Persistence |
| 4 | Atomic state + capacity check + slot allocation. If the zone is no longer Active (T-4 or a close happened while `LoadCharacter` ran): send `ZoneFullResponse(ZoneDoesNotExist)` and abort — the loaded data is discarded (EC-ZI-4). If zone at cap: send `ZoneFullResponse(ZoneFull)` and abort. | Zone Instancing |
| 5 | EntityID minted. Player slot written: `EntityID`, `CharacterID`, `ZoneSessionState = Connected`. | Zone Instancing |
| 6 | *(2026-12-04, Client State Mirror Story 014: immediately before the snapshot, `LocalPlayerIdentity { entityId }` (0xE1A2, R-OD, cap-exempt) tells the joining client the EntityID minted in step 5; the same on a token-path reconnect. The client does not enter without it.)* `ZoneStateSnapshot` assembled and emitted to joining client (bulk transfer, R-OD, `0xF000–0xFFFF`). Snapshot includes all current player **and** mob EntityState entries. Each entry carries `EntityType : byte` (`Player=0`, `Mob=1`). Player entries carry all EntityState fields. Mob entries carry `MobTypeID : ushort` in place of `characterName`, and omit character-specific fields (level, equipmentAppearanceFlags). Dead player entries carry `isInDeadState = true` and `respawnTicksRemaining = max(0, RespawnTick − currentTick)` — resolves Death & Respawn OQ-DR-6. *(EntityState restructured as tagged discriminated union — OQ-ZI-2 resolved 2026-05-29. Player body: 53–77B; mob body: 35B.)* `isInCombat` = auto-attack state CombatActive or OutOfRange, false for Idle and Prohibited (2026-11-11, quick spec `zone-entity-state-source-2026-11-11.md`). | Zone Instancing |
| 7 | `SessionReady` emitted **only after** the snapshot has been fully queued for transmission (per `networking-session.md` B-NP-8). `SkillCooldownSnapshot` emitted immediately after. | Networking Core |
| 8 | Party System notified if player is a party member: `NotifyZoneEntry(PartyID, EntityID, ZoneID)`. **Deferred to this step** (after `SessionReady` is queued) to prevent party state divergence — existing party members must not be told the player is "in zone" before the player has received zone state. | Zone Instancing |
| 9 | `PlayerJoinedZone` broadcast to all existing zone clients (R-OD). | Networking Core |
| 10 | Entity enters the server tick loop on the next tick boundary. | Networking Core |
| 11 | Client sends `ZoneEntryAck { ZoneID zoneId; uint snapshotVersion; }` (C→S, R-OD) once, when its dual gate opens. On receipt the slot leaves the **entering** phase (it is *acked*). From step 4 until the ack the slot is **entering** — its `ZoneSessionState` is `Connected`, but CR-ZI-17's stall timer runs. Steps 6–10 do not wait for the ack. An ack from a connection with no entering slot, an already-acked slot, or naming another zone is ignored and logged once per connection (`UnexpectedZoneEntryAck`). *(Added 2026-10-23.)* | Client / Zone Instancing |

**Dual-gate invariant (client):** The client must receive both `SessionReady` and a complete `ZoneStateSnapshot` reassembly before rendering or sending RPCs. Tick-rate messages (`EntityPositionUpdate`, `CycleTimerBroadcast`) received before the gate opens are **discarded** by the client — the next tick delivers fresh authoritative values.

---

**CR-ZI-9 — ZoneSnapshotRequest (Reassembly Retry)**

If the client's fragment reassembly times out (`FRAGMENT_REASSEMBLY_TIMEOUT_SECONDS`), it sends `ZoneSnapshotRequest { ZoneID zoneId; uint snapshotVersion; }` (C→S, R-OD). On receipt, Zone Instancing assembles a **fresh snapshot of the current zone state** at the time of assembly — not a cached version of the original. Entity states in the retransmit reflect the current tick; the client must expect entity states to differ from the original. The new `snapshotVersion` equals the current server tick (≥ the client's requested version). The client discards any lingering old-version fragments on receipt of `fragmentIndex=0` with the newer version (reassembly protocol step 5, `networking-wire-protocol.md`).

**Deduplication:** The server coalesces concurrent `ZoneSnapshotRequest` messages from the same `(ConnectionID, ZoneID)` pair — multiple requests arriving before the first retransmit completes are merged into a single assembly cycle.

**Rate-limiting:** The server processes at most 1 `ZoneSnapshotRequest` per `FRAGMENT_REASSEMBLY_TIMEOUT_SECONDS` per connection. Excess requests are silently dropped and logged as `SnapshotRequestRateLimited`. This prevents a client sending `snapshotVersion=0` repeatedly from triggering perpetual snapshot assembly.

*(`ZoneSnapshotRequest` schema defined in `networking-wire-protocol.md` — OQ-ZI-3 resolved 2026-05-29. Fields: `ZoneID zoneId`, `uint snapshotVersion`. Standalone: 22 bytes, R-OD, C→S.)*

---

**CR-ZI-10 — Zone Bounds Constraint**

Each zone template defines a walkable area as an axis-aligned rectangle in world-space. The **absolute maximum half-extent on any axis must not exceed 250 meters** — a conservative margin below the position encoding hard cap of ±327.67m per axis (CR-NET-7.2, `networking-wire-protocol.md`). Zone Instancing validates bounds at Loading-phase initialization and refuses to transition to Active if any walkable bound exceeds ±250m, logging a `ZoneBoundsExceedEncoding` critical alert. Specific bounds for each zone template are authored in the `ZoneDefinition` asset (Level Design responsibility). The movement system's `NAVMESH_STALL_RECOVERY_TICKS` teleport must not place entities outside zone bounds.

---

**CR-ZI-11 — GetTownRespawnPoint API**

Zone Instancing exposes: `GetTownRespawnPoint(ZoneID) : Vector3`

- Returns the static town-entry respawn `Vector3` authored for the zone template matching this `ZoneID`.
- Cached as a `Dictionary<ZoneTemplateID, Vector3>` keyed on **template** (not per-instance), built at server startup from all loaded `ZoneDefinition` assets. The lookup maps `ZoneID → ZoneTemplateID` via the routing table, then fetches from the template cache. The lookup is O(1) and synchronous. Since the cache is keyed on `ZoneTemplateID`, it remains valid after any zone instance closes — there is no window where a retiring `ZoneID` invalidates the respawn point lookup.
- **Fallback chain on missing authored point:**
  1. Authored `ZoneDefinition.townRespawnPoint` — return it.
  2. Zone bounds centroid (computed from walkable bounds min/max) — return it; log `TownRespawnPointNotAuthored` warning.
  3. `Vector3.zero` — log `TownRespawnPointMissing` critical alert (content authoring error).
  No exception is thrown in any case. The caller (`death-and-respawn.md` CR-DR-8) handles the retry/fallback path.
- **Authored point validity (2026-10-23, Story 005):** an authored point is used only when every coordinate is finite and its absolute value is at most 250 m (the CR-ZI-10 / position-encoding limit). An invalid authored point is treated as not authored: step 2 applies (the warning names the failing axis), or step 3 when the bounds are invalid too. "Valid walkable bounds" in steps 2–3 means the CR-ZI-10 bounds rule.
- **Zone process scope (2026-10-23, Story 005):** a zone process serves one zone, so its cache holds one template and the `ZoneID → ZoneTemplateID` mapping for its own `ZoneID` only; there is no routing table in the zone process. A `ZoneID` other than the process's own is a caller error: `Vector3.zero` + `TownRespawnPointMissing` critical alert on every such call, no exception. The fallback is resolved and logged once, when the cache is built.
- Resolves Death & Respawn OQ-DR-2.

---

**CR-ZI-12 — Zone Teardown Sequence**

When a zone enters `Closed` state, the following steps execute in order before any slot pool is released:

1. `CancelAllSpawnTimers(ZoneID)` called on Mob Spawning — prevents post-teardown spawn events.
2. For each occupied player slot:
   - `ZoneSessionState == Dead` or `Respawning`: call `SaveSession(id, ZoneClosed, hpOverride: 0f, ct)` on Character Persistence.
   - `ZoneSessionState == Disconnected_SessionActive` (ghost): **no `SaveSession` call** — saved in step 3.
   - Entering slot (no `ZoneEntryAck` yet, CR-ZI-8 step 11): **no `SaveSession` call** — changes in the entering window are discarded, as in CR-ZI-17 point 5 (EC-ZI-15).
   - Otherwise: call `SaveSession(id, ZoneClosed, ct)`.
   *(HP-override overload defined in `character-persistence.md` CR-CP-1 — OQ-ZI-6 resolved 2026-05-29.)*
3. Ghost session handler notified for each `Disconnected_SessionActive` slot. For each ghost it (a) applies the ghost's pre-disconnect snapshot (`networking-ghost-character-state.md` CGS-3 WAL entry, CGS-4 step 1) as that character's **only** teardown save — pre-disconnect HP, position, XP and every other snapshot field; ghost-period changes are not persisted, as on a normal TTL expiry; (b) moves the session to `Disconnected_SessionExpired` and invalidates its session token, as on a TTL expiry. It emits no `GhostExpiredEvent` and no `PlayerLeftZone` — the zone is closing and step 4 ends every connection. A ghost killed before teardown is no longer a ghost (CGS-5 already persisted it and expired the session), so no death processing happens here, and a teardown ghost is **not** a ghost death: it is never told `ZoneSessionEnded(GhostDeath=3)` (that is CR-GH-6's death-only path). Nothing is cached for the ghost's return — the process exits after teardown (EC-ZI-3). *(Revised 2026-10-22, user decision: one save per ghost, from the snapshot; ZoneID cache for `GhostDeath` removed in lean re-review #2.)*
4. `ZoneSessionEnded(ZoneClosed=0, gracePeriodSeconds=0)` sent to every `Connected` client that was not already sent one at T-4 — after T-4/T-5 nobody gets a second one; after T-6 from Loading or Active, every Connected client gets one. Then every remaining transport connection is closed by the server without waiting for graceful logout, and those sessions enter `Disconnected_SessionExpired` (no resume — the zone is closing). Ghosts have no transport connection, so step 3 sends nothing and cannot race this message.
5. `NotifyZoneExit(PartyID, EntityID)` called on Party System for every occupied player slot, ghosts included — ensures no `OutOfZone` state is left stale. **Every teardown save — step 2's `SaveSession` calls and step 3's ghost snapshot saves — must complete (or be committed to the write queue with guaranteed ordering) before `NotifyZoneExit` fires for that character**, to prevent the Party System from querying stale character state.
6. All player slots zeroed and returned to the free-list.
7. All mob slots zeroed and returned to the free-list.
8. `ZoneID` retired — never reallocated (`zone_id_seq`, CR-ZI-1). The zone process has no routing table (CR-ZI-11); the gateway removed the zone from its table on `ZoneDraining` (T-4), or removes it when the link closes at process exit (T-6 or T-7 from Active, which send no `ZoneDraining`).

**Draining maximum duration:** `ZONE_DRAIN_GRACE_SECONDS`. T-5 fires at the earliest of (a) the last player session released (voluntary disconnect or `SESSION_TTL_SECONDS` expiry), (b) the grace window expiring, and (c) the T-4 tick itself when no player slot is occupied at T-4. At (b), ghost sessions still holding slots have their TTL aborted: step 3 saves each one from its pre-disconnect snapshot (the same state a TTL expiry would persist), and step 4 force-closes any client still connected. A ghost's `SESSION_TTL_SECONDS` (300s) never extends a drain. *(Revised 2026-10-22 — the earlier "≥ `SESSION_TTL_SECONDS`" wait contradicted the forced teardown in `ZONE_DRAIN_GRACE_SECONDS`.)*

---

**CR-ZI-13 — Mob Entity Management Interface**

Zone Instancing exposes to Mob Spawning:

| Method | Signature | Notes |
|--------|-----------|-------|
| `TryAddMob` | `(ZoneID, MobTypeID, Vector3) : EntityID` | Allocates mob slot, mints EntityID from zone counter. Returns `EntityID(0)` if at `MAX_MOBS_PER_ZONE`. |
| `RemoveMob` | `(ZoneID, EntityID)` | Frees the mob slot. Called when mob corpse timer expires. |
| `GetMobCount` | `(ZoneID) : int` | Current live mob count. Used by Mob Spawning for density enforcement. |

Mob Spawning exposes to Zone Instancing:
- `CancelAllSpawnTimers(ZoneID)` — called during teardown (CR-ZI-12 step 1).

---

**CR-ZI-14 — Party Zone Membership Notifications**

- **Zone entry**: `NotifyZoneEntry(PartyID, EntityID, ZoneID)` — clears `OutOfZone` for this member; triggers `PartyStateUpdate` broadcast.
- **Zone exit** (voluntary logout, SESSION_TTL expiry, teardown, entry-stall reclamation): `NotifyZoneExit(PartyID, EntityID)` — sets member `OutOfZone`; triggers `PartyStateUpdate` broadcast. **All four exit causes must call this notification**, including teardown (CR-ZI-12 step 5) and the reclamation of an entering slot (CR-ZI-17 point 3). An entering slot reclaimed in the same tick as teardown is reclaimed first and is then no longer an occupied slot, so step 5 skips it (exactly one call).

---

**CR-ZI-15 — Relevance Filter Entity List**

Zone Instancing exposes: `GetPlayerEntityIDsInZone(ZoneID) : IReadOnlyList<EntityID>` — a read-only view of all occupied player slot EntityIDs. Consumed by the Networking Relevance Filter each tick during R-U batch construction. Excludes empty slots and mob slots. The filter must not mutate this view.

---

**CR-ZI-16 — Zone Transfers (Deferred to Vertical Slice)**

Zone-to-zone player transfers are **out of scope for MVP**. With one authored zone template (`StartingZone`), no player can voluntarily transfer to a different zone. `DisconnectType.ZoneTransfer = 2` is reserved in the wire protocol for future use. The full transfer wire flow (initiation message, ghost session interaction, cross-zone session token handling, persistence write ordering, Party `OutOfZone` transition protocol) is deferred. A dedicated design pass is required before Vertical Slice adds zone 2.

---

**CR-ZI-17 — Stale Slot Reclamation (Entry Stall)**

*(Rewritten 2026-10-23 around `ZoneEntryAck`, user decisions at Story 011 readiness: reclamation uses the leave path; no save.)* A slot is **stale** when it is still entering (CR-ZI-8 step 11 — no `ZoneEntryAck` received) and either:
- **(a) Stall timeout:** `ZONE_ENTRY_STALL_TIMEOUT_SECONDS` have elapsed since its allocation (CR-ZI-8 step 4). The timer runs on the main thread and is checked once per tick; or
- **(b) Duplicate handshake:** a `SessionHandshake` for the same `CharacterID` arrives on a different connection **to the same zone instance** (the client exhausted `MAX_SNAPSHOT_RETRANSMIT_ATTEMPTS` and reconnected, per F-ZI-2, or the app was suspended mid-entry). The slot is reclaimed at once, without waiting for the timer — when the new handshake passes token validation in CR-ZI-8 step 3, **before** `LoadCharacter` is called, and whatever `LoadCharacter` then returns (the old client has abandoned the slot either way; *user decision 2026-10-23*). A reconnect routed to a different zone instance (a separate process, ADR-007) never sees the old slot; (a) or (c) reclaims it there; or
- **(c) Transport drop:** the entering connection closes or hits the heartbeat timeout. No ghost session is created for an entering slot — the player never had control of the character.

Because steps 6–10 of CR-ZI-8 do not wait for the ack, a stale slot has already been announced: its entity is on the tick roster, other clients received `PlayerJoinedZone`, and a formal party received `NotifyZoneEntry`. Reclamation therefore runs the **leave path**, in this order:
1. The entity is removed from the tick roster (or from the pending list if step 10 has not run yet).
2. `PlayerLeftZone` is sent to every other zone client that was sent `PlayerJoinedZone` for this entity.
3. If the character is in a formal party: `NotifyZoneExit(PartyID, EntityID)`.
4. The slot is zeroed and returned to the free-list; zone occupied count decrements by 1 (this may start the T-7 idle timer). The connection-to-character directory entry is removed.
5. **No `SaveSession`.** `LoadCharacter` was read-only (EC-ZI-4), and the client never opened its gate, so it sent no RPC and earned nothing. Any server-side change during the entering window (for example, mob damage) is discarded; the character re-enters with its persisted state.
6. **Response:** in case (a), if the connection is still open, it receives `ZoneFullResponse(Other=255, retryAfterSeconds = 0)` and the server then **closes the transport connection** (*user decision 2026-10-23*) — no later RPC or `ZoneEntryAck` from it can be processed. In case (b) the old connection receives nothing — it is closed as under the session-stealing policy (`networking-session.md` B-NP-7), but without B-NP-7's persistence write (point 5 applies) — and the new handshake continues with CR-ZI-8 step 3 and, if `LoadCharacter` succeeds, step 4 against the freed slot. In case (c) there is no one to answer.
7. **Session and token** (all three cases, *user decision 2026-10-23*): the old session goes `Connected → Disconnected_SessionExpired` with **no persistence write and no TTL**. No ghost exists, so there is nothing to reconnect to: a retry is always a fresh connect (zero token, full auth — EC-TOK-1 fall-through). **Token** (`networking-session-token.md` CR-TOK-6/7 — one `ActiveSessionTokens[AccountID]` entry per account): in cases (a) and (c) the entry is deleted **only if its `sessionId` is the reclaimed session's**. In case (b) reclamation does **not** touch the entry: connection B already logged in (CR-ZI-8 step 1) before its handshake reached step 3, so session stealing (B-NP-7) already deleted A's token and the entry now holds B's — deleting it would strand B. *(Corrected 2026-10-23, lean verify.)*
8. **Client:** `ZoneFullResponse(Other)` normally arrives while the dual gate is still closed — the client shows its retry prompt. If the client's ack was lost or late and its gate had **already opened** (it rendered the zone and may have sent RPCs), the client must treat the message the same way: tear down the zone view, discard local zone state, and show the retry prompt; the closed connection then follows. A retry is a fresh connect (point 7).

**Not stale:** a duplicate `CharacterID` handshake against an **acked** slot is not covered by this rule. It is a duplicate login, handled by session stealing (`networking-session.md` B-NP-7, `authentication.md` EC-AUTH-6): the prior session is ended through its normal exit path, and the new handshake then enters normally.

`ZONE_ENTRY_STALL_TIMEOUT_SECONDS` (default 35s, slightly above `MaxZoneEntryStall = 30s`) is the stall timer of case (a). It is above F-ZI-2 so the client's own retransmit and reconnect logic always acts first; the server timer only catches clients that vanish without reconnecting. It does not delay case (b): an iOS app suspended for ~5s that reconnects is reclaimed by its new handshake, not by the timer.

---

### States and Transitions

| State | Description | Accepts players | Mobs spawning |
|-------|-------------|----------------|---------------|
| **Loading** | Initializing: ZoneDefinition loaded, bounds validated, slot arrays zeroed, respawn point cached, mob spawner primed | No | No |
| **Active** | Normal gameplay. Includes zero `Connected` players with ghosts remaining (tick loop continues). Zero sessions of any kind — admitted entries included — after the zone has held one runs the idle timer (T-7); a never-used instance (the warm spare, CR-ZI-6) has no idle timer | Yes | Yes |
| **Draining** | Entered only through T-4. No new player assignments; existing sessions continue until released or `ZONE_DRAIN_GRACE_SECONDS` expires (T-5). Never returns to Active | No | No |
| **Closed** | Terminal. All resources released. ZoneID retired. | — | — |

| # | From | To | Trigger | Side Effects |
|---|------|----|---------|-------------|
| T-1 | (new) | Loading | Gateway allocates a ZoneID from `zone_id_seq` (CR-ZI-1) and starts the zone process for a template (warm-spare rule, CR-ZI-6) | Gateway sets the template's `loadingInProgress` flag; in the process: slot arrays zeroed; ZoneDefinition loaded; bounds validated; respawn point cached |
| T-2 | Loading | Active | All initialization complete | `RegisterZone` (S10) adds the zone to the gateway's routing table and clears `loadingInProgress`; mob spawner starts. No idle timer starts (T-7) |
| T-3 | Loading | Closed | Init failure (bounds error, data missing, or `ZONE_LOAD_TIMEOUT_SECONDS` elapsed) | ZoneID retired (never reissued); `ZoneDefinitionLoadFailed` critical alert logged; gateway clears `loadingInProgress` and retries the start per the warm-spare rule (at most once per `ZONE_LOAD_TIMEOUT_SECONDS`). No login is waiting on it (CR-ZI-6 rule 4) |
| T-4 | Active | Draining | Process quit request (ADR-009 Amendment 1 `Application.wantsToQuit`, e.g. SIGTERM) or operator drain | Idle timer (T-7) cancelled; grace countdown of `ZONE_DRAIN_GRACE_SECONDS` starts; `ZoneSessionEnded(ZoneClosed=0, gracePeriodSeconds=ZONE_DRAIN_GRACE_SECONDS)` broadcast to Connected clients; `ZoneDraining` sent to the gateway, which stops routing here (ADR-016); further `Admit`s rejected; each admitted entry whose client has not arrived loses its reservation and is reported with `SessionReleased`, but its token is kept until its `CONNECTING_TIMEOUT_SECONDS` runs out so a late handshake gets `ZoneFullResponse(ZoneDoesNotExist)` (CR-ZI-8 step 3, EC-ZI-1). New `SessionHandshake`s get no slot. *The operator drain command is gateway-owned (ADR-016, Zone Instancing EPIC).* |
| T-5 | Draining | Closed | Last player session released (including via `SESSION_TTL_SECONDS` expiry), **or** `ZONE_DRAIN_GRACE_SECONDS` elapsed since T-4, **or** no player slot occupied when T-4 fires (T-5 then fires on the T-4 tick) | Teardown sequence (CR-ZI-12) runs in full; on grace expiry, step 3 saves and expires remaining ghosts and step 4 force-closes remaining connections |
| T-6 | Loading, Active or Draining | Closed | Emergency shutdown: a fatal error (ADR-009 A1 `RequestTeardown(Fatal)`), `EntityIDCounterExhausted`, a **second** quit request while Draining, or a quit request while Loading | Immediate teardown (CR-ZI-12; no grace); `ZoneSessionEnded(gracePeriodSeconds=0)` to Connected clients not already notified at T-4; from Loading, the `loadingInProgress` flag is cleared as at T-3 |
| T-7 | Active | Closed | Zero player sessions of any kind (no `Connected`, no `Disconnected_SessionActive`, no allocated-but-entering slot, **no admitted entry**) for `ZONE_IDLE_CLOSE_SECONDS`. The idle timer starts whenever occupied slots + admitted entries drop to 0 **after a slot has been allocated at least once** — never at T-2, so a never-used warm spare stays up (*user decision 2026-11-06*); a spare whose only admitted entry times out unused stays up too. An accepted `Admit` (CR-ZI-8 step 1) or a slot allocation (step 4) cancels it; the timer restarts if the admitted entry is then dropped with nothing else left (*lean verify 2026-11-06*: otherwise T-7 could close the zone between `AdmitResult` and the client's handshake). Timer and allocation both run on the main thread (Runtime Model), so they cannot race | Teardown sequence (CR-ZI-12) runs in full (no clients to notify); the process exits |

**ZoneSessionState enum** (`byte`): defines the per-slot session state written at CR-ZI-8 step 5.

| Value | Name | Description |
|-------|------|-------------|
| 0 | `Connected` | Player has an active TCP connection |
| 1 | `Disconnected_SessionActive` | TCP disconnected but SESSION_TTL not yet expired; slot held |
| 2 | `Dead` | Player is in death state awaiting respawn; slot held, counts toward capacity |
| 3 | `Respawning` | Respawn initiated, player transitioning back to Connected; slot held |

**Dead/Respawning during Draining:** A player in `Dead` or `Respawning` state when the zone enters T-4 (Draining) does NOT complete their respawn — the grace period (`ZONE_DRAIN_GRACE_SECONDS`) provides time for connected players to wrap up, but pending respawns are not executed. CR-ZI-12 step 2 calls `SaveSession(ZoneClosed, CurrentHP=0)` for all Dead/Respawning slots regardless of the grace window.

---

### Interactions with Other Systems

| System | Direction | Interface | Notes |
|--------|-----------|-----------|-------|
| **Authentication (gateway)** | ↔ Zone Instancing | Gateway → zone: `Admit`, `Evict`, `Reconnect`; zone → gateway: `RegisterZone`, `PlayerCount`, `ZoneDraining`, `SessionReleased`, results (ADR-016) | The gateway runs CR-ZI-6 and returns `ZoneID` + port in `LoginResponse`. *(OQ-ZI-4's `LoginResult` + `RoutingRedirectMessage` superseded 2026-11-04.)* |
| **Character Persistence** | ← Zone Instancing calls | `LoadCharacter(CharacterID)` on entry; `SaveSession(reason, HP)` on all exit paths | `LastZoneID = 0` → StartingZone routing. Teardown calls `SaveSession` per slot before freeing (CR-ZI-12). |
| **Networking Core / Tick Loop** | ↔ Zone Instancing | Zone Instancing provides entity roster per zone; tick loop drives per-zone combat evaluation | `LastBeatServerTick[]` is per-zone-instance, indexed by slot index (CR-ZI-4). |
| **Networking Session (Ghost)** | ↔ Zone Instancing | Ghost session handler notified during teardown before slot release (CR-ZI-12 step 3): applies the CGS-3 snapshot save and expires the session | A teardown ghost is not a ghost death — `ZoneSessionEnded(GhostDeath=3)` stays CR-GH-6's death-only path. |
| **Networking Relevance Filter** | ← Zone Instancing provides | `GetPlayerEntityIDsInZone(ZoneID)` — read-only player entity list per tick (CR-ZI-15) | Filter must not mutate the list. |
| **Death & Respawn** | ← Zone Instancing provides | `GetTownRespawnPoint(ZoneID) : Vector3` (CR-ZI-11); `isInDeadState`/`respawnTicksRemaining` in snapshot (CR-ZI-8 step 6) | Resolves OQ-DR-2 and OQ-DR-6. |
| **Party System** | ← Zone Instancing calls | `NotifyZoneEntry` / `NotifyZoneExit` on all entry/exit causes (CR-ZI-14) | Teardown must call `NotifyZoneExit` for all occupied slots (CR-ZI-12 step 5); entry-stall reclamation calls it too (CR-ZI-17 point 3). |
| **Mob Spawning** | ↔ Zone Instancing | `TryAddMob` / `RemoveMob` / `GetMobCount` from ZI; `CancelAllSpawnTimers(ZoneID)` from Mob Spawning (CR-ZI-12 step 1) | Mob Spawning owns spawn logic; Zone Instancing owns slots and EntityID minting. |
| **Movement System** | Zone Instancing constrains | Zone bounds define navmesh boundary (CR-ZI-10). All walkable bounds ≤ ±250m per axis. | `NAVMESH_STALL_RECOVERY_TICKS` teleport must not place entities outside zone bounds. |
| **Status Effects / Buffs** | ← Zone Instancing calls | `IZoneSlotReleaseListener.BeforeRelease(EntityID)` on every player and mob slot release, before the slot changes (CR-ZI-4 before-release hook) | Status Effects clears the entity's buffs synchronously (CR-SE-11 sequence contract). Resolves OQ-SE-2. |

## Formulas

**F-ZI-1 — ZoneStateSnapshot Fragment Count**

The number of `ZoneStateSnapshotFragment` packets required to transmit a complete zone snapshot:

```
F = max(1, ⌈(P × S_player + M × S_mob) / C_frag⌉)
```

Lower-bounded at 1: a zone snapshot always emits at least one fragment even if P=M=0 at the instant of assembly (joining client must receive a complete — though empty — snapshot for the dual-gate to open).

**Variables:**

| Variable | Symbol | Type | Range | Description |
|----------|--------|------|-------|-------------|
| Players in zone at snapshot time | `P` | int | [0, `MAX_PLAYERS_PER_ZONE`] | Occupied player slots at the moment of assembly |
| Mobs in zone at snapshot time | `M` | int | [0, `MAX_MOBS_PER_ZONE`] | Active (non-despawned) mob entities |
| Player EntityState byte size | `S_player` | int | 53–77 | Variable: tagged discriminated union (EntityType=1B header + shared header 32B + player fields 20–44B). Min 53B at empty name; max 77B at 24B name. Avg ~65B assumes a ~12-char name (S_player = 53 + name bytes). `isInDeadState` + `respawnTicksRemaining` add 5B vs. prior spec. OQ-ZI-2 resolved 2026-05-29. |
| Mob EntityState byte size | `S_mob` | int | 35 | Shared header (33B) + `MobTypeID : ushort` (2B). No `characterName`, no MP fields, no `level`, no `equipmentAppearanceFlags`. OQ-ZI-2 resolved 2026-05-29. |
| Fragment payload capacity | `C_frag` | int | 504 | `MAX_MESSAGE_BODY_BYTES − 8` (8-byte fragment header) per `networking-wire-protocol.md` (authoritative source for `MAX_MESSAGE_BODY_BYTES`). If `MAX_MESSAGE_BODY_BYTES` changes, recalculate. |
| Fragment count | `F` | int | ≥ 1 | Total fragments emitted |

**Output at design ceiling (P=50, M=150, avg sizes):**

```
F = max(1, ⌈(50 × 65 + 150 × 35) / 504⌉)
  = max(1, ⌈(3,250 + 5,250) / 504⌉)
  = max(1, ⌈8,500 / 504⌉)
  = 17 fragments
```

**Worst case (P=50 at max-length names, M=150):**

```
F = max(1, ⌈(50 × 77 + 150 × 35) / 504⌉)
  = max(1, ⌈(3,850 + 5,250) / 504⌉)
  = max(1, ⌈9,100 / 504⌉)
  = 19 fragments
```

Fragment count at peak load is in the range **[16, 19]** depending on character name lengths at snapshot time: 16 when every name is at `CHARACTER_NAME_MIN_LENGTH` (3 chars: S_player = 56, ⌈8,050 / 504⌉ = 16), 19 at the 24-byte name ceiling. AC-ZI-8 asserts the exact value for the names it supplies. At `MAX_MOBS_PER_ZONE = 500` (safe range ceiling): F = max(1, ⌈(50×77 + 500×35)/504⌉) = max(1, ⌈21,350/504⌉) = 43 fragments — mobile join latency increases significantly; content designers should not raise mob cap without re-verifying join latency budget.

All fragments are R-OD (reliable ordered); fragments are not UDP-dropped at the application level. Additional fragments increase join latency only in the presence of transport-layer retransmits.

**Cross-reference note (B-22):** B-22 re-validated in `networking-wire-protocol.md` (2026-05-29) at 17–19 fragments; the range is now [16, 19] (shorter minimum name), which only lowers the load. Bulk-transfer cap exemption holds regardless of fragment count. OQ-ZI-7 resolved — see `networking-wire-protocol.md` Open Questions B-22 re-validation entry for full analysis.

---

**F-ZI-2 — Worst-Case Zone Entry Stall**

```
MaxZoneEntryStall = MAX_SNAPSHOT_RETRANSMIT_ATTEMPTS × FRAGMENT_REASSEMBLY_TIMEOUT_SECONDS
```

| Variable | Value | Source |
|----------|-------|--------|
| `MAX_SNAPSHOT_RETRANSMIT_ATTEMPTS` | 3 | `networking-session.md` |
| `FRAGMENT_REASSEMBLY_TIMEOUT_SECONDS` | 10s | `networking-session.md` |
| **MaxZoneEntryStall** | **30s** | Derived |

If all 3 retransmit attempts fail, the client abandons and begins a full reconnect. 30 seconds is the maximum zone-entry wait before the client is told to retry. Both input constants are owned by `networking-session.md` — not tuning knobs for this GDD.

**Mobile lifecycle note:** 30 seconds exceeds the iOS app-backgrounding suspension window (~5s). If the player minimises the app during zone entry, the OS will suspend the process and reset the TCP connection. Zone Instancing's stale-slot reclamation (CR-ZI-17 case (b) on the reconnect's handshake, or case (c) when the server sees the transport drop) handles it. Client teams must handle mid-join process suspension as a normal path, not an error path.

## Edge Cases

**EC-ZI-1 — Join arrives while zone is in Loading state**
If a `SessionHandshake` arrives at a zone still in Loading state: server sends `ZoneFullResponse(ZoneDoesNotExist=1)`. Routing cannot cause this — a Loading zone has not sent `RegisterZone`, so the gateway never sends it `Admit` and no client is told its port; only a stray or forged handshake reaches it. The `ZoneDoesNotExist` response tells the client to return to login rather than loop-retrying; there is no server redirect (`RoutingRedirectMessage` retired 2026-11-04 — routing runs in the gateway). The same response covers a zone that left Active (T-4) after the gateway's `Admit`: on leaving Active the zone rejects new `Admit`s, ends the reservation of each admitted entry whose client has not arrived and sends `SessionReleased` for it, but keeps the entry's token until its `CONNECTING_TIMEOUT_SECONDS` runs out — so the late handshake passes the token check and gets `ZoneDoesNotExist` without a `LoadCharacter` call (CR-ZI-8 step 3; *user decision 2026-11-06*). T-7 cannot strand an admitted client (an accepted `Admit` cancels the idle timer). After T-6 the process is gone: the handshake gets no reply and the client's connection timeout returns it to login.

**EC-ZI-2 — Zone enters Draining while player is mid-snapshot reassembly**
If `ZoneSessionEnded` arrives at the client before the dual-gate opens (before `SessionReady` + complete snapshot reassembly): the client aborts reassembly, discards the partial buffer, and begins a full reconnect. `ZoneSessionEnded` received before the dual-gate opens is an unconditional abort — the client must not attempt to open the gate after receiving it.

**EC-ZI-3 — Ghost slot during zone teardown**
If a `Disconnected_SessionActive` slot is present when the zone enters Closed: CR-ZI-12 step 3 saves the ghost from its pre-disconnect snapshot and expires its session before the slot is freed. When the player next tries to reconnect, the zone process no longer exists and the session token is gone, so the reconnect gets the ordinary auth failure for an expired session (`networking-session-token.md` EC-TOK-1) and the client falls through to a fresh login. Routing (CR-ZI-6) then treats the saved `LastZoneID` as unrecognised (rule 2 falls through). The player is not told `GhostDeath` — the character did not die. *(Revised 2026-10-22, lean re-review #2: the earlier cached-`ZoneID` `GhostDeath` delivery contradicted step 3 and could not outlive the zone process.)*

**EC-ZI-4 — Concurrent join race at the last slot**
If two players atomically compete for the last available slot: one succeeds; the other receives `ZoneFullResponse(ZoneFull=0)`. The loser's `LoadCharacter` call has already completed (step 3). Character Persistence must not retain session-open side-effects from a rejected join — `LoadCharacter` is read-only. Loaded data is discarded; no `AbortLoad` call is required.

**EC-ZI-5 — Server crash after SessionReady but before snapshot delivery**
If the server crashes after emitting `SessionReady` but before the client receives any snapshot fragment: on reconnect, the client re-enters the full CR-ZI-8 entry sequence from step 2. There is no delta or resume path — every zone entry is a full snapshot. The client must not assume a prior `SessionReady` is still valid after a reconnect.

**EC-ZI-6 — ZoneSnapshotRequest arrives during Draining**
If the client sends `ZoneSnapshotRequest` while the zone is in Draining state: the server honors the retransmit — the zone still holds live state. If the zone has already reached Closed when the request arrives: server sends `ZoneFullResponse(ZoneDoesNotExist=1)`.

**EC-ZI-7 — Adversarial snapshotVersion in ZoneSnapshotRequest**
If a client sends a `ZoneSnapshotRequest` with a `snapshotVersion` greater than the current server tick (forged or corrupt): the server ignores the requested version field entirely and emits a fresh snapshot keyed to the current server tick. The client's stale-discard rule (`IsNewerVersion`, networking-wire-protocol.md CR-NET-7.5) correctly handles any version in response.

**EC-ZI-8 — All template instances full; new instance creation fails**
If every Active instance is at hard cap (or none exists) and the warm spare fails to reach Active (T-3 — bounds error, asset missing, or init timeout): logins receive `LoginResponse(ServerStarting)` (CR-ZI-6 rule 4) and the client retries per `auth-wire-messages.md`; after its retry budget it shows the server-error message. The gateway logs `ZoneDefinitionLoadFailed` and retries the start at most once per `ZONE_LOAD_TIMEOUT_SECONDS` (warm-spare rule) — a configuration error keeps failing until an operator fixes it.

**EC-ZI-9 — Two simultaneous first logins trigger duplicate instance creation**
Cannot happen: logins never start instances. Only the gateway's warm-spare rule does, and the per-template `loadingInProgress` flag allows at most one Loading instance per template. Simultaneous logins while that instance loads get CR-ZI-6 rule 4 (overflow or `ServerStarting`).

**EC-ZI-10 — TryAddMob returns EntityID(0) at mob cap**
If `TryAddMob` returns `EntityID(0)` because the zone is at `MAX_MOBS_PER_ZONE`: the mob was not spawned this cycle. Zone Instancing does not retry. Mob Spawning reschedules the spawn attempt for the next cycle via its normal respawn timer. A sustained cap-full condition is logged as a `MobSlotExhausted` advisory once per zone per minute.

**EC-ZI-11 — NotifyZoneExit called twice for the same entity**
If a player logs out during Active state (triggering `NotifyZoneExit`), their slot is emptied, and teardown later iterates occupied slots: the slot is already empty and is skipped (CR-ZI-12 step 5 is guarded to occupied slots only). If a bug causes `NotifyZoneExit` to fire twice for the same EntityID, the Party System must treat a second call for an unknown or already-exited EntityID as a no-op.

**EC-ZI-12 — EntityID counter exhaustion within a zone instance**
If the per-zone-instance EntityID counter approaches `uint.MaxValue` (requires ~4.3 billion entity-lifetime events in one zone session — not a practical concern): the allocator must not wrap to `0` (Invalid). On potential wrap, the zone emits a `EntityIDCounterExhausted` critical alert and immediately enters T-6 emergency Closed.

**EC-ZI-13 — ZoneEntryAck from a connection that is not entering**
An ack from a connection with no slot, from an already-acked slot, from a slot already reclaimed by CR-ZI-17 (the ack lost the race with the stall timer), or naming a zone other than the slot's zone: ignored; one `UnexpectedZoneEntryAck` anomaly is logged per connection; no response and no state change. A late ack never revives a reclaimed slot — in case (a) the server closed the connection after `ZoneFullResponse(Other)` (CR-ZI-17 point 6), so an ack still in flight is processed only if it was dequeued before the close, and then it falls under this edge case; the client re-enters through a fresh connect (CR-ZI-17 points 7–8).

**EC-ZI-14 — Transport drop while entering**
The entering connection closes or hits the heartbeat timeout before `ZoneEntryAck`: CR-ZI-17 case (c) runs on the next tick — leave path, no ghost session (`Disconnected_SessionActive` is never entered from an entering slot), no `SaveSession`. A drop after the ack is a normal disconnect and creates a ghost session as usual (`networking-session.md` ST-NET-1).

**EC-ZI-15 — Zone teardown while a slot is entering**
CR-ZI-12 treats an entering slot like a `Connected` slot except for the save: **no `SaveSession` in step 2** (changes in the entering window are discarded, as in CR-ZI-17 point 5; *user decision 2026-10-23*), `ZoneSessionEnded` in step 4, `NotifyZoneExit` in step 5 if in a formal party. The stall timer is not consulted during teardown. If a stall reclamation and teardown fall in the same tick, the reclamation runs first and step 5 skips the freed slot (CR-ZI-14).

## Dependencies

**Upstream (Zone Instancing depends on):**

| System | Status | What Zone Instancing needs from it |
|--------|--------|------------------------------------|
| **Networking Core** | Approved | `ZoneID` wire type (`uint`, 0=Invalid); `MAX_PLAYERS_PER_ZONE`; `TICK_RATE_HZ = 20`; `SESSION_TTL_SECONDS = 300`; tick loop for per-zone entity evaluation |
| **Authentication** | Revised 2026-11-04 (ADR-016) | Session token admitted by the gateway (`Admit`) and validated at `SessionHandshake`; `CharacterID` and `AccountID` established before zone entry; `LoginResponse` carries the assigned `ZoneID` and port |
| **Character Persistence** | Approved | `LoadCharacter(CharacterID) : CharacterLoadResult` on entry; `SaveSession(reason, HP)` on all exit paths; `LastZoneID` field for routing (0 = new character → StartingZone) |

**Downstream (depends on Zone Instancing):**

| System | Status | What it needs from Zone Instancing |
|--------|--------|-------------------------------------|
| **Death & Respawn** | Approved | `GetTownRespawnPoint(ZoneID) : Vector3` (resolves OQ-DR-2); `isInDeadState`/`respawnTicksRemaining` in ZoneStateSnapshot entry for reconnect-while-DEAD (resolves OQ-DR-6) |
| **Movement System** | Approved | Zone bounds (≤±250m per axis, CR-ZI-10) define the navmesh boundary for each template |
| **Party System** | Approved | `NotifyZoneEntry(PartyID, EntityID, ZoneID)` and `NotifyZoneExit(PartyID, EntityID)` on all entry/exit causes (CR-ZI-14) |
| **Networking Relevance Filter** | Approved | `GetPlayerEntityIDsInZone(ZoneID) : IReadOnlyList<EntityID>` per tick (CR-ZI-15) |
| **Networking Ghost Session** | Approved | Ghost handler applies the CGS-3 snapshot save and expires each ghost session before slot release during teardown (CR-ZI-12 step 3) |
| **Status Effects / Buffs** | Approved | `IZoneSlotReleaseListener.BeforeRelease(EntityID)` before every player and mob slot release (CR-ZI-4), so buff cleanup completes before the slot can be reassigned (CR-SE-11) |
| **Mob Spawning** | Approved | `TryAddMob`, `RemoveMob`, `GetMobCount` APIs (CR-ZI-13); `CancelAllSpawnTimers(ZoneID)` from Mob Spawning for teardown; `IMobDefinitionRegistry` injected into Mob Spawning at T-1 (reads `MaxHP` for zone snapshot) |
| **Navigation/Pathfinding** | Approved | Zone bounds define the pathfinding space for mob AI; `ZoneNavigationService.Initialize(ZoneID, NavMeshData)` called during zone `Loading` phase (CR-NAV-2); `Teardown()` called on zone `Closed` entry before per-mob despawn (CR-NAV-3) |
| **Client-Side Prediction** | Approved | Zone authority model — server-authoritative positions per zone |
| **Consumable Use System** | Approved | Zone entry, including same-zone token reconnect, resets HP / MP potion cooldowns and clears `UseItemRequest` dedup (consumable-use-system.md Rule 5.13, EC-9; Consumable Use epic D3). Added 2026-11-26. |

**Bidirectional consistency check:**
- Networking Core → references Zone Instancing in tick loop (mob entity count placeholder confirmed 150) ✓
- Networking Core → F-NET-9 (mob tick budget extension) confirms 150 mobs within the tick budget framework: mob CTBs not transmitted (Rhythm Mastery is player-only); mob HP/position subject to existing relevance filter (RFR-6) and drop policy; Beat evaluation O(200) ADR profiling requirement added. ✓ (OQ-ZI-8 resolved 2026-05-29)
- Character Persistence → `LastZoneID` field documented; first-login sentinel (0) handled by CR-ZI-6 ✓
- Character Persistence → `SaveSession(ZoneClosed[, hpOverride])` overload defined; `ZoneClosed` added to `SessionEndReason` ✓ (OQ-ZI-6 resolved 2026-05-29)
- Death & Respawn → OQ-DR-2 and OQ-DR-6 resolved by this GDD (pending re-review) ✓
- Party System → `OutOfZone` flag and zone membership notification interfaces match ✓
- Networking Relevance Filter → `GetPlayerEntityIDsInZone` noted as dependency ✓
- Authentication → `LoginResponse` carries `zoneId` + port; routing runs in the gateway; `RoutingRedirectMessage` retired ✓ (ADR-016, 2026-11-04; supersedes OQ-ZI-4's 2026-05-29 resolution)
- Networking Wire Protocol → B-22 re-validated at 17–19 fragments ✓ (OQ-ZI-7 resolved 2026-05-29); EntityState amended (EntityType, MobTypeID, isInDeadState, respawnTicksRemaining) ✓ (OQ-ZI-2 resolved); ZoneFullResponse + ZoneSnapshotRequest schemas defined ✓ (OQ-ZI-1, OQ-ZI-3 resolved)
- Mob Spawning → GDD Approved 2026-06-11; CR-ZI-13 bidirectional interface confirmed; `IMobDefinitionRegistry` injection at T-1 documented ✓
- Navigation/Pathfinding → GDD Approved 2026-06-14; Initialize/Teardown lifecycle confirmed (CR-NAV-2/3); `INavigationProvider` implementation confirmed ✓

## Tuning Knobs

| Knob | Constant | Default | Safe Range | Effect |
|------|----------|---------|------------|--------|
| Max zone population | `MAX_PLAYERS_PER_ZONE` | 50 | [10, 100] | Hard player slot ceiling. **Cascade:** (1) Raising to 100 requires `MAX_MESSAGE_BODY_BYTES ≥ 1,002` for the CycleBroadcast packet. (2) All mob OWL compensation indices shift: mob OWL index = `MAX_PLAYERS_PER_ZONE + mob_slot_index` — `networking-owl-compensation.md` must be updated concurrently. (3) Buffer pool grows ~4× at n=100 (~300 KB/zone vs. ~76.7 KB/zone at n=50). (4) F-ZI-1 fragment count increases. Authoritative definition in `networking-wire-protocol.md`; cross-referenced here. `byte` slot index type caps effective max at 255. |
| Max mob population | `MAX_MOBS_PER_ZONE` | 150 | [50, 500] | Hard mob slot ceiling. Drives `LastBeatServerTick[]` array size (`MAX_PLAYERS_PER_ZONE + MAX_MOBS_PER_ZONE`). Raising to 500: F-ZI-1 worst case = 43 fragments — significant mobile join latency risk. Content designers set actual density per template; this is the architecture ceiling. |
| Zone routing density threshold | `ZONE_OPEN_THRESHOLD` | 35 | [20, 48] | Minimum player count that ALL Active same-template instances must reach before a new instance is created (fill-first routing, CR-ZI-6). Must be < `MAX_PLAYERS_PER_ZONE` by at least 2 to prevent immediate re-trigger. Lower values = earlier sharding (less social density). Higher values = denser worlds (slower shard creation at cap). Drives Social Gravity pillar delivery. |
| Zone drain grace period | `ZONE_DRAIN_GRACE_SECONDS` | 60 | [30, 300] | Time given to Connected players after T-4 (ZoneSessionEnded broadcast) before teardown is forced (T-5): remaining connections are force-closed and remaining ghost TTLs aborted. Does not prevent teardown if all sessions release before this window expires (T-5). Value is transmitted to clients in `ZoneSessionEnded.gracePeriodSeconds`. The only zone-close grace constant — `networking-session.md`'s `ZONE_CLOSE_GRACE_PERIOD_SECONDS` (30, [10, 120]) was retired into it 2026-10-22. **Deployment constraint:** grace + the teardown persistence drain (ADR-011 `PERSISTENCE_WATCHDOG_TICKS` duration, ADR-009 A1 Decision 3 step 5) must stay below the host's stop timeout (systemd `TimeoutStopSec`, default 90s) or the process is killed mid-drain. |
| Zone idle close | `ZONE_IDLE_CLOSE_SECONDS` | 120 | [60, 600] | Time an Active zone that has held a player may hold zero player sessions and zero admitted entries before T-7 closes it and the process exits. A never-used instance (warm spare) does not idle-close. Must be > `ZONE_ENTRY_STALL_TIMEOUT_SECONDS` so a new instance survives its first player's entry. Lower: fewer idle processes, more reloads when players leave and return. Higher: idle processes linger. |
| Zone load timeout | `ZONE_LOAD_TIMEOUT_SECONDS` | 30 | [10, 120] | Maximum time a zone instance may remain in Loading state before T-3 abort is triggered. Prevents the per-template `loadingInProgress` flag from blocking the warm-spare rule indefinitely on asset load failure; also the minimum interval between warm-spare start retries (CR-ZI-6). Logins never wait on it. |
| Zone entry stall timeout | `ZONE_ENTRY_STALL_TIMEOUT_SECONDS` | 35 | [31, 60] | Stall timer: a slot not acked by `ZoneEntryAck` within this many seconds of its allocation is reclaimed (CR-ZI-17 case (a)). Must be > `MaxZoneEntryStall` (30s) so the client's own retransmit/reconnect logic fires first. Lower: a vanished client's slot (and the phantom entity other players see) is freed sooner, but a client still retransmitting may be cut off. Higher: phantom entities linger. Does not affect reconnects (case (b) is immediate). |
| Zone walkable bound | *(per-template, in ZoneDefinition asset)* | TBD per zone | max ±250m per axis | Hard constraint from CR-ZI-10 position encoding. Level Design authors bounds; Zone Instancing validates at Loading-phase init. Exceeding ±250m fails initialization (T-3). |
| Fragment reassembly timeout | `FRAGMENT_REASSEMBLY_TIMEOUT_SECONDS` | 10s | [5, 30s] | Time before client retransmits `ZoneSnapshotRequest`. Authoritative in `networking-session.md`. |
| Snapshot retransmit limit | `MAX_SNAPSHOT_RETRANSMIT_ATTEMPTS` | 3 | [1, 5] | Retransmit attempts before client abandons zone entry. `MaxZoneEntryStall = 3 × 10s = 30s` at defaults (F-ZI-2). Authoritative in `networking-session.md`. |

## Visual/Audio Requirements

None — Zone Instancing is pure infrastructure. All visual effects for zone entry (fade-in, spawn placement, HUD initialization) are owned by client systems consuming the snapshot data. Zone-entry UX belongs in the Combat UI GDD or a dedicated Zone Transition UX spec.

## UI Requirements

None — Zone Instancing has no player-facing UI. The dual-gate loading wait is invisible; any loading indicator is owned by the client app layer.

> **📌 UX Flag — Zone Entry:** If a loading screen or zone-entry transition is added (Vertical Slice scope), run `/ux-design` to create `design/ux/zone-entry.md` before writing stories.

## Acceptance Criteria

All Logic criteria are unit-testable without a running server. Integration criteria require a running zone instance and typically use `INetworkTestObserver` and/or mock Party System/notification bus.

**AC-ZI-1 (Logic)** — Given a player with `LastZoneID = 0` and no Active `StartingZone` instance (the warm spare is Loading), When zone routing runs (CR-ZI-6), Then the gateway replies `LoginResponse(ServerStarting)` without waiting, sends no `Admit`, and starts no second instance (`loadingInProgress` is set); and When the spare's `RegisterZone` arrives and the login is retried, Then the player is routed to it.

**AC-ZI-2 (Logic)** — Given a player with `LastZoneID != 0` and that zone is still Active, When zone routing runs, Then the player is assigned to that exact zone instance; `ZoneID` in the response matches `LastZoneID`.

**AC-ZI-3 (Logic)** — Given a player with `LastZoneID != 0` and that zone no longer exists (closed, or from a prior run — ZoneIDs are never reused, CR-ZI-1), When zone routing runs, Then the player is routed by rules 3–4 to an Active instance of the same template (or receives `ServerStarting` if none is routable); no `ZoneDoesNotExist` error is returned.

**AC-ZI-4 (Logic)** — Given a zone with exactly 49 of 50 player slots allocated, When two players submit entry requests targeting the same zone in the same server tick (concurrent request simulation), Then exactly one player receives a valid slot assignment and the other receives `ZoneFullResponse(ZoneFull=0)`; total occupied slot count after both requests is exactly 50, never 51.

**AC-ZI-5 (Integration)** — Given a zone template whose walkable bound exceeds ±250m on any axis (crafted test asset), When the zone Loading phase runs bounds validation (CR-ZI-10), Then the zone transitions to Closed via T-3 without reaching Active; a `ZoneBoundsExceedEncoding` critical alert is logged; the zone is never presented to the router.

**AC-ZI-6 (Integration)** — Given a player that has received `SessionReady` but whose `ZoneStateSnapshot` reassembly is incomplete (dual-gate not open), When the test observer captures that client's outbound message stream, Then zero outbound RPCs (`MovementIntentMessage`, `SkillCastRequest`, `NotifySkillUsed`) appear in the stream before the snapshot-reassembly-complete event is recorded. Verified via `INetworkTestObserver.OnZoneGateOpened(clientId)` hook.

**AC-ZI-7 (Logic)** — Given a client that has sent `ZoneSnapshotRequest` with `snapshotVersion = V`, When the server processes the request at current tick `T > V`, Then the retransmitted snapshot carries `snapshotVersion = T` (not V); the payload reflects zone state at tick T.

**AC-ZI-8 (Logic)** — Given a zone snapshot assembled at `P = 50` players and `M = 150` mobs with known `characterName` byte lengths, When F-ZI-1 is evaluated, Then the server emits exactly `F` `ZoneStateSnapshotFragment` messages where `F` equals F-ZI-1 evaluated for the supplied names — e.g. 16 with all names at `CHARACTER_NAME_MIN_LENGTH` (3), 17 with all at 11 characters, 19 with all at the 24-byte ceiling of `CHARACTER_NAME_MAX_LENGTH` (names are ASCII, so characters = bytes). The test must supply known character names to produce a deterministic expected value and assert the exact count via `INetworkTestObserver.GetOutboundMessageCount(clientId, ZoneStateSnapshotFragment.MessageTypeID)`.

**AC-ZI-9 (Logic)** — Given an Active zone with an authored town respawn point in its `ZoneDefinition`, When `GetTownRespawnPoint(ZoneID)` is called 1,000 consecutive times, Then every call returns the same `Vector3`; the 1,000 calls make zero GC allocations as measured by the Unity Test Framework constraint `UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory()` (it counts `GC.Alloc` profiler samples around the calls; warm up with one call first), and the same measure must register an allocation on a path known to allocate (positive control) in the same test file. `GC.Collect()` must not be called during the measurement. Note: neither `GC.GetTotalMemory(false)` (heap state, not allocation) nor `GC.GetAllocatedBytesForCurrentThread()` is acceptable — the latter returned 0 for an allocating path in the Unity 6.3 Editor's Mono (Story 005 code review, 2026-10-23), so a zero delta proves nothing.

**AC-ZI-10 (Logic)** — Given a zone whose `ZoneDefinition` has no town respawn point authored **and no valid walkable bounds** (a minimal/empty content-error ZoneDefinition that never passed loading validation), When `GetTownRespawnPoint(ZoneID)` is called, Then it returns `Vector3.zero`; a `TownRespawnPointMissing` critical alert is logged; no exception is thrown.

**AC-ZI-11 (Logic)** — Given a freshly created zone instance, When 10 entities (players or mobs) are added in sequence, Then they receive `EntityID` values `[1, 2, 3, …, 10]`; `EntityID = 0` never appears in any assignment.

**AC-ZI-12 (Integration)** — Given an Active zone with 3 connected players (1 in `Dead` state) and 5 mobs, When the teardown sequence runs to completion, Then: (a) `SaveSession` was called for the `Dead` player with `CurrentHP = 0`; (b) the other 2 players' sessions were saved; (c) the Party System mock received `NotifyZoneExit` for all 3 EntityIDs; (d) all player slots report `Empty`; (e) `ZoneSessionEnded(ZoneClosed=0)` appears in `INetworkTestObserver` capture for connected clients.

**AC-ZI-13 (Integration)** — Given a mock notification bus that counts `NotifyZoneExit` calls per EntityID, When a player exits a zone by any single cause (logout, SESSION_TTL expiry, teardown, or entry-stall reclamation — including a reclamation and a teardown in the same tick), Then the mock records exactly 1 `NotifyZoneExit` call for that EntityID — never 0, never 2.

**AC-ZI-14 (Logic)** — Given a player admitted to a zone with one other connected client and no `ZoneEntryAck` received, When `ZONE_ENTRY_STALL_TIMEOUT_SECONDS` elapse since slot allocation (driven by a test tick/clock source), Then: the entity is off the tick roster; the other client is sent `PlayerLeftZone` for that EntityID; the stalled connection is sent `ZoneFullResponse(Other=255, retryAfterSeconds=0)` and is then closed by the server; the session is `Disconnected_SessionExpired` and its token is no longer in `ActiveSessionTokens`; the slot is free and the occupied count is one lower; the directory has no entry for the connection; no `SaveSession` is called. When the ack arrives one tick before the timeout instead, none of this happens. *(Revised 2026-10-23; connection close and session/token outcome added in the lean re-review the same day.)*

**AC-ZI-28 (Logic) — Duplicate handshake reclaims an entering slot** — Given a character holding an un-acked slot on connection A, When a `SessionHandshake` for the same `CharacterID` arrives on connection B and passes token validation, Then A's slot is reclaimed by the leave path (no `SaveSession`, `PlayerLeftZone` to other clients, `NotifyZoneExit` if in a formal party) before `LoadCharacter` is called for B; A's connection is closed with no message, A's session is `Disconnected_SessionExpired`, A's token is not in `ActiveSessionTokens`, and B's token is still present and valid (the reclamation did not delete it); if B's `LoadCharacter` succeeds, the occupied count after B's admission equals the count before A's reclamation and the character holds exactly one slot; if B's `LoadCharacter` fails, B receives `ZoneFullResponse(LoadCharacterFailed)`, A stays reclaimed, and the character holds no slot.

**AC-ZI-29 (Logic) — Ack ends entering; stray acks ignored** — Given an entering slot, When a `ZoneEntryAck` for its zone arrives, Then the slot is acked and the stall timer no longer reclaims it. When an ack arrives from a connection with no slot, an acked slot, or naming another zone, Then no state changes and exactly one `UnexpectedZoneEntryAck` anomaly is logged for that connection, however many such acks it sends.

**AC-ZI-30 (Logic) — Transport drop while entering** — Given an un-acked slot, When its connection closes — and, as a second case, When the heartbeat timeout fires for it with no packet received — Then the leave path runs on the next tick with no ghost session created, no `SaveSession`, the session `Disconnected_SessionExpired` and its token deleted; given an acked slot, the same close or timeout creates a ghost session (`Disconnected_SessionActive`).

**AC-ZI-31 (Logic) — Teardown skips the save of an entering slot** — Given an Active zone with one acked `Connected` player and one un-acked (entering) player in a formal party, When teardown (CR-ZI-12) runs, Then `SaveSession` is called for the acked player only; `NotifyZoneExit` is called exactly once for each of the two; both connections receive `ZoneSessionEnded(ZoneClosed=0)`.

**AC-ZI-32 (Logic) — Admitted entries reserve capacity** — Given an Active zone with `MAX_PLAYERS_PER_ZONE = 50` (test config may lower it), 48 occupied slots and no admitted entries, When three `Admit`s arrive before any handshake, Then the first two are accepted and the third is rejected (full), and `PlayerCount` reports 50; When one admitted entry's `CONNECTING_TIMEOUT_SECONDS` elapses with no handshake, Then `PlayerCount` reports 49 and a new `Admit` is accepted; When an admitted client's handshake allocates its slot, Then `PlayerCount` is unchanged. *Advance ticks programmatically.*

**AC-ZI-33 (Logic) — Warm spare** — Given a gateway routing table (fake zone links, fake process starter), Then: (a) on gateway start with no zone registered after `GATEWAY_LINK_RETRY_SECONDS × 2`, exactly one `StartingZone` start is requested; (b) with one instance at 34 and `PlayerCount` rising to 35, exactly one start is requested, and none while that start is Loading; (c) a start whose process fails is retried no sooner than `ZONE_LOAD_TIMEOUT_SECONDS` later; (d) with an instance at 20 registered when the gateway starts, no start is requested; (e) with one instance whose `PlayerCount` goes 1 → 0, exactly one start is requested (the emptied instance is not the spare); (f) with that emptied instance and the new spare both Active at 0, a new character is routed to the emptied instance (tie-break). *Gateway test.*

**AC-ZI-34 (Logic) — Overflow and `ServerStarting`** — Given Active instances A at 40 and B at 45 (both ≥ `ZONE_OPEN_THRESHOLD`, below hard cap) and the spare Loading, When a new character requests routing, Then it is assigned to A (lowest count). Given every Active instance at hard cap and the spare Loading, When a login succeeds its credential check, Then the reply is `LoginResponse(ServerStarting)` within the request (no wait on the spare), no `Admit` is sent and no failure count changes. *Gateway test.*

**AC-ZI-35 (Logic) — Late handshake after the zone leaves Active** — Given an Active zone with one admitted entry whose client has not arrived, When a quit request moves the zone to Draining (T-4), Then `ZoneDraining` and one `SessionReleased` for that account are sent and `PlayerCount` no longer includes the entry; When that client's `SessionHandshake` with the matching token then arrives within `CONNECTING_TIMEOUT_SECONDS`, Then it receives `ZoneFullResponse(ZoneDoesNotExist=1)` and the connection is closed; `LoadCharacter` is not called; no slot is allocated. When the same handshake carries a wrong token, Then the connection is closed with no message (CR-TOK-9). When it arrives after `CONNECTING_TIMEOUT_SECONDS`, Then it is closed with no message (no record).

**AC-ZI-15 (Logic)** — Given a call to `GetPlayerEntityIDsInZone(ZoneID)`, When the returned `IReadOnlyList<EntityID>` is inspected, Then any attempt to cast to `IList<EntityID>` and call a mutating method results in `InvalidCastException` or `NotSupportedException` — no silent state corruption.

**AC-ZI-16 (Integration, Database)** — Given the gateway's ZoneID allocator on a test database, When it allocates 100 ZoneIDs, then is disposed and a new allocator instance (a simulated gateway restart) allocates one more, Then all 101 values are distinct and non-zero, and the 101st is greater than every earlier one (`zone_id_seq`, CR-ZI-1). *Gateway test (`gateway/IronGrind.Gateway.Tests/`).*

**AC-ZI-17 (Logic)** — Given a zone with 0 mobs, When `TryAddMob` is called 150 times, Then each call returns a distinct non-zero `EntityID` and `GetMobCount` returns 150. When `RemoveMob` is called for 50 entities, Then `GetMobCount` returns 100. When `TryAddMob` is called 51 more times, Then the first 50 return distinct new non-zero `EntityID`s and the 51st returns `EntityID(0)`; `GetMobCount` returns 150. *(Corrected 2026-10-22 at Story 003 readiness: after 50 removals 50 slots are free, so "each returns `EntityID(0)`, count remains 100" could not hold.)*

**AC-ZI-18 (Logic)** — Given a zone whose `ZoneDefinition` has no town respawn point authored **but has valid walkable bounds** (the typical under-authored zone that passed loading validation), When `GetTownRespawnPoint(ZoneID)` is called, Then it returns the bounds centroid `Vector3` (computed as `(boundsMin + boundsMax) * 0.5f`); a `TownRespawnPointNotAuthored` **warning** (not critical alert) is logged; `Vector3.zero` is NOT returned; no exception is thrown.

**AC-ZI-19 (Logic)** — Given a server with exactly one Active `StartingZone` instance at exactly `ZONE_OPEN_THRESHOLD = 35` players, When its `PlayerCount` reaches 35, Then the gateway starts one new `StartingZone` instance at once (warm spare, T-1) with a non-zero `ZoneID` distinct from the existing zone's; and When, after the spare's `RegisterZone`, a new character (no `LastZoneID`, not in a party) requests zone routing, Then it is assigned to the spare and the 35-player instance receives no new assignment. If the routing request arrives while the spare is still Loading, it goes to the 35-player instance (rule 4 overflow, below hard cap).

**AC-ZI-20 (Logic)** — Given a server with two Active `StartingZone` instances — instance A with 20 players and instance B with 30 players (both < `ZONE_OPEN_THRESHOLD = 35`) — When a new character (no party, no `LastZoneID`) requests zone routing, Then the character is assigned to instance B (player count 30, the highest below threshold, fill-first per CR-ZI-6 rule 3); instance A's player count is unchanged; no new zone instance is created.

**AC-ZI-21 (Logic) — Idle close (T-7)** — Given `ZONE_IDLE_CLOSE_SECONDS = 60` (test config) and an Active zone with one player slot, When that last session is released (explicit disconnect) and the tick counter advances by `60 × TICK_RATE_HZ` ticks with no slot allocated, Then the zone transitions Active → Closed exactly once at that tick and CR-ZI-12 runs; and Given the same setup, When a slot is allocated one tick before expiry, Then no transition occurs and the zone stays Active. A zone that reaches Active and never has a slot allocated does **not** close: after `2 × 60 × TICK_RATE_HZ` ticks it is still Active (warm spare), including when one `Admit` is accepted and its entry times out unused. Given the idle timer running, When an `Admit` is accepted one tick before expiry, Then no transition occurs at expiry; When that admitted entry then times out with no handshake, Then the timer restarts and T-7 fires `60 × TICK_RATE_HZ` ticks later. *Advance ticks programmatically — no wall-clock wait.*

**AC-ZI-22 (Logic) — Quit request drains (T-4 → T-5)** — Given an Active zone with 2 Connected players and 1 ghost, When a quit request arrives, Then the zone transitions Active → Draining; `ZoneSessionEnded(ZoneClosed=0, gracePeriodSeconds=ZONE_DRAIN_GRACE_SECONDS)` is captured for both Connected clients and not for the ghost; a new `SessionHandshake` is not assigned a slot. When all 3 sessions are then released before the grace expires — the 2 Connected players by explicit disconnect, the ghost by its session TTL expiring (test config `SESSION_TTL_SECONDS` below `ZONE_DRAIN_GRACE_SECONDS`; slot released with its final save) — Then T-5 fires on the tick the last one is released, not at grace expiry.

**AC-ZI-23 (Logic) — Grace expiry forces teardown** — Given a Draining zone with 1 Connected player and 1 ghost whose `SESSION_TTL_SECONDS` has 250s left, When the tick counter advances by `ZONE_DRAIN_GRACE_SECONDS × TICK_RATE_HZ` ticks from T-4, Then T-5 fires at that tick; the ghost's character is written exactly once during teardown — from its CGS-3 pre-disconnect snapshot (persisted HP equals the snapshot HP even though the ghost took damage after disconnecting), with no `SaveSession` call for it — and its session enters `Disconnected_SessionExpired` with its session token invalidated; no `GhostExpiredEvent`, `PlayerLeftZone` or `ZoneSessionEnded(GhostDeath=3)` is captured; `NotifyZoneExit` for the ghost fires only after its snapshot save completes; the Connected client's transport is closed by the server and its session enters `Disconnected_SessionExpired`; that client receives no second `ZoneSessionEnded`.

**AC-ZI-24 (Logic) — Second quit request (T-6)** — Given a Draining zone, When a second quit request arrives before the grace expires, Then the zone transitions Draining → Closed immediately via T-6; CR-ZI-12 runs in full (every occupied slot saved); no Connected client receives a second `ZoneSessionEnded`.

**AC-ZI-25 (Logic) — Empty zone drains at once** — Given an Active zone with no occupied player slot (never used, or idle timer running), When a quit request arrives, Then T-4 and T-5 both fire on that tick — the zone reaches Closed without waiting for `ZONE_DRAIN_GRACE_SECONDS` — and no `ZoneSessionEnded` is captured.

**AC-ZI-26 (Logic) — Quit request while Loading (T-6)** — Given a zone in Loading, When a quit request arrives, Then the zone transitions Loading → Closed via T-6 on that tick; it never reaches Active and never sends `RegisterZone` (the gateway clears its `loadingInProgress` flag when the start fails — gateway test).

**AC-ZI-27 (Logic) — Join whose load completes after T-4** — Given an Active zone and a `SessionHandshake` whose `LoadCharacter` (CR-ZI-8 step 3) is still pending, When a quit request moves the zone to Draining and the load then completes successfully, Then step 4 sends `ZoneFullResponse(ZoneDoesNotExist=1)`; no slot is allocated; no EntityID is minted; no `SaveSession` is called for that character.

## Open Questions

| ID | Question | Blocking? | Owner | Status |
|----|----------|-----------|-------|--------|
| OQ-ZI-1 | **`ZoneFullResponse` wire schema** must be registered in `networking-wire-protocol.md`. Fields: `ZoneID zoneId`, `JoinRejectedReason reason : byte`. CR-ZI-7 defines the behavior but no wire schema exists. Referenced in ST-NET-2 (`networking-session.md`) as "overflow response" without a schema. | **BLOCKING** — before implementation | `networking-wire-protocol.md` | **RESOLVED 2026-05-29** — Schema defined in `networking-wire-protocol.md` Zone Instancing Messages section. Fields: `ZoneID zoneId`, `JoinRejectedReason reason`, `byte retryAfterSeconds`. `JoinRejectedReason` enum also defined (ZoneFull=0, ZoneDoesNotExist=1, LoadCharacterFailed=2, Other=255). |
| OQ-ZI-2 | **`EntityState` struct needs `EntityType : byte` and `MobTypeID : ushort` fields** to support mob entities in `ZoneStateSnapshot` (CR-ZI-8 step 7). S_mob ≈ 37B after removing `characterName` and MP fields. Wire protocol amendment required. | **BLOCKING** — before implementation | `networking-wire-protocol.md` | **RESOLVED 2026-05-29** — EntityState restructured as tagged discriminated union in `networking-wire-protocol.md`. `EntityType : byte` is now first field. Player body: 53–77B (adds `isInDeadState` + `respawnTicksRemaining`). Mob body: 35B (shared header 33B + `mobTypeId : ushort` 2B). `EntityType` enum defined (Player=0, Mob=1). |
| OQ-ZI-3 | **`ZoneSnapshotRequest` wire schema** is referenced in `networking-session.md` and CR-ZI-9 but defined nowhere. Fields: `ZoneID zoneId`, `uint snapshotVersion`. Must be added to `networking-wire-protocol.md`. | **BLOCKING** — before implementation | `networking-wire-protocol.md` | **RESOLVED 2026-05-29** — Schema defined in `networking-wire-protocol.md` Zone Instancing Messages section. Standalone: 22 bytes (R-OD, C→S). Rate-limiting and forged-version behavior documented. |
| OQ-ZI-4 | **`LoginResult` in `auth-wire-messages.md`** must be amended to carry the server-assigned `ZoneID`. Without it, the client has no zone to target in `SessionHandshake`. Also: add a `RoutingRedirectMessage` (S→C) for the case where the assigned zone transitions between routing assignment and handshake arrival — the client needs a redirect path, not just a retry loop. | **BLOCKING** — before implementation | `auth-wire-messages.md` | **RESOLVED 2026-05-29** — `LoginResult` amended to unified success+failure result (adds `zoneId: uint` on success path). `RoutingRedirectMessage` schema added (carries `newZoneId: uint`; triggers on zone becoming unavailable before `SessionHandshake`). Both registered in `entities.yaml`. **Superseded 2026-11-04 (ADR-016):** `LoginResponse` carries `zoneId` + port; `RoutingRedirectMessage` retired (EC-ZI-1). |
| OQ-ZI-5 | **`INetworkTestObserver.OnZoneGateOpened(clientId)` hook** needed for AC-ZI-6 and AC-ZI-8 testability. Without this observer hook, the dual-gate invariant and snapshot fragment count cannot be independently verified. | **BLOCKING** — before implementation (previously under-triaged as "Recommended") | `networking-test-harness.md` | **RESOLVED 2026-05-29** — `OnZoneGateOpened(uint clientId)` added (fires when both dual-gate conditions met; marks gate-open instant for AC-ZI-6). `GetOutboundMessageCount(uint clientId, ushort messageTypeId)` added (query method for AC-ZI-8 fragment count assertion). AC-ZI-8 signature corrected (`serverId`→`clientId`, `typeof()`→`MessageTypeID`). |
| OQ-ZI-6 | **`SaveSession` signature mismatch:** CR-ZI-12 step 2 calls `SaveSession(ZoneClosed, CurrentHP=0)` for Dead/Respawning slots, but `character-persistence.md` does not define a `SaveSession` overload with an HP parameter. Either the Character Persistence API must be amended to accept an optional HP override, or Zone Instancing must call a separate HP-clear API before `SaveSession`. Resolve in `character-persistence.md`. | **BLOCKING** — before implementation | `character-persistence.md` | **RESOLVED 2026-05-29** — HP-override overload `SaveSession(CharacterID, SessionEndReason, float hpOverride, CancellationToken)` added to `ICharacterPersistence`; `ZoneClosed = 2` added to `SessionEndReason`. CR-ZI-12 step 2 call sites updated accordingly. |
| OQ-ZI-7 | **B-22 re-validation required.** Prior networking-wire-protocol.md review (B-22) analysed mass-join snapshot interaction with the 8-message priority cap assuming 7 fragments. This document establishes 17–19 fragments at peak. B-22 must be re-analysed at these fragment counts before zone instancing implementation begins. | **BLOCKING** — before implementation | `networking-wire-protocol.md` | **RESOLVED 2026-05-29** — B-22 re-validated in `networking-wire-protocol.md` (Zone Instancing amendment). Bulk-transfer exemption holds at any fragment count. Mass-join burst (~97KB) is a performance concern for OQ-NC-SER-3 load simulation, not a protocol issue. No protocol change required. |
| OQ-ZI-8 | **F-NET-9 (mob scope in tick budget) must be resolved before implementation.** Zone Instancing places up to 150 mobs in the tick loop (CR-ZI-8 step 10). F-NET-9 is an open BLOCKING item in `networking-core.md` establishing that mob entities are excluded from the F-NET-6 tick budget model. Until F-NET-9 is resolved and the per-zone tick budget impact of 150 mob entities is confirmed within budget, Zone Instancing's tick assumptions are unvalidated. | **BLOCKING** — before implementation | `networking-core.md` | **RESOLVED 2026-05-29** — F-NET-9 added to `networking-core.md`. Beat evaluation grows to O(200) at peak (4× n=50 baseline); ADR profiling requirement added. Mob CTBs not broadcast (Rhythm Mastery is player-only); mob HP scoped by RFR-6 relevance filter; mob positions subject to existing U-U drop policy. Per-client batch stays ≤118 U-U and ≤37 R-U sub-messages at standard density. OQ-NC-SER-3 in `networking-wire-protocol.md` updated with mob-density simulation tier. |
| OQ-ZI-9 | **Party co-location at login (CR-ZI-6 rule 1)** needs party membership at the gateway, which has none under ADR-016. Options: zones report party membership over the gateway link, or the gateway queries the Party System. Until then the gateway skips rule 1, so a party member logging in may land in a different instance from their party. | No — deferred at MVP | Party System + gateway epic | **OPEN 2026-11-04** (user decision: defer rule 1) |
