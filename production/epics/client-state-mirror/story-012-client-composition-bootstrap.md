# Story 012: Client Composition and Bootstrap Scene

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-09)
> **Layer**: Presentation (Client + DevHarness)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: M–L (~8–12 h: pure builder + EditMode test, MonoBehaviour shell, scene, dev target button, manual run) — set at `/story-readiness` 2026-12-09

## Context

**GDD**: `design/gdd/combat-ui.md` (TR-cui-010); `production/epics/combat-ui/EPIC.md` (real server data reaches the bar through this epic)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (Client composition; DevHarness is editor-only, define `UNITY_EDITOR`), ADR-016 (client login through the gateway)
**ADR Decision Summary**: A Client composition root builds the session, dispatcher, mirrors and senders and hands the Foundation views to `SkillBarPresenter`; editor-only helpers live in `IronGrind.DevHarness`.

**Engine**: Unity 6.3 LTS | **Risk**: MEDIUM (first scene with a real client connected to a local zone server; NGO client start/stop in the Editor)
**Engine Notes**: Use `docs/engine-reference/unity/` for NGO client start; the portable dev PostgreSQL and the local gateway / zone server must be running (see project notes).

**Control Manifest Rules (this layer)**:
- Required: composition by constructor injection, no singletons; DevHarness code in no player build
- Forbidden: a `CertificateHandler` that accepts every certificate in a client build (ADR-016)

---

## Acceptance Criteria

- [x] **Composition root**: a Client composition (MonoBehaviour shell + pure builder) creates the dispatcher (001), senders (004), catalog (005), mirrors (006–011) and an `IClientTickClock` from the session's last server tick, and calls `SkillBarPresenter.Initialize` / `InitializeAutoAttack` with them; drains the dispatcher each `Update` before the presenter, then calls `ClientDeathStateMirror.Tick()` (story 009: clears the input block 0.7 s after `RespawnConfirmed`) and `ClientChatState.Tick()` (story 011: fails own lines with no echo after 10 s); registers the three chat handlers (0xE192–0xE194) and the chat state as a zone exit listener.
- [x] **No-op sinks**: `IMpBarFlashSink` and `IReduceMotionSource` get Client defaults (no HUD yet; Reduce Motion off) — documented as placeholders for the HUD / settings epics.
- [x] **Bootstrap scene**: `Assets/Scenes/DevHarness/ClientBootstrap.unity` (name settled at readiness 2026-12-09) logs in through the gateway with a dev account, enters the zone and shows the real action bar. Assembly split: the pure builder and the MonoBehaviour shell are in `IronGrind.Client` (the real game reuses them); the scene, the dev login settings and the target button are in `IronGrind.DevHarness`. Login and zone entry reuse `ZoneEntryDevHarness`'s path (register-if-needed, gateway login, zone entry) and its `ZoneEntryHarnessConfig` asset.
- [x] **Dev target**: an editor-only "target nearest hostile" button picks the `Mob` entity from the **entry snapshot** whose snapshot position is nearest the local player's snapshot position, and sends `SetTarget` with it through story 004's setter. With no mob in the snapshot it logs "no mob in snapshot" and sends nothing. The pick can be stale (mobs move after entry; later spawns and deaths are not on the wire — TD-128); acceptable for a dev button.
- [x] **Smoke** (readiness 2026-12-09, user decision: the server round trip is the pass, full checks in story 013): in the scene, (1) the server layout appears on the bar on entry; (2) a Warrior skill tap with a target sends `SkillCastRequest` (seen in the zone log) and the client gets a `SkillCastResult` — accepted: the arc starts from the server expiry; rejected (e.g. out of range, the character cannot move to the mob yet): the slot shows the rejection feedback and the optimistic cooldown is reverted; either reply passes; (3) an HP potion tap at full HP is blocked by the client pre-check (Consumable Use Rule 3 Step 1(b)): no `UseItemRequest` is sent and the full-HP feedback shows. Potion stock −1 and HP rise are story 013's (they need a damaged character).
- [x] **Teardown**: leaving play mode disconnects cleanly: no exceptions and no errors in the Console; every warning that does appear is copied into the evidence doc; `ClientBindingMenuCatalog` and `ClientActionSlotPresentationSource` are disposed.

---

## Implementation Notes

- Combat UI's `ActionBarHarness.unity` shows the presenter wiring with fakes; mirror it with real objects.
- Start order for local runs: PostgreSQL (PowerShell Start-Process), gateway, zone server, then the scene.
- Story 005 (code review 2026-12-04): `ClientBindingMenuCatalog` and `ClientActionSlotPresentationSource` are `IDisposable` (they wait on `IItemDatabase.OnDatabaseReady` when the database is not ready at construction) — dispose both at bootstrap teardown. Each builds its own potion order; sharing one is optional.
- `IClientTickClock` built from `ClientZoneSession.LastServerTick` moves only when an envelope arrives, so the arc may step between messages. Acceptable here; if story 013's arc checks look wrong, check this first.
- **Performance**: no impact expected: the composition runs once at entry; per frame it is one dispatcher drain and two `Tick()` calls, with no allocation.

---

## Out of Scope

- Story 013: the full TD-127 check list.
- Login screens (Login / Registration UI epic).
- Potion stock −1 and HP rise on a real use, an accepted cast on a mob in range (need a damaged character / client movement: story 013, movement epic).
- Dev controls that damage the player or grant items.

---

## QA Test Cases

- **AC Composition root**: EditMode test of the pure builder with a fake transport: all views non-null, presenter receives them, drain order before presenter tick.
  - *Code review 2026-12-09:* "presenter receives them" is **manual-only**: `SkillBarPresenter` needs a `UIDocument` with a live panel, so `WirePresenter` cannot run in EditMode. The scene run covers it (bar shows the server layout, cast result feedback on the slot, full-HP potion block); the evidence doc says so. Drain before the presenter rests on `ClientCompositionRoot`'s `[DefaultExecutionOrder(-100)]`.
- **Manual (scene)**:
  - Setup: DB, gateway, zone server running; open the scene; Play.
  - Verify: entry log; bar shows the server layout; target button → `SetTarget` in the zone log (or "no mob in snapshot"); tap S1 → cast request in the zone log and a `SkillCastResult` back (arc from server expiry if accepted, rejection feedback if not); HP potion at full HP → no request sent, full-HP feedback; exit Play → clean disconnect.
  - Pass condition: all observed with no exceptions or errors in the Console; warnings copied into the evidence doc.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientComposition_tests.cs` + `production/qa/evidence/client-state-mirror-012-evidence.md` (manual run)

**Status**: [x] Created — ClientComposition_tests.cs 32 tests + 23-case registration table, SnapshotNearestMob_tests.cs 15; suite !Database 10438/10438 (2026-12-09 17:07Z); manual run in production/qa/evidence/client-state-mirror-012-evidence.md

---

## Dependencies

- Depends on: Stories 004, 005, 006, 007, 008, 009, 010, 011
- Unlocks: Story 013

---

## Completion Notes

**Completed**: 2026-12-09
**Criteria**: 6/6 passing. Composition root and no-op sinks: automated. Bootstrap scene, dev target, smoke and teardown: confirmed by the user's manual run (`production/qa/evidence/client-state-mirror-012-evidence.md`).
**Deviations** (advisory, all user decisions 2026-12-09):
- The local class comes from the dev config (`ZoneEntryHarnessConfig.ClassType`), not the wire; TD-130 logged.
- `IronGrind.DevHarness` references `IronGrind.DevHarness.Session` (reuses the zone-entry config, settings and `CreateNetworkConfig`); `AssemblyBoundary_tests.cs` updated.
- Presenter wiring ("presenter receives them") is covered only by the manual run: `SkillBarPresenter` needs a live `UIDocument` panel.
**Test Evidence**: `tests/EditMode/ClientStateMirror/ClientComposition_tests.cs`, `tests/EditMode/ClientStateMirror/SnapshotNearestMob_tests.cs`, `production/qa/evidence/client-state-mirror-012-evidence.md`.
**Code Review**: Complete (2026-12-09, APPROVED WITH SUGGESTIONS; all 11 items applied). Lean mode: QL-TEST-COVERAGE and LP-CODE-REVIEW gates skipped.
**Advisory**: chat drain-before-tick is proven by a `Changed`-count test (a Failed own line can still become Sent); the death order has no observable difference. Handlers for party disband, member health, invite, use item and skill unlock are proven registered but have no state test. Pre-existing flaky test seen once: `SkillSystem_Composition_Tests.test_composition_auto_and_cast_same_tick_both_resolve_auto_first_and_timer_is_zero` (random crit with fixture CritMultiplier 0).
**Files outside the list**: `tests/EditMode/Architecture/AssemblyBoundary_tests.cs`, `docs/tech-debt-register.md` (TD-130).
