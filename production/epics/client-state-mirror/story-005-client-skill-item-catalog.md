# Story 005: Client Skill and Item Catalog

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (Foundation data + Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: S (~2–3 h: Foundation read interface + server implementation, Client catalog, presentation source, tests)

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-3, CR-CUI-12, CR-CUI-14; `design/ux/action-bar.md` (Binding menu row, AC-AB-10); `design/gdd/skill-system.md`; `design/gdd/item-database.md`
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

> **CR-CUI-12 (amended 2026-11-30)**: "Skills section: all 10 class skills in unlock order, locked ones dimmed with a lock but bindable. Potions section: every potion item in the bag, HP then MP, Small → Medium → Large, with tier chip and count, plus the slot's own potion if at 0 … A caption line shows the touched icon's name, unlock level, current slot and count."
>
> **CR-CUI-14**: a locked slot "displays 'Unlocks at Level [X]' on tap."
>
> **CR-CUI-3**: "A class has 10 skills. Only 8 may be bound to the Combat UI bar simultaneously."

**ADR Governing Implementation**: ADR-012 (data and formulas the client needs live in one copy in `Foundation` that `ServerLogic` also uses)
**ADR Decision Summary**: The client must not reference `ServerLogic`; shared static data is declared once in `Foundation`.

**Engine**: Unity 6.3 LTS | **Risk**: LOW (no type or asset moves; `SkillDatabase` and its `.asset` stay where they are)
**Engine Notes**: `SkillDatabase` stays a `ScriptableObject` in `src/ServerLogic/SkillSystem/`; it only gains an interface. No meta / GUID change.

**Control Manifest Rules (this layer)**:
- Required: one copy of the skill definitions, read by both `ServerLogic` and `Client`
- Forbidden: a second hand-written copy of skill data on the client

**Decision (readiness 2026-12-04, user):** a **Foundation read interface**, not a move. `SkillDefinition` depends on server-only types (`DamageContext`, `DamageStat` in ServerLogic; `BuffDefinition` / `BuffDefinitionData` in StatusEffects), so moving it would drag them into `Foundation`. Instead a new Foundation interface `ISkillCatalog` (namespace `IronGrind.SkillSystem`, `src/Foundation/SkillSystem/ISkillCatalog.cs`) exposes the fields the client needs, and `SkillDatabase` implements it next to `ISkillDefinitionSource`. The class → skill list already lives in Foundation: `IClassRegistry.GetClassSkills(byte classType)` (`src/Foundation/LevelingSystem/`).

*Readiness facts checked in code:* no skill icon data exists anywhere (`SkillDefinition` has no icon field); items carry only an Addressables `IconAddress` string (`ItemDefinition`), and no sprites are loaded by address yet. Potions are `ItemCategory.Consumable` with `ConsumableData.EffectType` `RestoreHP` / `RestoreMP`; tiers are not a field — Small / Medium / Large differ by `EffectMagnitude` (80 / 220 / 500 in `MvpItemRecordData`). The harness labels tiers "S" / "M" / "L".

---

## Acceptance Criteria

- [x] **Foundation interface**: `ISkillCatalog` with `bool TryGetSkill(SkillID id, out SkillCatalogEntry entry)`; `SkillCatalogEntry` is a Foundation `readonly struct` with `SkillID Id`, `string DisplayName`, `int UnlockLevel`, `int CooldownTicks`, `TargetConstraint TargetConstraint`. Unknown or invalid id → false. `SkillDatabase` implements it from its `SkillDefinition`s (same values, no copy of the data).
- [x] **Skill view, static half**: a Client catalog class gives, per `SkillID`, the values `ILocalSkillStateView.GetUnlockLevel`, `GetTargetConstraint` and `GetCooldownTicks` need (story 007 delegates to it). Unknown id → unlock level 0, `TargetConstraint` default, cooldown 0, and one warning per unknown id for the life of the catalog.
- [x] **Binding menu catalog**: a Client `IBindingMenuCatalog`. `ClassSkills` = `IClassRegistry.GetClassSkills(localClassType)` (the menu sorts by unlock level itself); unknown class → empty list + one warning. `PotionItems` = every `Consumable` item whose `EffectType` is `RestoreHP` or `RestoreMP`, ordered **HP before MP, then by `EffectMagnitude` ascending (Small → Medium → Large)**, built once at construction (no per-read allocation).
- [x] **Presentation source**: a Client `IActionSlotPresentationSource`. `GetSkillName` → the catalog `DisplayName`; `GetPotionTierLabel` → "S" / "M" / "L" by the item's rank by `EffectMagnitude` within its family (RestoreHP or RestoreMP); non-potion item → null. `GetSkillIcon` and `GetItemIcon` return null (no icon data / no address loading yet — the view's fallback shows). Unknown skill or item id → null / null, one warning per unknown id.
- [x] **Server unchanged**: `SkillDatabase` still implements `ISkillDefinitionSource`; the existing skill asset loads; the full EditMode suite (!Database) passes with only this story's tests added.
- [x] **Boundary**: the Client classes reference no `ServerLogic` type (the architecture boundary test passes; `AssemblyBoundaryLists` gains `ISkillCatalog` and `SkillCatalogEntry`).

---

## Implementation Notes

- `ActionBarHarnessFakes` (`src/DevHarness/UI/CombatUI/`) shows the shapes the presenter expects; the harness potion order and "S" / "M" / "L" labels follow the rule in the ACs.
- The local class (`byte classType`) and the `ISkillCatalog` / `IClassRegistry` / `IItemDatabase` instances are constructor parameters; story 012 wires them (local class from the snapshot / login result, `SkillDatabase` asset reference in the client bootstrap).
- Tests use a test double for `ISkillCatalog` plus one test that reads the real `SkillDatabase` asset for each Warrior skill.

---

## Performance

No per-frame work: lists are built once at construction; lookups are over at most 10 skills and the potion list (6 items). No allocation per read.

---

## Out of Scope

- Story 007: unlocked flags and cooldown expiry from server messages.
- Story 012: wiring (local class, asset references).
- Skill and item **icons**: no skill icon data exists and item `IconAddress` loading through Addressables is not built; both getters return null until an art / Addressables story adds them (log as tech debt at `/story-done`).
- Moving `SkillDefinition` or `SkillDatabase` to `Foundation` (rejected at readiness, see Decision).

---

## QA Test Cases

- **AC Foundation interface**: for each Warrior skill in the asset, `ISkillCatalog.TryGetSkill` returns the same display name / unlock level / cooldown ticks / constraint as `ISkillDefinitionSource.TryGetDefinition`; id 0 and an unknown id → false.
- **AC Skill view, static half**: known id → the entry's values; unknown id twice → defaults, one warning.
- **AC Binding menu catalog**: Warrior → the registry's 10 skills; unknown class → empty + one warning; potion order HP S, HP M, HP L, MP S, MP M, MP L against the MVP item data; a shuffled test item list gives the same order; reading `PotionItems` twice allocates nothing.
- **AC Presentation source**: known skill → name; unknown skill twice → null, one warning; HP Medium → "M", MP Large → "L", a non-potion item → null; icons → null.
- **AC Server unchanged / Boundary**: suite green; boundary test green with the two new types listed.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientSkillItemCatalog_tests.cs` — must exist and pass

**Status**: [x] Created, 21 tests passing (suite !Database 10145/10145, 2026-12-04)

---

## Dependencies

- Depends on: None
- Unlocks: Stories 007, 012

---

## Completion Notes
**Completed**: 2026-12-04
**Criteria**: 6/6 passing (all automated, `ClientSkillItemCatalog_tests.cs` 21 tests; Boundary via the existing architecture boundary test)
**Deviations** (advisory, accepted):
- `SkillID.Invalid` (empty slot) returns the defaults without a warning (code review), as `ItemID.Invalid` does.
- A fourth potion tier in a family stays in the order without a label and logs one warning.
- `ClientBindingMenuCatalog` and `ClientActionSlotPresentationSource` are `IDisposable` (wait on `OnDatabaseReady`); story 012 notes the teardown.
- Files outside the list: `story-012-client-composition-bootstrap.md` (dispose note).
**Tech debt**: TD-129 (icons null: no skill icon data, no Addressables address loading).
**Test Evidence**: Logic: `tests/EditMode/ClientStateMirror/ClientSkillItemCatalog_tests.cs`
**Code Review**: Complete (`/code-review` 2026-12-04, fixes applied)
