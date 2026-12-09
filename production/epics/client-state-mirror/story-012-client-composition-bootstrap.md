# Story 012: Client Composition and Bootstrap Scene

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Client + DevHarness)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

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

- [ ] **Composition root**: a Client composition (MonoBehaviour shell + pure builder) creates the dispatcher (001), senders (004), catalog (005), mirrors (006–011) and an `IClientTickClock` from the session's last server tick, and calls `SkillBarPresenter.Initialize` / `InitializeAutoAttack` with them; drains the dispatcher each `Update` before the presenter, then calls `ClientDeathStateMirror.Tick()` (story 009: clears the input block 0.7 s after `RespawnConfirmed`) and `ClientChatState.Tick()` (story 011: fails own lines with no echo after 10 s); registers the three chat handlers (0xE192–0xE194) and the chat state as a zone exit listener.
- [ ] **No-op sinks**: `IMpBarFlashSink` and `IReduceMotionSource` get Client defaults (no HUD yet; Reduce Motion off) — documented as placeholders for the HUD / settings epics.
- [ ] **Bootstrap scene**: `Assets/Scenes/DevHarness/ClientBootstrap.unity` (name settled at readiness) logs in through the gateway with a dev account, enters the zone and shows the real action bar.
- [ ] **Dev target**: an editor-only "target nearest hostile" button sends `SetTarget` through story 004's setter.
- [ ] **Smoke**: in the scene, a Warrior skill tap sends a cast, the server accepts, the arc starts from the server expiry; an HP potion tap changes stock and HP; the server layout appears on entry.
- [ ] **Teardown**: leaving play mode disconnects cleanly (no exceptions, no NGO warnings beyond known ones).

---

## Implementation Notes

- Combat UI's `ActionBarHarness.unity` shows the presenter wiring with fakes; mirror it with real objects.
- Start order for local runs: PostgreSQL (PowerShell Start-Process), gateway, zone server, then the scene.
- Story 005 (code review 2026-12-04): `ClientBindingMenuCatalog` and `ClientActionSlotPresentationSource` are `IDisposable` (they wait on `IItemDatabase.OnDatabaseReady` when the database is not ready at construction) — dispose both at bootstrap teardown. Each builds its own potion order; sharing one is optional.

---

## Out of Scope

- Story 013: the full TD-127 check list.
- Login screens (Login / Registration UI epic).

---

## QA Test Cases

- **AC Composition root**: EditMode test of the pure builder with a fake transport: all views non-null, presenter receives them, drain order before presenter tick.
- **Manual (scene)**:
  - Setup: DB, gateway, zone server running; open the scene; Play.
  - Verify: entry log; bar shows the server layout; tap S1 → cast request in the zone log, arc starts; HP potion → stock −1.
  - Pass condition: all four observed with no errors in the Console.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientComposition_tests.cs` + `production/qa/evidence/client-state-mirror-012-evidence.md` (manual run)

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Stories 004, 005, 006, 007, 008, 009, 010, 011
- Unlocks: Story 013
