# Story 006: Resource, Target and Auto-Attack Mirrors

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

## Context

**GDD**: `design/gdd/combat-ui.md` (TR-cui-010), `design/gdd/auto-attack-combat.md` (cycle beat, in-combat), `design/ux/action-bar.md` (MP state, auto-attack toggle)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (mirrors implement the Foundation views), ADR-008 (state applied on the main-thread drain)
**ADR Decision Summary**: Presenters read only `ILocalResourceView`, `ILocalTargetView`, `ILocalAutoAttackView`; the Client mirror fills them from messages.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#.

**Control Manifest Rules (this layer)**:
- Required: mirrors register through the story 001 dispatcher and reset on zone entry
- Forbidden: a mirror writing back to the server

---

## Acceptance Criteria

- [ ] **Local entity**: `ILocalTargetView.LocalPlayerEntityId` is `ClientZoneSession.LocalEntityId` (story 014, `LocalPlayerIdentity` 0xE1A2 sent before the snapshot); the local `EntityState` is the snapshot entry whose `EntityId` equals it. 0 before entry.
- [ ] **Resources**: `ILocalResourceView` HP / MaxHP / MP / MaxMP are set from the snapshot's local `EntityState` (HP), then from `SelfResourceUpdate` (story 002), `EntityHealthUpdate` for the local entity id (HP only), and `UseItemResult.NewResourceValue` for the potion's resource. Before the first value all read 0.
- [ ] **Target**: `HostileTargetId` / `FriendlyTargetId` hold the last target the client set (story 004 `ClientTargetSelection.LastSentTargetId`; the mirror puts it in the hostile or friendly slot by the entity type from the snapshot); a target that dies (`EntityDied`) or leaves (`PlayerLeftZone`) is cleared to 0. Zone entry clears both.
- [ ] **Auto-attack**: `IsInCombat` from the snapshot's local `EntityState.IsInCombat`, then from the messages that change it (settle at readiness: `CycleTimerBroadcast` / `AutoFaceEvent` / other); `BeatSerial` increments once per local cycle beat; `IsProhibited` stays false (no buff messages yet — OQ-HUD-8; the server still refuses through `SkillCastResult`).
- [ ] **Zone entry reset**: all values return to their initial state on zone entry / reconnect, before the new snapshot is applied.

---

## Implementation Notes

- `EntityHealthUpdate` and `CycleTimerBroadcast` arrive in R-U batches (story 001 unpacks them).
- `CycleTimerInterpolator` (Foundation) may already give the beat; reuse it.

---

## Out of Scope

- Status effects / prohibited state (Status Effects TR-se-006, HUD OQ-HUD-8).
- Tap-to-target interaction (story 012 adds a dev button only).

---

## QA Test Cases

- **AC Resources**: snapshot HP 80/100 → 80/100, MP 0/0; `SelfResourceUpdate` 80/100/40/60 → all four; `EntityHealthUpdate` for another entity → no change; MP potion result 55 → MP 55.
- **AC Target**: set hostile 7 → 7; `EntityDied` 7 → 0; `EntityDied` 9 → still 7.
- **AC Auto-attack**: beats for the local entity → serial +1 each; beats for others → unchanged; `IsProhibited` false.
- **AC Zone entry reset**: after values set, entry → initial values.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ResourceTargetAutoAttackMirror_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001, Story 002, Story 004 (`ClientTargetSelection`), Story 014 (local entity id)
- Unlocks: Story 012
