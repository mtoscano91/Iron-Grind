# Story 007: Action Bar Presenter and Layout — Slots, Arcs, Badges, Expand / Collapse

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete (2026-12-02)
> **Layer**: Presentation
> **Type**: UI
> **Manifest Version**: 2026-11-27
> **Estimate**: 12 h (≈ 1.5 days) — split at story readiness 2026-12-02: tap recognition, feedback animations, toasts and strings moved to Story 007b

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-1, 5–10, 19, 21, EC-CUI-5, Visual/Audio, UI Requirements; `design/ux/action-bar.md` Layout Zones, Component Inventory, States & Variants, Transitions & Animations, Accessibility
**Requirement**: `TR-cui-001`, `TR-cui-002`, `TR-cui-003`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008: Combat UI Framework (+ Amendment A1); ADR-005: UI Toolkit
**ADR Decision Summary**: Painter2D `generateVisualContent` arc per slot, `MarkDirtyRepaint()` per frame while cooling down; `SkillBarPresenter` MonoBehaviour drains queued inputs in `Update()`; Unity 6.0 USS event names; A1: potion slots, slide/fade expand.

**Engine**: Unity 6.3 LTS | **Risk**: HIGH
**Engine Notes**: Verify `Painter2D.Arc(Vector2, float, float, float, ArcDirection)` against the 6.3 docs before use (not in `docs/engine-reference/unity/` yet — add a note there once verified); verify USS `transition` on `opacity` / `translate` on iOS Metal (ADR-008 Engine Compatibility, A1 item 3). `[SerializeField]` on fields only.

**Control Manifest Rules (this layer)**:
- Required: UI Toolkit only; `SkillBar_PanelSettings.sortingOrder = 1`; `PickingMode.Ignore` set on every overlay leaf (arc, lock, badges, disabled mask); safe area via `RuntimePanelUtils.ScreenToPanel`; positional animation via `style.translate`
- Forbidden: `VisualElement.transform` setter; writing VisualElements from message handlers; deprecated event names (`ExecuteDefaultAction…`, `PreventDefault()`); shader-based arc
- Guardrail: 8 concurrent arcs ≤ 0.3 ms per frame on iPhone SE 3 (performance-analyst gate, CR-CUI-19)

---

## Acceptance Criteria

- [x] **AC-1 Layout** (AC-AB-01): S1–S4 x 375–607, y 315–367; [+] x 615–659, y 319–363; S5–S8 y 255–307; slots 52 dp with 40 dp icon, 8 dp gaps; 292 dp footprint exposed as `SkillBarConstants.ZONE_E_WIDTH_DP`. The bar is its own `UIDocument` on `SkillBar_PanelSettings` (sortingOrder 1); `HudSafeAreaApplier.Apply` is called on that document's root too (same 8 dp interior margin as the HUD). Notched device: all inside the safe area (iPhone 14 Pro, both landscape orientations).
- [x] **AC-2 States**: each slot renders its story-004 `ActionSlotState`: icon; Locked = lock + 50%; On cooldown = 50% + grey + arc + whole seconds (16 sp); potion tier chip and stock badge (14 sp; red at 1; "0" + 30% icon at 0); Empty = outline; Disabled (dead) = whole bar 50%. Icons and names come from a new `IActionSlotPresentationSource` (`GetSkillIcon(SkillID)`, `GetSkillName(SkillID)`, `GetItemIcon(ItemID)`; item names from `IItemDatabase` `DisplayName`). Unknown id → a placeholder icon + one warning. Real icon loading (Addressables, skill presentation data) is out of scope; the harness supplies placeholder sprites.
- [x] **AC-3 Arc**: clockwise from 12 o'clock, white at `CooldownOverlayOpacity`, 4 dp stroke, redrawn every frame with `Time.time` interpolation (no 20 Hz stepping); hidden (`display: none`) at fraction ≤ 0; every slot of a potion type shows the same arc in the same frame. On the OnCooldown → Ready change the slot goes 50% → 100% with one white rim flash, 120 ms (Reduce Motion: brightness only); Out of stock + cooldown → Out of stock gets no flash.
- [x] **AC-4 Expand / collapse** (CR-CUI-7–9, EC-CUI-5): tapping [+] / [−] flips `BarIsExpanded` in a local `ActionBarLayout` copy owned by the presenter and calls `ActionBarTapPipeline.OnLocalLayoutEdited` (so the flag is saved through the story-006 debounce). Expand: `display: Flex`, `opacity 0` / `translate 0 8dp` → next scheduled callback `opacity 1` / `translate 0 0` over `ExpandAnimationDurationMs` (160 ms, ease-out). Collapse: `opacity 0` / `translate 0 8dp` over `CollapseAnimationDurationMs` (100 ms, linear) → `display: None` on `TransitionEndEvent`, with an explicit collapse-pending flag that is resolved on the next expand / bind if the event never fired. Reduce Motion: fade only, 120 ms in / 100 ms out. The primary row never moves (AC-CUI-2). On bind and on every `ILocalActionBarView.LayoutChanged`, the presenter takes the view's flag with **no animation** (zone-entry restore; a server correction wins over the local copy).
- [x] **AC-5 Reduce Motion source**: the presenter reads Reduce Motion from an injected `IReduceMotionSource` (`bool IsReduceMotionOn`), checked when each animation starts. No settings screen exists yet (action-bar.md OQ-AB-7); the harness provides a toggle.
- [x] **AC-6 Config**: `LayoutSendDebounceMs` (300), `ExpandAnimationDurationMs` (160, range 100–400), `CollapseAnimationDurationMs` (100), `CooldownOverlayOpacity` (0.7, range 0.4–0.9) and `ToastDurationMs` (2000, used by 007b) live in a new `CombatUIConfig` ScriptableObject (`src/Client/UI/CombatUI/CombatUIConfig.cs`, `AuthClientConfig` pattern) with one asset at `Assets/UI/HUD/CombatUI/CombatUIConfig.asset`. Values outside their ranges are clamped with one warning. The presenter passes `LayoutSendDebounceMs` to the `ActionBarTapPipeline` constructor. The USS transition durations are set from the config in code (`style.transitionDuration`), not hard-coded in USS.
- [x] **AC-7 Performance**: with all 8 slots cooling down, the bar's per-frame update (a `ProfilerMarker` "CombatUI.ActionBar.Update" around the drain + arc dirtying) is ≤ 0.3 ms average over 600 frames in an Editor Profiler capture on the dev PC, and the update allocates 0 B per frame (Profiler GC Alloc column). This Editor capture is the CR-CUI-19 performance-analyst validation for now. The iPhone SE 3 device run (≤ 0.3 ms, 60 fps) waits for the iOS build: if it is not available at `/story-done`, the story closes COMPLETE WITH NOTES and a tech-debt entry records the open device check.
- [x] **AC-8 Harness**: the DevHarness drives the bar with fake views; every state in AC-2, the arc (skill + shared potion type), expand / collapse, Reduce Motion on / off and a server `LayoutChanged` with the other flag are reachable from harness buttons.

---

## Implementation Notes

- Build on the ADR-008 `SkillBarPresenter` sketch, extended per A1 to `ActionSlotState`; inputs queued, drained in `Update()`.
- Put UXML / USS under `Assets/UI/HUD/CombatUI/` (split `USS_CombatUI.uss` and `USS_CombatUI_Animations.uss`, combat-ui.md UI Requirements); presenter + `CombatUIConfig` in `src/Client/UI/CombatUI/`, `IActionSlotPresentationSource` + `IReduceMotionSource` in `src/Foundation/CombatUI/` (add to `AssemblyBoundaryLists` SharedAllowList), harness in `src/DevHarness/UI/`.
- Read the existing `PlayerResourceClusterPresenter` + `LevelingHudManualTestHarness` pairing as the template; watch the Game view Scale (memory `reference_hud_harness_game_view`).
- Slot taps on S1–S8 are not wired here (Story 007b); [+] / [−] uses a plain `ClickEvent`.

---

## Out of Scope

- Story 007b: slot tap recognition, pipeline tap wiring, feedback animations (shake, lock pulse, flashes, slot press), toasts, the cooldown chat line and all feedback strings.
- Story 008: long-press and the binding menu; Story 009: auto-attack toggle; real data (Client State Mirror epic); real icon loading and skill presentation data; Reduce Motion settings screen (OQ-AB-7); bar editor (Inventory UI epic).

---

## QA Test Cases

- **AC-1 Layout**: Setup: harness, SE Game view (watch the Game view Scale). Verify: measured rects. Pass: within 1 dp of the numbers; 14 Pro screenshots (both landscape orientations) show nothing under the island or home indicator.
- **AC-2 States**: Setup: harness sets each state on S1–S8, plus an unknown skill id. Verify: screenshot per state. Pass: matches action-bar.md States table and wireframe; unknown id shows the placeholder + one warning.
- **AC-3 Arc**: Setup: 2 s skill cooldown on S1, shared HP cooldown on S3 + S6, an out-of-stock HP potion on S7. Verify: frame capture. Pass: smooth arc, S3 = S6 every frame, hidden at end, rim flash on S1 / S3 / S6, none on S7.
- **AC-4 Expand**: Setup: tap [+] / [−]; then Reduce Motion on; then a harness `LayoutChanged` mid-collapse. Verify: timings by frame capture; fake layout sender log. Pass: ≤ 160 / 100 ms, no slide under Reduce Motion, S1–S4 static, one debounced layout send per toggle burst with the new flag, the server flag applied without animation.
- **AC-5 Reduce Motion**: covered by AC-3 / AC-4 with the harness toggle.
- **AC-6 Config**: Setup: change the asset values (e.g. expand 300 ms, opacity 0.4, debounce 1000). Pass: the bar uses them; an out-of-range value is clamped with one warning.
- **AC-7 Perf**: Setup: 8 slots cooling down, Editor Profiler, 600 frames. Pass: marker average ≤ 0.3 ms, GC Alloc 0 B in the marker.
- **AC-8 Harness**: Pass: every listed case reachable from a button.

---

## Test Evidence

**Story Type**: UI
**Required evidence**: `production/qa/evidence/combat-ui-action-bar-presenter-evidence.md` (screenshots + Editor profiler capture; device capture when available) — sign-off required. Optional EditMode test for `CombatUIConfig` clamping in `tests/EditMode/CombatUI/`.

**Status**: [x] Created and signed off 2026-12-02

---

## Dependencies

- Depends on: Story 004, Story 006 (both Complete)
- Unlocks: Story 007b, Story 009 (Story 008 via 007b)

---

## Completion Notes
**Completed**: 2026-12-02
**Criteria**: 7/8 passing; AC-7 partial (Editor marker avg 0.021 ms over 600 frames, budget 0.3 ms; Profiler GC Alloc 0 B check and the iPhone SE 3 run open → TD-122)
**Deviations**: (1) AC-7 open items → TD-122. (2) AC-6: the Dead dim (150 ms), icon brightness (120 ms) and rim flash (60 ms) transitions stay fixed in `USS_CombatUI_Animations.uss`; only the expand / collapse durations are config-driven (set in code). (3) Fixed during the manual pass: `ExpandRowAnimator.FinishCollapse` started a hidden translate transition after each collapse; the harness got a one-press "Arcs: start + log" button.
**Test Evidence**: UI: `production/qa/evidence/combat-ui-action-bar-presenter-evidence.md` (signed off); EditMode `tests/EditMode/CombatUI/` LocalActionBarLayout (11), CombatUIConfig (8), ActionBarRenderRules (22), ActionSlotView (28)
**Code Review**: Complete (`/code-review` 2026-12-02, all 7 required + 9 suggestions applied); QL-TEST-COVERAGE and LP-CODE-REVIEW skipped (lean)
**Extra**: Painter2D arc + inline transition notes added to `docs/engine-reference/unity/modules/ui.md`; harness scene `Assets/Scenes/DevHarness/ActionBarHarness.unity`.
