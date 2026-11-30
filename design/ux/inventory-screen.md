# UX Spec: Inventory Screen (Bag + Gear)

> **Status**: Approved (lean re-review 2026-11-27: 0 blocking. First `/ux-review` 2026-11-27: NEEDS REVISION, 2 blocking + 9 advisory — all applied same day). Pre-epic gates: OQ-INVS-2, OQ-INVS-4, OQ-INVS-5
> **Author**: Manuel Toscano + ux-designer
> **Platform Target**: iOS (primary), Android later — touch only, landscape, safe areas (technical-preferences.md)
> **Last Updated**: 2026-11-30 (`design/ux/action-bar.md`: potions bind to the action bar — "Assign to HP / MP slot" → **"Put on bar"**, new **"Edit bar"** button + **bar editor** (the no-hold binding path; placement open, action-bar.md OQ-AB-3), the "potbar +" entry path removed; gap 3 / OQ-INVS-7 now the `SkillBarLayout` save, action-bar.md OQ-AB-2). Previous: 2026-11-27 (after approval: 64pt cell breakpoint gains a safe-height ≥ 372pt condition — `design/ux/npc-shop.md` `/ux-review` A3; no other change)
> **Journey Phase(s)**: Unknown — no `design/player-journey.md`. Assumed: the "breath between grinds" (Inventory GDD Player Fantasy), in town or in the field.
> **Template**: UX Spec
> **Scope (user decision 2026-11-27)**: one combined screen — 7 gear slots + 20-slot bag + item card (art bible 7.5). Covers the Inventory UI Requirements (inventory-system.md), the gear UI the Equipment GDD hands to the Inventory UI (equipment-system.md UI Requirements: equip, unequip, `EquipResult` messages, stat comparison, accessory merge), the bag side of the Consumable Use System (Use / ~~Assign to potbar~~ Put on bar + Edit bar, 2026-11-30). **Not in scope:** enhancement — it keeps its own NPC-opened screen (enhancement-system.md requires an NPC session; art bible 7.5 "Enhance button in the right panel" to be corrected); NPC Shop Sell tab and the Loot discard modal (separate screens that reuse this spec's bag grid component).

---

## Purpose & Player Need

The player arrives wanting to **sort out what they earned and wear the best of it**. This screen is the single place where all 20 bag slots and all 7 gear slots are visible together. Here the player equips and unequips gear, compares stats, uses potions or puts them on the action bar, discards, merges accessories, and reads enhancement levels.

If the screen did not exist or were hard to use, drops would pile up unseen, the bag would fill mid-grind with no quick way to clear it, and upgrades would never reach the character. That breaks the **Earned Power** pillar at the point where the loop should pay off (Inventory GDD Player Fantasy: "the breath between grinding and progression").

---

## Player Context on Arrival

| Visit type | When | Before arriving | Emotional state |
|---|---|---|---|
| **First visit** | Within the first minutes of play | First drop, or curiosity about starter gear | Curious |
| **Typical** | After a kill streak; on the "FULL" badge or the "Inventory full" toast; on a new drop to try on | Grinding mobs | Calm, deliberate. Art bible 2.7 mood is "Assessment" |
| **Pressured** | During combat, to change potions or clear a full bag | Fighting; possibly taking damage | Time-pressured. The world keeps running (no pause), hence the HP/MP strip and damage edge flash (see Layout) |

Arrival is always **voluntary**. The game never opens this screen on its own.

---

## Navigation Position

**HUD → Inventory (full screen).** It is a top-level destination, reachable any time the character is in the world, in or out of combat (user decision 2026-11-27).

~~Alternate path: tapping an **unassigned** potbar slot ("+") opens this screen (consumable-use-system.md UI Requirements, slot state "Unassigned").~~ *(Amended 2026-11-30: there is no potbar. Alternate path: [Open bag] in the action bar's long-press binding menu opens this screen with no selection — `design/ux/action-bar.md`.)*

These screens show bag data but do not open this screen: Enhancement NPC screen, NPC Shop Sell tab, Loot Table discard modal.

---

## Entry & Exit Points

| Entry Source | Trigger | Player carries this context |
|---|---|---|
| HUD bag button (Zone C, left of the minimap) | Tap | None. The screen opens with no selection. |
| ~~Potbar unassigned slot "+"~~ Action bar binding menu → [Open bag] *(amended 2026-11-30)* | Tap | ~~The potbar slot index (HP = 0 / MP = 1). The screen highlights bag potions of that slot's effect type and the item card offers "Assign to this slot".~~ None: opens like the bag button |

| Exit Destination | Trigger | Notes |
|---|---|---|
| HUD | Close button (top-right, 44pt) | Clears the selection. Closing changes no server state. |
| Death overlay | The character dies while the screen is open | The screen closes immediately. Requests already sent still resolve on the server; results update the bag cache. |
| Login / connection screens | Session ends, zone transfer, disconnect | The screen closes; the selection is discarded. |
| (stays open) | App backgrounded, then resumed | The screen stays open and redraws from the latest `InventoryFullSync` / `InventorySlotUpdate` state. |

No exit is one-way: the screen can always be reopened from the HUD.

**HUD amendments this spec needs** (`design/ux/hud.md`, not yet applied): a bag button in Zone C to the left of the minimap (32pt icon, 44pt tap target; art bible 7.6), and a red **"FULL"** text badge on that button while the bag holds 20/20 (Inventory Rule 4; text, not colour alone). The once-per-30-s "Inventory full" toast is separate from the Loot Table "{N} item(s) on ground — bag full" indicator, and both can show at once.

---

## Layout Specification

### Information Hierarchy

Ranked (user-approved 2026-11-27):

1. **Bag contents (20 slots).** Icon, tier border, quantity badge for stacks, `+N` level badge (enhancement level, or accessory level for a Ring / Necklace — see Component Inventory), lock state. This is the evidence of the grind and the main reason to open the screen.
2. **Selected item card.** Name, tier name, slot or category, stats, requirement (with the shortfall if not met), stat change against the item equipped in the same gear slot, and the actions for that item.
3. **Equipped gear (7 slots).** Weapon, Helmet, Chest, Legs, Boots, Ring, Necklace (`GearSlot` 0–6), with `+N`. An empty slot shows a faint outline of its category.
4. **Bag fill.** "17 / 20"; "FULL" at 20.
5. **HP/MP strip.** For awareness during combat (the world keeps running).
6. **Gold.** Reference only. It changes only through the NPC Shop.
7. **Sort control and Close.**

### Layout Zones

Three columns inside the safe area (Safe Area Container), with an 8pt outer margin (user decision 2026-11-27, option A):

| Zone | Position | Size | Content |
|---|---|---|---|
| **H — Header** | Top, full width | 44pt tall | Title, vital strip, gold, Close |
| **G — Gear column** | Left, below H | 2 × 52pt + 8pt gap = 112pt wide | 7 gear slots in a 2-column grid (row 4 holds Necklace alone) |
| **B — Bag** | Centre, below H | 5 columns × 4 rows. Cell = **64pt** when the safe width is ≥ 704pt **and** the safe height is ≥ 372pt, **56pt** otherwise (iPhone SE: 651pt wide; an 844 × 390 iPhone: 369pt safe height — amended 2026-11-27 from the `design/ux/npc-shop.md` review, A3). **8pt gutters** (accessibility-requirements.md touch target spacing; review 2026-11-27). 32pt footer under the grid | Bag grid + footer (fill count, sort toggle, or the move banner) |
| **C — Item card** | Right, below H, fills the remaining width | Minimum 200pt (SE about 203pt) | Item details; content scrolls, action buttons pinned to the bottom |

Gaps between columns: 12pt (covers the 8pt minimum between tappable elements, art bible 7.6).

Fit check: width on iPhone SE = 8 + 112 + 12 + 312 (5 × 56 + 4 × 8) + 12 + 203 + 8 = 667pt. With 64pt cells the height is 44 + 280 + 32 + 16 = 372pt, which is why 64pt cells also need a 372pt safe height. At the 704pt breakpoint with 64pt cells the bag is 352pt and the card exactly 200pt, which is why the breakpoint is 704 and not 700. Height on iPhone SE (375pt): 44 + 248 (4 × 56 + 3 × 8) + 32 footer + 16 margins = 340pt.

Display order of the bag grid: slot order 0–19, left to right and top to bottom, unless the sort toggle says "By type" (see Component Inventory).

### Component Inventory

| Zone | Component | Content | Interactive | Pattern |
|---|---|---|---|---|
| H | Title | "Inventory" | No | — |
| H | Vital strip | Thin HP and MP bars (4pt each) with numeric values. The screen edge flashes red when the character takes damage | No | Resource Bar (**new compact variant**) |
| H | Gold | `☿ 1,234,567` (same format as the HUD, currency-system.md UI Requirements) | No | — |
| H | Close | ✕ icon, 44 × 44pt | Yes | — |
| G | Gear slot × 7 | Icon, tier border, `+N` badge. Empty: faint category outline (e.g. a helmet shape) | Tap = select (shows the equipped item in the card) | **Item Slot (new)** |
| B | Bag slot × 20 | Icon, tier border, quantity badge (stacks > 1), `+N` level badge, lock icon + 40% dim when locked, selection ring when selected | Tap = select / deselect; long-press 0.8 s = discard | **Item Slot (new)**, Locked Item State |
| B footer | Fill count | "17 / 20"; at 20: "FULL" in Primary Text bold beside a Danger-coloured ⚠ icon (Accessibility: Danger on Panel Dark fails small-text contrast) | No | — |
| B footer | Sort toggle | "Slot order" ⇄ "By type". By type = equipment by gear slot (Weapon → Necklace), then potions, then scrolls; ties by tier (highest first), then enhancement level (highest first), then slot index. Display only — server slot indices never change (Inventory Rule 1, UI Req 7). Remembered per device | Yes | Touch Toggle |
| B footer | Move banner (replaces the footer while in move mode) | "Tap a slot to move to" + Cancel (44pt) | Yes | **Target-Pick Banner (new)** |
| C | Empty hint | "Tap an item to see details." | No | — |
| C | Item header | 48pt icon; name + `+N`; second line "{Tier} · {Slot}" for equipment, "Potion" / "Enhancement scroll" otherwise. The tier is always written out, so it is never shown by border colour alone | No | — |
| C | Stat rows | One row per stat: the item's value, and the change against the item currently equipped in the same gear slot: `▲ +3` (Success Green) / `▼ −2` (Danger Red) / `= 0` (grey). Arrow and sign always present. Values include the enhancement bonus. Shown for bag equipment only; for an equipped item, just the values. Empty gear slot: every stat shows as a gain | No | **Stat Delta Row (new)** |
| C | Requirement | Met: "Requires 30 STR" in Secondary Text. Not met: "⚠ Requires 30 STR (you have 24)" in Primary Text. Uses the **base** stat, not buffed (equipment-system.md UI Requirements). No line for items without a requirement | No | Inline Field Error (styling) |
| C | Description | Item Database `Description` | No (scrolls) | — |
| C | Primary action | Equip / Unequip / Use. Full card width, 44pt tall | Yes | Confirm Button with Spinner |
| C | Secondary actions | Text buttons, 44pt targets, only those that apply: ~~Assign to HP slot / Assign to MP slot~~ **Put on bar** *(2026-11-30)*, Merge, Move, Discard | Yes | — |
| Screen | **Edit bar** button *(added 2026-11-30, `design/ux/action-bar.md` Accessibility — the no-hold path)* | Text button, 112 × 44pt, at the **bottom of the gear column (Zone G)**, under the Necklace slot, bottom edge on the 8pt bottom margin — iPhone SE x 8–120, y 323–367 (gear slots end at y 284). Always visible; left-thumb reach *(placement: user decision 2026-11-30, closes action-bar.md OQ-AB-3)* | Yes — opens the bar editor | — |
| Overlay | **Bar editor** *(added 2026-11-30)* | *(Layout: user decision 2026-11-30.)* A 60% black scrim over the screen; the 8 action bar slots **exactly where the HUD bar sits**, expanded — S1–S4 at x 375–607, y 315–367 and S5–S8 at y 255–307 on the iPhone SE (no [+], no auto-attack toggle) — each as on the HUD (icon, tier chip, stock badge, lock). Top-left banner "Tap a slot to set it" (with a preselected potion: "Tap a slot for {item name}"), Done (44pt) top-right; the scrim itself does nothing on tap. Tap a slot → the action bar's icon-grid binding menu for that slot. Opened from "Put on bar": the potion is preselected and the first slot tap places it | Yes | Target-Pick Banner + action bar binding menu |
| Overlay | Discard sheet | Item icon + name; Quantity Selector for stacks (1 to stack size, default 1); "Discard" (destructive) / "Keep" | Yes | Destructive Confirmation Overlay + Quantity Selector |
| Overlay | Merge confirmation | "Merge 3 × {name} into 1 {result name}?" + "Merge" / "Keep" | Yes | Destructive Confirmation Overlay |
| Screen | Result messages | Failures and "Inventory full" | No | Toast Notification |

**Level badge (`+N`)** — one badge, two sources (review 2026-11-27):

- Weapon, Helmet, Chest, Legs, Boots: the slot's `EnhancementLevel`; no badge at 0.
- Ring, Necklace: the item's `EquipmentData.AccessoryLevel` (Item Database; 1–10, always shown, so a +1 ring shows "+1"). Accessories cannot be enhanced, so their `EnhancementLevel` is always 0 (equipment-system.md CR-EQS-14) and an accessory's level comes only from its record — each level is a separate `ItemID`.

The same rule applies to the gear slots and the card header. Badge colour bands, by the level shown (added 2026-11-27, `design/ux/enhancement-screen.md`; art bible §4): +1–+3 Primary Text, +4–+7 Enhancement Gold, +8–+10 Ascension White, on the dark plate.

**Actions by item type:**

| Selected item | Primary action | Secondary actions |
|---|---|---|
| Equipment (Weapon–Boots) in the bag | Equip | Move, Discard |
| Ring / Necklace in the bag | Equip | Merge (shown only when the bag holds ≥ 3 copies of the same `ItemID` that are not locked; disabled with a "Max level" note at `AccessoryLevel` 10; hidden when `MergeResultItemID` is null below level 10 — the top of the authored chain, item-database.md OQ-10; equipment-system.md CR-EQS-14 precondition 3), Move, Discard |
| Potion (`ConsumableData` set) | Use. While its effect type is on cooldown: disabled, label "Use (4s)" counting down (consumable-use-system.md UI Requirements) | ~~Assign to HP slot / Assign to MP slot (matches the potion's effect type; label "Assigned" + disabled if already assigned)~~ **Put on bar** (always enabled; a potion may sit in several slots — 2026-11-30), Move, Discard |
| Enhancement scroll (`ScrollData` set) | None. Card note: "Used at the Enhancement NPC." | Move, Discard |
| Locked item (mid-enhancement) | None. Card note: "Being enhanced." | None |
| Equipped item (gear slot selected) | Unequip | None |

Merge source selection: the selected item plus the two other unlocked copies with the lowest slot indices. The player does not pick them one by one.

~~When the screen was opened from an unassigned potbar slot, potions of that slot's effect type get a highlight ring, and their card's assign button reads "Assign to this slot".~~ *(Removed 2026-11-30 — no potbar; see "Put on bar" and the bar editor.)*

### ASCII Wireframe

iPhone SE (667 × 375pt), 56pt bag cells, bag item selected:

```
┌───────────────────────────────────────────────────────────────────┐
│ Inventory   HP▕████████░░▏180   MP▕█████░░░▏ 90   ☿ 1,234,567  [✕]│
├──────────┬──────────────────────────────────┬─────────────────────┤
│[Wpn][Hlm]│ [  ][  ][  ][  ][  ]             │ [ICON] Iron Mail +3 │
│ +5       │ [▣ ][  ][x5][  ][🔒]             │ Iron · Chest        │
│[Cst][Leg]│ [  ][  ][  ][  ][  ]             │ DEF  18   ▲ +4      │
│          │ [  ][+2][  ][  ][  ]             │ HP   40   = 0       │
│[Bts][Rng]│                                  │ ⚠ Requires 30 STR   │
│          │──────────────────────────────────│   (you have 24)     │
│[Nck]     │ 17 / 20          [Slot order ⇄]  │ [      Equip      ] │
│[Edit bar]│                                  │  Move   ·  Discard  │
└──────────┴──────────────────────────────────┴─────────────────────┘
 ▣ = selected (ring + thicker border)   🔒 = locked (mid-enhancement)
 x5 = stack quantity   +2 / +5 = enhancement level
```

### Deviations from Art Bible 7.5 (recorded 2026-11-27)

| Art bible 7.5 | This spec | Why |
|---|---|---|
| 40/60 split, item grid below the silhouette | Three columns: gear, bag, card | Four 64pt columns do not fit in 40% of an iPhone SE; gear, bag and card stay visible together |
| Character silhouette with slot overlays | 2-column gear grid | MVP simplicity. A silhouette can return later as a background behind the gear column |
| 64pt cards in the grid | 64pt, or 56pt when the safe width is < 704pt or the safe height is < 372pt | Fit on iPhone SE (still ≥ 44pt) |
| Enhance button in the right panel | No Enhance action here | Enhancement needs an NPC session (enhancement-system.md); it gets its own NPC-opened screen (user decision 2026-11-27) |
| Slots: Head, Chest, Legs, Weapon, Off-hand, Gloves, Ring × 2, Necklace | 7 slots: Weapon, Helmet, Chest, Legs, Boots, Ring, Necklace | `GearSlot` enum (equipment-system.md CR-EQS-1) |
| Rarity by border colour only in the grid | Tier border in the grid; tier name always written in the card | accessibility-requirements.md colour-as-only-indicator audit |

### Deviations from the Pattern Library (recorded 2026-11-27, review)

| Pattern | This spec | Why |
|---|---|---|
| Destructive Confirmation Overlay: cancel button labelled "Cancel" | Labelled **"Keep"** (discard sheet, merge confirmation); behaviour unchanged (focus starts on it, backdrop and back gesture = Keep) | "Keep" says what happens to the item; the same kind of recorded label deviation as login-registration.md "Go back" |
| Locked Item State: a tap gives no selection | A locked bag item **can be selected**; its card shows "Being enhanced." and no actions | The player can still read what the item is while it is being enhanced. The pattern now allows this per screen (interaction-patterns.md updated) |

---

## States & Variants

| State / Variant | Trigger | What Changes |
|---|---|---|
| **Default** | Screen opens | Nothing selected. Card: "Tap an item to see details." |
| **Loading** | Screen opened before `InventoryFullSync` (or the gear sync — see Data Requirements) has arrived for this zone entry | Grid and gear cells show placeholders; the card shows a small spinner and "Loading your bag…". Taps do nothing. Switches to Default when the data arrives |
| **Empty bag** | All 20 slots empty | 20 empty cells. Card: "Your bag is empty. Items you pick up appear here." Fill count "0 / 20" |
| **Full bag** | 20 / 20 slots occupied | Footer fill count reads "FULL" (Primary Text bold + Danger ⚠ icon); HUD bag button shows the "FULL" badge. Unequip is disabled with the note "Bag full — free a slot first." Equipping into an occupied gear slot stays enabled (a swap needs no free slot) |
| **Item selected** | Tap on a bag slot or a gear slot | Selection ring on the slot; card filled per "Actions by item type" (Layout) |
| **Empty gear slot selected** | Tap on an empty gear slot | Card: "No {slot} equipped." and "Equippable items in your bag are highlighted." Bag items for that gear slot get a highlight ring |
| **Requirement not met** | Selected bag item's `EquipRequirementMin` > the character's **base** value of `EquipRequirementStat` | Equip button disabled; the ⚠ requirement line shows the shortfall. No tap-then-fail |
| **Request pending** | Equip, Unequip, Use, Discard, Move or Merge sent | The pressed button shows a spinner (Confirm Button with Spinner); the affected slot(s) show a small spinner and ignore taps. Other slots stay usable. The Equipment System's gear-slot `Transitioning` state (`IsSlotTransitioning`) is server-internal and never reaches the client; this pending state is its only client-side counterpart. **No optimistic change:** slots update only from the server (`MoveResult`, `DiscardResult`, `EquipResult`, `UseItemResult`, `InventorySlotUpdate`) |
| **Move mode** | Tap Move on the card | Footer replaced by the Target-Pick Banner "Tap a slot to move to · Cancel"; the source slot pulses (static outline under Reduce Motion); Sort switches back to Slot order. The next bag-slot tap sends `MoveRequest(from, to)` and exits the mode. Tapping the source slot again, Cancel, Close or a gear slot exits without sending |
| **Sorted by type** | Sort toggle set to "By type" | Grid order changes per the sort rule; nothing else |
| ~~**Opened from the potbar**~~ | ~~"+" on an unassigned potbar slot~~ | *Removed 2026-11-30 (no potbar).* |
| **Bar editor open** *(2026-11-30)* | "Edit bar", or "Put on bar" on a potion card | The bar editor overlay; slot taps open the binding menu (or place the preselected potion); Done closes it. Bindings apply to the HUD bar at once |
| **Selected slot changed by the server** | An `InventorySlotUpdate` entry hits the selected slot | Same `ItemID`, new quantity or level: card updates in place. Different item or empty: selection clears silently and the card shows its hint |
| **Locked item** | The slot of the client's own pending `EnhancementAttemptRequest` (inventory-system.md Interactions: no wire lock message) | Lock icon + 40% dim; card note "Being enhanced." with no actions; long-press does nothing |
| **Narrow or short screen** | Safe width < 704pt, or safe height < 372pt (e.g. 844 × 390 iPhones) | Bag cells 56pt instead of 64pt; nothing else changes |

### Server Failures → Player Feedback

Shown as a Toast Notification unless stated otherwise. "Redraw" = clear the selection and re-render from the client bag cache, with no message (stale view; the authoritative `InventorySlotUpdate` has already arrived or will).

The texts below replace the example texts in equipment-system.md UI Requirements (that GDD now points here); final copy comes from the OQ-INVS-4 writer pass. "Retry" = the action stays available on the card with the same selection, so one tap repeats it.

| Request | Reason | Feedback |
|---|---|---|
| Equip / Unequip (`EquipResult.failReason`) | `StatRequirementNotMet` | "Requires {required} {stat} (you have {actual})" — base stat from the last `StatSnapshotEvent`. Normally prevented by the disabled button |
| | `InventoryFull` | "Bag full — free a slot first." |
| | `ItemLocked` | "This item is being enhanced." |
| | `ItemNotInInventory` | Redraw |
| | `SlotMismatch` | "This item goes in the {slot} slot." ({slot} = the item's `GearSlot` name). Normally unreachable: the client sends the item's own gear slot |
| | `InventoryError` | "Couldn't equip. Try again." + Retry |
| | `CriticalFailure`, unknown | "Couldn't equip. If this keeps happening, contact support." |
| Move (`MoveResult.reason`) | `SourceLocked`, `DestLocked` | "That item is being enhanced." |
| | `InvalidSlot`, unknown | "Couldn't move the item." |
| Discard (`DiscardResult.reason`) | `SlotLocked` | "This item is being enhanced." |
| | `SlotEmpty`, `InvalidQuantity` | Redraw |
| Use (`UseItemRejected.reason`) | `RejectedOnCooldown` | No toast; the Use button shows the cooldown again |
| | `CharacterDead` | None (the screen closes on death) |
| | `RejectedNoItem` | "No potions left." |
| | `RejectedRateLimited` | "Slow down." |
| | `RejectedInvalidTarget`, `RejectedInvalidItem`, `ServerError`, unknown | "Couldn't use this item." |
| Merge (`MergeResult`) | `RejectedMaxLevel` | "Already at max level." |
| | `RejectedInventoryFull` | "Bag full — free a slot first." |
| | `RejectedMergeError` | "Merge failed. Your items are safe." |
| | `RejectedInvalidSources`, `RejectedEquipped` | Redraw |
| | `CriticalRollbackFailed` | "Merge failed. Contact support if items are missing." |
| Any | No response within **10 s** (Confirm Button with Spinner timeout; value provisional — OQ-INVS-1) | The pattern's timeout toast, "Connection issue — try again." The spinner clears and the action can be retried |

---

## Interaction Map

Input: touch only (technical-preferences.md); no gamepad, no hover. Every tap target is at least 44 × 44pt with 8pt spacing. Audio cue names are placeholders for the Audio System; haptics use iOS standard feedback generators and respect the system haptics setting.

| Component | Action | Immediate Feedback | Outcome |
|---|---|---|---|
| Bag slot (not selected) | Tap | Selection ring; light selection haptic | Selects the slot; card shows the item. **In move mode:** sends `MoveRequest(source, this)` instead and exits move mode |
| Bag slot (selected) | Tap | Ring removed | Clears the selection; card shows its hint (user decision 2026-11-27: a second tap never fires an action) |
| Bag slot (empty) | Tap | — | Clears the selection (in move mode: sends the move — moving into an empty slot relocates the item) |
| Bag slot (occupied, not locked) | Long-press **0.8 s** (`DISCARD_HOLD_DURATION`; closes OQ-INV-1) | A progress ring fills around the slot during the hold; medium haptic on completion. Finger movement > 10pt cancels | Opens the discard sheet for **that** slot, whatever is selected (Inventory UI Req 3). No effect on locked or empty slots, or in move mode |
| Gear slot | Tap | Selection ring; light haptic | Card shows the equipped item, or the Empty gear slot state. Exits move mode without sending |
| Card: Equip | Tap | Button spinner | `EquipRequest(gearSlot, itemId, inventorySlot)`. Success: gear slot and bag slot redraw from the server, the card switches to the newly equipped gear slot, `sfx_equip` |
| Card: Unequip | Tap | Button spinner | `EquipRequest(gearSlot, itemId = 0)`. Success: the item appears in the bag and becomes the selection, `sfx_unequip` |
| Card: Use | Tap | Button spinner, then "Use (Ns)" countdown | `UseItemRequest`. The vital strip updates from `UseItemResult`; `sfx_potion` |
| ~~Card: Assign to HP / MP slot~~ Card: **Put on bar** *(2026-11-30)* | Tap | Bar editor opens with the potion preselected | Next slot tap binds it there (replacing what the slot held); toast "Put on S{n}." |
| **Edit bar** *(2026-11-30)* | Tap | Bar editor opens | Slot tap → binding menu (`design/ux/action-bar.md`) |
| Card: Merge | Tap | Merge confirmation opens | See next row |
| Merge confirmation | "Merge" / "Keep" / backdrop | Merge: spinner; Keep or backdrop: overlay closes | Merge: `RequestMerge(a, b, c)` (no wire message yet — Data Requirements gap 2). Success: the result item is selected, `sfx_merge` |
| Card: Move | Tap | Move mode | See the Move mode state |
| Card: Discard | Tap | Discard sheet opens | Same sheet as the long-press |
| Discard sheet: Quantity Selector | − / + | Value updates | Range 1 to the slot's stack size; hidden for `StackLimit = 1` items |
| Discard sheet: "Discard" | Tap | Spinner; heavy haptic on success | `DiscardRequest(slot, quantity)`; the sheet closes on `DiscardResult` |
| Discard sheet: "Keep" / backdrop | Tap | Overlay closes | Nothing sent (Destructive Confirmation Overlay: focus starts on "Keep") |
| Sort toggle | Tap | Label flips; grid reorders | Display only; the choice is saved on the device |
| Target-Pick Banner: Cancel | Tap | Banner closes, footer returns | Exits move mode |
| Close | Tap | Screen exits | Back to the HUD; selection and move mode discarded |

---

## Events Fired

No analytics events at MVP (same decision as login-registration.md).

| Player Action | Event / Message | Payload | Persistent state? |
|---|---|---|---|
| Equip | `EquipRequest` (R-OD) | `gearSlot`, `itemId`, `inventorySlot` | **Yes** — bag and gear (server-authoritative) |
| Unequip | `EquipRequest` (R-OD) | `gearSlot`, `itemId = 0` | **Yes** |
| Move | `MoveRequest` (R-OD) | `fromSlot`, `toSlot` | **Yes** — slot positions are stable across sessions (Inventory Rule 1) |
| Discard | `DiscardRequest` (R-OD) | `slotIndex`, `quantity` | **Yes** — items destroyed |
| Use | `UseItemRequest` (R-OD) | `requestId`, `itemId`, `quantity = 1` | **Yes** — stack decremented, HP/MP restored |
| Merge | Merge request (**no wire message yet**) | three slot indices | **Yes** — 3 items destroyed, 1 created |
| ~~Assign to potbar~~ Put on bar / bar editor binding *(2026-11-30)* | `SetActionBarLayout` (`design/quick-specs/action-bar-layout-save-2026-11-30.md`) | 8 × `{ kind, id }` + `barIsExpanded` | **Yes** — server-side `SkillBarLayout` (user decision 2026-11-30; `design/ux/action-bar.md` OQ-AB-2) |
| Sort toggle | None (device-local preference) | — | Device only |
| Select, deselect, move mode, open, close | None | — | No |

Every persistent change is decided by the server and reaches the bag only through server messages. This screen never edits its cache optimistically.

---

## Transitions & Animations

Follows art bible 7.4 ("fast in, faster out"). Durations are UI tuning values, not gameplay constants. The Reduce Motion column applies when the motion reduction setting is on (`design/accessibility-requirements.md`: fades instead of slides, no shake, no looping menu animation). The damage edge flash also follows the flash reduction toggle (same document: amplitude −80%).

| Transition | Default | Reduce Motion |
|---|---|---|
| Screen open | 180 ms, ease-out cubic: slides up 24px and fades 0 → 1 (art bible "Panel open"). The world shows through a dark backdrop during the 180 ms; the open screen is opaque | 180 ms fade only |
| Screen close | 100 ms linear fade | Same |
| Selection ring, card content change | Instant (art bible: static panels do not animate) | Instant |
| Button press | 80 ms scale to 0.94, 80 ms back | No scale |
| Long-press progress ring | Fills over 0.8 s, linear | Same — it is input feedback, not decoration |
| Move-mode source slot | Outline pulses at 1 Hz | Static thick outline |
| Discard sheet, merge confirmation | Destructive Confirmation Overlay: fade + scale, 200 ms | Fade only |
| Sort reorder | 120 ms cross-fade of the grid | Instant |
| Slot changed by the server (pickup, use, discard, move) | Icon swaps instantly + 150 ms brightness flash on the slot | No flash |
| Equip / unequip success | Item icon cross-fades between the bag slot and the gear slot, 150 ms | Instant |
| Damage edge flash | Red vignette at 35% opacity, fades out over 250 ms; at most once per 500 ms | Vignette shown for 250 ms with no fade animation; flash reduction toggle lowers the opacity to 7% |
| Vital strip | Bar fill animates; the number changes instantly (art bible 7.4) | Fill changes instantly |
| Toasts | Toast Notification pattern | The pattern's own Reduce Motion rule |

---

## Data Requirements

This spec says what the screen needs, not how it is delivered; delivery is an architecture decision. The UI owns no game state: it keeps only the selection, move mode and the sort preference.

| Data | Source System | Read / Write | Notes |
|---|---|---|---|
| Bag slots (`ItemID`, quantity, `EnhancementLevel`) | Inventory — `InventoryFullSync` (every zone entry) + `InventorySlotUpdate` (every change); also echoed by `MoveResult`, `DiscardResult`, `UseItemResult.newInventoryQuantity` | Read | **No client bag cache exists yet** (only the server senders are built). Both feeds carry absolute slot state on one ordered channel, so applying both is safe (wire protocol) |
| Locked slots | Client-derived: the item slot of its own pending `EnhancementAttemptRequest` | Read | No wire lock message by design (inventory-system.md Interactions) |
| Gear slots (`ItemID`, `EnhancementLevel` × 7) | Equipment | Read | **Gap 1 (blocking):** no message gives the client its gear slots after login, reconnect or zone transfer (networking-wire-protocol.md open item: "blocking for the Equipment UI"). `EquipResult` reports changes only |
| Item display: `DisplayName`, `Description`, `IconAddress`, `ItemCategory`, `StackLimit`, `GearTier`, `GearSlot`, `StatModifiers`, `EquipRequirementStat` / `Min`, `AccessoryLevel`, `ConsumableData.EffectType`, `ScrollData`, `MergeResultItemID` | Item Database (Foundation — client-readable) | Read | Icons load by `IconAddress` (Addressables). `AccessoryLevel` added to the Item Database schema 2026-11-27 (user decision at this review); **not in code yet** (`EquipmentData.cs`) — Item Database follow-up story |
| Stat values including the enhancement bonus (card stat rows and deltas) | Enhancement bonus formula | Read | **Gap 4:** `IEnhancementBonusProvider` is in `ServerLogic`, so the client cannot compute an enhanced item's real values. Options: move the pure formula to Foundation, or show base values with the `+N` badge only |
| Base stats for the equip requirement | Character Stats — `StatSnapshotEvent` | Read | **Gap 5:** `StatSnapshotEvent` has no wire schema and no code yet. Until it exists, Equip cannot be disabled ahead of time and the server's `StatRequirementNotMet` toast is the only feedback (its text then omits "(you have N)") |
| Potion cooldown remaining (Use label) | Consumable Use — client predict state (`EffectTypeCooldownRemaining`) | Read | Client side of the cooldown is not built yet (server `ConsumableCooldowns` only) |
| ~~Potbar assignment~~ Action bar layout *(2026-11-30)* | Combat UI `SkillBarLayout` (character save) | Write | **Gap 3 (closed 2026-11-30, `design/quick-specs/action-bar-layout-save-2026-11-30.md`):** ~~client-local at MVP~~ server-side, message and save field not designed yet (`design/ux/action-bar.md` OQ-AB-2) |
| Accessory merge | Equipment — `RequestMerge(a, b, c)` → `MergeResult` | Write | **Gap 2 (blocking for Merge only):** no wire request / result message. Merge can be left out of the first story and added when the message exists |
| Equip / Unequip | Equipment — `EquipRequest` / `EquipResult` | Write | Codecs exist |
| Move, Discard | Inventory — `MoveRequest` / `MoveResult`, `DiscardRequest` / `DiscardResult` | Write | Schemas in the wire protocol; **codecs not in code yet** |
| Use | Consumable Use — `UseItemRequest` / `UseItemResult` / `UseItemRejected` | Write | Codecs exist |
| Gold | Currency — `GoldSyncEvent` | Read | Same cache as the HUD gold display |
| HP / MP and damage taken | Same source as the HUD vital bars | Read | The edge flash fires when the local character's HP decreases |
| Sort preference | Device storage (PlayerPrefs) | Read / Write | Per device, not per account |

---

## Accessibility

Tier: **Standard** (`design/accessibility-requirements.md`, committed).

| Requirement | How this screen meets it |
|---|---|
| Touch targets ≥ 44 × 44pt (Apple HIG) | Bag cells 56 / 64pt; gear slots 52pt; Close, Cancel, Sort and the card's secondary text buttons padded to 44pt; primary action 44pt tall |
| Touch target spacing ≥ 8pt | 8pt gutters between bag cells; 8pt between gear slots; 12pt between columns. At 150% text the card's secondary actions wrap to a second row — gaps and 44pt targets never shrink |
| Minimum text size (menus: 16pt body; item stat values 14pt) | Card body text, buttons and hints 16pt; requirement line, card notes and stat values 14pt; quantity and `+N` badges 14pt bold on a dark backing plate |
| Text size adjustment (100% / 125% / 150%) | Card text scales; the card content scrolls; action buttons stay pinned. Grid badges cap at 125% so they fit a 56pt cell. Header items stay on one line; at 150% on screens < 704pt the "Inventory" title is hidden first |
| Text contrast ≥ 4.5:1 body, 3:1 large | All text in Primary Text `#E8E6DF` on Panel Dark `#1A1C1F` (≈ 14:1). Success Green and Danger Red are used **only** for arrows, icons and borders; delta numbers and "FULL" are Primary Text bold beside a coloured icon (Danger on Panel Dark ≈ 4.3:1 fails for small text — same finding as login-registration.md) |
| Colourblind modes (Protanopia/Deuteranopia, Tritanopia) | Tier borders, the ▲ / ▼ arrows, the "FULL" ⚠ icon and the damage edge flash take their colours from the active colourblind palette (accessibility-requirements.md: red → orange, green → teal; blue → purple, yellow → orange). The shape and text cues in the next row do not depend on it |
| No colour-only information | Tier: border colour + tier name written in the card. Stat change: ▲ / ▼ / = and a sign. Locked: lock icon + dim. Selected: ring + thicker border. Bag full: the word "FULL". Requirement not met: ⚠ icon + text. Highlighted (potbar entry, empty gear slot): ring + small corner dot |
| Alternative to sustained input | Discard is reachable with a single tap on the card's Discard button; the 0.8 s long-press is a shortcut, never the only path |
| Motion reduction and flashes | Reduce Motion column in Transitions & Animations; the damage edge flash follows the flash reduction toggle |
| No time pressure | Nothing on the screen is timed for the player. Combat continues in the world, shown by the vital strip and the edge flash |
| Safe areas | Root is a Safe Area Container |
| Screen reader (VoiceOver for menus — deferred post-launch) | Not implemented at MVP; labels and focus order defined now. Focus order: Close → gear slots (Weapon → Necklace) → bag slots in display order → Sort → card primary action → card secondary actions. Slot label: "{name}, plus {N}, {tier} {slot}, slot {index}, selected" ("being enhanced" when locked; "{qty} potions" for stacks; "empty" for an empty slot). Toasts are announced when they appear |

---

## Localization Considerations

All player-facing strings come from the UI string table (keys and final English copy: OQ-INVS-4 writer pass). Budget: +40% length over English.

| Element | Constraint | Priority |
|---|---|---|
| Card secondary actions ("Put on bar", "Merge", "Move", "Discard") | At +40% they wrap onto a second row in the 200pt card; a label never truncates and never shrinks below 16pt | **HIGH** |
| Sort toggle ("Slot order" / "By type") beside the fill count in the bag footer | ≤ 14 characters in English. If the localized label does not fit on a < 704pt screen, the toggle shows a sort icon + the short label (`sort.short.*` keys) | **HIGH** |
| Target-Pick Banner ("Tap a slot to move to" + Cancel) | ≤ 24 characters in English; wraps to two lines inside the 32pt footer by growing it to 44pt | **HIGH** |
| Item names (Item Database `DisplayName`) | Up to 2 lines in the card header, never truncated; the grid shows no text | Medium |
| Stat abbreviations (STR, DEF, …) | ≤ 4 characters per locale; otherwise the full stat name on a wrapped row | Medium |
| Toasts, card notes, empty hints | ≤ 60 characters in English; wrap freely | Medium |
| Numbers | Gold uses the HUD format (currency-system.md UI Requirements). Quantities, "17 / 20", "Use ({0}s)", requirement values are format strings with `{n}` placeholders, never concatenated | — |

---

## Acceptance Criteria

Each criterion is verifiable by a tester without other documents. "Oldest supported iPhone" = iPhone SE 3rd gen (hud.md device table).

- [ ] **AC-INVS-01 (performance)**: With the bag cache already received, the screen is fully drawn — all 20 bag slots, 7 gear slots and the header — within 200 ms of tapping the HUD bag button (the 180 ms open animation included), on the oldest supported iPhone.
- [ ] **AC-INVS-02 (navigation)**: The HUD bag button opens the screen with nothing selected; Close returns to the HUD and reopening shows nothing selected. ~~Tapping an unassigned potbar slot opens the screen with that slot's potions highlighted.~~ [Open bag] in the action bar's binding menu opens the screen with nothing selected *(2026-11-30)*. If the character dies while the screen is open, it closes.
- [ ] **AC-INVS-03 (grid)**: The 20 slots show in slot order 0–19. Stacks above 1 show their quantity; non-accessory items with enhancement level > 0 show `+N`; every Ring and Necklace shows `+N` equal to its Item Database `AccessoryLevel` (a +1 ring shows "+1"; a +1 and a +7 ring of the same type show different badges); every item has a tier border; a slot locked by the player's pending enhancement shows a lock icon and is dimmed.
- [ ] **AC-INVS-04 (selection)**: Tapping a slot selects it; tapping it again deselects it; tapping another slot moves the selection. No slot tap sends any request to the server (verified with a network log).
- [ ] **AC-INVS-05 (equip)**: Selecting a bag equipment item shows each stat with ▲ / ▼ / = and a signed change against the item equipped in the same gear slot. After Equip, the gear slot and bag slot change only when the server result arrives (verified with an artificial 2 s server delay: nothing changes for 2 s, then both update).
- [ ] **AC-INVS-06 (requirement)** *(conditional — needs `StatSnapshotEvent`, OQ-INVS-6)*: For an item whose requirement exceeds the character's base stat, Equip is disabled and the card shows "⚠ Requires {n} {stat} (you have {m})". A temporary buff that raises the effective stat above the requirement does not enable Equip. **Until `StatSnapshotEvent` exists, test the fallback instead:** Equip stays enabled, the card shows "⚠ Requires {n} {stat}" with no "(you have …)", and tapping Equip shows the toast "Requires {n} {stat} (you have {m})" from the server's rejection, with no change to gear or bag.
- [ ] **AC-INVS-07 (full bag)**: With 20 / 20 slots occupied, the footer shows "FULL", the HUD bag button shows the "FULL" badge, and Unequip is disabled with "Bag full — free a slot first." Equipping a bag item into an occupied gear slot still succeeds.
- [ ] **AC-INVS-08 (discard)**: Holding a bag slot for 0.8 s opens the discard sheet; releasing at 0.7 s, or moving the finger more than 10pt, opens nothing. The card's Discard button opens the same sheet. A stack of N offers quantities 1..N (default 1); an equipment item shows no quantity selector. "Keep" or a backdrop tap closes the sheet and sends nothing.
- [ ] **AC-INVS-09 (move)**: Move shows "Tap a slot to move to"; tapping another bag slot sends exactly one `MoveRequest` and the slots update from `MoveResult`. Entering move mode sets the sort back to Slot order. Moving onto a locked slot shows "That item is being enhanced." and changes nothing.
- [ ] **AC-INVS-10 (sort)**: "By type" orders equipment by gear slot (Weapon → Necklace), then potions, then scrolls, ties by tier then enhancement level (highest first). Sorting sends no request. The choice is still set after the app is relaunched.
- [ ] **AC-INVS-11 (potions)**: After using a potion, its Use button is disabled and counts down "Use (Ns)" until that effect type's cooldown ends; a potion of the other effect type stays usable. ~~Assign changes the label to "Assigned" and the potbar shows the potion.~~ "Put on bar" opens the bar editor with the potion preselected; tapping S{n} places it there, and the HUD action bar shows it in S{n} when the screen closes; "Edit bar" opens the same editor with nothing preselected *(2026-11-30, `design/ux/action-bar.md` AC-AB-14)*.
- [ ] **AC-INVS-12 (scrolls and locked items)**: An Enhancement Scroll's card has no Use, Put on bar or Equip action and shows "Used at the Enhancement NPC." A locked item's card has no actions and shows "Being enhanced."; long-press on it does nothing.
- [ ] **AC-INVS-13 (merge)**: Merge appears only on a Ring or Necklace when the bag holds at least 3 unlocked copies of the same item; for a +10 accessory it is disabled with "Max level"; for an accessory below +10 whose `MergeResultItemID` is null it does not appear. Merge always opens the confirmation overlay before anything is sent.
- [ ] **AC-INVS-14 (empty, loading, errors)**: With an empty bag the card shows "Your bag is empty. Items you pick up appear here." and the footer "0 / 20". Opening the screen before the bag sync arrives shows the Loading state, and taps do nothing. Each failure reason in "Server Failures → Player Feedback" shows its mapped text (or none). With the server not answering for 10 s, "Connection issue — try again." appears and the spinner clears.
- [ ] **AC-INVS-15 (server changes)**: When the server changes the selected slot to a different item or empties it (e.g. a discard from another path), the selection clears with no message; when only its quantity changes, the card shows the new quantity.
- [ ] **AC-INVS-16 (combat)**: With the screen open while a mob attacks, the HP number and bar in the header update with every hit and the red edge flash plays, at most once per 500 ms.
- [ ] **AC-INVS-17 (accessibility)**: On iPhone SE at 150% text size, every interactive element is at least 44 × 44pt with at least 8pt to its neighbours (bag cells included), and no text is truncated. Quantity and `+N` badges are at least 14pt. No state on the screen is distinguishable by colour alone (checked in greyscale). With Reduce Motion on, the screen fades in without sliding, the move-mode source slot does not pulse, and nothing scales on press.
- [ ] **AC-INVS-18 (narrow screens)**: On iPhone SE all three columns are visible at once with 56pt bag cells and no horizontal scrolling; on a screen with a safe width ≥ 704pt the cells are 64pt; on both, the item card is at least 200pt wide.
- [ ] **AC-INVS-19 (bar editor)** *(added 2026-11-30, closes action-bar.md OQ-AB-3)*: On iPhone SE the "Edit bar" button sits at x 8–120, y 323–367 under the Necklace slot with ≥ 8pt to every other target. Tapping it dims the screen and shows the 8 slots at the HUD bar positions (S1–S4 y 315–367, S5–S8 y 255–307, x 375–607); tapping a slot opens the icon-grid binding menu upward from it; a binding made there shows on the HUD bar when the Inventory closes (AC-AB-14). "Put on bar" on a potion card opens the same editor with the banner "Tap a slot for {item name}"; the first slot tap places it and shows "Put on S{n}."; Done with nothing placed changes nothing. Tapping the scrim does nothing (screenshots).

---

## Open Questions

| ID | Question | Owner | Gate |
|---|---|---|---|
| **OQ-INVS-1** | The 10 s "no response" timeout is provisional — no GDD defines a client request timeout. Confirm or replace with a networking-wide value. Retrying after a timeout is safe for Use (`requestId` dedup) and Equip (same-item guard), and Move / Discard resolve from the authoritative slot state | ux-designer / network-programmer | Advisory |
| **OQ-INVS-2** | **Gear sync to the client** (Data Requirements gap 1): no message gives the client its 7 gear slots on zone entry. Decide: a dedicated equipment sync sent with `InventoryFullSync`, or gear fields in `SessionReady` (networking-wire-protocol.md open item) | technical-director / network-programmer | **Blocking** — before the inventory screen epic |
| **OQ-INVS-3** | **Merge wire messages** (gap 2): no request / result message for `RequestMerge`. Add to the wire protocol, or ship the screen without Merge first | network-programmer | Blocks the Merge action only |
| **OQ-INVS-4** | **Writer pass**: string table keys and final English copy for every string in this spec (as login-registration.md OQ-LR-6) | writer | **Blocking** — before implementation |
| **OQ-INVS-5** | **Enhanced stat values on the client** (gap 4): `IEnhancementBonusProvider` is server-only. Decide: move the pure formula to Foundation so the card shows real values and deltas, or show base values plus the `+N` badge only | technical-director | **Decide before the epic** |
| **OQ-INVS-6** | `StatSnapshotEvent` has no wire schema (gap 5). Until it exists, the requirement line cannot show "(you have N)" and Equip cannot be disabled ahead of time; the server rejection toast is the fallback | network-programmer / Leveling owner | Advisory |
| **OQ-INVS-7** | **RESOLVED 2026-11-30** — bar layout (incl. potions) saved server-side per `design/quick-specs/action-bar-layout-save-2026-11-30.md`. Was: Potbar assignment persistence (gap 3): assignment is client-local at MVP and lost on relaunch until the Consumable Use epic D2 adds persistence. *(Superseded 2026-11-30: potions bind to the action bar; its whole layout is saved server-side — `design/ux/action-bar.md` OQ-AB-2. "Edit bar" placement on this screen: action-bar.md OQ-AB-3.)* | Consumable Use owner | Advisory |
| **OQ-INVS-8** | `design/ux/hud.md` amendment: bag button in Zone C to the left of the minimap (32pt icon, 44pt target) and the red "FULL" badge at 20 / 20 | ux-designer | **Done 2026-11-27** (applied with approval) |
| **OQ-INVS-9** | `design/art/art-bible.md` 7.5 correction note: 7 gear slots, no Enhance button (NPC screen), three-column layout and 56pt cells on narrow screens (see "Deviations from Art Bible 7.5") | art-director | **Done 2026-11-27** (applied with approval) |
| **OQ-INVS-10** | `design/gdd/inventory-system.md`: UI Requirement 5 lists "sell" on the equipment card (selling is NPC-Shop-only; this screen has no Sell); OQ-INV-1 (0.8 s hold) and OQ-INV-3 (sort: Slot order / By type) can be marked resolved by this spec | game-designer | **Done 2026-11-27** (applied with approval) |
| **OQ-INVS-11** | **Accessory level records.** `AccessoryLevel` was added to the Item Database schema (user decision 2026-11-27), but item-database.md lists only 8 MVP accessory records (1 Ring + 1 Necklace type × 4 tiers), while merge needs one record per level (+1 … +10) linked by `MergeResultItemID`. Decide how many accessory records MVP ships and their levels (item-database.md OQ-10). Code: add the field to `EquipmentData.cs` | game-designer / economy-designer; Item Database follow-up story | Blocks the Merge action and the accessory `+N` badge only |

**Resolved here:** OQ-INV-1 (`DISCARD_HOLD_DURATION` = 0.8 s), OQ-INV-3 (sort options), the selection state machine and the equipment card layout (Inventory UI Req 3 and 5).
