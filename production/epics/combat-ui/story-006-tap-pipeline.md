# Story 006: Tap Pipeline — Pre-Checks, Feedback Decisions and Layout Send Debounce

> **Epic**: Combat UI (Action Bar)
> **Status**: Ready
> **Layer**: Presentation (Foundation / Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-10, CR-CUI-14, CR-CUI-16 (skill + potion rows), CR-CUI-17, CR-CUI-18, EC-CUI-7, EC-CUI-9; `design/ux/action-bar.md` States → Blocked taps, Server rejections (potions); `design/quick-specs/action-bar-layout-save-2026-11-30.md` rule 4 (debounce)
**Requirement**: `TR-cui-005`, `TR-cui-006`, `TR-cui-007` (client debounce)
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008 (+ A1); ADR-012 request senders
**ADR Decision Summary**: A tap is decided in logic, not in the view: the pipeline returns either a request to send or a feedback decision the presenter renders.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Pure logic; injectable clock for the debounce.

**Control Manifest Rules (this layer)**:
- Required: requests go out only through `ISkillCastRequestSender` / `IUseItemRequestSender` / `IActionBarLayoutSender`
- Forbidden: VisualElement access from this logic

---

## Acceptance Criteria

- [ ] **Skill tap**, checks in order: Empty → toast "Hold to set this slot."; Locked → lock pulse + "Unlocks at Level {X}."; Dead → shake; OnCooldown → no shake, no sound, cooldown line; no hostile target (SingleHostile) → "Select a target"; no friendly target (SingleFriendly) → "Select a target", except self when solo; all pass → `SkillCastRequest` + optimistic cooldown (none for `CooldownTicks == 0`).
- [ ] **Potion tap**, checks in order: Empty, Dead, OnCooldown (type timer) as above; out of stock → shake + "No potions left."; resource full → shake + "Already at full HP." / "Already at full MP."; pass → `PotionClientCooldowns.TryUse` (story 005: predicts, takes the requestId and sends `UseItemRequest`; its `OnCooldown` result is handled like the OnCooldown check).
- [ ] **Cooldown line**: at most once per cooldown per skill / per potion effect type; in a party it is a local chat line "{name} is on cooldown."; solo it is a 2 s toast with the same words; a new cooldown can write it again.
- [ ] **Skill results** map per CR-CUI-18 (OnCooldown → revert + cooldown line, not shake; Silenced → purple flash + X + toast; others as the table); **potion rejections** map per action-bar.md Server rejections (each clears the predicted cooldown on every slot of the type).
- [ ] S5–S8 taps are ignored while the bar is collapsed (CR-CUI-10).
- [ ] Two taps on different slots in one frame are decided independently (EC-CUI-7).
- [ ] **Layout send**: any bind / clear / expand change schedules one `SetActionBarLayout` 300 ms after the last change (`LayoutSendDebounceMs`); a layout applied from a server push does not schedule a send.

---

## Implementation Notes

- The output is a small decision value (send X / feedback Y / ignore) so the presenter (story 007) only renders.
- Solo vs party reads a party-membership flag from a view (filled later by the Client State Mirror; a fake here).
- Toast and chat-line strings come from a localized string table, not literals in logic.

---

## Out of Scope

- Rendering of shake / flash / toast (story 007); the chat panel itself (party chat UI epic).

---

## QA Test Cases

- **AC-1 Skill order**: table-driven, one case per check, plus "dead and on cooldown" → shake (dead wins) and "locked and on cooldown" → lock pulse.
- **AC-2 Potion order**: out of stock + full HP → "No potions left." (stock first); cooldown + out of stock → cooldown line.
- **AC-3 Once per cooldown**: 6 taps in one cooldown → 1 line; after expiry and a new cast, 1 more. Solo → 1 toast.
- **AC-4 Results**: each `SkillCastRejectionCode` and each `UseItemRejectedReason` → the documented decision; rejections clear the prediction.
- **AC-5 Collapsed**: tap S6 collapsed → ignored; expanded → acts.
- **AC-6 Multi-touch**: S1 and S2 in one frame → two requests.
- **AC-7 Debounce**: 5 changes within 300 ms → 1 send with the final layout; server push → 0 sends.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/CombatUI/ActionBarTapPipeline_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 004, Story 005
- Unlocks: Story 007, Story 008
