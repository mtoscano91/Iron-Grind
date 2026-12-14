# Evidence: mob healing after giving up (AC-10, manual run)

**Spec**: `design/quick-specs/mob-healing-and-retaliation-2026-12-14.md`
**Type**: Integration (documented playtest; AC-1 to AC-9 are covered by EditMode tests)
**Date**: 2026-12-14
**Tester**: user (main Editor, ClientBootstrap scene, one client); logs and database read by Claude
**Build**: `3981f46`; Unity 6.3 LTS (6000.3.10f1); zone server `Builds/ZoneServer` rebuilt 2026-12-14; zone 1 pid 16824

## Results

| Check | Result | Evidence |
|-------|--------|----------|
| A Bandicoot that gave up heals to full | **PASS** | Client log, entity 52, 17:06:11.870Z to 17:06:18.438Z: HP 23, 28, 34, 39, 45, 50, 55 of 55, one step per second = 5.5 HP/s = 10% of MaxHP. User: "mob healed". |
| Auto-attack button dims without a target | **PASS** | User: "the button dimmed". |
| The toggle stays on after a kill | **PASS** | Each of the next targets lost HP about 1 s after `target set`, until the user turned it off for the healing check. |
| Loot still works | **PASS** | 4 kills: XP 280 -> 360, gold 40 -> 69 (`gold_version` 7 -> 11), three `bag item` increases. One potion arrived 1.9 s after its kill, so it was walked over. |
| Errors | None | No exceptions in the client or zone log. |

## Limits

- Retaliation from outside aggro range was not played: player attacks do not reach that far. It is covered by `EnemyAI_HealingRetaliation_tests`.
- The log does not show the mob's state, so "walked home" is the user's observation. The 10% rate only applies after a mob gives up.
- The mob's HP was read from the Console; there is no target health bar yet.

## Finding

`SaveSession for CharacterID(13) took 99.9454 ms` (critical at 100 ms): second sample for TD-139.
