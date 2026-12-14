# Evidence: Entity Display Story 010 (two-client end-to-end run)

**Story**: `production/epics/entity-display/story-010-two-client-end-to-end-run.md`
**Type**: Integration (documented playtest; harness helpers covered by EditMode tests)
**Date**: 2026-12-11
**Tester**: user (manual run in the Editor and a Multiplayer Play Mode virtual player); log lines read by Claude from the two Editor logs and the zone log
**Build**: run on `2ed96e1` + the logging fix, committed after the run as `32e359a` (code-review fixes after that: harness logs and tests only); Unity 6.3 LTS (6000.3.10f1); zone server build `Builds/ZoneServer` from 2026-12-11 11:25 (no server code changed since)

## Setup

1. Services: PostgreSQL, Caddy and the gateway (`Builds/start-e2e.ps1`, `ZONE_LAUNCHER=none`) were already running; zone 1 started by Claude with `Builds/start-zone-smoke.ps1` before each run (pids 17772, 1668, 8700, 18132).
2. Two clients on one machine (decided at readiness / dev-story): client **A** = main Editor in Play Mode on `Assets/Scenes/DevHarness/ClientBootstrap.unity`, account `zetest`, character `Juanperez` (CharacterID 13); client **B** = Multiplayer Play Mode 2.0.2 virtual player (Player 2, project folder `Library/VP/mppm8c2ff33f`), account `zetest_v3f`, character `Juanperez_v3f` (CharacterID 85) — names from `VirtualPlayerNames` (log: `virtual player: user=zetest_v3f character=Juanperez_v3f`).
3. Logs: A = `%LOCALAPPDATA%\Unity\Editor\Editor.log`, B = `Library/VP/mppm8c2ff33f/Logs/Editor.log`, zone = `%LOCALAPPDATA%\IronGrind\zone-ms007.log`. Harness lines carry the `[ClientBootstrap]` prefix.
4. Harness additions (DevHarness only): `TargetHealthLog` (`target set` / `target hp=… [dead]` / `target cleared`), `EntityLifecycleLog` (`entity added` / `entity removed`), `RegistryNearestMob` ("Target nearest mob" from the registry). The first two were added during the run, after run 2 (see below). EditMode suite: 10742 passed / 0 failed / 137 skipped before the logging fix; all green after it (user, Test Runner, count not recorded); count after the code-review fixes recorded at `/story-done`.

### Run conditions found during the run

- The zone closes itself after 2 min with no session (`Closed(Idle)` at tick 2400); a client then reports `entry failed reason=LoginFailed`. The zone was restarted right before each Play.
- Leave only closes the connection (TD-103, no logout message): the server keeps the character as a ghost for 10 s heartbeat + 300 s `SESSION_TTL_SECONDS`.
- Re-entering while the previous session is a ghost admits the character again as a new entity. Logged as TD-136 during this run; corrected 2026-12-14: not a bug, the old entity is removed first (see Findings).
- The Game view mouse drives the joystick ("Use Mouse Input", TD-135); both players used the mouse.

## Dev data change (local database only)

To reach level 5 (Warrior Stab, skill 102, `UnlockLevel: 5`) without ~80 kills, B's experience was raised while the zone was closed (no ghost to overwrite it), user decision 2026-12-11 19:12 UTC:

```sql
UPDATE character_records SET experience = 1740
WHERE character_id = 85 AND character_name = 'Juanperez_v3f' AND level = 2 AND experience = 220;  -- UPDATE 1
```

L5 threshold 1752 (`XpThresholdTable`); type-1 mob `KillXP` 20 (`MobRoster.asset`).

## Results

| AC | Check | Result | Evidence |
|----|-------|--------|----------|
| AC-1 | Each client sees the other's capsule move | **PASS** | User, run 1 (17:20): both players moved with the joystick and saw each other move. Confirmed visually; "within one tick step" was not measured. |
| AC-2 | Respawned mob appears on both | **PASS** | Run 3 (18:10): 11 respawns, each `entity added id=N kind=Mob type=1 hp=55/55` on A and B within ~25 ms, e.g. id 51 at 18:10:51.569 (A) / 18:10:51.564 (B); ids 51–61. User confirmed on screen. |
| AC-3 | Kill: dead material on both, removed after the corpse linger, killer's target cleared | **PASS** | Mob 51 (killed by B): `target hp=27/55 id=51 dead`, `target cleared id=51` 18:11:13.016; `entity removed id=51` 18:11:14.509 (B) / 18:11:14.523 (A) = 1.5 s (`DEATH_LINGER_TICKS_DEFAULT` 30). Same pattern for mob 13 (killed by A) and ids 52–57. User confirmed dead material on both and target cleared. |
| AC-4 | Target HP from `EntityHealthUpdate` | **PASS** | `target hp=` lines fall on each hit and end dead: 55 → 27 → dead (auto-attack), 55 → 44 → 16 → dead (with a cast), 55 → 11 → dead (Stab). The first line comes with the first hit (the registry raises a change only when HP changes). |
| AC-5 | Client leaving removes its capsule on the other | **PASS with deviation** (removed after 5 min 8 s, the ghost TTL) | Roles swapped from the story (A left, B observed; the path is symmetric). A left 18:14:51; B, still in the zone, logged `entity removed id=62` at 18:19:59 = 5 min 8 s (10 s heartbeat + 300 s ghost, TD-103). User confirmed. Removal right after Leave needs the logout message (TD-103, next item). |
| AC-6 | Camera follows the local capsule, no jitter | **PASS** | User: 10 s+ of movement with turns on each client; capsule kept its screen position. `camera follows the local view entity=…` on each entry. |
| AC-7 | TD-127: AC-CUI-8 (Warrior Stab accepted on a mob in range, cooldown display) | **PASS** | Run 4 (19:15, B at L5): `cast result skill=102 accepted clientTick=1389`, mob 51 55 → 11 → dead; `cooldown skill=102 expiry=1427 … remaining=38 ticks`; `cooldown over skill=102 expiry=1427 clientTick=1427` (2.0 s, 40 ticks). User confirmed the arc and countdown on S2 on a re-check. Note: skill 101 (Slash) has `CooldownTicks: 0`, so it never shows an arc (expected). |
| AC-7 | TD-127: AC-CUI-21 (locked → ready on `SkillUnlockNotification` from a kill's level-up, S2 and S6 same frame) | **PARTIAL** | First kill at 19:15:02.94 (tick 1091): max HP 420 → 480 in that tick = L2 → L5 (CR-2.9, three level-ups). User: Stab unlocked at L5. Stab was bound to S2 11 s later (`bar layout … s2=Skill 102` at tick 1310), so the as-written case (pre-bound locked S2 + S6 drop the lock in the same frame, no rebind) was not exercised. Stays open in TD-127. |
| AC-8 | TD-128 confirmed / TD-127 narrowed | **DONE** | TD-128 stays RESOLVED (AC-2–4 pass). TD-127 narrowed: AC-CUI-8 as written closed; AC-CUI-21 pre-bound case, AC-AB-02 and AC-CUI-17 (iOS) remain. |
| AC-9 | Teardown: no exceptions or errors | **PASS** | No exceptions or errors in A, B or the zone log across the runs. Searched each log from the run start with `grep -a -B6 "^UnityEngine.Debug:Log(Warning\|Error)\|Exception"` (client logs) and `grep "^\[" … \| grep -i error` (zone log): only the warnings below, no `LogError`, no exception. |

### Warnings (copied from the consoles)

| Warning | Where | Count per run | Assessment |
|---------|-------|---------------|------------|
| `Client request not sent by ClientMovementIntentSender: the zone session is not Entered.` | A and B | 1–3, right after Leave | Expected: the joystick still sends for a frame after the session ends. |
| `[SkillBarPresenter] No skill icon for Skill id 101; showing the placeholder.` (and 102) | A and B | 1–2 | Expected: no skill icon art yet. |
| `[ClientMessageOutbox] UnknownClient: clientId=N - type 0xE135 / 0xE133 dropped` | zone | 1–2 after a client left | Messages for a client already removed; harmless. |
| `[CharacterPersistence] SaveSession for CharacterID(13) took 51.9 ms (warning at 50 ms)` | zone | 1 | Slightly over the 50 ms warning on the dev machine. |

## Findings

- **TD-136 (new, logged 2026-12-11)**: logging in again while the previous session is a ghost admits the same character as a new entity. Seen on the wire: A's entry snapshot at 18:14:45 listed B's old entity 50 (ghost, 420/420) and A then got `PlayerJoinedZone` for B's new entity 63. **Correction 2026-12-14: not a bug.** A's log also shows `entity removed id=50` at 18:14:47.574, before `entity added id=63` at 18:14:48.207: the gateway evicts the old session before it admits the new login. TD-136 closed.
- **TD-103 (existing)**: Leave is a transport drop; the capsule disappears for others only after 5 min 10 s. User asked for faster removal → TD-103 is the next item (logout message → immediate `PlayerLeftZone`). The 300 s ghost for real drops is a GDD rule (`networking-session.md` CR-NET-6.1, safe range 60–600 s).
- **Observation**: a remote player added by `PlayerJoinedZone` reads `hp=0/0` in the client registry until an `EntityHealthUpdate` arrives (the message carries no HP). Nothing displays it yet.
- **Not a bug**: the first `target hp=` line of a full-health mob comes with its first hit (e.g. `27/55` after one 28-damage hit), because the registry raises `StateChanged` only on a change.

## Sign-off

- User: AC-1, AC-2, AC-3, AC-5, AC-6, AC-7 (Stab cooldown) confirmed on screen during the run, 2026-12-11.
