# Evidence: loot in the live zone (AC-13, manual run)

**Spec**: `design/quick-specs/loot-zone-wiring-2026-12-14.md` (TD-107, TD-059)
**Type**: Integration (documented playtest; the other ACs are covered by EditMode tests, with the limits noted in the spec)
**Date**: 2026-12-14
**Tester**: user (main Editor, ClientBootstrap scene); logs and database read by Claude
**Build**: `a214a64`; Unity 6.3 LTS (6000.3.10f1); zone server `Builds/ZoneServer` rebuilt 2026-12-14 13:46

## Setup

- Services: `Builds/start-e2e.ps1`; zone 1: `Builds/start-zone-smoke.ps1` (pid 15188).
- Client A = AccountID 8, CharacterID 13, solo. The second client (CharacterID 85) entered and did not fight.
- Sources: the Editor log, `%LOCALAPPDATA%\IronGrind\zone-ms007.log`, and `character_records` read before and after the run.

## Results

| Check | Result | Evidence |
|-------|--------|----------|
| Kills pay gold | **PASS** | `gold_balance` 0 -> 40, `gold_version` 0 -> 7: seven payments, in the 28 to 56 range of seven Bandicoots (4-8 each). |
| Kill count agrees | **PASS** | Client log: seven targets died. XP 140 -> 280 = 7 x 20. The user remembered five. |
| Drops reach the bag | **PASS** | Eight `bag item=` increases in the client log; the saved bag holds the same eight items: 3 x ItemID 32, 1 x 1, 2 x 13, 2 x 25. The potions stacked. |
| Character that did not fight | **PASS** | CharacterID 85 still has 0 gold and an empty bag. |
| Saved at logout | **PASS** | `Clean logout done for account 8`; `save_version` 21 -> 22. |
| Errors | None | No exceptions and no loot errors in the zone log. |

## Limits

- The player stood within 2 units of every kill, so items arrived at once. "No delivery out of reach" is covered by `test_loot_wiring_solo_kill_pays_gold_once_and_delivers_only_in_reach`.
- Party split, round-robin and auctions were not played; they are covered by EditMode tests.
- One kill dropped nothing (entity 51). That is expected for these chances.
