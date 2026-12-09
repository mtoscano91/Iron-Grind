# Story 013: Combat UI End-to-End Checks (TD-127)

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation
> **Type**: UI
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

## Context

**GDD**: `design/gdd/combat-ui.md` ACs, `design/ux/action-bar.md` ACs (the rows listed in TD-127)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008 (combat UI framework)
**ADR Decision Summary**: The action bar's logic is unit / harness tested; these checks confirm it with real server data.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Editor Game view / Device Simulator; device-only rows stay with TD-122 / TD-124.

**Control Manifest Rules (this layer)**:
- Required: evidence doc with screenshots and sign-off

---

## Acceptance Criteria

*The TD-127 rows that do not need a device, run in the story 012 scene:*

- [ ] **AC-CUI-3 / AC-AB-11**: first fill of the bar seen on the client on first entry.
- [ ] **AC-CUI-6 / AC-CUI-18 / AC-AB-17**: layout kept across zones, app restart and relog.
- [ ] **AC-CUI-8**: real Warrior Stab cooldown arc.
- [ ] **AC-CUI-9**: cold start, then `SkillCooldownSnapshot` restores running cooldowns.
- [ ] **AC-CUI-21**: locked → ready on `SkillUnlockNotification`, S2 and S6 in the same frame.
- [ ] **Potion use** (moved here from story 012 at its readiness, 2026-12-09): with the character below max HP, an HP potion tap sends `UseItemRequest`; stock −1 and HP rise on the bar's views.
- [ ] **Device rows**: AC-AB-02 (request in the touch-up frame on device) and AC-CUI-17 (two-finger tap) are recorded as still deferred to TD-122 / TD-124.
- [ ] **TD-127** updated: closed if every non-device row passes, otherwise narrowed to what failed or remains.

---

## Implementation Notes

- A row that fails is fixed in its owning story (or logged as a bug), not patched in the evidence doc.
- Setup gap to settle at this story's readiness (found at story 012 readiness, 2026-12-09): the client does not send movement yet, so the character stays at the spawn point. AC-CUI-8 (accepted Stab), AC-CUI-21 (kill a mob) and Potion use (damaged character) need a mob in melee range and a way to take damage: a spawn next to a mob, a dev character saved damaged, or DevHarness controls.

---

## Out of Scope

- iOS build rows (TD-122, TD-124).

---

## QA Test Cases

- **AC-CUI-3 / AC-AB-11**: Setup: new character, first entry. Verify: bar filled with the server's default layout. Pass: same as the server default, no empty flash longer than one frame (screenshot).
- **AC-CUI-6 / 18 / AC-AB-17**: Setup: change a slot; change zone; restart the client; log out and in. Verify: the changed slot each time. Pass: layout identical after all three.
- **AC-CUI-8**: Setup: Warrior at Stab unlock level. Verify: tap Stab → arc runs for its cooldown. Pass: arc empties at the server expiry (zone log tick vs. visual).
- **AC-CUI-9**: Setup: cast a long cooldown, stop the client, restart. Verify: arc resumes with the remaining time. Pass: arc matches the server's expiry.
- **AC-CUI-21**: Setup: character one XP short of the level unlocking S2 and S6. Verify: kill a mob. Pass: both unlock in the same frame (frame-step screenshot).

---

## Test Evidence

**Story Type**: UI
**Required evidence**: `production/qa/evidence/client-state-mirror-013-evidence.md` with screenshots and sign-off

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 012
- Unlocks: None (closes TD-127's non-device rows)
