# Story 006: Resource, Target and Auto-Attack Mirrors

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: M (~4–6 h: three mirrors, snapshot read, target serial on `ClientTargetSelection`, tests)

## Context

**GDD**: `design/gdd/combat-ui.md` (TR-cui-010), `design/gdd/auto-attack-combat.md` (Rule 9 `CycleTimerBroadcast` every tick; COMBAT_ACTIVE = action timer running; Beat Event = cycle reset), `design/ux/action-bar.md` (MP state, auto-attack toggle)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (mirrors implement the Foundation views), ADR-008 (state applied on the main-thread drain)
**ADR Decision Summary**: Presenters read only `ILocalResourceView`, `ILocalTargetView`, `ILocalAutoAttackView`; the Client mirror fills them from messages.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#.

**Control Manifest Rules (this layer)**:
- Required: mirrors register through the story 001 dispatcher and reset on zone exit
- Forbidden: a mirror writing back to the server

*Readiness 2026-12-04 (user "fix all"), what the wire carries today:*
- The snapshot is the assembled byte buffer from `ClientZoneSession.SnapshotAssembled` (raised before `Entered`): a run of `EntityStateCodec.TryReadBody` entries (pattern: `SnapshotNameLog.FormatPlayerNames`). A player `EntityState` has `CurrentHp` / `MaxHp` / `CurrentMp` / `MaxMp` / `IsInCombat` / `CycleTimer`.
- No server code sends `EntityHealthUpdate` (type and batch category exist, no producer). `UseItemResult` has no resource kind (only `ItemId`), and `SelfResourceUpdate` (story 002) already sends the value a potion changes.
- `CycleTimerBroadcast` (0x0302, U-U, `{EntityId, CycleTimer 0–10,000}`) comes every tick for every player, IDLE players included with their timer frozen; mobs never. No message after the snapshot carries `IsInCombat`.
- `EntityDied` (0xE160) is sent for players only. The wire has no mob death, kill or despawn message, and later mob spawns are not announced (TD-128). `PlayerJoinedZone` (0xE133) announces players.

---

## Acceptance Criteria

- [x] **Local entity**: `ILocalTargetView.LocalPlayerEntityId` reads `ClientZoneSession.LocalEntityId` (story 014; 0 when not entered). The local `EntityState` is the snapshot entry whose `EntityId` equals it.
- [x] **Resources**: `ILocalResourceView` HP / MaxHP / MP / MaxMP are set from the snapshot's local `EntityState` (all four), then from each `SelfResourceUpdate` (story 002, all four). Before the first value all read 0. `UseItemResult` and `EntityHealthUpdate` are not used (see Context).
- [x] **Target selection signal**: `ClientTargetSelection` (story 004) gains `int SelectionSerial`, incremented on every successful `RecordSent` (the same id sent again counts), and an internal `Recorded` event raised after it; the target mirror applies each selection when it is recorded (code review 2026-12-04: a lazy check on view reads lost a selection when two were sent between reads).
- [x] **Target slots**: a new selection with id ≠ 0 goes to `FriendlyTargetId` when the id is a known player (snapshot player entries, `PlayerJoinedZone`, the local player), otherwise to `HostileTargetId`; the other slot keeps its value. A selection of 0 clears both. A target named by `EntityDied` or `PlayerLeftZone` is cleared to 0 in whichever slot holds it (`PlayerLeftZone` also removes the id from the known players). A dead or despawned mob target is **not** cleared (no wire signal, TD-128).
- [x] **In combat**: `IsInCombat` starts from the snapshot's local `EntityState.IsInCombat`. After that, for each `CycleTimerBroadcast` entry whose `EntityId` is the local entity: in combat = the `CycleTimer` value differs from the previous local sample; unchanged = not in combat. Entries for other entities change nothing.
- [x] **Beat**: `BeatSerial` increments once each time a local sample is lower than the previous local sample (cycle reset; one lost packet in a 20-tick cycle still shows the drop). The first local sample after an entry (compared against the snapshot's `CycleTimer`) can count; nothing counts before the snapshot. `IsProhibited` stays false (no buff messages yet — OQ-HUD-8; the server still refuses through `SkillCastResult`).
- [x] **Zone exit reset**: the mirror implements `IClientZoneExitListener`; `OnZoneExit` returns HP / MP, both target slots, the known players, the in-combat flag and the previous cycle sample to their initial state; the next snapshot (`SnapshotAssembled`) sets them again. `BeatSerial` is **not** reset (it only counts up; the presenter treats any change as a pulse). A selection made before the exit is cleared by the exit and not re-applied after the new entry.
- [x] **No allocation** per message in steady state: `SelfResourceUpdate`, `CycleTimerBroadcast`, `EntityDied`, `PlayerLeftZone`, `PlayerJoinedZone` (after the known-player set has grown) and a target selection, asserted with `Assert.That(() => …, Is.Not.AllocatingGCMemory())` (`using Is = UnityEngine.TestTools.Constraints.Is;`, TD-121). Decoding the snapshot once per entry may allocate (player names).

---

## Implementation Notes

- `CycleTimerBroadcast` arrives in the U-U cycle batch and `SelfResourceUpdate` in the R-U batch; story 001 unpacks both. Read `PlayerJoinedZone` with its codec but do not keep the name (no per-message allocation beyond the codec's string; if the codec allocates the name, read only the entity id from the body).
- `CycleTimerInterpolator` smooths the charge bar only; beat detection is the plain compare above.
- The `SelectionSerial` change is in story 004's `src/Client/Requests/ClientTargetSelection.cs`; add a test in `ClientRequestSenders_tests.cs` that the serial increments on success only.
- An out-of-range attacker's timer sitting full reads as not in combat (the toggle shows ON idle); accepted.

## Performance

One handler call per message on the main-thread drain; `CycleTimerBroadcast` is the busiest (20 Hz, one entry per zone player, only the local entry does work). No allocation per message (AC above).

---

## Out of Scope

- Status effects / prohibited state (Status Effects TR-se-006, HUD OQ-HUD-8).
- Mob death / despawn / spawn on the wire (TD-128).
- HP of other entities (no `EntityHealthUpdate` producer).
- Tap-to-target interaction (story 012 adds a dev button only).

---

## QA Test Cases

- **AC Local entity**: identity 7, snapshot with entities 7 and 9 → `LocalPlayerEntityId == 7`, resources from entry 7; after exit → 0.
- **AC Resources**: snapshot HP 80/100 MP 30/60 → 80/100/30/60; `SelfResourceUpdate` 70/100/40/60 → all four; before the snapshot all 0.
- **AC Target selection signal**: send 7, send 7 again → serial +2; a refused send (not entered) → serial unchanged.
- **AC Target slots**: snapshot player 9, mob 20 → select 20 → hostile 20; select 9 → friendly 9, hostile still 20; select 0 → both 0; `PlayerJoinedZone` 11 then select 11 → friendly; select 9, `EntityDied` 5 → friendly still 9; `EntityDied` 9 → friendly 0, hostile unchanged; select 9 again, `PlayerLeftZone` 9 → friendly 0, and selecting 9 afterwards goes to the hostile slot (no longer a known player).
- **AC In combat**: snapshot IsInCombat false, CycleTimer 0 → samples 0, 500, 1000 (local) → true; 1000, 1000 → false; samples for entity 9 only → unchanged.
- **AC Beat**: local samples 9500, 0 → serial +1; 9500, (lost), 500 → +1; 500, 1000 → +0; samples for other entities → +0.
- **AC Zone exit reset**: values set, `OnZoneExit` → initial values, `BeatSerial` unchanged; a selection made before the exit is not applied after the next snapshot.
- **AC No allocation**: second message of each kind wrapped in `Is.Not.AllocatingGCMemory()`.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ResourceTargetAutoAttackMirror_tests.cs` — must exist and pass

**Status**: [x] Created, 38 tests passing (suite !Database 10124/10124, 2026-12-04)

---

## Dependencies

- Depends on: Story 001, Story 002, Story 004 (`ClientTargetSelection`), Story 014 (local entity id) — all Complete
- Unlocks: Story 012

---

## Completion Notes
**Completed**: 2026-12-04
**Criteria**: 8/8 passing (all automated, `ResourceTargetAutoAttackMirror_tests.cs` 38 tests; selection serial also in `ClientRequestSenders_tests.cs`)
**Deviations** (advisory, accepted):
- Mirrors expose handler methods and do not register with the dispatcher (one handler per type id; `EntityDied` will be shared with story 009). Story 012 wires them.
- `PlayerJoinedZone`: only the leading entity id is read (the codec allocates the name); bodies shorter than `MinBodySize` are refused.
- Reconnect with a different local id is tested with a fresh session (`ClientZoneSession.Begin` runs once); the mirrors read `LocalEntityId` live.
- Accepted limits (in the ACs): a dead mob stays the hostile target (TD-128); an attacker whose timer sits full out of range reads as not in combat.
- Files outside the list (code review): `ClientTargetSelection.cs` (`SelectionSerial` + internal `Recorded` event), Foundation `BatchSubMessageCodec.TryReadSelfResourceUpdateBody` / `TryReadCycleTimerBroadcastBody` (tests in `SelfResourceUpdate_tests.cs`).
**Test Evidence**: Logic: `tests/EditMode/ClientStateMirror/ResourceTargetAutoAttackMirror_tests.cs`
**Code Review**: Complete (`/code-review` 2026-12-04, fixes applied)
