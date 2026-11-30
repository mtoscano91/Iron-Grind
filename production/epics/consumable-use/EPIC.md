# Epic: Consumable Use

> **Layer**: Feature
> **GDD**: design/gdd/consumable-use-system.md
> **Architecture Module**: Consumable Use (`architecture.md` layer map, Feature), `src/ServerLogic/` (ADR-012)
> **Status**: Complete (2026-11-26)
> **Stories**: 7 created 2026-11-26 — see Stories
> **Manifest Version**: 2026-11-06

## Overview

The Consumable Use System is the server-authoritative execution layer for HP and MP potions. A client sends `UseItemRequest { requestId, itemId, quantity = 1 }`; the server checks, in GDD order, that the character is not Dead or Respawning, holds the item, is not on that EffectType's cooldown, that the item has a non-null `ConsumableData` with a RestoreHP / RestoreMP effect and a positive magnitude, and that the target pool exists (MaxHP / MaxMP > 0). It then, as one uninterruptible step, consumes one unit (`ConsumeItem`, lowest slot first), restores the resource through `ApplyRegen` / `ApplyManaRegen` (clamped, no overheal — F-CUS-1, F-CUS-2) and starts the per-EffectType cooldown from the item's authored `CooldownSeconds`. The HP and MP cooldowns are independent, are not persisted, and reset to 0 on every zone entry including a same-zone reconnect. The server answers `UseItemResult` (resource as `FloorToInt`, total bag count of the item) or `UseItemRejected { reason }`; nothing is consumed on a rejection. Requests are deduplicated on `(charId, messageType, requestId)` (ADR-001 A1) and never touch the auto-attack schedule. All magnitudes and cooldowns are Item Database data; there are no Consumable Use tuning values in code.

## Scope (user decisions 2026-11-26, `/create-epics`)

**Server only**, as with Death & Respawn, Party System and NPC Shop.

**D1 — Hotbar and client behaviour go to presentation.** The hotbar slot model (Rules 1–2), client pre-check and cooldown predict (Rule 3 Steps 1–2), the client cooldown timers, `HotbarStateChangedEvent`, toasts, the bag "Use" button state, long-press quick-picker, visuals and audio are built with the hotbar in the presentation epics, after `/ux-design` (GDD UI flag).

**D2 — Hotbar assignment persistence moves with the hotbar.** AC-CUS-17 and EC-10 assume the server saves hotbar assignments, but there is no client → server assign message in `networking-wire-protocol.md` and no hotbar field in the character save (`character-persistence.md`, ADR-006). Designing both (`/quick-design`) belongs to the presentation epic that builds the hotbar. This epic does not change the persistence schema.

> **2026-11-30 (`design/ux/action-bar.md`, user decision):** the separate hotbar no longer exists — potions bind to the Combat UI action bar's 8 slots. D1's hotbar work becomes the action bar's potion slots (`ActionSlotStateChanged` replaces `HotbarStateChangedEvent`); D2 becomes the server-side `SkillBarLayout` save for the whole bar (action-bar.md OQ-AB-2, `/quick-design` before the bar's presentation epic).

**D3 — No `lastSeenUseItemRequestId`; clear dedup on zone entry instead.** EC-12 / AC-CUS-32 seed the client counter from a handshake field that does not exist; the server → client fields belong to the undesigned `SessionReady` schema (`networking-wire-protocol.md` OQ-NC-SER-2, partially resolved 2026-11-11). As NPC Shop did for `OpenNPCInteraction`, the server clears the character's `UseItemRequest` dedup entries on zone entry and reconnect, so a client counter that restarts cannot receive a stale cached result. AC-CUS-32 waits for the `SessionReady` schema.

What already exists (built by earlier epics):

| Piece | Where |
|-------|-------|
| `HasItem(ItemID)`, `ConsumeItem(ItemID, quantity)` (lowest slot first), `ConsumeItemResult` / `ConsumeItemFailReason`, `InventoryChangedEvent` → `InventorySlotUpdate` sync | `src/ServerLogic/InventorySystem/` |
| `ApplyRegen`, `ApplyManaRegen`, `GetEffectiveStat(MaxHP / MaxMP)` | `src/ServerLogic/CharacterStats/CharacterStats.cs` |
| `ConsumableData { EffectType, EffectMagnitude, CooldownSeconds }`, `EffectType`, the 6 potion records (ItemIDs in `Assets/data/items/consumables/`); scrolls carry `ScrollData` and a null `ConsumableData` | `src/Foundation/ItemDatabase/` |
| Per-player death state (`DeathStateKind.Dead`, `Respawning`), `IPlayerDeathStateReader` | `src/ServerLogic/DeathAndRespawn/` |
| Inbound request dispatcher, irreversible-write hold (`UseItemRequest` row 9: R-OD, request, held) | ADR-014, ADR-011 |
| RPC guard chain (session-ready → rate limit → ownership), production session authority grant on admit and reconnect | `src/ServerLogic/Networking/RpcGuards/`, `GuardChainSessionAuthority` (NPC Shop Story 010) |
| Request dedup on `(charId, messageType, requestId)` for the shop | NPC Shop epic |
| Wire schemas for `UseItemRequest`, `UseItemResult`, `UseItemRejected` (design only, no codecs or IDs) | `design/gdd/networking-wire-protocol.md` §Consumable Use System |

Gaps this epic closes: no consumable can be used; the three messages have no codecs or IDs; there is no server cooldown state and no zone-entry reset.

Moved out:

| Item | Owner |
|------|-------|
| Hotbar model, assignment, quick-picker, client pre-check / predict, client cooldown timers, `HotbarStateChangedEvent`, toasts, bag Use button (Rules 1, 2, 3 Steps 1–2, 4.9 UI; EC-1, EC-2, EC-5, EC-6, EC-11, EC-13, EC-15; AC-CUS-01 to 08, 11, 13, 13b, 14, 15, 16, 20, 24, 25, 28 to 31) | Presentation epics, after `/ux-design` (D1) |
| Hotbar assignment save / load and EC-10 load validation (AC-CUS-17, 23) | Presentation epic that builds the hotbar (D2) |
| `requestId` counter seeding from the server (EC-12, AC-CUS-32) | `SessionReady` schema work (D3) |
| Visual / audio feedback (GDD Visual/Audio) | Presentation / audio epics |

## Governing ADRs

| ADR | Decision Summary | Engine Risk |
|-----|-----------------|-------------|
| ADR-001: Purchase Transaction Integrity | Amendment A1: dedup key `(charId, messageType, requestId)` for `SESSION_TTL_SECONDS`, a duplicate returns the cached `UseItemResult` without re-processing | LOW |
| ADR-006: Persistence Layer | Consumable use changes in-memory bag and HP / MP that the normal session save persists; no new table (D2) | LOW |
| ADR-011: Async Persistence and the Tick Loop | `UseItemRequest` is held while an irreversible write is in flight for the character | LOW |
| ADR-012: Server/Client Assembly Boundary | Use logic in `IronGrind.ServerLogic`; codecs in Foundation | LOW |
| ADR-014: Inbound Request Dispatch and Tick Order | `UseItemRequest` is an R-OD request handled on the tick through the dispatcher (row 9, held) | LOW |

## GDD Requirements

TR-IDs below are registered in `docs/architecture/tr-registry.yaml` (2026-11-26). No requirement needs a new ADR.

| TR-ID | Requirement | ADR Coverage |
|-------|-------------|--------------|
| TR-cus-001 | Validation in GDD order: Dead / Respawning → `CharacterDead`; `HasItem` false → `RejectedNoItem`; server EffectType cooldown active → `RejectedOnCooldown`; `ConsumableData` non-null (scrolls rejected), EffectType RestoreHP / RestoreMP, `EffectMagnitude > 0`; `GetEffectiveStat(MaxHP / MaxMP) > 0` else `RejectedInvalidTarget`; no rejection consumes an item or starts a cooldown (Rule 3 Step 4, Rule 4 note, EC-8, EC-14; AC-CUS-09, 10, 26, 27) | ADR-014 ✅ |
| TR-cus-002 | Execution as one uninterruptible step after validation: `ConsumeItem(itemId, 1)` (lowest slot first), `ApplyRegen` / `ApplyManaRegen` clamped to the max (F-CUS-1, F-CUS-2, no overheal), start the EffectType cooldown; `UseItemResult { requestId, itemId, newResourceValue = FloorToInt, newInventoryQuantity = total count of the item in the bag }` (Rule 3 Steps 5–6, Rule 6; AC-CUS-20b, 21, 22) | ADR-014 ✅ |
| TR-cus-003 | Per-character HP and MP server cooldowns, independent, set from the consumed item's `CooldownSeconds`, expired with a `<= 0` guard, not persisted, reset to 0 on every zone entry including same-zone reconnect; bag and hotbar uses share them (Rule 5, EC-7, EC-9; AC-CUS-12, 18 server side) | ADR-014 ✅ |
| TR-cus-004 | Dedup on `(charId, messageType, requestId)` for `SESSION_TTL_SECONDS`, a duplicate returns the cached result; one character's requests processed in order; held during irreversible writes; the character's `UseItemRequest` dedup entries cleared on zone entry and reconnect (D3) | ADR-001, ADR-011, ADR-014 ✅ |
| TR-cus-005 | Wire: codecs and R-OD IDs for `UseItemRequest`, `UseItemResult`, `UseItemRejected` and `UseItemRejectedReason`; routing registry and ADR-014 entries; a malformed body or `quantity ≠ 1` handled per the wire GDD | ADR-014 ✅ |
| TR-cus-006 | A potion use does not change the auto-attack schedule or toggle (Rule 7; AC-CUS-19, restated against the existing auto-attack state at readiness) | ADR-014 ✅ |
| TR-cus-007 | Zone wiring: use handler, cooldown state and zone-entry reset composed in the zone server; end-to-end check that an admitted player uses a potion and receives `UseItemResult`, the restored resource and the bag update, and that a second use within the cooldown is rejected | ADR-014 ✅ |

## Open Items for Story Readiness

1. **Message IDs.** Three new R-OD messages; `0xE18E` upward looks free in `src/Foundation/Networking/WireProtocol/`. Check every ID against the R-OD range 0xE000–0xEFFF and record them in `networking-wire-protocol.md`.
2. **Reason enum gaps.** The wire GDD's `UseItemRejectedReason` lists `CharacterDead = 0`, `RejectedOnCooldown = 1`, `RejectedNoItem = 2`, `ServerError = 255` — no `RejectedInvalidTarget` (Step 4e, EC-14, AC-CUS-27), and no named code for a Step 4(d) failure (null `ConsumableData`, wrong EffectType, magnitude 0). Amend the wire GDD at the codec story.
3. **Zone-entry hook.** There is no single ZoneEntry signal in the server. Pick the seam for the cooldown reset and dedup clear (admit in `ZoneEntryCompletion` and the token reconnect path used by `GuardChainSessionAuthority`).
4. **Cooldown clock.** ~~Decide tick-counted vs wall-clock cooldown and the injectable seam the tests use.~~ Decided 2026-11-26 (Story 002 readiness): wall clock, injected `Func<double> clockSeconds`, stored expiry compared lazily.
5. **AC-CUS-19.** It names an `IAutoAttackScheduler` with `NextFireTime` / `AttackIntervalTicks` that does not exist; restate it against the real auto-attack state.
6. **GDD housekeeping.** Verify the GDD's 6 bidirectionality rows (Inventory, Character Stats, Item Database, Character Persistence, Death & Respawn, Zone Instancing); the GDD header still says "Designed — In Review" while `systems-index.md` says Approved (lean re-review #3, 2026-06-11).
7. **Rate limit.** The GDD sets none for `UseItemRequest`; the guard chain's per-connection limit applies. Confirm at the handler story.

## Definition of Done

This epic is complete when:
- All stories are implemented, reviewed, and closed via `/story-done`
- The in-scope acceptance criteria from `design/gdd/consumable-use-system.md` are verified (AC-CUS-09, 10, 12, 18, 19, 20b, 21, 22, 26, 27, server side); the moved-out criteria are listed above
- All Logic and Integration stories have passing test files in `tests/`

## Stories

Created 2026-11-26 (lean: QL-STORY-READY skipped; QA test cases written at creation, refine at `/story-readiness`). Suggested order: 001 → 002 → 003 → 004 → 005 → 006 → 007. Open item 7 (rate limit) answered: ADR-014 cites ADR-001's 10 requests per second per character for `UseItemRequest` — Story 003 reuses `ShopRequestCache` for dedup and the limit.

| # | Story | Type | Status | ADR |
|---|-------|------|--------|-----|
| 001 | [UseItem wire messages](story-001-useitem-wire-messages.md) | Logic | Complete (2026-11-26) | ADR-014, ADR-001 A1 |
| 002 | [Per-type cooldown state](story-002-per-type-cooldown-state.md) | Logic | Complete (2026-11-26) | ADR-014 |
| 003 | [Use request — happy path and execution](story-003-use-request-happy-path.md) | Integration | Complete (2026-11-26) | ADR-001 A1, ADR-014 |
| 004 | [Use request — rejection paths and auto-attack independence](story-004-use-request-rejections-and-auto-attack.md) | Integration | Complete (2026-11-26) | ADR-014 |
| 005 | [Zone entry reset and session end](story-005-zone-entry-reset-and-session-end.md) | Integration | Complete (2026-11-26) | ADR-014, ADR-001 A1 |
| 006 | [Zone composition wiring](story-006-zone-composition-wiring.md) | Integration | Complete (2026-11-26) | ADR-014, ADR-011 |
| 007 | [End-to-end potion use](story-007-end-to-end-potion-use.md) | Integration | Complete (2026-11-26) | ADR-014, ADR-001 A1 |

## Next Step

All 7 stories Complete (2026-11-26). Follow-ups: TD-118 (zone sends no InventorySlotUpdate; AC-1 slot-update clause of Story 007 deferred), TD-119 (zone slot never set to ghost).
