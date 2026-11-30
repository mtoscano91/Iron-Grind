# Story 007: Action Bar Presenter and Layout — Slots, Arcs, Badges, Expand / Collapse

> **Epic**: Combat UI (Action Bar)
> **Status**: Ready
> **Layer**: Presentation
> **Type**: UI
> **Manifest Version**: 2026-11-27

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-1, 5–10, 19, 21, Visual/Audio, UI Requirements; `design/ux/action-bar.md` Layout Zones, Component Inventory, States & Variants, Transitions & Animations, Accessibility
**Requirement**: `TR-cui-001`, `TR-cui-002`, `TR-cui-003`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008: Combat UI Framework (+ Amendment A1); ADR-005: UI Toolkit
**ADR Decision Summary**: Painter2D `generateVisualContent` arc per slot, `MarkDirtyRepaint()` per frame while cooling down; `SkillBarPresenter` MonoBehaviour drains queued inputs in `Update()`; Unity 6.0 USS event names; A1: potion slots, slide/fade expand.

**Engine**: Unity 6.3 LTS | **Risk**: HIGH
**Engine Notes**: Verify `Painter2D.Arc(Vector2, float, float, float, ArcDirection)` against the 6.3 docs before use; verify USS `transition` on `opacity` / `translate` on iOS Metal (ADR-008 Engine Compatibility, A1 item 3). `[SerializeField]` on fields only.

**Control Manifest Rules (this layer)**:
- Required: UI Toolkit only; `SkillBar_PanelSettings.sortingOrder = 1`; `PickingMode.Ignore` set on every overlay leaf (arc, lock, badges, disabled mask); safe area via `RuntimePanelUtils.ScreenToPanel`; positional animation via `style.translate`
- Forbidden: `VisualElement.transform` setter; writing VisualElements from message handlers; deprecated event names (`ExecuteDefaultAction…`, `PreventDefault()`); shader-based arc
- Guardrail: 8 concurrent arcs ≤ 0.3 ms per frame on iPhone SE 3 (performance-analyst gate, CR-CUI-19)

---

## Acceptance Criteria

- [ ] SE layout (AC-AB-01): S1–S4 x 375–607, y 315–367; [+] x 615–659, y 319–363; S5–S8 y 255–307; slots 52 dp with 40 dp icon, 8 dp gaps; 292 dp footprint exposed as `SkillBarConstants.ZONE_E_WIDTH_DP`. Notched device: all inside the safe area (iPhone 14 Pro, both landscape orientations).
- [ ] Each slot renders its story-004 state: icon, lock + 50%, 50% + grey + arc + seconds (16 sp), potion tier chip and stock badge (14 sp; red at 1; "0" + 30% icon), empty outline, Disabled 50%.
- [ ] Arc: clockwise from 12 o'clock, 60 fps `Time.time` interpolation, hidden (`display: none`) at fraction ≤ 0; every slot of a potion type shows the same arc in the same frame.
- [ ] Expand: slide 8 dp + fade 160 ms ease-out; collapse 100 ms linear then `display: None` on `TransitionEndEvent` with the collapse-pending guard; Reduce Motion fade only; primary row never moves (AC-CUI-2).
- [ ] Feedback from story 006 decisions: shake (±4 dp, 3 cycles, 180 ms; Reduce Motion red outline 200 ms), lock pulse, red / purple flashes, toasts over the bar; cooldown-ended rim flash (none for Out of stock + cooldown). *(Added at story 006 readiness 2026-11-30:)* map each `ActionBarFeedback` value + skill / item id + unlock level to its localized string (story 006 builds no strings); recognise a tap (hold < 500 ms, movement < 8 dp) before calling `ActionBarTapPipeline.OnSlotTapped`; pass `LayoutSendDebounceMs` (default 300) from config to the pipeline constructor.
- [ ] With all 8 slots cooling down the HUD holds 60 fps on the SE (profiler capture; device run when the iOS build exists, Editor capture until then).
- [ ] The DevHarness drives the bar with fake views (all states reachable from harness buttons).

---

## Implementation Notes

- Build on the ADR-008 `SkillBarPresenter` sketch, extended per A1 to `ActionSlotState`; inputs queued, drained in `Update()`.
- Put UXML / USS under `Assets/UI/HUD/CombatUI/` (split `USS_CombatUI.uss` and `USS_CombatUI_Animations.uss`, combat-ui.md UI Requirements); presenter in `src/Client/UI/CombatUI/`, harness in `src/DevHarness/UI/`.
- Read the existing `PlayerResourceClusterPresenter` + harness pairing as the template.

---

## Out of Scope

- Story 008: long-press and the binding menu; Story 009: auto-attack toggle; real data (Client State Mirror epic); bar editor (Inventory UI epic).

---

## QA Test Cases

- **AC-1 Layout**: Setup: harness, SE Game view (watch the Game view Scale — memory `reference_hud_harness_game_view`). Verify: measured rects. Pass: within 1 dp of the numbers; 14 Pro screenshots show nothing under the island or home indicator.
- **AC-2 States**: Setup: harness sets each state on S1–S8. Verify: screenshot per state. Pass: matches action-bar.md States table and wireframe.
- **AC-3 Arc**: Setup: 2 s skill cooldown and a shared HP cooldown on S3 + S6. Verify: smooth arc (no 20 Hz stepping), S3 = S6 every frame, hidden at end. Pass: as described.
- **AC-4 Expand**: Setup: tap [+] / [−], then Reduce Motion on. Verify: timings by frame capture. Pass: ≤ 160 / 100 ms, no slide under Reduce Motion, S1–S4 static.
- **AC-5 Feedback**: Setup: harness fires each feedback decision. Pass: each animation as specified; no shake on the cooldown decision.
- **AC-6 Perf**: Setup: 8 slots cooling down. Verify: profiler. Pass: bar update ≤ 0.3 ms, 60 fps.

---

## Test Evidence

**Story Type**: UI
**Required evidence**: `production/qa/evidence/combat-ui-action-bar-presenter-evidence.md` (screenshots + profiler capture) — sign-off required

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 004, Story 006
- Unlocks: Story 008, Story 009
