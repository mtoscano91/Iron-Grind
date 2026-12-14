# Evidence: ghost entry on disconnect (AC-11, two-client run)

**Spec**: `design/quick-specs/ghost-entry-on-disconnect-2026-12-14.md` (TD-119, TD-132, TD-105)
**Type**: Integration (documented playtest; the other ACs are covered by EditMode tests)
**Date**: 2026-12-14
**Tester**: user (main Editor and a Multiplayer Play Mode virtual player); logs read by Claude
**Build**: `5f98973`; Unity 6.3 LTS (6000.3.10f1); zone server `Builds/ZoneServer` rebuilt 2026-12-14 10:09

## Setup

- Services: `Builds/start-e2e.ps1`; zone 1: `Builds/start-zone-smoke.ps1` (pid 13780).
- A = main Editor, AccountID 8, CharacterID 13, EntityID 49 (client 1). B = virtual player, AccountID 80, CharacterID 85, EntityID 50 (client 2, then 3 and 4 after the two reconnects).
- Logs: the two Editor logs (`%LOCALAPPDATA%\Unity\Editor\Editor.log`, `Library/VP/mppm8c2ff33f/Logs/Editor.log`) and `%LOCALAPPDATA%\IronGrind\zone-ms007.log`. Times are UTC.

## Results

| Check | Result | Evidence |
|-------|--------|----------|
| AC-11: drop 1 recovers in about 2 s | **PASS** | B `dropping the connection` 15:20:54.184, `entered entity=50` 15:20:55.829 = 1.64 s. Zone: `account 80 is a ghost from tick 1762`, then `Reconnect client 3 ... (was client 2)`. |
| AC-11: drop 2 (during a fight) recovers in about 2 s | **PASS** | B `dropping the connection` 15:21:48.013, `entered entity=50` 15:21:49.408 = 1.39 s. Zone: ghost from tick 2837, then `Reconnect client 4 ... (was client 3)`. User: "B came back in about 2 seconds". |
| The other client keeps one B | **PASS** | A logged `entity added id=50` once (15:20:29.790) and `entity removed id=50` once (15:21:59.846, after B's Leave). |
| Mobs keep attacking the ghost (CR-AI-10) | **PASS (logs)** | B's last HP before drop 2 was 242; the first value after it was 232. Mob hits were 2 HP each, so five hits landed while B was away. The user could not see this on screen. |
| Leave still works after reconnects | **PASS** | `Clean logout done` for accounts 80 and 8. The zone closed itself (`Closed(Idle)`, tick 5493) 2401 ticks after the last logout (tick 3092), so no ghost was left. |
| Errors | One | `SaveSession for CharacterID(85) took 122.9504 ms (critical at 100 ms)`, see below. No exceptions in either client log or the zone log. |

The slot's ghost flag in the snapshot (TD-119, TD-105) has no on-screen sign in this run; it is covered by AC-6 in EditMode (10814 passed / 0 failed, 2026-12-14).

## Findings

1. **The first reconnect try was refused on both drops** (`reconnect refused; retry 1/4 in 1 s`; gateway: `token rejected`). The refusal was logged 0.26 s and 0.07 s after the drop, and the retry 1 s later succeeded. Likely cause, not verified: the token login reaches the zone before the tick that makes the session a ghost. Most of the recovery time is this 1 s wait. Logged as TD-138.
2. **Logout save over the critical limit:** 122.95 ms for CharacterID 85, against 92.43 ms in the TD-103 run the same day. Logged as TD-139.
