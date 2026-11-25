# Story 010: End-to-End Buy and Sell

> **Epic**: NPC Shop
> **Status**: Complete (2026-11-25)
> **Layer**: Feature
> **Type**: Integration
> **Estimate**: 8 h (6 h + the D6 production fix)
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/npc-shop.md` — Player Fantasy (sell-off then buy), CR-SHOP-3 to CR-SHOP-7
**Requirement**: `TR-shop-008`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014; ADR-001
**ADR Decision Summary**: Requests flow through the real intake, dispatcher and tick; purchase writes complete through the tick completion queue on the in-memory store; outstanding purchase records are refunded on load before admission (ADR-001 A2, Story 008).

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — no engine API involved (EditMode composition rig).

**Control Manifest Rules (this layer)**:
- Required: deterministic tests (no wall-clock dependence — inject the clock)
- Guardrail: shop handling adds no measurable tick cost (log, no assert)

---

## Decisions (readiness 2026-11-25, user "A, apply the other fixes too")

- **D1 Rig: the real admission path.** Not the Party Story 012 `Admit` (it calls `ApplyLoadedRecord` directly and skips the load-path reconciliation). Reuse `EnterThroughAdmission` from `CharacterPersistence_ZoneSavePath_tests.cs`: `WiRig` with `RecordStoreOverride = InMemoryCharacterRecordStore` (it is also the purchase store, so `HasPurchaseStore` is true and the reconciler runs), `EntryTokenValidatorOverride` accepting all, `Admission.BeginEntry(new ZoneEntryRequest(...))`, then ticks. Requests are sent through `Net.Intake.TryAccept` with a client envelope, and replies are decoded from `Net.Seam.Sent` (top-level messages and R-U batch sub-messages), as Party Story 012's `Send` / `MessagesTo`.
- **D2 Seed data.** Real items: `ItemDatabaseOverride = new MvpItemFixture().Database`. Real catalog: `NpcShopCatalogOverride = NpcShopCatalogValidator.Validate(<Assets/data/Shop/NpcShopCatalog.asset>, items).Catalog` (Bronze Enhancement Scroll, item 35, costs 90). Each character's record is inserted into the in-memory store before entry with 500 gold and a stack of 10 HP Potion (Small) (item 29) in the bag; expected sell gold is computed from the item's `SellPriceGold` (F-NS-2), not hard-coded.
- **D3 Town hub.** `TownHubQueryOverride = new ZoneDefinitionSlotTownHubQuery(slot)` — the production query — over a `ZoneDefinitionSlot` holding a `ZoneDefinition` created in the test with `SetIsTownHubForTests(true)`.
- **D4 GoldSyncEvent.** Delivered by Currency Story 008 (R-U batch sub-message to the owning client); this story checks it arrives.
- **D5 Expected log lines.** The "NavMesh unavailable" error on each rig's first entry (EditMode scene has no NavMesh); in the AC-5 test, the `PendingPurchaseReconciled` info line. Nothing else at warning or error level over the scenario.
  - *Amended at `/dev-story` 2026-11-25 (user decision): also EditMode rig noise — the "no state data" warnings (`SnapshotEntitySkipped`, `PlayerJoinedZoneSkipped`: no NavMesh, so no movement state for an entering player) and the `SessionReady not implemented` stand-in warning. The test class gets one skill so EC-SK-12 ("class has no skills") is not logged.*
- **D6 Guard-chain session authority (production fix, added at `/dev-story` 2026-11-25, user decision "fix it in this story").** Both tests first failed: every shop request was dropped by `CrossCuttingRpcGuardChain` as "references unknown EntityID", because nothing in production called `RegisterEntityOwnership` or `MarkSessionReady` — only tests did, so no really admitted player could send any entity RPC. New `IZoneSessionAuthority` (`ZoneInstancing/`), set once on `ZoneEntryCompletion.SetSessionAuthority`, called at step 7 right after `SessionReady` and the cooldown snapshot, on admission and on token reconnect; a grant registers the client as owner, marks it ready and clears the ready flag of the entity's previous owner (from the guard chain's own record, new `CrossCuttingRpcGuardChain.TryGetEntityOwner` — not the connection directory). `ZoneEntryReclamation.SetSessionAuthority`: a rebound slot reverted to its ghost (stall or transport drop before the ack) grants the ghost's connection again, so the reverted connection keeps no authority (fixed at `/code-review`). New `ZoneServer/GuardChainSessionAuthority` implements it and is also a slot-release listener (unregisters the entity, clears its client's ready flag), placed before Combat in both release composites. Regression tests: `ZoneInstancing_EntryCompletion_tests.cs` (8), `ZoneTokenPathReconnect_tests.cs` (2, through the real wiring: reconnect and stall revert), `NpcShop_EndToEnd_tests.cs` (1, composed zone: a never-admitted connection and A naming B's entity are dropped, B still works, release withdraws A's authority); pinned release-listener counts 6 → 7 (D&R and Party composition tests). Estimate 6 h → 8 h.
- **Deviation (Implementation Notes "never sleep").** The real write queue and load run on worker threads, so the pump waits 5 ms per tick within a fixed tick budget, as `CharacterPersistence_ZoneSavePath_tests.cs` does; no assertion depends on wall-clock time.

---

## Acceptance Criteria

- [x] **AC-1 Session**: player A, admitted through the real admission path (D1) in a town-hub zone (D3), sends `OpenNPCInteraction` → receives `NPCInteractionOpened`.
- [x] **AC-2 Sell then buy**: A sells 5 HP Potion (Small) → `SellResult` (gold earned = 5 × `SellPriceGold`), a `GoldSyncEvent` with the new absolute balance and `Reason = ItemSell`, the slot down by 5. Then A buys 1 Bronze Enhancement Scroll → `BuyResult` only after the purchase write completes (pumped ticks), balance down by 90, a `GoldSyncEvent` with that balance, the scroll in A's bag, and no outstanding purchase record in the store.
- [x] **AC-3 Refund round trip**: with A's bag full, a buy → `RejectedInventoryFull`; A's balance (in memory and in the stored record after the refund) equals the balance before the request; no outstanding purchase record.
- [x] **AC-4 Close**: A sends `CloseNPCInteraction`, then a buy → `RejectedNoNPCSession`; no gold change.
- [x] **AC-5 Crash refund on load**: a purchase record for character D is written directly to the in-memory store (`BeginPurchaseAsync`, stored gold already debited) before D enters; on entry the record is refunded before D is admitted: one `PendingPurchaseReconciled` log, no outstanding record, and D's admitted balance = stored balance + the record's total cost. D's first buy afterwards builds on the refunded balance (its `BuyResult` balance = refunded − 90).
- [x] **AC-6 Bystander**: player B, admitted in the same zone, receives no shop message (`NPCInteractionOpened`, `SellResult`, `BuyResult`, `Rejected*` shop types) and no `GoldSyncEvent` for A over the scenario.
- [x] **AC-7 Quiet**: no warning or error over the scenario other than the D5 lines (`LogAssert.Expect` for those; a problem counter over the window reads 0).

---

## Implementation Notes

- Bounded pumping: tick until the expected reply arrives or a fixed tick budget (e.g. 20) runs out — never sleep, never wait on a wall clock.
- Helpers under 40 lines each: `StartZone`, `Enter`, `Send` (envelope + intake), `MessagesTo`, `Pump`, `Open` / `Sell` / `Buy` / `Close`.
- Teardown: as Party Story 012 (`DisposeSkillTeardown`), so the full teardown's SaveSession errors do not leak into the test.

---

## Out of Scope

- Client UI (presentation epics)
- MCR-4 forced `GoldSyncEvent` delivery (Currency Story 008 D5)

---

## QA Test Cases

*Refined at `/story-readiness` 2026-11-25.*

- **AC-1–AC-4, AC-6**: one scenario test split into helpers, decoding every message A and B receive; each step asserts the exact reply type and fields (request id echoed, balances).
- **AC-5**: second test: seed character D's record and one `BeginPurchaseAsync`, enter D, assert the refund log, no outstanding record, admitted balance, then one buy and its `BuyResult` balance.
- **AC-7**: problem counter 0 over both tests apart from the expected lines.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/NpcShop/NpcShop_EndToEnd_tests.cs` — must exist and pass

**Status**: [x] Created — 3 tests, pass (full EditMode `-testCategory "!Database"` 9045/9045, 2026-11-25 23:43:05Z); D6 regression tests in `tests/EditMode/Integration/ZoneInstancing/ZoneInstancing_EntryCompletion_tests.cs`

---

## Dependencies

- Depends on: NPC Shop Story 009 (Complete), Currency Story 008 (GoldSyncEvent outbound delivery)
- Unlocks: None (epic complete)

---

## Completion Notes

**Completed**: 2026-11-25
**Criteria**: 7/7 passing, all automated (`tests/EditMode/NpcShop/NpcShop_EndToEnd_tests.cs`, 3 tests); full EditMode `-testCategory "!Database"` 9045/9045 (23:43:05Z).
**Deviations**: Advisory, user-approved — (1) scope grew by the D6 production fix (guard-chain ownership and SessionReady were never granted to admitted players): new `IZoneSessionAuthority`, `GuardChainSessionAuthority`, `CrossCuttingRpcGuardChain.TryGetEntityOwner`, hooks in `ZoneEntryCompletion` and `ZoneEntryReclamation`, composition wiring, 3 pinned listener-count tests; estimate 6 h → 8 h. (2) D5 expected lines widened to the EditMode "no state data" and SessionReady stand-in warnings, now matched by tag and type and counted exactly. (3) The pump sleeps 5 ms per tick (worker-thread write queue), as the ZoneSavePath tests. Not done (user: notes only, no tech debt): the guard's ready flag is not cleared at ghost conversion — no single ghost-conversion hook in the zone; the dispatcher drops removed connections and a reverted reconnect restores the ghost's grant.
**Test Evidence**: Integration — `tests/EditMode/NpcShop/NpcShop_EndToEnd_tests.cs`; D6 regression tests in `tests/EditMode/Integration/ZoneInstancing/ZoneInstancing_EntryCompletion_tests.cs` (8) and `tests/EditMode/Gateway/ZoneTokenPathReconnect_tests.cs` (2).
**Code Review**: Complete — unity-specialist ISSUES (2 should-fix), qa-tester GAPS; user "fix all", applied (reverted-reconnect revoke, directory-independent revoke, shop-type list, noise counting, bystander positive control, wait-until checks, composed D6 tests). Lean mode: QL-TEST-COVERAGE and LP-CODE-REVIEW skipped.
