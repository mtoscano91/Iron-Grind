# Evidence: Client State Mirror Story 012 (Client composition and bootstrap scene)

**Story**: `production/epics/client-state-mirror/story-012-client-composition-bootstrap.md`
**Type**: Integration (manual scene run + EditMode tests)
**Date**: 2026-12-09
**Tester**: user (manual run in the Editor); confirmations recorded at `/story-done`
**Build**: commit `81a8ae4`, Unity 6.3 LTS Editor, local PostgreSQL + gateway + zone server

## Setup

1. Portable PostgreSQL started (PowerShell `Start-Process`), then the gateway, then the zone server.
2. `Assets/Scenes/DevHarness/ClientBootstrap.unity` opened; Play.
3. Dev account and class from `Assets/Scenes/DevHarness/ZoneEntryHarnessConfig.asset` (class 0 = Warrior; TD-130).

## Results

| Check (story AC) | Expected | Result |
|---|---|---|
| Bootstrap scene | `[ClientBootstrap]` register ok / skipped, items loaded, `entered`; the bar shows the server layout | PASS (user confirmed) |
| Dev target | "Target nearest mob" logs `SetTarget sent id=…` with the matching `SetTarget` in the zone log, or `no mob in snapshot` | PASS (user confirmed) |
| Smoke (2) cast | S1 tap sends `SkillCastRequest` (zone log); a `SkillCastResult` comes back: arc from the server expiry if accepted, rejection feedback if not (either passes, readiness option a) | PASS (user confirmed); accepted vs. rejected not recorded |
| Smoke (3) potion | HP potion tap at full HP: client pre-check blocks it, no `UseItemRequest` sent | PASS (user confirmed) |
| Teardown | Exit Play: `composition disposed (binding menu catalog, slot presentation source)` logged; no exceptions or errors | PASS (user confirmed) |

**Warnings seen at teardown**: not recorded.

## Coverage notes

- Presenter wiring ("presenter receives them", QA case AC Composition root) is covered only by this run: `SkillBarPresenter` needs a `UIDocument` with a live panel, so `ClientComposition.WirePresenter` cannot run in EditMode.
- Automated: `tests/EditMode/ClientStateMirror/ClientComposition_tests.cs` (32 tests + 23-case registration table), `tests/EditMode/ClientStateMirror/SnapshotNearestMob_tests.cs` (15); suite (!Database) 10438/10438, 2026-12-09 17:07Z.
- Deferred to story 013: potion stock −1 and HP rise on a real use, an accepted cast on a mob in range, the TD-127 rows.

## Sign-off

User confirmed all checks 2026-12-09 (`/story-done`).
