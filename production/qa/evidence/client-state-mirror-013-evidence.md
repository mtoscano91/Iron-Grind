# Evidence: Client State Mirror Story 013 (Combat UI end-to-end checks, TD-127)

**Story**: `production/epics/client-state-mirror/story-013-td127-end-to-end-run.md`
**Type**: Integration (EditMode tests + manual run in the bootstrap scene)
**Date**: 2026-12-09
**Tester**: user (manual run in the Editor); log lines read from the Editor log and the zone log; confirmations recorded at `/story-done`
**Build**: commit `1f4484f` plus the story's uncommitted changes (reconnect retry, harness run log), Unity 6.3 LTS Editor; zone server rebuilt 2026-12-09 17:27 local (`Builds/ZoneServer`, `IronGrind.ServerLogic.dll`); local PostgreSQL 16 + Caddy + gateway (`ZONE_LAUNCHER=none`)

## Setup

1. Zone server rebuilt (the previous build was from 2026-11-16, before this epic's server messages). The build's settings side effects (`PC_RPAsset.asset`, `UniversalRenderPipelineGlobalSettings.asset`, `ProjectSettings.asset`, `UnityConnectSettings.asset`) were reverted.
2. `Builds/start-e2e.ps1` (PostgreSQL, Caddy, gateway), then `Builds/start-zone-smoke.ps1` (zone 1, port 7777) before each run.
3. Scene `Assets/Scenes/DevHarness/ClientBootstrap.unity`. Dev account changed in the Inspector (not saved) to username `cs013a`, character `Firstfill` (class 0, Warrior; CharacterID 61, AccountID 56).
4. Harness additions for this run (editor-only): `ClientBootstrapRunLog` Console lines (cast results, cooldown expiry changes, "cooldown over" with the previous frame's tick, HP / MP, bag totals, server and bar layouts) and the "Pause On First Snapshot" checkbox (`Debug.Break` at the first snapshot).

### Run conditions found during the run

- The zone server closes itself after 120 s with no player (`ZONE_IDLE_CLOSE_SECONDS`); it was restarted before each Play.
- Leave and exit Play only close the connection (the client has no logout message). The server keeps the character as a ghost and saves it when the session TTL ends, 300 s later (`SESSION_TTL_SECONDS`). Every database edit below waited for `save_version` to rise first.
- Frame-stepping from Play start makes the client's 10 s connect timeout fire (the timer counts real time, the connection only moves on frames). Hence the auto-pause at the first snapshot.
- A long Editor pause (over the server's 10 s heartbeat timeout) drops the connection; the client then reconnects with its token (seen once, 21:29:26 UTC, same entity 49).

## SQL used

Read with `psql -h 127.0.0.1 -U irongrind -d irongrind` (password from the secrets file, never printed).

```sql
-- checks (AC-CUI-3, AC-CUI-6 / 18)
SELECT character_id, character_name, level, save_version, last_saved_at_utc,
       octet_length(action_bar_layout), encode(action_bar_layout, 'hex')
FROM character_records WHERE lower(character_name) = lower('Firstfill');

-- setup for Rush and the potion (after the save at 21:53:00 UTC, save_version 6)
UPDATE character_records
SET level = 20,
    current_hp = max_hp / 2,
    inventory_slots = jsonb_set(inventory_slots, '{0}', '{"item_id": 29, "count": 5, "enhancement_level": 0}')
WHERE character_id = 61 AND save_version = 6;

-- MP refill after four Rush casts (after the save at 22:13:17 UTC, save_version 12)
UPDATE character_records SET current_mp = max_mp WHERE character_id = 61 AND save_version = 12;
```

## Results

| Check (story AC) | Expected | Result |
|---|---|---|
| Clock (automated) | `SessionTickClock_tests.cs` (19) + composition test | PASS: EditMode suite all green in the Test Runner (user, 2026-12-09, after the last change) |
| AC-CUI-3 / AC-AB-11 first fill | New character's first entry: the bar fills with the server default layout; no empty frame after the first filled one | PASS. Auto-pause at `snapshot assembled bytes=1742`, `entered entity=49 serverTick=458` (21:27:42 UTC). Slot 1 filled (Slash, drawn as the icon fallback, TD-129) and never empty again over 20–30 stepped frames (user). Screenshot: `production/qa/evidence/devharness-013-2a.png`. Saved layout 21:34:30 UTC: `save_version 1`, 41 bytes, `0165` + 39 zero bytes (slot 1 = skill 101 Slash) |
| AC-CUI-6 / AC-CUI-18 / AC-AB-17 layout kept | A changed slot is the same after Leave + enter, exit Play + Play, log out + in | PASS. Edit: `bar layout s1=Empty …` then `… s4=Skill 101 …` (21:40:31). (1) Leave 21:40:42, entered 21:40:55: `server layout s1=Empty s2=Empty s3=Empty s4=Skill 101 …`. (2) Exit Play 21:41:12, entered 21:41:21: same. Saved 21:46:40 UTC, `save_version 5`, 41 bytes, `0165` at slot 4. (3) Zone server restarted (new process, tick 0), `LoadCharacter ok … CharacterID(61)`, entered 21:47:47: `server layout … s4=Skill 101 …` |
| AC-CUI-8 Rush arc | Arc shrinks every rendered frame; empties within one tick of the server expiry | PASS. Arc shrank on every Step (user, 21:55 run). Clean run 22:14: `cast result skill=104 accepted`, `cooldown skill=104 expiry=719`, `cooldown over skill=104 expiry=719 clientTick=719 previousFrameTick=718`; second cast `expiry=1329`, `cooldown over … expiry=1329 clientTick=1329 previousFrameTick=1328`. (Earlier runs: 70 ticks late with the Editor paused through the expiry; 4 ticks late in one run before the previous-frame tick was logged, most likely a slow frame) |
| AC-CUI-9 cooldown after a drop | On re-entry the arc resumes from `SkillCooldownSnapshot` and empties at the server expiry | PASS on the GDD's pass / fail conditions (see notes). Cast 22:14:46 `expiry=1329`; Drop 22:14:48; `reconnect refused; retry 1/4 … 4/4`; `reconnect ok` 22:15:03.698; `entered entity=49`; zone log `Reconnect client 2 CharacterID(61) -> EntityID(49) (was client 1)`; arc resumed and ended at `clientTick=1329` |
| Drop button | Shown only while `Entered`; logs the drop; zone log shows a reconnect to the same entity | PASS. Hidden while reconnecting, back after entry (user). `[ClientBootstrap] … dropping the connection (token reconnect)`; zone log reconnect line above (no new admission) |
| Potion use | HP potion tap: stock −1, HP rises | PASS. 21:57:34: `hp 200 -> 280 / 400`, `bag item=29 total 5 -> 4`, no `use item rejected`; stock badge 5 → 4 (user) |

**Other lines seen**: `cast result skill=104 rejected code=InsufficientMana` with the prediction reverted (`expiry=0`) after four casts left 20 MP (correct server behaviour). On exit Play a `disconnected` and one `reconnect refused; retry 1/4` appear just before `leave`: Unity stops the network before the harness's `OnDestroy`; harmless. The only errors in the Editor log are expected ones from EditMode tests run in the same Editor session.

## Findings from the run (fixed in this story)

- **Reconnect refused while the server still saw the connection.** The client tried one token login 80 ms after the drop; the zone refuses a reconnect while the session is `Connected` (`GatewayReconnectHandler`) and only moves it to `Disconnected_SessionActive` after its 10 s heartbeat timeout (`ConnectionStateMachine.HEARTBEAT_TIMEOUT_SECONDS`). Fix: `ClientZoneSession` retries a refused reconnect login with the same token, `ReconnectLoginAttempts` = 5, waits `ReconnectRetryBaseDelaySeconds` = 1 doubling (1, 2, 4, 8 s = 15 s, longer than the 10 s timeout); tests in `tests/EditMode/Client/ClientZoneSession_tests.cs`. User approved 2026-12-09.

## Notes

- **AC-CUI-9 "Ready first"**: the story text said the slot first shows Ready. The GDD AC-CUI-9 fails only if the slot shows a cooldown before `SkillCooldownSnapshot` arrives or does not update when it does; neither happened. The snapshot is applied in the same frame as entry, so there is no visible Ready moment.
- **Locked while reconnecting**: during the reconnect (about 15 s) slot 1 showed **Locked**: `ClientSkillStateMirror.OnZoneExit` clears the unlock flags with the cooldowns. CR-CUI-20 covers zone entry only, not the reconnecting bar. User decision 2026-12-09: log it (TD-131, Combat UI GDD open question OQ-CUI-8), not fix it here.
- **Reconnect takes 10–15 s**: a consequence of the server's heartbeat-timeout-only detection (TD-132).
- Slot icons are the fallback (no skill icon art, TD-129); slots were identified by the Console layout lines.

## Deferred rows (stay in TD-127)

- AC-CUI-8 as written (real Warrior Stab accepted on a mob) and AC-CUI-21 (locked → ready by gaining a level from a kill): need client movement.
- AC-AB-02 (request in the touch-up frame) and AC-CUI-17 (two-finger tap): need a device (TD-122 / TD-124).

## Sign-off

User confirmed the visual checks (first fill, arc per frame, drop button, potion stock) and the results above, 2026-12-09 (`/story-done`).
