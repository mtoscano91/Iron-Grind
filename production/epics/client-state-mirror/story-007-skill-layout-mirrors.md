# Story 007: Skill State and Action-Bar Layout Mirrors

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: M (~4–6 h: skill state mirror with prediction and stale rule, layout mirror, tests)

## Context

**GDD**: `design/gdd/combat-ui.md` (CR-CUI-17 / 18 prediction and revert, CR-CUI-20 cold start, EC-CUI-4, AC-CUI-6, AC-CUI-18, AC-CUI-21), `design/gdd/skill-system.md` CR-SK-12 / CR-SK-21 / CR-SK-23; `design/gdd/networking-wire-protocol.md` (`SkillCooldownSnapshot`, `SkillUnlockNotification`, `SkillCastResult`, `SkillCooldownUpdate`); quick spec action-bar-layout-save (rule 5, full-state replace); TD-127 rows AC-CUI-3, 6, 8, 9, 18, 21, AC-AB-11, 17
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (mirror implements the Foundation view), ADR-008 (updates enqueued by the dispatcher, drained in `Update`)
**ADR Decision Summary**: The skill view's dynamic half (unlocked, cooldown expiry) and the server layout come from server messages; the static half comes from story 005's catalog. The mirror also implements the Foundation `ISkillCooldownPrediction` (its doc: "Implemented by the Client State Mirror"); the tap pipeline decides when to predict and revert.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#. Handlers have the dispatcher shape `(uint serverTick, ReadOnlySpan<byte> body)` (story 001); bodies come without sub-message framing (use or add Foundation `TryRead…Body` readers, as story 006 did).

**Control Manifest Rules (this layer)**:
- Required: absolute expiry ticks as sent (CR-SK-12); no client-side recomputation of cooldowns
- Forbidden: the mirror changing the layout on its own (layout edits go out through story 004's sender)

*Readiness 2026-12-04 (user "fix all") — server facts checked in code:*
- `SkillCooldownSnapshotResponder` writes `cooldownExpiryTick = 0` for a locked skill, the same as an unlocked skill never cast; no message carries the unlock flags. The server's own rule (`SkillSystemService`) is `unlocked = level >= UnlockLevel` at spawn, then `SkillUnlockNotification` on level-up. The local level is in the entity snapshot (`EntityState.Level`, `SnapshotLocalState.TryFindLocal`).
- `SkillCastResult` carries `NewCooldownTicks`, not an expiry tick. `SkillCastOutputEmitter` always enqueues a `SkillCooldownUpdate` right after the caster's result for an accepted cast and for an `OnCooldown` rejection (CR-SK-23); in the R-U batch `SkillCastResult` (category 4) is written before `SkillCooldownUpdate` (category 6).
- Accepted results go to the caster and to every client whose relevance set holds the caster or the target; rejections go to the caster only.
- R-U batches are `ReliableUnordered` on the contract (NGO `Reliable`); the snapshot is R-OD on another pipeline.

---

## Acceptance Criteria

- [x] **Unlocked at entry**: when the entity snapshot is assembled (`ClientZoneSession.SnapshotAssembled`), each skill of the local class is unlocked when the local `EntityState.Level` ≥ its unlock level from the story 005 catalog, otherwise locked. Skills not in the catalog's class list read locked. No local entity in the snapshot → all locked, one warning.
- [x] **Cooldown snapshot**: `SkillCooldownSnapshot` (0xE150) sets the cooldown expiry of every listed skill (padding entries `(0, 0)` skipped); `HasCooldownData` is true for them afterwards; a skill not listed has no data (Ready, CR-CUI-20). A snapshot entry with expiry ≠ 0 also marks the skill unlocked (the server sends 0 for locked skills). A malformed body (not 80 bytes) is dropped and logged once.
- [x] **Cooldown update**: `SkillCooldownUpdate` (0x030A) sets the skill's expiry tick and `HasCooldownData` true. `SkillCastResult` never sets an expiry (it has none).
- [x] **Stale rule**: per skill the mirror keeps the server tick of the message that last set its expiry (snapshot or update). A server value applies when its tick is the same as or newer than the stored one (`StaleDiscardComparer.IsNewerVersion(stored, incoming)` or equal); an older one is ignored. Expiry values are not compared, so a later lower expiry from a newer tick applies.
- [x] **Unlock**: `SkillUnlockNotification` (0xE151) sets the skill unlocked in the same drain, so S2 and S6 flip in one frame (AC-CUI-21). An unknown skill id is ignored and logged once.
- [x] **Cast result hook**: for a `SkillCastResult` (0x0309) whose `CasterId` equals the session's `LocalEntityId`, the mirror raises `event Action<SkillID, bool, SkillCastRejectionCode> LocalCastResult` (skill, accepted, code), the shape of `SkillBarPresenter.OnSkillCastResult`; story 012 connects them. Results for other casters (bystander copies of accepted casts) raise nothing. The rejection code is passed through unchanged, unknown values included (the pipeline maps them).
- [x] **Prediction**: the mirror implements `ISkillCooldownPrediction`. `Predict(skill, expiryTick)` stores the skill's previous state (expiry, has-data) and shows the predicted expiry (`HasCooldownData` true). Any server value for that skill replaces the prediction. `Revert(skill)` restores the stored state only while the prediction is still in place; after a server value arrived it does nothing (so a `Revert` after the companion `SkillCooldownUpdate` cannot wipe it). `Revert` without a `Predict` does nothing.
- [x] **Layout**: `ActionBarLayoutMessage` (0xE1A1) replaces `ILocalActionBarView.Layout` and raises `LayoutChanged` once per message, also when the layout is equal (`LocalActionBarLayout` relies on it to cancel a pending send, quick spec rule 5). Before the first message `Layout` is the default (empty, collapsed). `LocalActionBarLayout` wraps this view unchanged. A malformed body is dropped and logged once.
- [x] **Zone exit**: on `IClientZoneExitListener.OnZoneExit` the skill mirror clears unlocked flags, cooldown data, stored ticks and predictions (`HasCooldownData` false until the next snapshot, CR-CUI-20). The layout mirror keeps its layout until the next `ActionBarLayoutMessage` (the server sends one on every entry, so bindings and the expanded flag survive re-entry — AC-CUI-6 / 18).
- [x] **No allocation** per handled message and per `Predict` / `Revert` in steady state, asserted with `Assert.That(() => …, Is.Not.AllocatingGCMemory())` (TD-121).

---

## Implementation Notes

- Two Client classes in `src/Client/Mirrors/`: a skill state mirror (implements `ILocalSkillStateView` and `ISkillCooldownPrediction`; `GetUnlockLevel`, `GetTargetConstraint`, `GetCooldownTicks` delegate to the story 005 catalog) and a layout mirror (implements `ILocalActionBarView`). Like story 006, the mirrors expose handlers; story 012 registers them with the dispatcher.
- Per-skill state in fixed arrays indexed by the class skill position (at most 10, `SkillCooldownSnapshot.EntryCount`); lookup by `SkillID` over those 10 entries — no dictionary needed.
- `IClientTickClock` (story 012) gives the presenter the current server tick from `_lastServerTick`.
- The server half is Combat UI stories 002–003 (layout first-fill, persistence) and Skill System stories 003 / 009 / 010.

---

## Performance

One small handler call per skill message (a cast, a level-up, a zone entry); no per-frame work in the mirror. No allocation per message (AC above). The presenter reads the view each frame through plain getters.

---

## Out of Scope

- Story 005: static skill data (unlock level, target constraint, cooldown ticks, class skill list).
- Story 012: registering the handlers, connecting `LocalCastResult` to the presenter, `IClientTickClock`.
- EC-CUI-4 snapshot re-request after 5 s: no client → server message exists for it; recovery through the `OnCooldown` rejection's companion `SkillCooldownUpdate` is covered by the AC above.
- Cooldowns kept across a reconnect (a reconnect is a fresh admission; the server's snapshot carries none — CR-SK-12 clarification).

---

## QA Test Cases

- **AC Unlocked at entry**: catalog S1 unlock 1, S2 unlock 5; snapshot local level 3 → S1 unlocked, S2 locked; level 5 → both; no local entity → all locked + one warning for two snapshots; skill outside the class → locked.
- **AC Cooldown snapshot**: S1 expiry 100, S2 expiry 0, padding → `GetCooldownExpiryTick(S1)` 100, `HasCooldownData(S1)` and `(S2)` true, a skill not listed false; level-locked S3 with expiry 200 in the snapshot → unlocked; 79-byte body → dropped, one log.
- **AC Cooldown update / Stale rule**: update (tick 10) 150 → 150; update tick 9 with 300 → stays 150; update tick 12 with 120 → 120 (lower expiry, newer tick); two updates with the same tick → the second applies; wraparound: stored tick `uint.MaxValue − 1`, update tick 2 → applies. Accepted `SkillCastResult` alone → expiry unchanged.
- **AC Unlock**: two notifications in one drain → both unlocked after it; unknown id → ignored, one log.
- **AC Cast result hook**: local caster accepted → one event (skill, true, 0); local rejected `OnCooldown` → (skill, false, OnCooldown); other caster → no event; unknown code 200 → passed through.
- **AC Prediction**: Predict(S1, 500) with no data → `HasCooldownData` true, 500; Revert → no data again. Predict then update 450 then Revert → 450 stays. Revert without Predict → no change. Batch order result → Revert → update gives the update's value.
- **AC Layout**: message → `Layout` equals the decoded layout, `LayoutChanged` once; same layout again → raised again; before any message → default; `LocalActionBarLayout` over the mirror sees `LastChangeSource == Server`.
- **AC Zone exit**: after exit → no cooldown data, all locked, predictions gone (Revert does nothing); layout unchanged until the next message.
- **AC No allocation**: warm each handler once, then each handler and Predict / Revert under `Is.Not.AllocatingGCMemory()`.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/SkillLayoutMirror_tests.cs` — must exist and pass

**Status**: [x] Created, 55 tests passing (suite !Database 10200/10200, 2026-12-04)

---

## Dependencies

- Depends on: Story 001 (Complete, dispatcher), Story 004 (Complete, `LocalEntityId` use pattern), Story 014 (Complete, `LocalEntityId`), Story 005 (catalog: unlock level, constraint, cooldown ticks, class skill list — implement 005 first)
- Unlocks: Story 012

---

## Completion Notes
**Completed**: 2026-12-04
**Criteria**: 10/10 passing (all automated, `SkillLayoutMirror_tests.cs` 55 tests)
**Deviations** (advisory, accepted):
- `ClientSkillStateMirror` takes the class skill list as a constructor argument (story 012 passes `ClientBindingMenuCatalog.ClassSkills`); `SkillID.Invalid` and repeated ids are skipped, more than 10 skills keeps the first 10 with a warning.
- `ClientActionBarLayoutMirror` blanks structurally invalid slots (`ActionBarStructuralCheck.InvalidSlotMask`) and logs once — not in the ACs, follows the codec's caller contract.
- Malformed bodies log once per message type; unknown skill ids once per mirror.
- A stale (ignored) server value does not end a prediction; only an applied one does.
- The entity-snapshot level rule runs once per entry before any skill message (the session drops messages before `Entered`), documented in the class remarks.
**Tech debt**: None.
**Test Evidence**: Logic: `tests/EditMode/ClientStateMirror/SkillLayoutMirror_tests.cs`
**Code Review**: Complete (`/code-review` 2026-12-04, fixes applied)
