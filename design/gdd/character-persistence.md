# Character Persistence

> **Status**: In Review
> **Author**: Manuel Toscano + Claude Code agents
> **Last Updated**: 2026-11-04 (Character Persistence Story 020: EC-CP-1 covers unknown bag items too — dropped at import, the next save corrects the record; a zone without an item database fails startup.) Previous: 2026-10-28 (Character Persistence Story 005 readiness: load step 4 and save step 3 go through the Equipment System's `RestoreSlots` / `ExportSlots`; empty gear slot with a level → `CorruptRecord`; slot mismatch → `ItemDatabaseMiss`; EC-CP-1 alert source.) Previous: 2026-10-15, second revision (epic design conflicts 2 and 7, Story 008 readiness: `SaveIrreversibleOutcome` writes the whole record — CR-CP-4, CR-CP-10; after a write with an unknown outcome the next write re-reads the stored `SaveVersion` — CR-CP-6, EC-CP-5; AC-CP-32 to AC-CP-34 added.) Earlier the same day: (implementation-driven corrections from Character Persistence Stories 003–007, epic design conflicts 1, 3, 4, 11, 12, 13: the load splits into `LoadCharacter` (validation, async) and `ApplyLoadedRecord` (writes, on the tick thread); 19 restored fields through four setters, CurrentHP / MP written at step 8; `CharacterLoadCode.InventoryNotRestored`; load steps 9–10 moved to the session handshake; saves take their snapshot before the CR-CP-7 queue; save gear written back as loaded until an Equipment System supplies it; gold balance and version through Currency's persistence seam.) Previous: 2026-10-01 (TD-045: `InventoryEnhancementLevels[20]` added — bag items persist their enhancement level; inventory restore/save go through the Inventory System's `ImportSnapshot`/`ExportSnapshot`; a refused inventory load fails the login; session release calls `UnregisterCharacter`. The logical field count stays 23 — the levels are stored inside the existing inventory-slots field / `inventory_slots` JSONB column.) Previous: 2026-05-29 (OQ-ZI-6: ZoneClosed added to SessionEndReason; SaveSession HP-override overload added)
> **Implements Pillar**: Earned Power (every stat, every item, every enhancement level is permanently remembered — the world holds the record of what the player earned)

## Overview

Character Persistence is the server-side save and load layer that makes character state durable across sessions. On successful authentication, it loads the character record for the authenticated `CharacterID` — restoring base stats to Character Stats, equipment slots to the Equipment System, inventory contents to the Inventory System, and gold balance to the Currency System — so the game server resumes exactly where the player left off. Writes flow in the other direction: irreversible outcomes (level-ups, enhancements, respecs) are flushed to the database immediately per the Commit-Before-Broadcast contract (Networking Core CR-NET-5); all remaining session state is written when the session expires — either on clean logout or after the 300-second session TTL following a disconnect. Character Persistence does not compute any game values — it serializes and restores what other systems own. It owns the character record schema, the load sequence, and the session-expiry save protocol.

## Player Fantasy

Character Persistence is infrastructure — the player never calls a save function, never watches a progress bar, never sees a confirmation. What they feel is the covenant.

**The Ledger That Never Forgets** *(Earned Power — continuity of accumulation)*: A player lands a +9 at 2am, exhausted, and closes the app before they've fully processed what happened. There is no save prompt. No confirmation. The next morning, the +9 is simply there — not because the game was lucky, but because the system inscribed the outcome the instant it was computed and confirmed, before any outcome message was ever sent to the client. The Commit-Before-Broadcast rule is not a technical constraint. It is this promise made mechanical: *you cannot lose what the server already wrote down.*

*Pillar alignment*: Earned Power. The grind is only meaningful if the record is permanent. Every level, every enhancement, every session of farming that moved a character forward is real because this system makes it impossible for the server to forget. Authentication owns identity — no one can impersonate you. Character Persistence owns accumulation — everything you built is still there when you come back.

## Detailed Design

### Core Rules

**CR-CP-1 — ICharacterPersistence Interface**

Character Persistence is a plain .NET service class (not MonoBehaviour). All methods are async with a `CancellationToken` parameter.

```csharp
interface ICharacterPersistence
{
    Task<CharacterLoadResult>  LoadCharacter(CharacterID id, AccountID ownerAccountID, CancellationToken ct);
    Task<CharacterSaveResult>  SaveIrreversibleOutcome(CharacterID id, IrreversibleOutcomeTrigger trigger, CancellationToken ct);
    Task<CharacterSaveResult>  SaveSession(CharacterID id, SessionEndReason reason, CancellationToken ct);
    // HP-override overload: used by Zone Instancing (CR-ZI-12 step 2) to write CurrentHP=0 for Dead/Respawning
    // slots on zone teardown. hpOverride replaces the CurrentHP value read from Character Stats at save time.
    // All other fields (including CurrentMP) follow the normal CR-CP-10 save sequence.
    Task<CharacterSaveResult>  SaveSession(CharacterID id, SessionEndReason reason, float hpOverride, CancellationToken ct);
    Task                       CreateStub(AccountID accountId, CharacterID characterId, ClassType classType, CancellationToken ct);

    // PendingPurchase lifecycle — ADR-001 Decisions 2–4; stored in separate pending_purchases table, same DB (ADR-006 Decision 3)
    Task<PendingPurchaseBeginResult>           BeginPurchase(CharacterID charId, PendingPurchaseRecord record, uint goldBalance, uint goldVersion, CancellationToken ct); // ADR-001 A2
    Task<CharacterSaveResult>                  CompletePurchase(long purchaseId, CharacterID charId, CancellationToken ct); // ADR-001 A2 addendum
    Task<CharacterSaveResult>                  RefundPurchase(long purchaseId, CharacterID charId, uint goldBalance, uint goldVersion, CancellationToken ct); // ADR-001 A2
    Task<IReadOnlyList<PendingPurchaseRecord>> LoadOutstandingPurchases(CharacterID charId, CancellationToken ct);
}

enum PendingPurchaseResult : byte
{
    Success             = 0,
    InsufficientGold    = 1,
    ConcurrencyConflict = 2,
    DatabaseError       = 255,
}

struct PendingPurchaseRecord
{
    long     Id;         // DB-generated primary key (BIGSERIAL); 0 before insert
    CharacterID CharId;
    uint     RequestId;
    uint     ItemId;
    int      Quantity;
    uint     TotalCost;
    PendingPurchaseState State;  // GoldDebited=0, Refunded=1, Completed=2
}
```

struct CharacterLoadResult { CharacterLoadCode Code; ZoneID LastZoneID; CharacterRecord Record; }   // Record: set only on Success (2026-10-15)

// Service method, not on the interface (2026-10-15, ADR-011 Decision 3): the load's writes to game state.
// Called by the caller from its ITickCompletionQueue callback, on the tick thread, with LoadCharacter's Record;
// the caller allocates the EntityID. Returns the outcome of CR-CP-3 steps 4–8.
CharacterLoadCode ApplyLoadedRecord(EntityID entityId, CharacterRecord record);

enum CharacterLoadCode : byte
{
    Success              = 0,
    CharacterNotFound    = 1,
    AccountMismatch      = 2,
    CorruptRecord        = 3,
    ItemDatabaseMiss     = 4,
    InventoryNotRestored = 5,   // CR-CP-3 step 5: the Item Database was not ready; retry or reject the login (2026-10-15)
    DatabaseError      = 255,
}

enum CharacterSaveResult : byte
{
    Success              = 0,
    CharacterNotFound    = 1,
    ConcurrencyConflict  = 2,
    DatabaseError        = 255,
}

enum IrreversibleOutcomeTrigger : byte
{
    LevelUp            = 0,
    EnhancementResult  = 1,
    RespecCommit       = 2,
    ItemConsumption    = 3,
}

enum SessionEndReason : byte
{
    CleanLogout       = 0,
    SessionTTLExpiry  = 1,
    ZoneClosed        = 2,  // zone instance entered Closed state; Zone Instancing calls SaveSession per slot (CR-ZI-12 step 2)
}
```

**CR-CP-2 — Character Record Schema**

The character record stores ~~23~~ 24 logical fields (field 24 `ActionBarLayout` added 2026-11-30, `design/quick-specs/action-bar-layout-save-2026-11-30.md`). Fields marked *not persisted* exist only in server memory during a session.

| Field | Type | Notes |
|-------|------|-------|
| CharacterID | uint | Primary key |
| AccountID | uint | Foreign key — verified on every load |
| CharacterName | string | Max 26 bytes UTF-8 |
| ClassType | byte | |
| Level | int | |
| Experience | int | |
| HeldFreePoints | int | Unspent stat points |
| STR / DEX / VIT / INT | int × 4 | Base attribute values |
| MaxHP / MaxMP / AttackPower / Defense / MagicDefense | int × 5 | Computed base stats |
| CritChance / CritMultiplier / AttackRange / AttackSpeedMultiplier / MovementSpeed | float × 5 | Computed base stats |
| CurrentHP / CurrentMP | float | Saved as of last write |
| GoldBalance | uint | |
| GoldVersion | uint | Optimistic concurrency field for Currency System |
| LastZoneID | uint | Zone the character was in when the session ended |
| GearSlots[7] | {ItemID, EnhancementLevel: byte}[] | Fixed-capacity array (IL2CPP safe) |
| InventorySlots[20] | ItemID[] | Fixed-capacity array |
| InventoryItemCounts[20] | int[] | Parallel to InventorySlots. Typed as `int` to match Inventory System's in-memory `Quantity: int` representation. The character record uses a dense fixed-capacity layout; the Inventory System's sparse snapshot format `({SlotIndex, ItemId, Quantity, EnhancementLevel})` is distinct — Character Persistence translates between them at load/save boundaries (see CR-CP-3 step 5, CR-CP-10 step 4). |
| InventoryEnhancementLevels[20] | byte[] | Parallel to InventorySlots. Per-item enhancement level of each bag slot (`[0, MAX_ENHANCEMENT_LEVEL]`; 0 for empty slots and stacks) — required by Enhancement System CR-ENH-1 and inventory-system.md Rule 1.4. Maps to `InventorySnapshot` entry `EnhancementLevel`. Stored inside the same `inventory_slots` JSONB entry as the item and count (ADR-006 Amendment 1), so it does not add to the 23-logical-field count. *(Added 2026-10-01, TD-045.)* |
| SaveVersion | uint | Incremented on every write; used for optimistic concurrency |
| CreatedAtUtc | DateTime | |
| LastSavedAtUtc | DateTime | |
| ActionBarLayout | byte[41], **nullable** | *(Added 2026-11-30, `design/quick-specs/action-bar-layout-save-2026-11-30.md`.)* 8 × `{ kind: byte (0 Empty, 1 Skill, 2 Potion), id: uint }` + `barIsExpanded: byte`; slot 0–3 = S1–S4, 4–7 = S5–S8. **NULL = no saved layout** (CreateStub leaves it NULL) → first-fill at load. Held in server memory during the session; written only with the normal saves (no save per bar edit). |

Fields **not persisted** (server memory only, never written to DB):
- Buff modifier values
- Equipment modifier values (recomputed from Item Database on load)
- PrestigeBand / equipmentAppearanceFlags (derived from EnhancementLevel on equip)
- IsTransitioning (transient Equipment System state)

**CR-CP-3 — Load Sequence**

Executed in this exact order. Step 3 (stat init) must complete before step 4 (equipment re-registration).

*Split (2026-10-15, ADR-011 Decision 3):* `LoadCharacter` runs steps 1–3 as **validation only**, on the fetched record (the fetch is its first `await`, so it may not touch game state). Every write — step 3's onward — runs in `ApplyLoadedRecord`, synchronously on the tick thread, from the caller's completion callback. Validation that belongs to a later step's data (step 4's `EnhancementLevel`) may move into `LoadCharacter`.

| Step | Action | Error path |
|------|--------|-----------|
| 1 | Validate `CharacterID != CharacterID.Invalid` | Return `CorruptRecord` |
| 2 | Fetch record; verify `AccountID` FK matches `ownerAccountID` | `CharacterNotFound` or `AccountMismatch` |
| 3 | Pre-validate the record before any write: Level ∈ [1, 60]; Experience ≥ 0; HeldFreePoints ≥ 0; STR/DEX/VIT/INT ∈ [1, 999]; MaxHP/MaxMP ∈ [1, 99999]; AttackPower/Defense/MagicDefense ≥ 0; all float stats > 0 and finite; `GoldBalance` ≤ `GOLD_CAP`; `CurrentHP` and `CurrentMP` not NaN; the record's `CharacterID` equals the requested one. If any check fails → return `CorruptRecord` without any write. Then (in `ApplyLoadedRecord`) restore the base fields through their owners: the 11 int stats via `SetBaseStat`, the 5 float stats via `SetBaseStatFloat`, `HeldFreePoints` via Leveling's `RegisterPlayerClassType` then `RestoreLevelingState` (no `StatID` exists for it). `CurrentHP` / `CurrentMP` are written at step 8, not here. *(Corrected 2026-10-15: 19 restored fields, not 20; `SetBaseStat` never rejects, so that error path is removed.)* | `CorruptRecord` if validation fails |
| 4 | Re-register equipment modifiers: for each occupied GearSlot, validate `slot.EnhancementLevel ≤ MAX_ENHANCEMENT_LEVEL (10)` first — if violated, return `CorruptRecord` (out-of-range level must not reach IEnhancementBonusProvider). Then call `TryGetItem()` on Item Database, `GetFlatBonus()` / `GetElementalBonus()` on IEnhancementBonusProvider, `AddEquipmentModifier()`. On ItemDatabaseMiss: remove slot, log alert, set Code = `ItemDatabaseMiss`, continue. *(2026-10-28, Story 005 readiness: an empty slot with a non-zero level is also `CorruptRecord`; both level checks run in `LoadCharacter`. The Equipment System does the rest — `ApplyLoadedRecord` calls `UnregisterCharacter`, `RegisterCharacter(charId, entityId)`, then `RestoreSlots` (CR-EQS-15), which logs each dropped slot. A slot whose item belongs to another gear slot is dropped the same way and also gives `ItemDatabaseMiss`. The caller admits the player on `ItemDatabaseMiss`.)* | `CorruptRecord` on invalid EnhancementLevel. ItemDatabaseMiss is non-blocking (load continues). |
| 5 | Restore inventory: build an `InventorySnapshot` from the 20 slots, counts and enhancement levels (dense-to-sparse translation: iterate slots 0–19, skip slots where ItemID = ItemID.Invalid; each entry is `{SlotIndex, ItemId, Quantity, EnhancementLevel}`) and call `Inventory.ImportSnapshot(charId, snapshot)`. If it returns `false` (Item Database not ready) the load **fails** — retry or reject the login; a refused import must never be treated as an empty inventory (inventory-system.md Persistence and Load Edge Cases). | `InventoryNotRestored` (2026-10-15); nothing after this step is written; the caller discards the entity |
| 5b | *(Added 2026-11-30, `design/quick-specs/action-bar-layout-save-2026-11-30.md` rule 2.)* Restore the action bar layout. If `ActionBarLayout` is NULL: **first-fill** — unlocked class skills in unlock order from S1, then each distinct bag potion item (non-null `ConsumableData`, RestoreHP / RestoreMP) in the next Empty slot, HP before MP, Small → Medium → Large; `barIsExpanded = 0`. Otherwise validate each slot (Skill in `GetClassSkills(classType)`, locked allowed — combat-ui.md EC-CUI-2; Potion: item exists, `ConsumableData` non-null, RestoreHP / RestoreMP, stock not checked — consumable-use-system.md EC-10; bad `kind` / id / flag) → failing slots become Empty, warning logged. Either way mark the layout dirty so the next save writes it. | Never fails the load |
| 6 | Restore gold: write `GoldBalance` and `GoldVersion` into Currency System through its persistence seam (state restore — not `AddGold()`; no `GoldSyncEvent`). Both fields are required: `GoldBalance` for the correct balance; `GoldVersion` so the optimistic-concurrency counter continues across sessions. | |
| 7 | AtCap: no call. Leveling keeps no at-cap flag; it derives at-cap from `GetBaseStat(Level) == 60`, written at step 3 (no formula re-evaluation, no level-up events). *(Corrected 2026-10-15.)* | |
| 8 | Write `CurrentHP` / `CurrentMP` through `SetCurrentHP` / `SetCurrentMP` — here, not at step 3, because those setters clamp to the **effective** maximum, final only after step 4. **Dead-on-load correction (EC-DR-2, death-and-respawn.md):** if `savedCurrentHP <= 0`, write the effective MaxHP instead — a player whose session TTL expired during a Death & Respawn DEAD state must load alive, not dead. The setters clamp `CurrentHP` to `[0, MaxHP]` and `CurrentMP` to `[0, MaxMP]` (F-CP-4). | |
| 9 | *Removed 2026-10-15:* the gold seed (`GoldVersion`) reaches the client in the session handshake (`networking-session.md` CR-NET-6, `SessionHandshakeData`), not as a `GoldSyncEvent` from the load. | |
| 10 | *Removed 2026-10-15:* the stat baseline reaches the client through the session handshake / `SessionReady` flow (`networking-core.md` session-ready row), not from the load. | |
| 11 | `LoadCharacter` returns `CharacterLoadResult { Code, LastZoneID, Record }` — `Code` is the outcome of steps 1–3. `ApplyLoadedRecord` returns the outcome of steps 4–8 (`Success`, `ItemDatabaseMiss` or `InventoryNotRestored`). *(2026-10-15.)* | |

**CR-CP-4 — Save Triggers**

All saves are event-driven. There is no periodic or heartbeat save.

| Trigger | Method | When |
|---------|--------|------|
| Level-up | `SaveIrreversibleOutcome(LevelUp)` | After level granted, before broadcast (CR-NET-5) |
| Enhancement result | `SaveIrreversibleOutcome(EnhancementResult)` | After enhancement applied, before broadcast |
| Respec commit | `SaveIrreversibleOutcome(RespecCommit)` | After respec applied, before broadcast |
| Item consumption | `SaveIrreversibleOutcome(ItemConsumption)` | After item consumed, before broadcast |
| Clean logout | `SaveSession(CleanLogout)` | On player-initiated logout |
| Session TTL expiry | `SaveSession(SessionTTLExpiry)` | 300s after disconnect (CR-NET-2) |
| Zone teardown — alive slot | `SaveSession(ZoneClosed)` | Zone instance entering Closed state; per-slot (CR-ZI-12 step 2) |
| Zone teardown — Dead/Respawning slot | `SaveSession(ZoneClosed, hpOverride: 0f)` | Same trigger; slot in `Dead` or `Respawning` state must persist HP=0 (CR-ZI-12 step 2) |
| Zone teardown — ghost slot (`Disconnected_SessionActive`) | No `SaveSession` call — the ghost handler applies the pre-disconnect snapshot (`networking-ghost-character-state.md` CGS-3 WAL entry, CGS-4 step 1) | Same trigger; one write per ghost, same state as a TTL expiry (CR-ZI-12 step 3; added 2026-10-22) |

Consecutive level-ups within a single tick: one atomic write for the final state after all levels are granted. No intermediate writes.

*What an irreversible save writes (2026-10-15):* `SaveIrreversibleOutcome` writes the whole record. It takes the same snapshot as `SaveSession` (CR-CP-10 steps 2–6: the 19 base fields, the gear slots, the inventory, gold balance and version, `LastZoneID`) and makes the same single `UPDATE` of all 23 persisted fields (step 7). There is no per-trigger subset. The `trigger` is recorded in the log lines and does not change which fields are written. Gold and other state gained since the last save are written with the outcome. The HP-override path does not apply: `CurrentHP` is read from Character Stats.

**CR-CP-5 — SaveIrreversibleOutcome Failure Protocol**

If `SaveIrreversibleOutcome` returns any non-Success code:
1. Do **not** broadcast the outcome to the client.
2. Signal the calling system to revert its in-memory mutations (**caller-owns rollback**):
   - **Leveling System**: reverts `Level`, `Experience`, and any derived stat changes back to pre-level-up values.
   - **Enhancement System**: restores the bag (enhancement-system.md CR-ENH-15 Rollback) — reverts the bag item's `EnhancementLevel` after a success outcome, or re-inserts the destroyed item at its previous level after a destruction outcome, and restores the consumed scroll.
   - **Item Consumption System**: reverts inventory slot changes.
   - **Respec System (RespecCommit)**: reverts stat changes AND issues a compensating `AddGold(amount, GoldTransactionReason.RespecRefund)` to refund the gold debit. The compensating `AddGold()` call must occur before the disconnect is issued.
3. Disconnect the client (`DisconnectReason.Other` — see OQ-CP-1 to promote to `PersistenceFailure`).
4. Fire a critical infrastructure alert.
5. **Preserve the session's rolled-back in-memory state for `SESSION_TTL_SECONDS`.** Do NOT tear down the session immediately. When the TTL fires, `SaveSession(SessionTTLExpiry)` writes the rolled-back state normally, protecting mid-session gold and other non-irreversible session state. The client is disconnected; the server session remains in the Loaded state until TTL expiry.

This protocol applies exclusively to `SaveIrreversibleOutcome` failures. `SaveSession` failures are governed by CR-CP-11.

**CR-CP-6 — Atomicity and Optimistic Concurrency**

Every save is a single database transaction. `SaveVersion` is incremented by 1 on every write. The `UPDATE` statement includes a `WHERE SaveVersion = <expected>` clause. If the update affects zero rows (version mismatch or record deleted), return `ConcurrencyConflict`. No partial writes; no retries on concurrency conflict.

`ConcurrencyConflict` log severity depends on the triggering method:
- `SaveIrreversibleOutcome` → `ConcurrencyConflict`: log a **CRITICAL** error and abort the session. No expected same-session double-call scenario exists for irreversible commits — this indicates an unexpected external write or a persistence layer bug.
- `SaveSession` → `ConcurrencyConflict`: log a **WARNING**. The clean-logout + TTL double-call race (EC-CP-4) is the expected cause; character data is not corrupted.

*Version after an unknown outcome (2026-10-15, ADR-011 Decision 2):* a write that ends in `DatabaseError` after its store update started (a timeout, a cancel, or a store fault) may or may not have committed. The service then marks the character's version as unknown and does not advance it. At its turn in the CR-CP-7 queue, the next write for that character first fetches the stored `SaveVersion`, uses it as the expected version, and logs one WARNING. A successful write clears the mark. If the fetch fails, the write returns `DatabaseError`, writes nothing, and the mark stays. A `ConcurrencyConflict` does not set the mark: the store answered, and the conflict stands. If the timed-out command is still running when the next write fetches, the database row lock makes the next update wait and then match zero rows. That update returns `ConcurrencyConflict`, and the committed state is kept. This is acceptable because a character has one writer, the zone process holding its session (ADR-007).

**CR-CP-7 — Concurrent Save Invariant**

At most one in-flight save per `CharacterID` at any moment. A second save call while one is in flight is queued, never executed in parallel. This is enforced by the persistence layer; callers do not need to coordinate.

*Snapshot and version (2026-10-15, ADR-011 Decision 3):* every save copies what it needs from live game state on the tick thread **before** entering the queue; a queued write never reads live state at its turn. Which `SaveVersion` a queued write expects depends on the method: `SaveSession` takes it at call time, so a second `SaveSession` queued behind the first conflicts (EC-CP-4, WARNING per CR-CP-6); `SaveIrreversibleOutcome` reads the latest version at its turn, so two irreversible writes give N + 1 then N + 2 (AC-CP-21). The service holds each loaded character's current `SaveVersion` and advances it after every successful write. A session-end save (clean logout, TTL expiry) is started only when the character's mutation gate is open; one requested while an irreversible write is in flight waits for the gate to open and then takes its snapshot, so it neither conflicts with that write nor stores an outcome the write later rolls back (ADR-011 Decision 4; 2026-10-16, Character Persistence Story 017).

**CR-CP-8 — CHARACTER_LOAD_TIMEOUT_SECONDS = 10**

`LoadCharacter` receives a `CancellationToken` that fires after 10 seconds. This is less than the networking layer's `CONNECTING_TIMEOUT_SECONDS` (30s), so a load timeout is surfaced to the auth layer before the connection itself times out.

**CR-CP-9 — CreateStub**

`CreateStub` writes a complete Level 1 record at registration. No special path in `LoadCharacter` for first-login — all records are loaded uniformly.

Stub default values (all classes identical at Level 1):

| Field | Value |
|-------|-------|
| Level | 1 |
| Experience | 0 |
| HeldFreePoints | 0 |
| STR / DEX / VIT / INT | 10 each |
| MaxHP | 400 |
| MaxMP | 220 |
| AttackPower | 30 |
| Defense | 20 |
| MagicDefense | 4 |
| CritChance | 0.065 |
| CritMultiplier | 1.5 |
| AttackRange | 3.0 |
| AttackSpeedMultiplier | 1.030 |
| MovementSpeed | 5.0 |
| CurrentHP | 400 |
| CurrentMP | 220 |
| GoldBalance | 0 |
| GoldVersion | 0 |
| LastZoneID | 0 |
| GearSlots | All empty |
| InventorySlots | All empty |
| SaveVersion | 0 |

`LastZoneID = 0` (`ZoneID.Invalid`) is the valid **first-login sentinel**. `CharacterLoadResult.LastZoneID = 0` signals Zone Instancing to place the character in the designated starting zone rather than restoring to a prior zone. Zone Instancing must handle this case explicitly (tracked as a dependency constraint on the Zone Instancing GDD).

**CR-CP-10 — SaveSession Step Sequence**

Executed by `SaveSession` in this exact order. Steps 2–6 gather in-memory state; step 7 commits atomically. *(Reordered 2026-10-15, ADR-011 Decision 3: steps 2–6 and the expected `SaveVersion` are read first, on the tick thread; only then does the write take its place in the queue of step 1 — see CR-CP-7.)* `SaveIrreversibleOutcome` runs steps 2–7 the same way (CR-CP-4). It differs in three places: the expected version is read at its turn (CR-CP-7), a conflict is CRITICAL (CR-CP-6), and failures go to CR-CP-5 instead of steps 9–10.

| Step | Action | Error path |
|------|--------|-----------|
| 1 | Take the per-`CharacterID` save slot (CR-CP-7 queue invariant — at-most-one write in flight), **after** steps 2–6 have been read (2026-10-15) | Waits if a save is already in flight |
| 2 | Read the base fields from their owners: the 11 int stats with `GetBaseStat()`, the 5 float stats with `GetBaseStatFloat()`, `CurrentHP` / `CurrentMP` with `GetCurrentHP()` / `GetCurrentMP()`, `HeldFreePoints` with Leveling's `GetLevelingState()` (corrected 2026-10-15 — 19 fields through four getters, not 20 `GetBaseStat()` calls). **HP-override path:** if the HP-override overload was called, replace the `CurrentHP` value read from Character Stats with `hpOverride` before step 7. `CurrentMP` is read normally from Character Stats regardless. | — |
| 3 | Read GearSlots: for each of the 7 slots, `{ItemID, EnhancementLevel}` (explicitly excludes `IsTransitioning`). *From Story 005 (2026-10-28): read from `IEquipmentService.ExportSlots(charId)`, the live slots, so a slot dropped at load is written empty. (2026-10-15 to 2026-10-28 the slots kept from the load were written back unchanged.)* | — |
| 4 | Read InventorySlots, InventoryItemCounts and InventoryEnhancementLevels: call `Inventory.ExportSnapshot(charId)` and expand its entries `{SlotIndex, ItemId, Quantity, EnhancementLevel}` into the 20-slot dense layout; slots absent from the snapshot are written as empty (`ItemID.Invalid`, count = 0, level = 0). When the session's resources are released after the save (clean logout or TTL expiry), call `Inventory.UnregisterCharacter(charId)`. | Updated 2026-10-01 |
| 5 | Read `GoldBalance` and `GoldVersion` from Currency System through its persistence seam (`TryGetState(CharacterID, out balance, out version)`; `GetBalance` returns the balance only — corrected 2026-10-15). A character Currency has no state for fails the save with `DatabaseError` and nothing written. | `DatabaseError` |
| 6 | Read `LastZoneID` from Zone Instancing for the character's current zone | — |
| 7 | Write DB transaction: `UPDATE` character record with all ~~23~~ 24 persisted fields (incl. the in-memory `ActionBarLayout`, read with steps 2–6 — added 2026-11-30, quick spec action-bar-layout-save); include `LastSavedAtUtc = UtcNow`, `SaveVersion = SaveVersion + 1`; predicate: `WHERE CharacterID = @id AND SaveVersion = @expected` | 0 rows affected → `ConcurrencyConflict` (CR-CP-6). DB error → `DatabaseError`. |
| 8 | On `ConcurrencyConflict`: log per CR-CP-6 severity rule; return `ConcurrencyConflict` to caller | See EC-CP-4 for the expected double-call race |
| 9 | On `DatabaseError` from `SaveSession(CleanLogout)`: log critical error; return `DatabaseError` to the auth/logout layer. The client may retry logout or receive an error response. The session is **not** torn down immediately. | — |
| 10 | On `DatabaseError` from `SaveSession(SessionTTLExpiry)`: log critical error; release session resources regardless (client already disconnected). | — |
| 11 | On `Success`: release save slot; return `Success` | — |

**CR-CP-11 — Save Failure Protocol Authority**

CR-CP-5 (caller-rollback + session-preservation + disconnect) applies **exclusively** to `SaveIrreversibleOutcome` failures. `SaveSession` failures do NOT trigger CR-CP-5. This aligns with `networking-core.md` CR-NET-5.5, which governs retry policy for non-irreversible save failures.

| Failure path | Protocol |
|---|---|
| `SaveIrreversibleOutcome` → non-Success | CR-CP-5: caller rollback → client disconnect → critical alert → session preserved for TTL |
| `SaveSession(CleanLogout)` → non-Success | Log critical error; return `DatabaseError` to caller. Client may retry logout. Character Persistence does not issue disconnect. |
| `SaveSession(SessionTTLExpiry)` → non-Success | Log critical error; release session resources regardless. Client already disconnected. |
| `SaveSession(ZoneClosed[, hpOverride])` → non-Success | Log critical error; Zone Instancing continues teardown (slot released regardless — zone is closing). Client already disconnected or connection will be closed by `ZoneSessionEnded`. Character Persistence does not block zone teardown on save failure. |

**CR-CP-12 — PendingPurchase Storage and Lifecycle** *(propagated from ADR-001 Decision 2–4, 2026-06-27)*

`PendingPurchase` records are stored in a dedicated `pending_purchases` table in the same PostgreSQL database as `character_records` (ADR-006 Decision 3). They are **not** part of the character record schema (CR-CP-2) and are not read or written by `LoadCharacter`, `SaveSession`, or `SaveIrreversibleOutcome`.

**Gold authority (ADR-001 Amendment A2, 2026-10-26).** During a session the Currency System's in-memory balance is the authority. The purchase methods never compute a debit or a credit: the caller passes the in-memory `goldBalance` and `goldVersion`, and the store writes them as absolute values on `character_records` without advancing `save_version`, so the next `SaveSession` writes the same values.

`BeginPurchase(charId, record, goldBalance, goldVersion)` is the only write path that shares a database transaction with another system: the `pending_purchases` INSERT (state `GoldDebited`, store-generated id) and the UPDATE of `character_records.gold_balance` and `gold_version` execute atomically in a single `NpgsqlTransaction` — both or neither. The caller has already debited in memory with `TrySpendGold` (the authoritative funds check; `npc-shop.md` CR-SHOP-5 step 9d) and passes the values after it; if `BeginPurchase` fails, the caller restores memory with `AddGold(charId, totalCost, CompensatingRefund)`. The store does not check the balance and does not return `InsufficientGold` or `ConcurrencyConflict`; an unknown character returns `DatabaseError` and writes nothing.

`LoadOutstandingPurchases` returns all records with `state = GoldDebited` for a given `charId` (an empty list when there is none). This is called during the reconnect reconciliation step (CR-NET-6.4 step 2 in `networking-session.md`) to refund any purchases whose item-grant step did not complete before a server crash or session expiry. Each outstanding record is resolved by a refund (below).

`CompletePurchase(purchaseId)` is called on successful `PickupRequest` — it deletes the record. No gold is written.

`RefundPurchase(purchaseId, charId, goldBalance, goldVersion)` is called on `PickupRequest` failure (ADR-001 Decision 3) or on reconnect reconciliation — it deletes the record and writes the given balance and version in one transaction. The caller runs it **before** crediting memory: it computes `goldBalance` = cap-safe (F-CS-1) in-memory balance + `totalCost` and `goldVersion` = in-memory version + 1, and calls `AddGold(charId, totalCost, CompensatingRefund)` only after `RefundPurchase` returns `Success`, so a failed refund leaves the record outstanding and is refunded exactly once later. No record is ever stored as `Refunded` or `Completed`.

Both `CompletePurchase(purchaseId, charId)` and `RefundPurchase` are idempotent on missing `purchaseId` (record already deleted by a prior reconciliation) — they return `Success` without error; an id that belongs to another character returns `CharacterNotFound` and changes nothing. `BeginPurchase` is idempotent on `(charId, RequestId)`: an outstanding record with the same `RequestId` is returned (`Success`, its id) and nothing is written.

**Ordering and unknown outcomes (ADR-001 A2 addendum, 2026-10-26).** The three purchase writes run through the per-character write queue (CR-CP-7) so they are ordered with `SaveSession` / `SaveIrreversibleOutcome`; `LoadOutstandingPurchases` is not queued. A write whose store call started and then timed out or was cancelled in flight returns `OutcomeUnknown`: the caller does not compensate and retries the same call with the same arguments until a definite result. A call that never reached the store, or a store fault, returns `DatabaseError` (nothing applied).

### States and Transitions

A character record passes through the following lifecycle states on the server:

| State | Meaning |
|-------|---------|
| **Stub** | Record written by `CreateStub` at registration; never loaded into a live session |
| **Unloaded** | Record exists in DB; no active server session holds it |
| **Loading** | `LoadCharacter` in progress; no client traffic yet |
| **Loaded** | Character active in a session; reads and writes are live |
| **Saving (Partial)** | `SaveIrreversibleOutcome` in flight; session continues after write completes |
| **Saving (Full)** | `SaveSession` in flight; session ends after write completes |

| From | To | Trigger |
|------|----|---------|
| — | Stub | Registration (`CreateStub`) |
| Stub | Unloaded | Automatic (Stub and Unloaded are equivalent for load purposes) |
| Unloaded | Loading | Auth success → `LoadCharacter` called |
| Loading | Loaded | `LoadCharacter` returns `Success` |
| Loading | Unloaded | `LoadCharacter` returns any non-Success code |
| Loaded | Saving (Partial) | Irreversible outcome event |
| Saving (Partial) | Loaded | `SaveIrreversibleOutcome` returns `Success` |
| Saving (Partial) | Loaded (client disconnected) | `SaveIrreversibleOutcome` fails → caller rollback + client disconnect; session preserved in memory for SESSION_TTL_SECONDS |
| Loaded (client disconnected) | Saving (Full) | `SessionTTLExpiry` fires after SESSION_TTL_SECONDS |
| Loaded | Saving (Full) | Clean logout or SessionTTLExpiry |
| Saving (Full) | Unloaded | `SaveSession` completes (Success or failure) |

### Interactions with Other Systems

| System | Direction | Contract |
|--------|-----------|---------|
| **Authentication** | Upstream caller | Calls `LoadCharacter` on Auth_Success, then — from its tick completion callback — `ApplyLoadedRecord(entityId, result.Record)` with an `EntityID` it allocates, discarding the entity on any code other than `Success` / `ItemDatabaseMiss`; calls `CreateStub` at registration (CR-AUTH-8 step 6). The client receives gold and stats through the session handshake, not from the load (2026-10-15) |
| **Character Stats** | Downstream | Load: `SetBaseStat()` for the 11 int stats and `SetBaseStatFloat()` for the 5 float stats (step 3); `SetCurrentHP()` / `SetCurrentMP()` (step 8). Save: the matching getters (`GetBaseStat`, `GetBaseStatFloat`, `GetCurrentHP`, `GetCurrentMP`). Must not call `GetEffectiveStat()` — persists base values only. Keyed by `EntityID`: the caller allocates it at load; the service keeps `CharacterID → EntityID` for the session (corrected 2026-10-15) |
| **Equipment System** | Downstream | Load: calls `AddEquipmentModifier()` per occupied slot after stat init (step 4). Save: reads the 7 slots from `ExportSlots()` (CR-EQS-15; 2026-10-28 — before that the slots kept from the load were written back). Load step 4 goes through `RegisterCharacter()` + `RestoreSlots()`, which make the `AddEquipmentModifier()` calls |
| **Item Database** | Downstream | Load: calls `TryGetItem(ItemID)` to resolve each occupied gear slot for modifier re-registration |
| **IEnhancementBonusProvider** | Downstream | Load: calls `GetFlatBonus(level, baseFlatBonus, gearTier)` and `GetElementalBonus(level, baseElementalDamage, gearTier, isWeapon)` per slot during equipment re-registration (signatures per enhancement-system.md, corrected 2026-10-01) |
| **Inventory System** | Downstream | Load: `ImportSnapshot(charId, snapshot)` — item, count and enhancement level per slot (state restore; fires no events). Save: `ExportSnapshot(charId)`. Session release: `UnregisterCharacter(charId)` |
| **Currency System** | Downstream | Through its persistence seam (2026-10-15). Load: restores `GoldBalance` and `GoldVersion` (state restore, not `AddGold()`; no `GoldSyncEvent` — the session handshake delivers the gold seed). Save: reads balance and version |
| **Leveling System** | Downstream | Load: `RegisterPlayerClassType` then `RestoreLevelingState` for `HeldFreePoints` (step 3); at-cap needs no call — it is derived from `Level == 60` (step 7, corrected 2026-10-15). Save: `GetLevelingState` for `HeldFreePoints`. Save trigger: `LevelUp` irreversible outcome fires after level is granted |
| **Networking Core** | Upstream trigger | CR-NET-2: session TTL expiry triggers `SaveSession(SessionTTLExpiry)`. CR-NET-5: irreversible outcome events trigger `SaveIrreversibleOutcome` before any broadcast |
| **Zone Instancing** | Bidirectional | Downstream consumer: receives `LastZoneID` from `CharacterLoadResult` for zone placement. Upstream caller: calls `SaveSession(ZoneClosed)` per slot during zone teardown (CR-ZI-12 step 2); calls `SaveSession(ZoneClosed, hpOverride: 0f)` for Dead/Respawning slots |
| **NPC Shop** | Upstream caller | Calls `BeginPurchase` (atomic PendingPurchase INSERT + gold debit), `CompletePurchase` (PickupRequest success), `RefundPurchase` (PickupRequest failure). Reconnect reconciliation calls `LoadOutstandingPurchases` + `RefundPurchase` per outstanding record (ADR-001 Decisions 2–4; CR-CP-12; `networking-session.md` CR-NET-6.4 step 2) |

## Formulas

**F-CP-1 — Load Timeout Budget**

`CHARACTER_LOAD_TIMEOUT_SECONDS = 10`

This value is a sub-budget of the networking layer's connection timeout:

`CHARACTER_LOAD_TIMEOUT_SECONDS (10) < CONNECTING_TIMEOUT_SECONDS (30)`

This guarantees the persistence layer surfaces a timeout before the connection layer drops the client, allowing a clean `LoadCharacter` failure path (return `DatabaseError`, auth layer rejects login gracefully) rather than a silent connection drop.

**F-CP-2 — SaveVersion Increment**

On every successful write:

`SaveVersion_new = SaveVersion_current + 1`

Write predicate: `UPDATE … WHERE CharacterID = @id AND SaveVersion = @expected`. If rows affected = 0 → `ConcurrencyConflict`.

`SaveVersion` is a monotonically increasing uint. Overflow at `uint.MaxValue` (4,294,967,295) wraps to 0; a character would require ~4.3 billion saves for this to occur (accepted for the optimistic-concurrency purpose only). **`SaveVersion` MUST NOT be used by monitoring, log correlation, or event ordering systems as a monotonic sequence number** — `LastSavedAtUtc` is the correct ordering field for audit trail purposes. The monotonic increase guarantee does not survive wrap events.

**F-CP-3 — Stub Level-1 Base Stats**

Pre-computed constants — no formula; these are the canonical L1 values for all classes. Source: Character Stats GDD (L1 spawn values). Owned by Character Stats; Character Persistence stores them verbatim.

| Stat | Value | Type |
|------|-------|------|
| MaxHP | 400 | int |
| MaxMP | 220 | int |
| AttackPower | 30 | int |
| Defense | 20 | int |
| MagicDefense | 4 | int |
| CritChance | 0.065 | float |
| CritMultiplier | 1.5 | float |
| AttackRange | 3.0 | float |
| AttackSpeedMultiplier | 1.030 | float |
| MovementSpeed | 5.0 | float |
| CurrentHP (initial) | 400.0 | float |
| CurrentMP (initial) | 220.0 | float |
| STR / DEX / VIT / INT | 10 each | int |

**F-CP-4 — CurrentHP/MP Clamp on Load**

```
RestoredHP = clamp(saved_CurrentHP, 0, computed_MaxHP)
RestoredMP = clamp(saved_CurrentMP, 0, computed_MaxMP)
```

Applied at load step 8, after equipment modifiers are re-registered (step 4) so `MaxHP`/`MaxMP` reflect equipment bonuses. A `MaxHP` reduced by an item removal clamps the restored HP down without error.

Example: `saved_CurrentHP = 650`, `computed_MaxHP = 500` (after ItemDatabaseMiss removed a slot) → `RestoredHP = 500`.

## Edge Cases

**EC-CP-1 — ItemDatabaseMiss on Load**

A gear slot references an ItemID that no longer exists in the Item Database (item deleted post-ship, data corruption, migration error).

*What happens*: The slot is removed from the in-memory record (the DB record is corrected on the next save). Load continues without interruption. `CharacterLoadResult.Code` is set to `ItemDatabaseMiss`. A critical alert is logged (by the Equipment System's `RestoreSlots`, one `Debug.LogError` per slot — 2026-10-28). The code is returned by `ApplyLoadedRecord` (CR-CP-3 split, 2026-10-15). The character logs in without the missing item equipped; HP/MP are clamped to the now-lower effective MaxHP/MaxMP via F-CP-4.

*Bag items (2026-11-04, Character Persistence Story 020)*: a bag entry whose `ItemID` the Item Database does not know follows the same rule. The Inventory System's `ImportSnapshot` leaves that slot empty and logs one warning; the load continues and the code is not changed. The next save writes the bag without it, so the stored record is corrected (item-database.md EC-20: callers clean up stale references). Because a zone with no item database would treat every item this way, a zone server without one fails startup at S5 instead of starting (ADR-009 Amendment 1).

*What does not happen*: The load is not aborted. The client is not disconnected. No player-facing error is surfaced at this stage.

**EC-CP-2 — CurrentHP Exceeds MaxHP on Load**

Saved `CurrentHP` is greater than `computed_MaxHP` after equipment re-registration (e.g., a bonus item was removed from the DB since last save).

*What happens*: F-CP-4 clamp is applied at step 8: `RestoredHP = clamp(saved_CurrentHP, 0, computed_MaxHP)`. The character loads with full HP relative to their new max. No error, no alert. The clamp is always applied — not only on mismatch.

**EC-CP-3 — IsTransitioning Flag Set at Disconnect**

A player disconnects while `IsTransitioning` is true in the Equipment System (a merge or equip operation mid-flight).

*What happens*: `IsTransitioning` is not persisted (CR-CP-2). On `SaveSession(SessionTTLExpiry)` after the 300s TTL, the in-memory record is written. If the Equipment System's transaction completed before disconnect, the state is consistent and writes correctly. If the transaction did not complete, the Equipment System's rollback path (CR-EQS-14) restored pre-operation state — also correct to save. Character Persistence does not inspect `IsTransitioning`; the Equipment System owns that invariant.

**EC-CP-4 — Duplicate SaveSession Call**

`SaveSession` is called twice for the same `CharacterID` (e.g., clean logout and session TTL both fire within the 300-second window).

*What happens*: The second call hits the optimistic concurrency check. The first write incremented `SaveVersion`; the second write's `WHERE SaveVersion = @expected` predicate matches zero rows and returns `ConcurrencyConflict`. This is logged as a warning (not a critical error — this race is expected). Character data is not corrupted; the first write captured the correct final state.

**EC-CP-5 — SaveIrreversibleOutcome Failure**

The DB write for an irreversible outcome fails or times out.

*What happens*: Per CR-CP-5 — the outcome is not broadcast. The **calling system reverts its own in-memory mutations** (caller-owns rollback). For `RespecCommit`: the caller also issues a compensating `AddGold()` to refund the gold debit before disconnect. The client is disconnected (`DisconnectReason.Other`). A critical infrastructure alert fires. The server **preserves the session's rolled-back in-memory state for `SESSION_TTL_SECONDS`** — it does not tear down the session immediately. When the TTL fires, `SaveSession(SessionTTLExpiry)` writes the rolled-back state to DB, protecting mid-session gold and other non-irreversible session state accumulated before the failed outcome. The DB record reflects the state before the failed outcome. On re-authentication, the character loads from the last successfully written state; the outcome is absent as if it never occurred. No duplication; no phantom progress. *A timeout that did commit (2026-10-15):* the outcome is unknown, so the service re-reads the version before the next write (CR-CP-6). The TTL save then writes the rolled-back state over the committed one, and the database again holds the state from before the failed outcome.

*What does not happen*: The outcome is never broadcast before the write succeeds. The Commit-Before-Broadcast rule (CR-NET-5) is the mechanical guarantee of this invariant. The session is not immediately torn down — the 300s TTL save still fires.

## Dependencies

**Upstream — Systems that call into Character Persistence**

| System | What it calls | When |
|--------|--------------|------|
| **Authentication** | `LoadCharacter`, `CreateStub` | On Auth_Success; on account registration |
| **Networking Core** | Triggers `SaveIrreversibleOutcome` (CR-NET-5); triggers `SaveSession` (CR-NET-2) | On irreversible outcomes; on session TTL expiry |
| **Zone Instancing** | `SaveSession(ZoneClosed)` and `SaveSession(ZoneClosed, hpOverride)` | Per slot during zone teardown (CR-ZI-12 step 2) |

**Downstream — Systems Character Persistence calls into**

| System | What Character Persistence calls | GDD |
|--------|----------------------------------|-----|
| **Character Stats** | `SetBaseStat()` on load; `GetBaseStat()` on save | character-stats.md |
| **Equipment System** | `AddEquipmentModifier()` on load | equipment-system.md |
| **Item Database** | `TryGetItem(ItemID)` on load | item-database.md |
| **IEnhancementBonusProvider** | `GetFlatBonus()`, `GetElementalBonus()` on load | enhancement-system.md |
| **Inventory System** | `ImportSnapshot` on load; `ExportSnapshot` on save; `UnregisterCharacter` on session release — item, count and enhancement level per slot | inventory-system.md |
| **Currency System** | Direct GoldBalance write on load; `GoldSyncEvent` emit; direct GoldBalance read on save | currency-system.md |
| **Leveling System** | At-cap notification on load if `Level == 60` | leveling-system.md |

**Downstream consumers (receive output)**

| System | What it receives | When |
|--------|-----------------|------|
| **Zone Instancing** | `CharacterLoadResult.LastZoneID` | After `LoadCharacter` returns `Success` |
| **Consumable Use System** / **Combat UI** | Potion cooldowns are not persisted. *(2026-11-30:)* the action bar layout (skills and potions) is field 24 `ActionBarLayout`, loaded, validated or first-filled and sent to the client per `design/quick-specs/action-bar-layout-save-2026-11-30.md`. Earlier note: Hotbar assignments are not yet in the save schema (deferred with the hotbar UI, Consumable Use epic D2, 2026-11-26). *(2026-11-30: no separate hotbar — potion bindings, like skills, live in the Combat UI `SkillBarLayout` (8 × `{ kind, id }` + `barIsExpanded`, `combat-ui.md` CR-CUI-15); its save message and field are designed in `design/ux/action-bar.md` OQ-AB-2.)* | — |
| **Death & Respawn** | In-session respawn restores character HP/position via Death & Respawn system directly in memory — `LoadCharacter` is **NOT** called on respawn (the character is already loaded in server memory). `SaveIrreversibleOutcome` is not triggered by death. Character Persistence is only invoked at login (`LoadCharacter`) and session end (`SaveSession`). | Not yet authored (#7) — must enforce this contract |

**Bidirectional verification status**

- Authentication — references Character Persistence (CR-AUTH-8) ✓
- Networking Core — references Character Persistence (CR-NET-2, CR-NET-5) ✓
- Zone Instancing — calls `LoadCharacter` on entry; calls `SaveSession(ZoneClosed[, hpOverride])` on teardown (CR-ZI-12); receives `LastZoneID` ✓ (OQ-ZI-6 resolved 2026-05-29)
- Character Stats, Equipment System, Inventory System, Currency System, Leveling System — must be verified for reverse reference before implementation
- Death & Respawn — not yet authored; must include Character Persistence when designed

## Tuning Knobs

| Knob | Current Value | Safe Range | Effect |
|------|--------------|------------|--------|
| `CHARACTER_LOAD_TIMEOUT_SECONDS` | 10 | 5–25 | How long `LoadCharacter` waits for the DB before returning `DatabaseError`. **Must stay below `CONNECTING_TIMEOUT_SECONDS` (30s)** — exceeding it makes a DB timeout look like a connection timeout to the client. Lower values surface DB failures faster at the cost of rejecting slow-but-valid loads during DB load spikes. |
| `SESSION_TTL_SECONDS` | 300 | 60–600 | Time the server preserves a disconnected session before firing `SaveSession(SessionTTLExpiry)` and releasing resources. Owned by Networking Core (CR-NET-2) — listed here for cross-reference only. Lower values reduce server memory pressure; higher values allow seamless reconnect at the cost of holding resources longer. |

`SaveVersion` overflow at `uint.MaxValue` is an accepted behavior (F-CP-2), not a tunable knob.

## Visual/Audio Requirements

None. Character Persistence is server-side infrastructure. It produces no visual or audio output. Client-side feedback for load state (connecting screen, etc.) belongs to the UI layer and is out of scope for this system.

## UI Requirements

None. Character Persistence exposes no UI surface. The `CharacterLoadResult.Code` field is available to the auth/login flow for mapping to player-facing error messages, but the message text and display logic belong to the UI system.

## Acceptance Criteria

**Load Sequence**

| ID | Scenario | Pass condition |
|----|----------|---------------|
| AC-CP-1 | `LoadCharacter` called with valid `CharacterID` and matching `AccountID` | Returns `CharacterLoadResult { Code = Success, LastZoneID = <saved value> }` |
| AC-CP-2 | `LoadCharacter` called with `CharacterID.Invalid` | Returns `Code = CorruptRecord`; no DB query issued |
| AC-CP-3 | `LoadCharacter` called with `CharacterID` whose DB record has a different `AccountID` | Returns `Code = AccountMismatch` |
| AC-CP-4 | `LoadCharacter` called for a `CharacterID` not in the DB | Returns `Code = CharacterNotFound` |
| AC-CP-5 | `LoadCharacter` called; DB responds after 10.5 seconds (injected delay) | Returns `Code = DatabaseError` before `CONNECTING_TIMEOUT_SECONDS` (30s) elapses |
| AC-CP-6 | After `LoadCharacter` succeeds, `GetBaseStat(MaxHP)` | Returns the value stored in the DB record |
| AC-CP-7 | After `LoadCharacter` succeeds, `GetEffectiveStat(AttackPower)` | Equals `GetBaseStat(AttackPower)` + weapon flat bonus for the loaded enhancement level |
| AC-CP-8 | *Moved 2026-10-15 (CR-CP-3 step 9 removed):* after a successful load, the client receives the gold seed (balance and `GoldVersion`) | Verified by the session-handshake work (Networking / Authentication), not by Character Persistence |
| AC-CP-9 | *Moved 2026-10-15 (CR-CP-3 step 10 removed):* after a successful load, the client receives its stat baseline | Verified by the session-handshake work (Networking / Authentication), not by Character Persistence |
| AC-CP-10 | `LoadCharacter` for a character with `Level == 60` | Leveling System reports at-cap; no level-up event emitted |

**Gear slot load — step ordering**

| ID | Scenario | Pass condition |
|----|----------|---------------|
| AC-CP-11 | Character has gear in slot 0; `TryGetItem` returns the item | All of step 3's writes (11 `SetBaseStat`, 5 `SetBaseStatFloat`, `RestoreLevelingState`) complete before the first `AddEquipmentModifier` call (corrected 2026-10-15) |
| AC-CP-12 | Gear slot references an ItemID not in Item Database (injected: item deleted) | Slot removed from in-memory record; `Code = ItemDatabaseMiss`; load completes; client not disconnected |

**Save triggers**

| ID | Scenario | Pass condition |
|----|----------|---------------|
| AC-CP-13 | Level-up event fires; `SaveIrreversibleOutcome(LevelUp)` succeeds | Level-up broadcast sent only after DB write confirms success. **Test requires**: `ISavePersistence` mock with controllable Task delay — hold write open, assert no LevelUpBroadcast received on `IEventBus` mock, release write, assert LevelUpBroadcast received within one server tick. |
| AC-CP-14 | `SaveIrreversibleOutcome(LevelUp)` DB write fails (injected failure); character was at Level 10 pre-outcome | Outcome not broadcast. Caller (Leveling System) reverts: `GetBaseStat(Level)` = 10 (pre-outcome); `Experience` = pre-level-up value. `DisconnectReason.Other` sent to client. `ICriticalAlertService.AlertFired` count = 1. Session preserved in memory (not immediately torn down). `SaveSession(SessionTTLExpiry)` fires after TTL and writes rolled-back state. **Requires**: `IEventBus` mock, `ISavePersistence` fault injection, `ICriticalAlertService` spy, injectable TTL. |
| AC-CP-15 | Clean logout then re-login | `LoadCharacter` returns all 23 persisted schema fields matching pre-logout values: all 20 base stats via `GetBaseStat()`, `GoldBalance`, `GoldVersion`, `LastZoneID`, all 7 `GearSlots` (`ItemID` + `EnhancementLevel`), all 20 `InventorySlots` (`ItemID` + `Count` + `EnhancementLevel`), `CurrentHP`, `CurrentMP`. `SaveVersion` = N+1 (incremented by `SaveSession`). `CreatedAtUtc` unchanged. **Explicitly excluded from verification** (not persisted per CR-CP-2): buff modifier values, equipment modifier computed values, `PrestigeBand`, `IsTransitioning`. |
| AC-CP-16 | Session TTL expires after disconnect | `SaveSession(SessionTTLExpiry)` called; DB record's `LastSavedAtUtc` updated; `SaveVersion` incremented. **Test requires**: injectable `SESSION_TTL_SECONDS` (set to 1s, not 300s real-time wait) via `ISessionConfiguration`; injectable system clock. |
| AC-CP-17 | Two consecutive level-ups granted in one tick | One `SaveIrreversibleOutcome` call with final level; not two |
| AC-CP-27 | Enhancement result fires; `SaveIrreversibleOutcome(EnhancementResult)` succeeds | Enhancement result broadcast sent only after DB write confirms success. Verified via `IEventBus` mock + `ISavePersistence` Task delay injection (same pattern as AC-CP-13). |
| AC-CP-28 | Respec committed; `SaveIrreversibleOutcome(RespecCommit)` DB write fails (injected) | Caller (Respec/Class System) reverts stat changes. Compensating `AddGold(amount, GoldTransactionReason.RespecRefund)` called before disconnect — verify via Currency System spy that `GoldBalance` returns to pre-debit value. Outcome not broadcast. Client disconnected. Critical alert fired. |
| AC-CP-29 | Item consumed; `SaveIrreversibleOutcome(ItemConsumption)` succeeds | Item consumption broadcast sent only after DB write confirms success. Verified via `IEventBus` mock + `ISavePersistence` Task delay injection. |
| AC-CP-30 | `SaveSession(id, ZoneClosed, hpOverride: 0f, ct)` called for a character whose in-memory `CurrentHP` = 650 | DB record's `CurrentHP` = 0 after write. `CurrentMP` unchanged (reads from Character Stats normally). `SaveVersion` incremented. |
| AC-CP-31 | `SaveSession(id, ZoneClosed, ct)` (no HP override) called for a character with `CurrentHP` = 350 | DB record's `CurrentHP` = 350 (normal read from Character Stats — null-override path is identical to standard `SaveSession`). |

**Optimistic concurrency**

| ID | Scenario | Pass condition |
|----|----------|---------------|
| AC-CP-18 | `SaveSession` called; write succeeds | DB row's `SaveVersion` = previous value + 1 |
| AC-CP-19 | `SaveVersion` mismatch injected on a `SaveIrreversibleOutcome` call via direct DB row update by a separate connection before the write commits | Returns `ConcurrencyConflict`. `Logger.Critical()` called exactly once (per CR-CP-6: `SaveIrreversibleOutcome` conflict = CRITICAL). Session aborted. **Requires**: `ILogger` spy injected at construction. |
| AC-CP-20 | `SaveSession` called twice for the same `CharacterID` before first DB round-trip returns (Task delay injected on first write) | Second call returns `ConcurrencyConflict`. `Logger.Warning()` called; `Logger.Critical()` NOT called (per CR-CP-6: `SaveSession` conflict = WARNING). Character data in-memory state matches pre-first-call snapshot. **Requires**: `ILogger` spy; `ISavePersistence` mock with Task delay. |

**Concurrent save invariant**

| ID | Scenario | Pass condition |
|----|----------|---------------|
| AC-CP-21 | Two `SaveIrreversibleOutcome` calls issued for same `CharacterID`; first write is held open via injected Task delay (500ms) | Second call does not begin its DB operation until first completes — verified via `ISaveCoordinator` spy recording `(CharacterID, write-started-timestamp, write-completed-timestamp)` with no timestamp overlap. Both writes complete with SaveVersion N+1 then N+2. Zero parallel DB writes for same `CharacterID`. **Requires**: `ISaveCoordinator` spy interface defined in the persistence layer. |
| AC-CP-32 | Since the load, gold, inventory and `CurrentHP` have changed with no save; then `SaveIrreversibleOutcome(id, LevelUp, ct)` | `Success`. One store update. The stored record holds all 23 fields as they were in memory at the call: the new level, gold balance and version, inventory, HP. `SaveVersion` = N+1. *(Added 2026-10-15, CR-CP-4.)* |
| AC-CP-33 | `SaveIrreversibleOutcome` times out (injected short timeout) but the store commits it (N → N+1). The caller rolls back, then `SaveSession(id, SessionTTLExpiry, ct)` | The first call returns `DatabaseError`. The `SaveSession` returns `Success`, and the stored record holds the rolled-back in-memory state. `SaveVersion` = N+2. One WARNING for the re-read, and no CRITICAL from the second call. *(Added 2026-10-15, CR-CP-6.)* |
| AC-CP-34 | Same as AC-CP-33, but the timed-out write never commits | `SaveSession` returns `Success`, `SaveVersion` = N+1, one WARNING for the re-read. *(Added 2026-10-15, CR-CP-6.)* |

**CreateStub**

| ID | Scenario | Pass condition |
|----|----------|---------------|
| AC-CP-22 | `CreateStub` called for new AccountID/CharacterID | DB record exists; subsequent `LoadCharacter` returns `Success`; `GetBaseStat(MaxHP)` = 400, `GetBaseStat(AttackPower)` = 30, GoldBalance = 0 |
| AC-CP-23 | `LoadCharacter` called for a freshly created stub | Load proceeds identically to any other character — no special code path |

**HP/MP clamp**

| ID | Scenario | Pass condition |
|----|----------|---------------|
| AC-CP-24 | Character saved with `CurrentHP = 650`; on reload, ItemDatabaseMiss reduces computed `MaxHP` to 500 | `RestoredHP = 500`; no error |
| AC-CP-25 | Character saved with `CurrentHP = 300`, `MaxHP = 400`; no equipment changes on reload | `RestoredHP = 300` (unchanged) |

**End-to-end**

| ID | Scenario | Pass condition |
|----|----------|---------------|
| AC-CP-26 | Player closes app with a +9 weapon equipped; re-opens 8 hours later | +9 weapon present; enhancement level and gear slot assignment identical to the moment the app was closed |

## Open Questions

| ID | Question | Blocking? | Status |
|----|----------|-----------|--------|
| OQ-CP-1 | Should `DisconnectReason.PersistenceFailure` be added as a distinct disconnect code (vs. the current `DisconnectReason.Other` used in CR-CP-5)? A dedicated code would allow client telemetry to distinguish persistence failures from other disconnects, and a client-side message ("session ended — no changes to your character") would prevent player distrust after a failed enhancement attempt. | **Recommended** — escalated: player trust in the Legendary Gear pillar depends on distinguishing "server error, data safe" from a generic disconnect. | Open — target pre-launch |
| OQ-CP-2 | If the client closes between `SaveIrreversibleOutcome` DB write and broadcast delivery (e.g., app killed mid-animation after an enhancement), the player re-logs with the enhancement present but receives no celebration notification. Should the login flow or Enhancement System track whether the enhancement broadcast was acknowledged and replay it on next login? | No — Character Persistence does not own this. | Open — dependency on Enhancement System + Login UI; must be tracked in the Enhancement System GDD. |
| OQ-CP-3 | `networking-wire-protocol.md` has OQ-NC-SER-2: `SessionReady` schema is pending Character Persistence GDD fields (`currentHP`, `maxHP`, `currentMP`, `maxMP`, `level`, `heldFreePoints`, `goldBalance`, `goldVersion`). All of these are defined in CR-CP-2. | No — resolved by this GDD. | **Action required**: Update `networking-wire-protocol.md` to close OQ-NC-SER-2 before implementation begins. |
| OQ-CP-4 | Should `CreateStub` have a defined timeout constant analogous to `CHARACTER_LOAD_TIMEOUT_SECONDS`? The `CancellationToken` parameter exists but its timeout source is unspecified. If `CreateStub` hangs, registration completes from the auth side but the character record is never written. | No — auth layer's connection timeout implicitly bounds it. | Open — recommended to define explicitly (`CHARACTER_STUB_TIMEOUT_SECONDS`) before implementation. |
