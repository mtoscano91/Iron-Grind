# Quick Design Spec: Action Bar Layout Save

**Type**: Addition
**System**: Combat UI (action bar) + Character Persistence
**GDD Reference**: `design/gdd/combat-ui.md` CR-CUI-9 / CR-CUI-15 / EC-CUI-2 / EC-CUI-10; `design/gdd/consumable-use-system.md` EC-10; `design/gdd/character-persistence.md` CR-CP-2 / CR-CP-3 / CR-CP-4 / CR-CP-10
**Closes**: `design/ux/action-bar.md` OQ-AB-2
**Date**: 2026-11-30
**Decisions (user, 2026-11-30)**: written with the next normal record save (no save per bar edit); first-fill runs on the server at load.

## Change Summary

The server keeps each character's action bar layout in memory for the session and writes it as one new field of the character record whenever the record is saved anyway. The client sends the whole layout when it changes; the server sends it to the client at zone entry.

## Motivation

CR-CUI-9 and CR-CUI-15 say `SkillBarLayout` is saved server-side, but no wire message, save field or load step exists (action-bar.md OQ-AB-2). Without it, every binding, potion choice and the expanded flag is lost at logout — the bar is the player's plan for the session (action-bar.md Purpose), so losing it each login breaks that.

## Design Delta

Current text (`combat-ui.md` CR-CUI-15, amended 2026-11-30):

> The save message, save field and load validation do not exist yet — `/quick-design` before the bar's presentation epic (action-bar.md OQ-AB-2).

This spec defines them (rules below).

## New Rules / Values

1. **Record field `ActionBarLayout`** (field 24 of `character-persistence.md` CR-CP-2): 8 × `{ kind: byte, id: uint }` followed by `barIsExpanded: byte` — **41 bytes**. `kind`: 0 = Empty (id must be 0), 1 = Skill (`SkillID`), 2 = Potion (`ItemID`). Index 0–3 = S1–S4, 4–7 = S5–S8. Stored as one **nullable** column (encoding is the implementer's choice, e.g. `bytea`). **NULL = no saved layout** — the only case in which first-fill runs. `CreateStub` (CR-CP-9) leaves it NULL.

2. **Load step** (new step in `character-persistence.md` CR-CP-3, in `ApplyLoadedRecord` after step 5 — needs the restored inventory):
   - **NULL → first-fill on the server** (CR-CUI-15): the class's unlocked skills (`IClassRegistry.GetClassSkills`, `IsUnlocked`, unlock-level order) from S1; then each distinct potion `ItemID` in the bag (non-null `ConsumableData`, RestoreHP / RestoreMP) into the next Empty slot, HP before MP, Small → Medium → Large; `barIsExpanded = 0`.
   - **Not NULL → validate** each slot: Skill → must be in `GetClassSkills(classType)` (EC-CUI-2; a locked skill is valid, CR-CUI-14); Potion → the item exists, `ConsumableData` non-null, `EffectType` RestoreHP or RestoreMP (EC-10; stock is not checked — 0 is valid); `kind` > 2, an Empty slot with id ≠ 0, or `barIsExpanded` > 1 → that slot Empty / flag 0. Each failure is logged as a warning.
   - Either way the layout is marked **dirty** so the next save writes it (a first-filled layout is therefore never refilled). This step **never fails the load**.

3. **Save**: `SaveSession` gets a read step in CR-CP-10 (the in-memory layout, alongside steps 2–6), and `SaveIrreversibleOutcome` writes it with the whole record. **There is no save just for a bar edit** — layout changes ride the existing event-driven triggers (CR-CP-4: logout, TTL expiry, zone close, level-up, enhancement, item consumption, respec). The ghost pre-disconnect snapshot (`networking-ghost-character-state.md` CGS-3) includes the layout.

4. **`SetActionBarLayout`** — client → server, R-OD, MessageTypeID **0xE1A0** (confirmed 2026-11-30, Combat UI Story 001; R-OD range 0xE000–0xEFFF), 41-byte body = the rule 1 layout.
   - Client sends the **whole** layout **300 ms after the last change** (bind, clear, expand / collapse; debounce knob below) — a burst of edits sends one message. Not sent for a change that the server itself pushed (rule 5).
   - Server: a malformed body (length ≠ 41) is dropped and logged as malformed (CR-NET-7.4), nothing changes. Otherwise it applies the rule 2 per-slot checks; valid slots replace the in-memory layout; if any slot was corrected to Empty, the server replies with `ActionBarLayout` (rule 5, EC-CUI-10).
   - Accepted while dead, in town and in combat (CR-CUI-11). No `requestId`, no dedup: R-OD is ordered and the message is a full-state replace, so the last one wins.
   - Rate limit: more than `LAYOUT_MESSAGES_PER_SECOND_MAX` (4) in one second → the extras are dropped silently (ADR-014 inbound table row: R-OD, request, no dedup).

5. **`ActionBarLayout`** — server → owning client, R-OD, MessageTypeID **0xE1A1** (confirmed 2026-11-30), 41-byte body. Sent (a) at zone entry and on every reconnect, after `InventoryFullSync`; (b) after a rule 4 correction. The client replaces its whole bar with it (EC-CUI-10) and refreshes every slot's state. In-flight casts and potion uses are not cancelled.

6. **Save failure**: there is no save acknowledgement and the bar never shows a save error. A bar edit lives in server memory until the next record save; if that save fails (CR-CP-11) or the server crashes, the player logs in with the last saved layout — the same exposure every session-saved field has. Accepted (user, 2026-11-30): a bar is rebuilt in seconds.

### Tuning Knobs

| Knob | Default | Range | Category | Rationale |
|---|---|---|---|---|
| `LayoutSendDebounceMs` (client) | 300 | 100–1000 | feel / gate | One message per burst of edits; short enough that a logout right after an edit still carries it (logout is sent after the debounced message, R-OD order) |
| `LAYOUT_MESSAGES_PER_SECOND_MAX` (server) | 4 | 2–10 | gate | The debounce makes > 1/s rare; caps a spamming client |

Client knob in `CombatUIConfig.asset`; server constant in the server config used by ADR-014 limits.

## Affected Systems

| System | Impact | Action Required |
|---|---|---|
| Character Persistence | New field 24, load step, save read step | Update `character-persistence.md` CR-CP-2, CR-CP-3, CR-CP-10, Interactions row, "23 logical fields" → 24; DB migration (nullable column, no new table — ADR-006) |
| Networking | 2 new R-OD messages | Add schemas to `networking-wire-protocol.md`, routing rows to `networking-channel-contract.md`, a row to ADR-014's inbound table; final ids at story readiness |
| Ghost state | Snapshot field | `networking-ghost-character-state.md` CGS-3 includes `ActionBarLayout` |
| Combat UI | Save path defined | `combat-ui.md` CR-CUI-9 / CR-CUI-15 / EC-CUI-1 / EC-CUI-2: point to this spec (first-fill is server-side) |
| Consumable Use | Load check location | `consumable-use-system.md` EC-10: point to this spec |
| Action Bar UX | OQ closed | `design/ux/action-bar.md` OQ-AB-2 → resolved; Events Fired row names `SetActionBarLayout` |
| Registry | Entity revised | `entities.yaml` `SkillBarLayout`: wire / save details |

## Acceptance Criteria

- [ ] **First-fill**: a new character's first login gives S1 = the L1 skill, then each bag potion item in the next Empty slot; after logout and login the same layout returns; clearing a slot and relogging does not refill it.
- [ ] **Round trip**: bind a potion to S6, expand the bar, log out, log in — S6 and the expanded flag are restored (covers AC-AB-17, AC-CUI-6, AC-CUI-18).
- [ ] **Debounce**: 5 edits within 300 ms send exactly one `SetActionBarLayout` carrying the final layout (network log).
- [ ] **Validation on receipt**: an injected layout with another class's skill in S2 and an item with null `ConsumableData` in S5 → S2 and S5 become Empty in server memory, the server sends `ActionBarLayout`, the client shows them Empty; the other 6 slots are kept.
- [ ] **Malformed**: a 40-byte body changes nothing and logs a malformed-message warning.
- [ ] **Load correction**: a saved layout holding a potion `ItemID` removed from the Item Database loads with that slot Empty, and the next save writes it Empty.
- [ ] **Save triggers**: a level-up save and a TTL-expiry (ghost) save both write the current in-memory layout.
- [ ] **Rate limit**: 10 messages in one second → only the first 4 are applied.
- [ ] **No regression**: a record whose column is NULL loads normally (first-fill); all existing Character Persistence tests pass.

## GDD Update Required?

Yes — the pointer and schema updates listed under Affected Systems (character-persistence.md, the three networking docs + ADR-014 row, ghost state CGS-3, combat-ui.md, consumable-use-system.md, action-bar.md, entities.yaml).
