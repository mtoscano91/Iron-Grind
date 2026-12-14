# Evidence: TD-103 client logout (AC-10, two-client run)

**Spec**: `design/quick-specs/client-logout-2026-12-11.md`
**Type**: Integration (documented playtest; AC-1 to AC-9 are covered by EditMode tests)
**Date**: 2026-12-14
**Tester**: user (main Editor and a Multiplayer Play Mode virtual player); logs read by Claude
**Build**: `408be70` + the review fix in `ZoneLogoutIntake` (one record per connection per tick); Unity 6.3 LTS (6000.3.10f1); zone server `Builds/ZoneServer` rebuilt 2026-12-14 09:09 with both

## Setup

- Services: `Builds/start-e2e.ps1`; zone 1: `Builds/start-zone-smoke.ps1` (pid 16820).
- A = main Editor, AccountID 8, CharacterID 13, EntityID 49 (client 1). B = virtual player, AccountID 80, CharacterID 85, EntityID 50 (client 2).
- Logs: the two Editor logs (`%LOCALAPPDATA%\Unity\Editor\Editor.log`, `Library/VP/mppm8c2ff33f/Logs/Editor.log`) and `%LOCALAPPDATA%\IronGrind\zone-ms007.log`. Times are UTC.

## Results

| AC | Check | Result | Evidence |
|----|-------|--------|----------|
| AC-10 | B presses Leave; A sees B removed within ~1 s | **PASS** | B `leave: logout sent` 12:50:11.432; A `entity removed id=50` 12:50:11.753 = about 0.32 s. User: "B disappeared right away". |
| AC-10 | Clean-logout save in the zone log | **PASS** | `Clean logout started for account 80 (client 2) at tick 488`; `SaveSession for CharacterID(85) took 92.4321 ms`; `Clean logout done for account 80; closing client 2`. |
| AC-10 | `PlayerLeftZone` is `Graceful` | **PASS (indirect)** | The zone does not log the message. A received the removal, and the "done" line comes after `ProcessExplicitDisconnect`, which only sends `Graceful`; the value itself is asserted in `ZoneInstancing_Logout_tests`. |
| AC-10 | No ghost; server closes the transport | **PASS** | The session is released before the "done" line, with no error logged; B `closed by server after logout` 12:50:11.825, then `session ended`, no reconnect. |
| Regression | EditMode suite (`!Database`) | **PASS** | 10803 passed / 0 failed (2026-12-14 12:06Z). The run before it failed on TD-110 (known flake) and on an assertion in the new test, since removed. |

## Finding: stopping Play does not deliver the logout

A did not press Leave; Play was stopped 9.7 s after B left. `OnDestroy` called `LeaveImmediately()`: `leave: logout sent` 12:50:21.418, `leave now` 12:50:21.420. The zone log has no logout for account 8, so the request never arrived. This is the fallback that `LeaveImmediately()` documents (the transport shuts down before the request is flushed) and is outside AC-10. It was seen once, in the Editor; a player build or iOS was not tested.

Ghost check: with no session left the zone closes itself after 2400 ticks (2 min), so a clean leave by A would have closed it at about 12:52:21. It was still running at 12:52:59, so A's session was still held. Logged as TD-137.
