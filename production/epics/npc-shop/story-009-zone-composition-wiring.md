# Story 009: Zone Composition Wiring

> **Epic**: NPC Shop
> **Status**: Complete (2026-11-25)
> **Layer**: Feature
> **Type**: Integration
> **Estimate**: 8 h
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/npc-shop.md` — CR-SHOP-3, CR-SHOP-4 (close triggers), Interactions table
**Requirement**: `TR-shop-008`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: Requests are registered on the inbound dispatcher before `Seal()` and handled in the dispatch phase; async completions run in the tick completion phase. Decision 1 table: `BuyRequest` (9 bytes) and `SellRequest` (10) are **held** during an irreversible write; `OpenNPCInteraction` (4) and `CloseNPCInteraction` (0) are not; none of the four has a rate-limited tag (a held type must not, Decision 3).

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — no engine API beyond the existing serialized `ScriptableObject` field pattern on `ZoneServerHost`.

**Control Manifest Rules (this layer)**:
- Required: one composition root (`ZoneServerComposition`); override seams for tests as the existing `*Override` pattern
- Guardrail: no per-tick allocation added by the shop

---

## Decisions (readiness 2026-11-25, user "apply all the fixes")

- **D1 In-flight source.** Neither existing structure can answer `IPurchaseInFlightQuery`: `ShopRequestCache` completes the entry when `BuyResult` is sent (before `CompletePurchase` resolves), drops it on every open (`ClearCharacter`) and on session end; `NpcShopService` keeps each `PurchaseInFlight` only inside its callbacks. New `ShopPurchasesInFlight : IPurchaseInFlightQuery` (in `src/ServerLogic/NpcShop/`): a count per `(CharacterID, requestId)` (a count, not a set: the client's request counter restarts at 0 on each open, so two purchases can share a key). Main thread only.
  - **Added** just before the first `BeginPurchase` call of a buy.
  - **Removed** exactly once, when the buy's last store write ends: `CompletePurchase` `Success` or its retries exhausted (Story 006 AC-5 accepted risk unchanged: the next reconnect refunds); the Story 007 refund ending in any way (success, exhausted, failed, untracked); `BeginPurchase` ending without a purchase id (failed, or unknown with its retries exhausted). Once removed, a still-outstanding record is refunded at the next reconnect (Story 008 D2).
  - `NpcShopService` gets it as a new constructor argument (null → `ArgumentNullException`, as the others).
- **D2 Build order.** `ZoneInstancingWiringOptions.PurchaseInFlight` is read in `BuildZoneInstancing`, which runs before the shop is built. The composition creates `ShopPurchasesInFlight` before `BuildZoneInstancing`, passes it as `PurchaseInFlight`, and hands the same instance to `NpcShopService` later.
- **D3 Open / Close registration moves to this story.** `EnhancementInboundRegistration.Register` already registers `OpenNPCInteraction` and `CloseNPCInteraction`; the dispatcher throws on a second registration of a type, so composing Enhancement later would collide. New `NpcInteractionInboundRegistration.Register(dispatcher, NpcInteractionRequestHandlers)` registers Open / Close; `EnhancementInboundRegistration.Register` keeps only its three Enhancement types and loses its `npcHandlers` parameter; `Enhancement_ClientMessages_integration_tests.cs` calls both. Buy / Sell go in `NpcShopInboundRegistration.Register(dispatcher, NpcShopService)`.
- **D4 Tags.** `RpcTypeTag` gains `BuyRequest` and `SellRequest` (next free values after `PartyDisbandRequest = 14`) with no guard-chain limit (as `OpenNPCInteraction`): the 10/s limit is `ShopRequestCache`'s (Story 004).
- **D5 Catalog override and missing catalog.** `NpcShopCatalogOverride` is a `ValidatedNpcShopCatalog` (validation is the loader's job, tested in Story 001). With no override and no `IZoneShopCatalogData` on the S2 loader (or a null `LoadedShopCatalog`), S5 logs one `NO_SHOP_CATALOG_ERROR` and fails — as the missing item database does (`NO_ITEM_DATABASE_ERROR`, Character Persistence Story 020). Every existing composition rig that runs S5 with the stand-in loader therefore sets the override to a shared empty validated catalog (helper next to `EmptyItemDatabase()`).
- **D6 Session-end hook.** There is no separate "zone exit" hook: `IZoneSlotReleaseListener.BeforeRelease(EntityID)` carries no reason, and the player slot is released at session end (logout, ghost expiry, transfer out, zone close — `SessionEndCoordinator` → `ZonePlayerExit`), not at disconnect, which is what CR-ENH-17 asks. The tracker's `NotifyZoneTransition` and `NotifySessionEnded` do the same thing. One `NpcShopSlotReleaseListener` maps the EntityID to its CharacterID (the pool's lookups still work during `BeforeRelease`) and calls the tracker's, the cache's and the service's `NotifySessionEnded`, each in its own try/catch (a listener must not throw).
- **D7 TTL and clock.** Lifetime = `IronGrind.Networking.CommitBeforeBroadcastSequencer.SESSION_TTL_SECONDS` (the tracker's documented production value). One clock (`Func<double>`, wall clock seconds) feeds both the tracker and the cache; `NpcShopClockOverride` replaces it in tests.

---

## Acceptance Criteria

- [x] **AC-1 Build**: `ZoneServerHost` gets a serialized `NpcShopCatalog` field set to `Assets/data/Shop/NpcShopCatalog.asset` in the zone server scene, and the host chain becomes `ZoneMobDataLoader(ZoneClassSkillDataLoader(ZoneShopCatalogLoader(catalog, ZoneItemDataLoader(items, stand-in))))`. `ZoneMobDataLoader` and `ZoneClassSkillDataLoader` implement and forward `IZoneShopCatalogData` from `rest` (null when `rest` has none), and still forward `IZoneItemData`. `ZoneServerComposition` takes the catalog from `NpcShopCatalogOverride`, else from the S2 loader's `IZoneShopCatalogData`; neither → S5 fails with `NO_SHOP_CATALOG_ERROR` (D5). It builds one `NpcInteractionSessionTracker` (`ZoneDefinitionSlotTownHubQuery` over the zone's definition slot, the D7 clock and TTL), one `ShopRequestCache` (same clock), `ShopPurchasesInFlight` (D2) and `NpcShopService` (zone Inventory, item database in use, zone Currency for `ICurrencyService` and `ICurrencyStateRestore`, the catalog, `PersistenceService`, the tick completion queue, the cache, the outbox, the in-flight set).
- [x] **AC-2 Requests**: before `Seal()`, `NpcInteractionInboundRegistration` registers Open (`RpcTypeTag.OpenNPCInteraction`, not held, 4 bytes) and Close (`CloseNPCInteraction`, not held, 0) to `NpcInteractionRequestHandlers`, and `NpcShopInboundRegistration` registers Buy (`RpcTypeTag.BuyRequest`, **held**, 9) and Sell (`RpcTypeTag.SellRequest`, **held**, 10) to `NpcShopService.HandleBuy` / `HandleSell` (D3, D4). `EnhancementInboundRegistration` no longer registers Open / Close. The composed dispatcher's `IsRegistered` is true for all four ids.
- [x] **AC-3 Session end**: `NpcShopSlotReleaseListener` (D6) is in both composite release listeners (with and without Death and Respawn), before `AutoAttackCombat`, which stays last. Releasing a player's slot clears the tracker session, the cache entries and rate history, and the service's unknown-item flag; an unknown EntityID or a throwing callee changes nothing else (logged). `ShopRequestCache.ClearCharacter` is subscribed to the tracker's `SessionOpened`.
- [x] **AC-4 Reconciliation**: the composition passes `ShopPurchasesInFlight` as `ZoneInstancingWiringOptions.PurchaseInFlight` (D2), so the reconciler no longer uses `NoPurchaseInFlight` in production. The set follows D1: a buy is in flight from just before `BeginPurchase` until its last store write ends, including the window after `BuyResult` while `CompletePurchase` is pending, and is removed exactly once on every terminal path. `NoPurchaseInFlight` remains only as the reconciler's null default (tests and rigs without a shop). **Release gate (Story 008 review):** no release build ships before this AC.
- [x] **AC-5 Shared tracker**: the tracker is exposed on the composition (internal `NpcInteractionSessions`, non-null after S5) so the Enhancement handlers can later share it; exactly one tracker is built per zone.
- [x] **AC-6 Pinned tests**: existing composition rigs that run S5 with the stand-in loader set `NpcShopCatalogOverride` to a shared empty validated catalog (D5); tests that pin dispatcher registrations, release-listener lists or composition `Observe` step lists are updated; `Enhancement_ClientMessages_integration_tests.cs` uses both registrations (D3); the full EditMode `-testCategory "!Database"` suite passes.

---

## Implementation Notes

- Follow Party Story 011 (`ZoneServerComposition` party block, `PartySystemConfigOverride`, recording-dispatcher descriptor tests as in `PartySystem_InviteFlow_tests.cs`, composite listeners). Seams: `NpcShopCatalogOverride` (D5), `NpcShopClockOverride` (D7), and internal getters for the tracker, cache, service and in-flight set.
- Async completions (BeginPurchase etc.) already go through the zone's `ITickCompletionQueue`; pass the composition's queue.
- `ShopPurchasesInFlight` add / remove must allocate nothing per tick (a `Dictionary<(CharacterID, uint), int>` mutated per purchase is fine; remove the key at count 0).
- `ZoneShopCatalogLoader` already forwards `IZoneItemData`, so `ZoneClassSkillDataLoader` keeps finding the item database through it.

---

## Out of Scope

- Story 010: end-to-end scenario
- Enhancement handler registration and composition (Enhancement epic); this story only moves Open / Close out of `EnhancementInboundRegistration`
- Cross-process in-flight purchases (Story 008 D2 residual risk)

---

## QA Test Cases

*Refined at `/story-readiness` 2026-11-25.*

- **AC-1**: composition with `NpcShopCatalogOverride` → service, tracker, cache, in-flight set non-null; no override + stand-in loader → S5 fails, one `NO_SHOP_CATALOG_ERROR`; a loader chain `Mob(ClassSkill(ShopCatalog(Item)))` over a valid catalog → composition uses the loader's catalog; `ZoneMobDataLoader` / `ZoneClassSkillDataLoader` forward `LoadedShopCatalog` (and null when `rest` has none).
- **AC-2**: recording dispatcher → Open / Close / Buy / Sell descriptors with the tags, held flags and body sizes of ADR-014's table; Enhancement registration records exactly its three types; composed dispatcher `IsRegistered` true for 0xE110, 0xE111, 0xE180, 0xE182.
- **AC-3**: admit a player, open the shop, put a cache entry in, release the slot → tracker inactive, cache empty for the character; listener with an unknown EntityID → no change; throwing callee → logged, the others still called; open after a cached request → cache cleared (`SessionOpened`).
- **AC-4**: composition seam → the wiring's reconciler holds the composed `ShopPurchasesInFlight`; set unit tests: in flight after `BeginPurchase` starts, still in flight after `BuyResult` with `CompletePurchase` pending, removed after `CompletePurchase` success / exhausted, after refund (each outcome class), after `BeginPurchase` failed / unknown-exhausted; two buys with the same key → removed only after both end; a buy in flight at reconnect is not refunded by reconciliation through the composed zone (Story 008 AC-8).
- **AC-5**: one tracker instance reachable from the composition; the handlers and the service share it.
- **AC-6**: full suite count recorded.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/NpcShop/NpcShop_Composition_tests.cs` — must exist and pass

**Status**: [x] Created — 16 tests, all pass (full EditMode `-testCategory "!Database"` 9014/9014, 2026-11-25 17:29:46Z)

---

## Dependencies

- Depends on: Stories 001, 002, 004, 005, 006, 007, 008 (all Complete)
- Unlocks: Story 010

---

## Completion Notes

**Completed**: 2026-11-25
**Criteria**: 6/6 passing, all automated (no deferred items)
**Deviations** (advisory):
- Added test seam `TownHubQueryOverride` (not listed in the story): opens a session in composition tests without a loaded zone definition.
- `/code-review` (user "fix all"): `StartRefund` wraps the refund-time gold read in try/catch → refund-failed path (a throw would leak the in-flight key); internal callback constructor on `NpcShopSlotReleaseListener` (throwing-callee test); `NpcShopClockOverride` doc corrected (the composition's monotonic stopwatch); tests for untracked Begin / Refund writes, untrackable `CompletePurchase`, refund-time read throw, a buy ended twice, no zone definition.
- Files touched beyond the listed scope, all required by D3/D4/AC-1: `EnhancementInboundRegistration` + its integration test, `RpcTypeTag` + guard chain, Mob / ClassSkill loaders, `ZoneServerHost` + `ZoneServer.unity`, `PendingPurchaseReconciler` (`InFlightQuery` seam), pinned counts in Party / Death and Respawn / EnemyAI / Gateway / Navigation / CompositionWiring tests.
**Test Evidence**: `tests/EditMode/NpcShop/NpcShop_Composition_tests.cs` (16); in-flight cases in `NpcShop_BuyFailure_tests.cs` (17 incl. test cases); `NpcShop_Reconciliation_tests.cs` (1); loader / scene tests in `ZoneServer_ItemDataLoader_tests.cs` (3) and `EnemyAI_Config_tests.cs` (3).
**Code Review**: Complete (`/code-review` 2026-11-25: unity-specialist CLEAN with 2 nits, qa-tester GAPS; all fixed). Lean mode: QL-TEST-COVERAGE and LP-CODE-REVIEW skipped.
**Not covered**: no end-to-end reconnect-during-a-buy test through the composed zone (identity of the composed set plus the reconciler-level skip test cover it). Story 008 release gate (AC-4) is now met.
