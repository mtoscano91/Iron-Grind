# Story 006: Tap Pipeline — Pre-Checks, Feedback Decisions and Layout Send Debounce

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete
> **Layer**: Presentation (Foundation / Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: 7 h (set at `/story-readiness` 2026-11-30: two tap paths, two result tables, once-per-cooldown tracking, debounce, 5 small view / prediction interfaces with fakes; debounce kept in this story by user decision)

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-10, CR-CUI-14, CR-CUI-16 (skill + potion rows), CR-CUI-17, CR-CUI-18, EC-CUI-7, EC-CUI-9; `design/ux/action-bar.md` States → Blocked taps, Server rejections (potions); `design/quick-specs/action-bar-layout-save-2026-11-30.md` rules 4–5 (debounce, server push)
**Requirement**: `TR-cui-005`, `TR-cui-006`, `TR-cui-007` (client debounce)
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008 (+ A1); ADR-012 request senders
**ADR Decision Summary**: A tap is decided in logic, not in the view: the pipeline returns either a request to send or a feedback decision the presenter renders.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Pure logic; the debounce is driven by `Tick(float deltaSeconds)` (no `Time` inside the logic). Logging via `UnityEngine.Debug`, asserted with `LogAssert`.

**Control Manifest Rules (this layer)**:
- Required: requests go out only through `ISkillCastRequestSender` / `PotionClientCooldowns.TryUse` (→ `IUseItemRequestSender`) / `IActionBarLayoutSender`
- Forbidden: VisualElement access from this logic; game state owned by UI (all state is read from views; the only state kept here is the once-per-cooldown memory and the pending layout send)

---

## Acceptance Criteria

- [x] **Skill tap** `OnSlotTapped(slotIndex, clientCurrentTick)` for a Skill slot, checks in order (CR-CUI-16): (1) Empty → `EmptySlotHint`; (2) not unlocked → `LockedPulse` carrying the skill's `UnlockLevel`; (3) dead / respawning → `Shake`; (4) on cooldown (`ActionSlotStateModel` state OnCooldown) → no request, the once-per-cooldown line (`CooldownLine` in a party / `CooldownToast` solo) or `Silent` when already written for this cooldown; (5) `TargetConstraint.SingleHostile` and no hostile target → `SelectTarget`; (6) `SingleFriendly` and no friendly target → `SelectTarget`, except when not in a party → the local player is the target; `Self` → the local player is the target, no check; an unknown constraint → `SelectTarget` + one warning. All pass → `ISkillCastRequestSender.SendSkillCastRequest(skillId, targetEntityId)` once, and `ISkillCooldownPrediction.Predict(skillId, clientCurrentTick + CooldownTicks)` unless `CooldownTicks == 0` (CR-CUI-17); decision `SentSkillCast`.
- [x] **Potion tap** for a Potion slot, checks in order: Empty, Dead, OnCooldown (effect-type timer > 0) as above; out of stock (`GetStock ≤ 0`) → `Shake` + `NoPotionsLeft`; target resource full (`CurrentHP ≥ MaxHP` for RestoreHP / `CurrentMP ≥ MaxMP` for RestoreMP) → `Shake` + `FullHp` / `FullMp`, except an MP potion with no MP pool (`MaxMP ≤ 0`, EC-14) → `NoMpToRestore`; pass → `PotionClientCooldowns.TryUse(itemId)`: `Sent` → `SentUseItem`; `OnCooldown` → handled as check 4; `InvalidItem` → `SomethingWentWrong`, one warning. A potion item missing from the item database or without `ConsumableData` → `SomethingWentWrong`, no request.
- [x] **Once per cooldown**: skills — at most one line per distinct `cooldownExpiryTick` of that skill (a new cooldown has a new expiry and can write again); potions — at most one line per effect type until a new use of that type is `Sent`. In a party the decision is `CooldownLine`, solo `CooldownToast` (same once rule, same skill / item id for "{name}"). A server `OnCooldown` / `RejectedOnCooldown` rejection uses the same rule.
- [x] **Skill results** `OnSkillCastResult(skillId, accepted, code)` (matched by `SkillID`, EC-CUI-9; no queue): accepted → `Silent`, no revert. Rejected → `ISkillCooldownPrediction.Revert(skillId)` then: `InvalidSkill` (1) → `Silent` + one warning; `SkillLocked` (2) → `LockedPulse`; `OnCooldown` (3) → once-per-cooldown line (the corrected cooldown arrives as `SkillCooldownUpdate` through the mirror, not here); `InvalidTarget` (4) → `NoValidTarget`; `OutOfRange` (5) → `OutOfRange`; `InsufficientMana` (6) → `InsufficientManaFlash`; `ServerError` (7) → `ServerErrorToast`; `Silenced` (8) → `SilencedFlash`; `CasterNotAlive` (9) → `Shake`; any other code → `ServerErrorToast` + one warning.
- [x] **Potion rejections** `OnUseItemRejected(requestId, reason)`: calls `PotionClientCooldowns.OnRejected(requestId, reason, out itemId)` (clears the prediction per story 005); unknown requestId → `Silent` (story 005 already logs). Known: `RejectedNoItem` → `NoPotionsLeftToast` (toast only — `NoPotionsLeft` is the out-of-stock tap's shake + toast); `RejectedInvalidTarget` → `NoMpToRestore`; `RejectedOnCooldown` → once-per-cooldown line; `CharacterDead` → `Shake`; `RejectedInvalidItem` / `ServerError` → `SomethingWentWrong`; `RejectedRateLimited` → `Silent`.
- [x] **Collapsed and multi-touch**: a tap on S5–S8 (index 4–7) while `Layout.BarIsExpanded == false` → `Ignored`, no request, no line (CR-CUI-10). Two taps on different slots in one frame are decided independently and each sends its own request (EC-CUI-7). An index outside 0–7 throws `ArgumentOutOfRangeException`.
- [x] **Layout send debounce**: `OnLocalLayoutEdited(in ActionBarLayout)` (bind, clear, expand / collapse) stores the layout and restarts a `LayoutSendDebounceMs` timer; `Tick(deltaSeconds)` sends `IActionBarLayoutSender.SendLayout` once with the last stored layout when the timer elapses; `OnServerLayoutApplied(in ActionBarLayout)` cancels any pending send and schedules nothing (server full replace wins, quick spec rule 5). `LayoutSendDebounceMs` is a constructor value, 100–1000 inclusive (default 300, quick spec knob), else `ArgumentOutOfRangeException`; a bad `Tick` delta (negative / NaN / infinite) is ignored.
- [x] **New Foundation interfaces** (minimal, fakes in tests): `ILocalSkillStateView` gains `GetUnlockLevel(SkillID)` and `GetTargetConstraint(SkillID)`; `ILocalTargetView` (`HostileTargetId`, `FriendlyTargetId`, `LocalPlayerEntityId`; 0 = none); `ILocalPartyView.IsInParty`; `ILocalResourceView` (`CurrentHP`, `MaxHP`, `CurrentMP`, `MaxMP`); `ISkillCooldownPrediction` (`Predict(SkillID, uint expiryTick)`, `Revert(SkillID)` — implemented later by the Client State Mirror). Story 005 change: `PotionClientCooldowns` stores the `ItemID` per pending request and `OnRejected(uint requestId, UseItemRejectedReason reason, out ItemID itemId)` returns `bool` (false for an unknown id); story 005 tests updated.

---

## Implementation Notes

- Files: `src/Foundation/CombatUI/ActionBarTapPipeline.cs` (class), `ActionBarTapDecision.cs` (readonly struct: `Kind`, `Feedback`, `SkillId`, `ItemId`, `UnlockLevel`), `ActionBarFeedback.cs` (enum), plus the new interfaces in the same folder; namespace `IronGrind.CombatUI`; add every new public type to `SharedAllowList` in `tests/EditMode/Architecture/AssemblyBoundaryLists.cs`.
- The output is a small decision value (sent / feedback / ignored) so the presenter (story 007) only renders. Feedback values: `None`, `EmptySlotHint`, `LockedPulse`, `Shake`, `CooldownLine`, `CooldownToast`, `SelectTarget`, `NoPotionsLeft`, `FullHp`, `FullMp`, `NoMpToRestore`, `SomethingWentWrong`, `NoValidTarget`, `OutOfRange`, `InsufficientManaFlash`, `ServerErrorToast`, `SilencedFlash`, `Silent`, `NoPotionsLeftToast`. **No strings in this logic**: story 007 maps feedback + skill / item id + unlock level to localized text (there is no string table in `src/` yet).
- Slot state for checks 2–4 comes from `ActionSlotStateModel` (story 004) — one source for what the slot shows and what the tap does.
- Constructor takes `ILocalActionBarView`, `ILocalSkillStateView`, `ILocalDeathStateView`, `ILocalTargetView`, `ILocalPartyView`, `ILocalResourceView`, `IItemDatabase`, `PotionClientCooldowns`, `ISkillCastRequestSender`, `ISkillCooldownPrediction`, `IActionBarLayoutSender`, `int layoutSendDebounceMs`.
- Keeping the local layout view up to date after an edit is the presenter / mirror's job (stories 007 / 008), not this story's.

---

## Performance

Taps and results run on input / message events, not per frame; `Tick` runs every frame and must not allocate. Decisions are structs; no strings are built in this logic (warnings only on error paths). The once-per-cooldown memory is a pre-sized `Dictionary<SkillID, uint>` (≤ 8 bound skills) and a 2-entry array per effect type; no LINQ, no closures, no boxing.

---

## Out of Scope

- Rendering of shake / flash / toast / chat line and the localized strings (story 007); the chat panel itself (party chat UI epic); receiving network messages and implementing the views / `ISkillCooldownPrediction` (Client State Mirror epic); the binding menu (story 008); tap gesture recognition (hold < 500 ms, movement < 8 dp — story 007).

---

## QA Test Cases

- **AC-1 Skill order**: one case per check (Empty, Locked with level 5, Dead, OnCooldown, SingleHostile no target, SingleFriendly no target in party, SingleFriendly solo → self, Self → self, pass → one request with the right target + Predict at tick + CooldownTicks); `CooldownTicks == 0` → request, no Predict; dead + on cooldown → `Shake`; locked + on cooldown → `LockedPulse`.
- **AC-2 Potion order**: out of stock + full HP → `NoPotionsLeft` (stock first); cooldown + out of stock → cooldown line; full MP on an MP potion → `FullMp`; pass → `SentUseItem` and the type timer running; missing item → `SomethingWentWrong`.
- **AC-3 Once per cooldown**: 6 taps in one skill cooldown → 1 `CooldownLine` then 5 `Silent`; a new expiry → 1 more; solo → `CooldownToast` once; potion: line once, a new `Sent` use re-arms it; server `RejectedOnCooldown` after a tap line in the same cooldown → `Silent`.
- **AC-4 Skill results**: accepted → `Silent`, no Revert; each code 1–9 → its feedback + exactly one Revert; code 200 → `ServerErrorToast` + warning.
- **AC-5 Potion rejections**: each `UseItemRejectedReason` → its feedback and the type timer cleared; unknown requestId → `Silent`.
- **AC-6 Collapsed / multi-touch**: tap S6 collapsed → `Ignored`; expanded → acts; S1 and S2 in one frame → two requests; index 8 → throws.
- **AC-7 Debounce**: 5 edits within 300 ms (Tick 0.05 s between) → 0 sends, then after 0.3 s → 1 send with the final layout; server push after an edit → 0 sends; debounce 99 / 1001 → throws; NaN delta → ignored.
- **AC-8 Story 005 change**: `OnRejected` returns true + the requested `ItemID` for a pending id, false for an unknown one.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/CombatUI/ActionBarTapPipeline_tests.cs` — must exist and pass (plus the updated `PotionClientCooldown_tests.cs`)

**Status**: [x] Created and passing (`ActionBarTapPipeline_tests.cs` 85 tests + `PotionClientCooldown_tests.cs` AC-8 tests; suite !Database 9664/9664 on 2026-11-30)

---

## Dependencies

- Depends on: Story 004 (Complete), Story 005 (Complete)
- Unlocks: Story 007, Story 008

---

## Completion Notes
**Completed**: 2026-11-30
**Criteria**: 8/8 passing (all automated; none deferred)
**Deviations**: ADVISORY (all reworded into the ACs above): (1) AC-5 server `RejectedNoItem` → new `ActionBarFeedback.NoPotionsLeftToast` (toast only, action-bar.md Server rejections), distinct from the tap's `NoPotionsLeft` (shake + toast); (2) AC-2 MP potion with `MaxMP ≤ 0` → `NoMpToRestore` instead of `FullMp` (user-approved at `/code-review`, EC-14 wording); (3) AC-1 unknown `TargetConstraint` → `SelectTarget` + warning (was a silent hostile fallback).
**Test Evidence**: Logic — `tests/EditMode/CombatUI/ActionBarTapPipeline_tests.cs` (85 tests, incl. zero-allocation Tick and tap paths via `Is.Not.AllocatingGCMemory()`); `PotionClientCooldown_tests.cs` (AC-8)
**Code Review**: Complete (`/code-review` 2026-11-30, all fixes applied); lean mode, QL-TEST-COVERAGE and LP-CODE-REVIEW gates skipped
**Scope note**: `AssemblyBoundaryLists.cs` gains 8 SharedAllowList entries; `ActionSlotState_tests.cs` FakeSkills gains `GetUnlockLevel` / `GetTargetConstraint`; `PotionClientCooldowns` exposes internal `EFFECT_TYPE_COUNT` / `TryGetEffectIndex` shared with the pipeline. Tech debt: none.
