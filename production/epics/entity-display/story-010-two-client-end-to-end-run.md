# Story 010: Two-Client End-to-End Run

> **Epic**: Entity Display
> **Status**: Ready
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
**Engine Notes**: Two clients on one machine: Editor + a Windows client build, or Multiplayer Play Mode if installed — decide at readiness. Device draw-call and frame-time checks (ADR-017 (1)–(3)) stay deferred to the iOS build.

---

## Acceptance Criteria

- [ ] Two clients in the zone: each sees the other's capsule at its server position and moving when the other uses the joystick.
- [ ] A mob respawning while both are in the zone appears on both (`MobEnteredZone`).
- [ ] Killing a mob: both see it turn to the dead material; it disappears after the corpse linger (`MobLeftZone`); the killer's hostile target clears.
- [ ] Targeting a mob shows its HP changing in the target mirror (`EntityHealthUpdate`) — logged or shown in the dev harness.
- [ ] Client B leaving: its capsule disappears on client A (`PlayerLeftZone`).
- [ ] Camera follows the local capsule on each client without visible jitter.
- [ ] TD-127: attempt a real Warrior Stab accepted on a mob in range (AC-CUI-8 as written) and AC-CUI-21 (locked → ready on `SkillUnlockNotification` from a kill's level-up); record pass, fail or not reachable.
- [ ] TD-128 marked resolved in `docs/tech-debt-register.md` if the death/despawn/HP rows pass; TD-127 narrowed or closed by the result.
- [ ] Teardown: no exceptions or errors in either console; warnings copied to the evidence.

---

## Implementation Notes

- Setup follows story 013 of Client State Mirror (`production/qa/evidence/client-state-mirror-013-evidence.md`): portable PostgreSQL, gateway, zone server build, dev accounts; a second dev account / character for client B.
- Fixes found during the run go back to the owning story or a new tech-debt row, with the user's decision.
- Watch remote facing (story 006): facing comes from per-tick position deltas at 1 cm resolution; note any visible yaw jitter on slow or diagonal movers (fix in story 008 by view smoothing, or raise `FACING_MIN_MOVE_M`).

---

## Out of Scope

- Device-only checks (iOS build).
- Client-Side Prediction smoothness.

---

## QA Test Cases

- **AC-1**: Setup: two clients entered. Verify: A moves B's capsule only when B moves. Pass: positions match within one tick step on both screens.
- **AC-2**: Setup: kill a mob, wait for its respawn timer. Verify: new capsule on both clients. Pass: appears on both, at the spawn point.
- **AC-3**: Setup: A targets and kills a mob. Verify: dead material on both, gone after ~1.5 s, A's target cleared. Pass: all three.
- **AC-4**: Setup: A targets a mob and hits it. Verify: HP values decrease in the harness log. Pass: values match the damage.
- **AC-5**: Setup: B leaves. Verify: capsule removed on A. Pass: removed.
- **AC-6**: Verify: camera stays on the local capsule while moving and turning. Pass: no visible jitter.
- **AC-7/8**: TD-127 rows attempted; register updated per result.
- **AC-9**: consoles clean at teardown.

---

## Test Evidence

**Story Type**: Integration (documented playtest)
**Required evidence**: `production/qa/evidence/entity-display-010-evidence.md` — screenshots, console notes, user sign-off

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Stories 001–009
- Unlocks: Epic completion
