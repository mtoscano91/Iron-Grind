# Story 010: Two-Client End-to-End Run

> **Epic**: Entity Display
> **Status**: Complete (2026-12-11)
> **Layer**: Presentation
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: S–M

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` (all ACs end to end); `design/gdd/movement-system.md` CR-MOV-3, CR-MOV-6; TD-127 open rows (`design/gdd/combat-ui.md` AC-CUI-8 real Stab on a mob, AC-CUI-21 unlock from a kill's level-up); TD-128
**Requirement**: `TR-ent-011`

**ADR Governing Implementation**: ADR-017 (whole decision, Validation Criteria "Manual")
**ADR Decision Summary**: Two clients see each other move; mobs appear, die (dead material) and disappear after the corpse linger; camera follows the local player.

**Engine**: Unity 6.3 LTS | **Risk**: HIGH (first multi-client visual run)
**Engine Notes**: Two clients on one machine via **Multiplayer Play Mode** (`com.unity.multiplayer.playmode`, user decision 2026-12-11 at dev-story; replaces the readiness choice of a Windows client build, which would need the Editor-only `IronGrind.DevHarness` assembly and its `AssetDatabase` item loading moved into a development-build assembly). Client A = the main Editor in Play Mode on `Assets/Scenes/DevHarness/ClientBootstrap.unity`; client B = one Multiplayer Play Mode virtual player (Window > Multiplayer > Multiplayer Play Mode, activate Player 2). The virtual player runs the same scene and config asset; `VirtualPlayerNames` gives it its own account (username and character name + `_v` + two letters/digits of its `Library/VP/<folder>`). The package is added by the user through the Package Manager (the version Unity 6.3 offers), recorded in `.claude/docs/technical-preferences.md`; it is Editor-only and not in any build. Device draw-call and frame-time checks (ADR-017 (1)–(3)) stay deferred to the iOS build.

---

## Acceptance Criteria

- [x] Two clients in the zone: each sees the other's capsule at its server position and moving when the other uses the joystick.
- [x] A mob respawning while both are in the zone appears on both (`MobEnteredZone`).
- [x] Killing a mob: both see it turn to the dead material; it disappears after the corpse linger (`MobLeftZone`); the killer's hostile target clears.
- [x] Targeting a mob shows its HP changing (`EntityHealthUpdate`): the dev harness logs `target hp=<current>/<max> id=<id>` each time the targeted mob's HP changes in the client entity registry; HP goes down on each hit and reaches 0 when the mob dies (`EntityDied`).
- [x] Client B leaving: its capsule disappears on client A (`PlayerLeftZone`).
- [x] Camera follows the local capsule on each client: during 10 s of joystick movement with at least two turns, the local capsule stays at the same screen position (as story 009 smoke check 3); user sign-off.
- [x] TD-127: attempt a real Warrior Stab accepted on a mob in range (AC-CUI-8 as written) and AC-CUI-21 (locked → ready on `SkillUnlockNotification` from a kill's level-up); record pass, fail or not reachable.
- [x] TD-128 (already RESOLVED 2026-12-10 by stories 001–007): resolution confirmed in `docs/tech-debt-register.md` if the spawn / death / despawn / HP rows (AC-2–4) pass, or reopened with the failing row; TD-127 narrowed or closed by the result.
- [x] Teardown: no exceptions or errors in either console; warnings copied to the evidence.

---

## Implementation Notes

- Setup follows story 013 of Client State Mirror (`production/qa/evidence/client-state-mirror-013-evidence.md`): portable PostgreSQL, gateway, zone server build, dev accounts; a second dev account / character for client B (derived for the virtual player, see Engine Notes).
- Code scope (small, DevHarness only, no game-code change): `TargetHealthLog` (subscribes to `IClientEntityRegistry.StateChanged`, logs `target hp=<CurrentHP>/<MaxHP> id=<id>[ dead]` via `Milestone` when the target's HP or dead flag changed, including a death that arrives after the mirror cleared the target, plus `target set` / `target cleared` lines from a per-frame `Tick`; disposed with the entity display); `EntityLifecycleLog` (`entity added id= kind= [type=] hp=` / `entity removed id=` from the registry, log proof for AC-2, AC-3 removal and AC-5; added during the run 2026-12-11); `VirtualPlayerNames` (virtual player account); `RegistryNearestMob` ("Target nearest mob" now picks the nearest living mob from the registry, so respawned mobs can be targeted; the entry-snapshot pick stays as fallback). Tests: `tests/EditMode/EntityDisplay/TwoClientHarness_tests.cs`.
- Fixes found during the run go back to the owning story or a new tech-debt row, with the user's decision.
- Watch remote facing (story 006): facing comes from per-tick position deltas at 1 cm resolution; note any visible yaw jitter on slow or diagonal movers (fix in story 008 by view smoothing, or raise `FACING_MIN_MOVE_M`).

---

## Out of Scope

- Device-only checks (iOS build).
- Client-Side Prediction smoothness.

---

## QA Test Cases

- **AC-1**: Setup: two clients entered. Verify: A moves B's capsule only when B moves. Pass: positions match within one tick step on both screens.
- **AC-2**: Setup: kill a mob, wait for its respawn timer (common mob: `RESPAWN_DELAY_COMMON_TICKS_DEFAULT` 60 ticks = 3 s after removal). Verify: new capsule on both clients. Pass: appears on both, at the spawn point.
- **AC-3**: Setup: A targets and kills a mob. Verify: dead material on both, gone after the corpse linger (`DEATH_LINGER_TICKS_DEFAULT` 30 ticks = 1.5 s), A's target cleared. Pass: all three.
- **AC-4**: Setup: A targets a mob and hits it until it dies. Verify: `target hp=` lines in A's harness log. Pass: each line lower than the one before, last line 0 (or the target clears on `EntityDied`).
- **AC-5**: Setup: B leaves. Verify: capsule removed on A. Pass: removed.
- **AC-6**: Verify: camera stays on the local capsule while moving and turning. Setup: 10 s of joystick movement with at least two turns, on each client. Pass: local capsule stays at the same screen position; user signs off.
- **AC-7/8**: TD-127 rows attempted; register updated per result.
- **AC-9**: consoles clean at teardown.

---

## Test Evidence

**Story Type**: Integration (documented playtest)
**Required evidence**: `production/qa/evidence/entity-display-010-evidence.md` — screenshots, console notes, user sign-off

**Status**: [x] Created — `production/qa/evidence/entity-display-010-evidence.md` (user sign-off 2026-12-11)

---

## Dependencies

- Depends on: Stories 001–009
- Unlocks: Epic completion

---

## Completion Notes

**Completed**: 2026-12-11
**Criteria**: 9/9 (AC-1–AC-6, AC-8, AC-9 pass; AC-5 passes only after the 10 s + 300 s ghost TTL, TD-103; AC-7 recorded: AC-CUI-8 Stab PASS, AC-CUI-21 PARTIAL — unlock on a kill's L2 → L5 level-up seen, pre-bound S2 + S6 case not exercised, kept open in TD-127)
**Test Evidence**: `production/qa/evidence/entity-display-010-evidence.md` (documented two-client playtest, user sign-off); harness helpers covered by `tests/EditMode/EntityDisplay/TwoClientHarness_tests.cs` (60 tests, 4 fixtures). EditMode suite 10777 passed / 0 failed / 137 skipped (Test Runner, 2026-12-11 19:37Z).
**Code Review**: Complete (`/code-review` 2026-12-11: unity-specialist CLEAN, qa-tester GAPS non-blocking → all applied); LP-CODE-REVIEW and QL-TEST-COVERAGE skipped (lean)

### Deviations (advisory)
- **Two-client setup**: Multiplayer Play Mode 2.0.2 virtual player instead of the Windows client build chosen at readiness (the ClientBootstrap harness is in the Editor-only `IronGrind.DevHarness` assembly and loads items through `AssetDatabase`). User decision at `/dev-story`. Package recorded in technical-preferences.
- **AC-5**: the capsule disappears 5 min 8 s after Leave (heartbeat 10 s + `SESSION_TTL_SECONDS` 300 s), because Leave is a transport drop (TD-103, next item per user). Roles swapped in the run (A left, B observed).
- **AC-7 dev data**: B's experience set to 1740 in the local dev database to reach level 5 (user decision); the level-up itself came from a real kill.

### Scope additions (DevHarness only)
`VirtualPlayerNames` (virtual player account), `RegistryNearestMob` ("Target nearest mob" from the registry), `TargetHealthLog` (target set / hp / dead / cleared lines), `EntityLifecycleLog` (entity added / removed, added during the run). No game-code change.

### Findings logged
- TD-136 (new): a fresh login admits a character still present as a ghost (seen on the wire: A received B's ghost 50 and B's new entity 63).
- TD-127 narrowed (AC-CUI-8 closed); TD-128 stays resolved.
