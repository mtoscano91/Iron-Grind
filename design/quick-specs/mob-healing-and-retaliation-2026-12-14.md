# Quick Design Spec: Mob healing, retaliation and subspecies steps

**Type**: Addition
**System**: Enemy AI
**GDD Reference**: `design/gdd/enemy-ai.md` — CR-AI-3, CR-AI-9, CR-AI-10, States table; `design/gdd/loot-table-system.md` — CR-LT-3, CR-LT-4, Species and subspecies
**Date**: 2026-12-14
**Estimated Implementation**: ~5 h (Part A only)

## Change Summary

Part A: mobs heal out of combat, heal twice as fast after giving up a chase, and fight back when hit. Part B: records the approved size of one subspecies step.

## Motivation

Mobs never heal and only notice players inside `AggroRange`. A player who can hit from further away could kill a mob that never reacts, or pull it past its leash again and again and keep the damage. No ranged class exists yet; this closes the gap first.

## Part A: New Rules

1. **Healing.** A mob with HP above 0 and below its effective MaxHP heals while it is in `Dormant` or `Returning`. It never heals in `Pursuing`, `WindingUp`, `AttackExecution`, `Recovering` or `Dead`.
2. **Rates.** `MOB_REGEN_PERCENT_PER_SECOND` = 5 (% of effective MaxHP). A mob that **gave up** heals at `MOB_REGEN_PERCENT_PER_SECOND × MOB_GIVE_UP_REGEN_MULTIPLIER` (2), so 10%.
3. **Gave up.** Set on every entry into `Returning`. Cleared when the mob reaches full HP or gets a new target. The faster rate therefore continues after the mob is home.
4. **Cadence.** Healing is applied once per second (20 ticks), not every tick, to keep health updates low. The first heal comes one second after the mob becomes eligible.
5. **Retaliation.** A `Dormant` mob hit by a player takes that player as its target on its next tick, also outside `AggroRange`.
   - The attacker must be a valid target under CR-AI-10 (alive, in the zone, within `LeashRange` of the spawn point).
   - If several players hit it before that tick, the first hit wins.
   - A mob that already has a target keeps it (CR-AI-3: aggro does not transfer).
6. **While returning.** A `Returning` mob ignores hits until it is home: it can be damaged and it keeps healing. Otherwise a player at the edge of the leash could turn it around forever.
7. **Attacker out of leash reach.** A `Dormant` mob hit by a player it cannot chase stays where it is and counts as having given up, so it heals at the faster rate.
8. **Loot credit.** When healing brings a mob to full HP, its loot damage record is dropped (`ILootTableService.ClearMob`). This replaces "a returning mob keeps its record" in `loot-zone-wiring-2026-12-14.md` rule 3 for mobs that heal fully.

### Example

A Bandicoot (55 HP) at 25 HP that gives up heals 5.5 HP per second and is full after 6 seconds. From `Dormant` without giving up it would take 11 seconds.

### Tuning Knobs

| Knob | Default | Range | What breaks |
|------|---------|-------|-------------|
| `MOB_REGEN_PERCENT_PER_SECOND` | 5 | [0, 20] | Too high: a player who pauses for a moment loses their progress. 0: no healing. |
| `MOB_GIVE_UP_REGEN_MULTIPLIER` | 2 | [1, 5] | 1: giving up costs the player nothing extra. |

Both belong in `EnemyAIConfig`.

## Part B: Subspecies Step (approved, not applied yet)

Each subspecies is the one before it with **+10% stats** (MaxHP, AttackPower, Defense) and **+20% XP and gold**. Steps multiply: step *n* = base × 1.1ⁿ or 1.2ⁿ, rounded to the nearest whole number. Reward grows faster than stats so that moving up pays for the longer, more dangerous fight.

| Mob | HP | Attack | XP |
|---|---|---|---|
| Bandicoot | 55 | 28 | 20 |
| Wild Bandicoot | 61 | 31 | 24 |
| Bandicoot Scavenger | 67 | 34 | 29 |
| Giant Bandicoot | 73 | 37 | 35 |

Defense starts at 2, so +10% rounds to no change. It needs a higher base or its own rule.

The roster and loot tables keep their current test values (user decision 2026-12-14). Still needed before replacing them: the gear tier each species drops, and the drop-rate step.

## Affected Systems

| System | Impact | Action Required |
|--------|--------|-----------------|
| Enemy AI | Healing, retaliation, two config values | Code; GDD update |
| Loot Table System | Record dropped at full HP | Code (one call); GDD note |
| Combat and Skill | Player hits on mobs are reported to Enemy AI | Code, at the shared damage applier |
| Entity health messages | More updates while a mob heals | Check only |

## Acceptance Criteria

- [x] AC-1: A damaged `Dormant` mob heals 5% of effective MaxHP after 20 ticks, not at tick 19, and stops exactly at MaxHP.
- [x] AC-2: A mob that entered `Returning` heals 10% per second, also after reaching `Dormant`, until it is full or gets a target.
- [x] AC-3: No healing in `Pursuing`, `WindingUp`, `AttackExecution`, `Recovering` or `Dead`.
- [x] AC-4: An Enraged mob heals from its effective MaxHP.
- [x] AC-5: A `Dormant` mob hit from outside `AggroRange` pursues the attacker on its next tick.
- [x] AC-6: A mob with a target does not switch when another player hits it. A `Returning` mob does not turn around.
- [x] AC-7: A hit from a player beyond the leash causes no chase and starts the faster healing.
- [x] AC-8: At full HP the damage record is gone: a second player who then kills the mob gets the loot. A partly healed mob keeps its record.
- [x] AC-9: With every mob at full HP, the healing work allocates nothing.
- [x] AC-10 (manual): in the ClientBootstrap scene, a Bandicoot pulled past its leash walks home and its health visibly refills. PASS 2026-12-14, `production/qa/evidence/mob-healing-evidence.md`.
- [x] No regression: the EditMode suite passes (`!Database`): 10860 passed / 0 failed, 2026-12-14.

## GDD Update Required?

Yes, applied 2026-12-14 (healing is CR-AI-15). `enemy-ai.md`: CR-AI-3 (retaliation), a new healing rule, States table, Tuning Knobs. `loot-table-system.md`: CR-LT-4 (record dropped at full HP), species note (step sizes). `entities.yaml`: the two new constants.
