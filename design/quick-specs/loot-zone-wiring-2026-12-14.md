# Quick Design Spec: Loot in the live zone, server side (TD-107, TD-059)

**Type**: Addition (wiring of an approved system)
**System**: Loot Table System / Zone Server composition
**GDD Reference**: `design/gdd/loot-table-system.md` — CR-LT-1 to CR-LT-16, AC-LT-19, AC-LT-27; `docs/architecture/ADR-011` (mutation gate), `ADR-013` (random provider), `ADR-014` (tick order)
**Date**: 2026-12-14
**Estimated Implementation**: ~8 h

## Change Summary

The Loot Table System is built and tested but the zone uses a stand-in, so kills give nothing. This spec connects it: kills pay gold, items drop, and a player who walks within `PICKUP_RADIUS_UNITS` gets the item in the bag.

## Scope

**In**: server composition, damage attribution, mutation-gate check, loot table asset with **test data**, zone-close flush, tests.

**Out (next job, client side)**: the loot messages (`GroundItemSpawned`, `GroundItemAssigned`, `GroundItemDespawned`, `LootBidUpdate`, `LootBidRequest`, `AuctionResolved`, `BagFullPickupBlocked`, `GroundItemExpiryWarning`), visible drops, the bag-full prompt, auction bidding, and `ClientBackgrounded` / `ClientForegrounded`.

**What players see until then**: gold and bag changes (both already reach the client). Ground items are invisible. A rare drop in a party of 2+ opens an auction nobody can bid in, so after 30 s it goes to the next member in turn (CR-LT-10).

## New Rules

1. **Real service.** The zone builds the Loot Table System over the zone's own item database, inventory, currency, `PartyRegistry` and the one process-level `IRandomProvider`, and passes it to Enemy AI in place of `StandInLootTableService`. A composition without Enemy AI (a passed navigation seam) builds no loot system.
2. **Damage attribution.** Every auto-attack and skill hit by a player on a mob is recorded once, with `FinalDamage`, before the damage is applied. Both paths use the same inner damage applier, so one wrapper there covers both. Hits by mobs, hits on players and zero damage are not recorded.
3. **Mob reset.** A mob that returns to its spawn point keeps its HP, so it keeps its damage record. (Mobs have no healing today. The user asked on 2026-12-14 for faster healing when a mob gives up; that is a separate spec, which must also say when healing drops the damage record.) The record is dropped when the kill is resolved and whenever the mob leaves the zone.
4. **Tick order.** A loot step runs in phase 3 after Auto-Attack Combat and Skill cast, and before the outbound steps: ground items first, then auctions (the order the Loot Table tests use). Loot is resolved in Enemy AI's death routine, as today.
5. **Save gate (ADR-011, TD-059).** While a character's mutation gate is held, or that character's session end is in flight, no loot is delivered to them: no pickup attempt, no bag-full result, no notice. It is retried on the first tick after the block ends. For an auction, the check comes before any gold is spent; a blocked bidder is delayed, not disqualified, and gets no winner grace for it.
6. **Expiry still applies.** A blocked pickup does not extend `expiryTick`. An auction at its closing tick waits for a blocked bidder and does not despawn while waiting.
7. **Disconnects.** When a character leaves the zone, the ground item service is told (`NotifyClientDisconnected`). A ghost keeps its assigned items and may still receive one it is standing on; the round-robin already skips ghosts.
8. **Zone close.** The loot flush (`LootTeardownCoordinator`) runs before the zone's closing saves, so gold and items it delivers are saved. The flush cannot wait: a bidder blocked by the save gate at that moment is skipped, with no gold spent.
9. **Loot tables are data.** A `LootTableSet` asset (`Assets/data/Loot/LootTables.asset`) is assigned on the zone server host and validated after the Item Database is ready. A missing asset, a validation issue, or a roster mob without a table stops startup with one error per problem.
10. **Enraged bonus.** Not applied: the rule is still open (enemy-ai.md OQ-AI-1). The existing warning stays.

## Loot Tables — TEST DATA ONLY

User decision 2026-12-14: these values exist to exercise every gear tier and path. **They are not the intended design** (next section). The asset carries the same note.

| MobTypeID | Mob | Gold | Gear entries (each of the 7 pieces) | Potions (each) |
|---|---|---|---|---|
| 1 | Bandicoot | 4–8 | Bronze, 0.07 | HP and MP Small, 0.25 |
| 2 | Wild Bandicoot | 8–25 | Iron, 0.03 | HP and MP Medium, 0.25 |
| 3 | Bandicoot Scavenger | 25–75 | Steel, 0.0065 | HP and MP Large, 0.25 |
| 4 | Giant Bandicoot | 75–200 | DarkSteel, 0.0015 | HP and MP Large, 0.25 |

## Intended Long-Term Design (user direction, 2026-12-14)

- A **species** (Bandicoot) has **4 subspecies**. Each is 2 levels above the one before it.
- Each step up gives a little more stats, a little more XP, a little more coins and a slightly better drop rate.
- Subspecies do **not** move up a gear tier. A Giant Bandicoot must not drop DarkSteel because it is the fourth Bandicoot.

Not decided yet, so not designed here: the size of "a little" per step, which gear tier the Bandicoot species drops, and which species drop the higher tiers.

Current data that does not fit: the `MobRoster` stats and KillXP (20 / 45 / 100 / 250) are far steeper than "a little more" and `MobDefinition` has no level field. Both were already marked provisional. Replacing the test tables and the roster values is a separate balance job.

## Affected Systems

| System | Impact | Action Required |
|--------|--------|-----------------|
| Loot Table System | Drop rate wording, save gate, species note | GDD updated with this spec |
| Zone Server | New composition part, loot step, host asset field | Code |
| Auto-Attack / Skill System | Damage applier is wrapped | Code, no rule change |
| Zone Instancing | Loot flush before closing saves | Code |
| Enemy AI | Real loot service instead of the stand-in | Code, no rule change |
| Mob Spawning | Its "different power tiers" family wording differs from the species rule | GDD update not made, needs approval |

## Acceptance Criteria

- [x] AC-1: A solo player kills a mob with auto-attacks: gold in `[GoldMin, GoldMax]` is added once, on the tick the death is resolved.
- [x] AC-2: A kill made only with skill damage gives the same credit. A hit is never recorded twice. (Tested in parts: both paths share the recording applier, and it records each hit once; no test casts a skill to a kill.)
- [x] AC-3: A dropped common item is delivered when its owner comes within `PICKUP_RADIUS_UNITS`, and not before. (Tested with drop chance 1, so no scripted random is needed.)
- [x] AC-4: In a party, gold is split by party size and common drops go round-robin through the real `PartyRegistry`.
- [x] AC-5: A rare drop in a party of 2+ with no bids is assigned round-robin at the end of the auction window.
- [x] AC-6: While the gate is held, or a session end is in flight, no pickup is attempted and no bag-full event is raised; the item is delivered on the first tick after the block ends (AC-LT-27).
- [x] AC-7: An auction whose winning bidder is blocked at closing spends no gold until the block ends, then resolves normally.
- [x] AC-8: A mob that returns to spawn and is then killed still credits the earlier damage. A reused mob EntityID starts with no record. (The reused id is tested. The return to spawn follows from the code: only a spawn, a resolved kill or the zone close drops the record.)
- [x] AC-9: Zone close runs the loot flush before the saves; gold and items it delivered are in the saved record. (Tested: the flush runs while players still hold their slots; the saved record itself is not read back, because the rig has no database.)
- [x] AC-10: The shipped asset validates against the shipped item database, and every roster `MobTypeID` has a table.
- [x] AC-11: A missing asset or an invalid table stops startup with a clear error.
- [x] AC-12: With no ground items and no auctions, the loot step allocates nothing.
- [x] AC-13 (manual): in the ClientBootstrap scene, killing Bandicoots raises gold, and walking over the bodies puts items in the bag. PASS 2026-12-14: 7 kills, 40 gold, 8 items; `production/qa/evidence/loot-zone-wiring-evidence.md`.
- [x] No regression: the EditMode suite passes (`!Database`): 10836 passed / 0 failed, 2026-12-14.

## GDD Update Required?

Yes, applied with this spec in `design/gdd/loot-table-system.md`: drop rate targets are per gear tier and shared by its 7 pieces; F-LT-4 example; save-gate rule in CR-LT-7, CR-LT-9, CR-LT-13.2 and Interactions; AC-LT-27; species note. Closes the Loot Table part of TD-059.
