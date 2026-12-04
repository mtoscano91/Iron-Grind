# Story 005: Client Skill and Item Catalog

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Foundation data + Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

## Context

**GDD**: `design/gdd/combat-ui.md` (slot icons, names, unlock level, target constraint), `design/gdd/skill-system.md`, `design/gdd/item-database.md`; `design/ux/action-bar.md` (binding menu order)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (data and formulas the client needs live in one copy in `Foundation` that `ServerLogic` also uses)
**ADR Decision Summary**: The client must not reference `ServerLogic`; shared static data is declared once in `Foundation`.

**Engine**: Unity 6.3 LTS | **Risk**: MEDIUM (moving or splitting a `ScriptableObject` type keeps asset GUIDs only if the script's GUID / meta file moves with it)
**Engine Notes**: If `SkillDatabase` (a `ScriptableObject` in `src/ServerLogic/SkillSystem/`) moves assemblies, move its `.cs.meta` with it so the existing asset still resolves; verify in the Editor that the asset loads.

**Control Manifest Rules (this layer)**:
- Required: one copy of the skill definitions, read by both `ServerLogic` and `Client`
- Forbidden: a second hand-written copy of skill data on the client

---

## Acceptance Criteria

- [ ] **Decision at readiness**: either move the skill definition type (and `ISkillDefinitionSource`) to `Foundation`, or declare a Foundation read interface the server's `SkillDatabase` implements; record the choice in this story.
- [ ] **Static skill data**: the client can read, per `SkillID`: unlock level, target constraint, cooldown ticks, display name and icon; a class's skill list in display order.
- [ ] **Presentation source**: a Client `IActionSlotPresentationSource` returns skill icon / name and item icon / potion tier label from the catalog and `IItemDatabase`; an unknown id returns null / empty and logs once.
- [ ] **Binding menu catalog**: a Client `IBindingMenuCatalog` returns the local class's skills in display order and the potion items in the HP→MP, S→L order (matching the harness fake).
- [ ] **Skill view, static half**: `GetUnlockLevel`, `GetTargetConstraint` and `GetCooldownTicks` of `ILocalSkillStateView` come from this catalog (story 007 supplies the dynamic half).
- [ ] **Server unchanged**: the full EditMode suite still passes after the move; the existing skill asset loads.

---

## Implementation Notes

- `ActionBarHarnessFakes` (`src/DevHarness/UI/CombatUI/`) shows the shapes the presenter expects.
- The local class comes from the snapshot / login result (story 012 wires it).

---

## Out of Scope

- Story 007: unlocked flags and cooldown expiry from server messages.

---

## QA Test Cases

- **AC Static skill data**: for each Warrior skill in the asset, the catalog returns the same unlock level / constraint / cooldown as the server's `SkillDatabase`.
- **AC Presentation source**: known skill → name + icon; unknown → null, one warning for two calls.
- **AC Binding menu catalog**: order equals the expected list; potion order HP S, HP M, HP L, MP S, MP M, MP L (confirm against the item data).
- **AC Server unchanged**: suite count unchanged and green.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientSkillItemCatalog_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: None
- Unlocks: Stories 007, 012
