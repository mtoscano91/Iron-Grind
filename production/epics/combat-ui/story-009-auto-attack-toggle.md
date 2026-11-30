# Story 009: Auto-Attack Toggle (Zone E, above [+])

> **Epic**: Combat UI (Action Bar)
> **Status**: Ready
> **Layer**: Presentation
> **Type**: UI
> **Manifest Version**: 2026-11-27

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-1 (amended 2026-11-30); `design/gdd/auto-attack-combat.md` Auto-Attack Toggle Button; `design/ux/action-bar.md` Layout Zones E3, Component Inventory, Accessibility, AC-AB-13, AC-AB-15
**Requirement**: `TR-cui-008`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-005: UI Toolkit (HUD-owned element); ADR-012 request sender
**ADR Decision Summary**: HUD element in UI Toolkit; the tap goes out through a Foundation request sender (`SetAutoAttack`, existing message 0xE050).

**Engine**: Unity 6.3 LTS | **Risk**: MEDIUM
**Engine Notes**: Animation via `style.scale` / USS transitions only.

**Control Manifest Rules (this layer)**:
- Required: `style.scale` for the punch / pulse; Reduce Motion honoured
- Forbidden: `VisualElement.transform` setter

---

## Acceptance Criteria

- [ ] 44 dp pill at SE x 615–659, y 263–307, same place collapsed and expanded; ≥ 8 dp from S8 and [+].
- [ ] OFF: dark panel, outline sword; ON: filled sword + Gold `#D4AF37` 1 dp border; ON + combat: pulse 1.0 → 1.05 → 1.0 on each beat; ON + prohibited: Ash `#4A4E57` border + diamond mark.
- [ ] Tap: scale punch 1.0 → 1.15 → 1.0 (80 ms) and one `SetAutoAttack(on / off)` through a request sender; Reduce Motion: no punch, no beat pulse.
- [ ] Disabled (50%) with the bar while dead.
- [ ] In town the NPC Interaction button sits left-aligned at x 375 above the top skill row (y 263–307 collapsed, 203–247 expanded) with no overlap with the toggle (AC-AB-15).
- [ ] No haptics (user decision 2026-11-30).

---

## Implementation Notes

- Toggle state (off / on / combat beat / prohibited) comes from a Foundation view (fake in the harness; real in the Client State Mirror epic).
- The NPC button move is a layout change of the existing HUD element spec (`design/ux/hud.md`); if that button isn't built yet, implement only its position rule in the harness layout and note it.

---

## Out of Scope

- Auto-attack server logic (Auto-Attack Combat epic, Complete).

---

## QA Test Cases

- **AC-1 Position**: Setup: harness, collapsed and expanded. Pass: rect within 1 dp; unchanged across states.
- **AC-2 Looks**: Setup: harness sets each state; colourblind modes. Pass: each state distinguishable by icon fill / mark, not colour alone.
- **AC-3 Tap**: Pass: one `SetAutoAttack` per tap (sender fake log); punch visible; none under Reduce Motion.
- **AC-4 Town**: Setup: harness town flag + NPC in range. Pass: NPC button at x 375, no overlap (screenshots collapsed / expanded).

---

## Test Evidence

**Story Type**: UI
**Required evidence**: `production/qa/evidence/combat-ui-auto-attack-toggle-evidence.md` (screenshots) — sign-off required

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 007
- Unlocks: None
