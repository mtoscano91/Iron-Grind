# UX Spec: Action Bar (skills + potions + auto-attack)

> **Status**: Approved 2026-11-30 (`/ux-review` NEEDS REVISION → 2 blockers + 5 advisories fixed same session; propagation OQ-AB-1 / OQ-AB-8 applied; combat-ui.md and consumable-use-system.md re-approved the same day)
> **Author**: Manuel Toscano + ux-designer
> **Last Updated**: 2026-11-30
> **Journey Phase(s)**: Field grinding (primary), town between runs (no `design/player-journey.md` yet)
> **Template**: UX Spec
> **Requirements input**: `design/gdd/combat-ui.md` (CR-CUI-1..21, OQ-CUI-1), `design/gdd/consumable-use-system.md` (Rules 1–5, slot states, Visual/Audio, UI Requirements), `design/gdd/auto-attack-combat.md` (Auto-Attack Toggle Button), `design/ux/hud.md` (Zone E, NPC Interaction Button, Party Frames, Loot Notification, Player Dead State), `design/accessibility-requirements.md` (Standard tier)
> **Scope decisions (user, 2026-11-30)**: potions go on the skill bar itself, Knight Online style — no separate 2-slot potbar. Any of the 8 slots holds a skill, one exact potion item (e.g. HP Medium), or nothing, in any mix. The same potion may be bound to several slots; every slot holding a potion of one effect type shares that type's cooldown. This spec also places the auto-attack toggle. Supersedes combat-ui.md CR-CUI-2 (skills-only slots) and the consumable-use-system.md 2-slot hotbar (Rule 1); the GDDs are amended after this spec (propagation at the end).

---

## Purpose & Player Need

The player arrives wanting to **act on the fight without looking away from it**: fire a skill, drink a potion, start or stop auto-attack, all with the right thumb while the left thumb steers. The bar is the one place every combat action lives, so what a player binds there is their plan for the session. It holds the skills they lean on and the potion tiers they're willing to pay for, in the slots their thumb finds without looking.

What the bar must do, in priority order:
1. **Readiness at a glance.** For every slot: ready, cooling down (and for how long), or unusable (locked, out of stock, no target, dead). It answers this without the player reading any text.
2. **One tap = one action.** A tap on a ready slot acts at once. A blocked tap always says why — a red outline on the slot, a toast, or the once-per-cooldown chat line *(amended 2026-12-02, user decision: a red outline replaces the slot shake)* (States → Blocked taps) — so a tap never fails silently (combat-ui.md CR-CUI-16, consumable-use-system.md Rule 3 Step 1).
3. **The plan is the player's.** Long-press any slot to bind a skill, a potion or nothing, at any time, mid-fight included. A potion that runs out keeps its slot and comes back when restocked (consumable-use-system.md Rule 2.6).
4. **Stock is part of the read.** A potion slot shows how many are left, so the player sees "2 Large left" before the pull, not after.

If the bar fails, the player looks down at the wrong moment, taps a potion that's cooling down while the HP bar drains, or carries the wrong tier into a fight. That's exactly the misjudgment the potion economy is built to punish (consumable-use-system.md Player Fantasy: "resource judgment under pressure"), so it has to come from the player's choice and not from the UI.

---

## Player Context on Arrival

The bar is not a screen the player goes to: it is part of the HUD and always there. These are the situations it must serve:

| # | Situation | What the player was just doing | State | What the bar must do |
|---|---|---|---|---|
| 1 | First zone entry, new character | Finished registration and class choice | Curious, learning | Arrive pre-filled: the first unlocked skills in unlock order (combat-ui.md CR-CUI-15), then the bag's potions in the next empty slots (**First-fill rule** below), so the first fight works with no setup |
| 2 | Grinding a pull | Joystick with the left thumb, taps with the right | **Time-pressured, eyes on the fight** | Readiness in peripheral vision; a tap acts at once; blocked taps say why (Blocked taps) |
| 3 | HP dropping mid-pull | Watching the HP bar | Stressed | The potion slot is where the thumb expects it; cooldown and stock readable at a glance |
| 4 | Between pulls | Walking to the next pack | Relaxed | Re-plan: long-press to swap a tier or a skill without opening a menu |
| 5 | In town before a run | Just bought potions at the shop | Planning | Bind the session's tiers; restocked potion slots light up with no rebinding |
| 6 | Just died | Death overlay up | Startled, hands still moving | Every slot disabled; stray taps show the red outline and send nothing (`design/ux/death-overlay.md`) |

**First-fill rule** *(user decision 2026-11-30)*: on a character's first zone entry with no saved layout, after the skills fill from S1 (CR-CUI-15), each potion item in the bag goes into the next empty slot, HP before MP and Small → Medium → Large within each. Empty slots only, and only that one time: a saved layout is never refilled, even if slots are empty.

---

## Navigation Position

Not a screen. It lives at **HUD → Zone E** (bottom-right, right thumb) and is visible whenever the HUD is the top screen: in the field and in town *(user decision 2026-11-30: visible in town, so the player plans and binds there; skills and auto-attack simply have no target in town)*, solo or in a party. Modal screens (Inventory, NPC Shop, Enhancement, Party Panel) cover it, and it comes back unchanged when they close. The only screen it opens is the Inventory, from the long-press menu (see Entry & Exit Points).

---

## Entry & Exit Points

| Entry source | Trigger | Context carried |
|---|---|---|
| Zone entry (login, zone change, same-zone reconnect, respawn) | HUD shown | Saved `SkillBarLayout` (skills, potions, expanded flag); potion cooldowns reset to 0 (consumable-use-system.md Rule 5.13); skill cooldowns from `SkillCooldownSnapshot` (combat-ui.md CR-CUI-20) |
| A modal screen closes | Back to the HUD | Layout unchanged; bag counts may have changed (Shop, Inventory), so potion stock badges update |

| Exit / destination | Trigger | Notes |
|---|---|---|
| Inventory screen | Long-press menu → "Open bag" | Replaces the GDD's "tap an unassigned slot's + opens the Inventory" (consumable-use-system.md UI Requirements): with mixed slots, an empty slot is bound through the long-press menu |
| Covered by a modal screen | Bag, Party or NPC Interaction button | No state change; cooldowns keep running underneath |
| Disabled (not hidden) on death | `DeathStateEntered` | Slots disabled until T + 0.7 s after `RespawnConfirmed` (`hud.md` Player Dead State) |

---

## Layout Specification

### Information Hierarchy

1. **Can I use this slot right now?** Full brightness = ready. Dimmed + cooldown arc = cooling down. Dimmed + a mark = unusable: lock (skill not unlocked), "0" (out of stock), or the whole bar disabled while dead.
2. **What's in the slot.** A skill icon or a potion icon. Potion tiers carry a written **S / M / L** mark, so tier is never shown by size or colour alone; HP and MP potions differ by icon shape as well as hue.
3. **How long until it's ready.** Whole seconds counting down on the cooldown arc.
4. **Potion stock.** A count badge, red at 1, "0" at none (consumable-use-system.md Visual/Audio), so out of stock never looks like cooling down.
5. **Auto-attack on or off**, plus its combat pulse — a bar-level state, not a slot.
6. **Expanded or collapsed** ([+] / [−]).
7. **Why a tap failed** — only when it happens: a red outline on the slot and / or a short toast, or for a cooldown the once-per-cooldown chat line (States → Blocked taps).

### Layout Zones

All positions are inside the Safe Area Container. Examples use the iPhone SE (667 × 375, no insets; content box x 8–659, y 8–367), like the other HUD specs.

| Zone | Contents | Position (SE) |
|---|---|---|
| **E1 Primary row** | S1–S4 (52 dp) + [+]/[−] (44 dp) | S1 x 375–427, S2 435–487, S3 495–547, S4 555–607, y 315–367; [+] x 615–659, y 319–363 (combat-ui.md CR-CUI-5, unchanged; footprint 292 dp unchanged) |
| **E2 Expanded row** | S5–S8 on a translucent backing | Same x as S1–S4, y 255–307 (CR-CUI-6, unchanged) |
| **E3 Auto-attack toggle** | 44 dp pill | x 615–659, y 263–307: right column, level with E2, above [+]. **Never moves** (same place collapsed or expanded) *(user decision 2026-11-30)* |
| **NPC Interaction button** (town only, moved) | Text button | **Left-aligned** with Zone E at x 375; bottom 8 dp above the top skill row: y 263–307 collapsed, y 203–247 expanded. Was right-aligned (`hud.md` NPC Interaction Button), which is now E3 |
| **Binding menu** (long-press) | Overlay | Opens upward from the top-centre of the pressed slot, clamped to the safe area on all sides (CR-CUI-13 rule, plus horizontal clamping) |

**Party frames make room** *(user decision 2026-11-30)*: the frames show the **other** members only (at most 3; your own HP is in Zone A), so the stack ends at y ≈ 250 on the SE (96 + 3 × 46 + 2 × 8) and clears E3 (top y 263). Propagates to `hud.md` Party Frames + height proof and `design/gdd/hud.md` CR-HUD-9 ("up to 4 frames").

### Component Inventory

| Zone | Component | Content | Interactive | Pattern |
|---|---|---|---|---|
| E1 / E2 | **Action slot** (× 8) | 40 dp icon on a 52 dp chamfered slot. Cooldown arc + whole seconds (16 sp bold, centred). **Potion:** tier chip "S" / "M" / "L" top-left (14 sp bold — HUD text floor, see Accessibility), stock badge bottom-right (14 sp bold; count; red at 1; "0" at none). **Skill:** lock icon + 50% when not unlocked (CR-CUI-14). **Empty:** faint outline only | Tap = use; long-press ≥ **500 ms** (finger moves < 8 dp) = binding menu | Skill Slot (extended to potions), Cooldown Arc, Item Slot badges — **pattern update: "Action Slot"** |
| E1 | **Expand toggle** | + / − | Tap | Expand/Collapse |
| E3 | **Auto-attack toggle** | Sword icon (32 dp visual, 44 dp target). OFF: dark panel, no glow. ON (idle / out of range): Gold `#D4AF37` 1 dp border. ON with no target: the same border at 40% opacity (2026-12-14; a kill does not turn the toggle off). ON + combat: pulse 1.0 → 1.05 → 1.0 on each beat. ON + prohibited: Ash Mid `#4A4E57` border (auto-attack-combat.md Auto-Attack Toggle Button) | Tap | Touch Toggle |
| Overlay | **Binding menu** *(user decision 2026-11-30: icon grid)* | Title "Set S{n}" + caption line (the touched icon's name; skills add "Lv {X}" when locked and "On S{m}" when already bound elsewhere; potions add "×{count}"). Grid of 52 dp cells, 6 columns, 8 dp gaps: **Skills** (all 10 class skills, unlock order; locked ones dimmed with a lock but bindable, CR-CUI-14) in 2 rows; **Potions** header, then 1 row: every potion item in the bag, HP then MP, S → M → L, each with its tier chip and count, plus the slot's own potion if it is at 0. Bottom row: **[Empty slot]** and **[Open bag]** text buttons (44 dp). Size ≈ 376 × 308 dp | First tap on an icon selects it and shows its caption; a second tap on the same icon binds it and closes the menu. Tap outside (transparent blocker) closes without change | Long-Press Context Menu — **pattern update: grid variant** |
| Over the bar | **Fail toast** | Exactly the strings of States → Blocked taps and Server rejections: "Hold to set this slot." · "Unlocks at Level {X}." · "Select a target" · "No potions left." · "Already at full HP." / "Already at full MP." · "You have no MP to restore." · "Something went wrong. Try again." · solo only: "{name} is on cooldown." (once per cooldown). Skill server rejections: combat-ui.md CR-CUI-18 strings *(corrected 2026-11-30, ux-review)* | No | Toast Notification + red outline (Shake Feedback, action-bar variant: no motion, 2026-12-02) |

**One long-press threshold** for every slot: 500 ms (combat-ui.md CR-CUI-11). Replaces the 400 ms of consumable-use-system.md UI Requirements, whose own note recommended 500–600 ms.

### ASCII Wireframe

iPhone SE, bottom-right of the HUD (x 300–667, y 200–375). Warrior in a party of 3. Skill names are placeholders; not to scale.

```
COLLAPSED                                    · = chat corridor (Compose on narrow)

                                   ┌─party frame 2─┐  (frames end y≈250)
                                   └───────────────┘
                                                  ┌────┐
                                                  │ ⚔  │ E3 auto-attack (ON, gold)
                                                  └────┘ y 263–307
 ·  ┌──┐ ┌────┐┌────┐┌────┐┌────┐ ┌────┐
 ·  │✎ │ │Slsh││Bash││S HP││M HP│ │ +  │
 ·  └──┘ │    ││ 4 ◔││  12││   1│ └────┘
         └────┘└────┘└────┘└────┘          E1 y 315–367
        Compose  S1    S2    S3    S4   [+]
                       ↑cooldown 4s  ↑stock red at 1

EXPANDED (in town: NPC button left-aligned above E2)

         ┌─ Shop ─┐                                    y 203–247
         └────────┘
         ┌────┐┌────┐┌────┐┌────┐         ┌────┐
         │Taun││M MP││ ⛶  ││ 🔒 │         │ ⚔  │       E2 y 255–307
         │    ││   0││    ││Lv12│         └────┘       E3 (same place)
         └────┘└────┘└────┘└────┘
         ┌────┐┌────┐┌────┐┌────┐ ┌────┐
         │Slsh││Bash││S HP││M HP│ │ −  │              E1
         └────┘└────┘└────┘└────┘ └────┘
           S5: skill  S6: MP Medium out of stock ("0", dimmed)
           S7: empty (faint outline)  S8: locked skill

BINDING MENU (long-press S3; opens upward, clamped)

   ┌ Set S3 ─────── HP Potion (Small) ×12 ──┐
   │ [Sl][Ba][Ta][Wh][Ch][Sh]               │  Skills (unlock order)
   │ [Cl][🔒][🔒][🔒]                        │
   │ Potions                                 │
   │ [S HP 12]◉[M HP 1][M MP 0]              │  ◉ = selected (caption above)
   │ [ Empty slot ]        [ Open bag ]      │
   └─────────────────────────────────────────┘   ≈ 376 × 308 dp
```

S3 (HP Small) and S4 (HP Medium) share the one HP cooldown: when either is used, both show the same arc and seconds. Here only S2 (a skill) is cooling down.

---

## States & Variants

### Slot states

With mixed slots, the potion "Unassigned" state (consumable-use-system.md States) and the skill `Empty` state (combat-ui.md States) are one **Empty** state.

| State | Holds | Condition | Look |
|---|---|---|---|
| **Empty** | nothing | — | Faint outline |
| **Locked** | skill | `IsUnlocked == false` | Icon 50% + lock (CR-CUI-14) |
| **Ready** | skill / potion | Cooldown over; potion: stock ≥ 1 | Full brightness |
| **On cooldown** | skill / potion | Skill: its own timer. Potion: **its effect type's timer, shared by every slot holding an HP (or MP) potion** (Rule 5) | Icon 50% + grey tint + arc + whole seconds; a potion keeps its stock badge |
| **Out of stock** | potion | Stock 0, cooldown over | Icon 30% + "0" badge; the binding is kept (Rule 2.6) |
| **Out of stock + cooldown** | potion | Stock 0, timer running | Arc + seconds over the 30% icon; on expiry, plain Out of stock (no ready flash) |
| **Disabled** | whole bar + auto-attack toggle | `Dead` or `Respawning` | Everything at 50%; overrides all other states until T + 0.7 s after `RespawnConfirmed` |

Restock (pickup, purchase, bag move) brings an Out of stock slot back to Ready, or to On cooldown if its type's timer is still running, with no rebinding.

### Bar states

| State / variant | Trigger | What changes |
|---|---|---|
| Collapsed / Expanded | [+] / [−] | E2 shown or hidden; persisted (CR-CUI-9) |
| Cold start | Zone entry | Skills show Ready until `SkillCooldownSnapshot` arrives (CR-CUI-20); potion cooldowns are 0 (Rule 5.13) |
| First zone entry, no saved layout | New character | First-fill rule (Player Context on Arrival) |
| Town | Town hub | Same bar, same pre-checks as the field (CR-CUI-16): a skill that needs a target answers "Select a target" (no hostiles in town); a skill that targets yourself is sent and the server's normal validation decides — the bar adds no town-only rule *(clarified 2026-11-30, ux-review)*. NPC button left-aligned above the bar |
| Dead | `DeathStateEntered` | Disabled (above). **Long-press binding still works** *(user decision 2026-11-30)*: planning while waiting is harmless |
| Binding menu open | Long-press | Menu over the HUD; the world keeps running; slots under the menu keep updating |
| Binding menu, no potions in bag | — | The Potions row reads "No potions in your bag."; [Open bag] stays |

### Potion use flow

Tap → pre-checks (below) → the predicted cooldown starts at once on **every slot of that effect type** (Rule 3 Step 2) → `UseItemResult` sets the stock badge from `newInventoryQuantity`, or `UseItemRejected` clears the predicted cooldown on those slots and shows the reason. The stock badge never changes on the prediction (EC-2).

### Blocked taps

| Cause | Holds | Response |
|---|---|---|
| Empty slot | — | Toast "Hold to set this slot." (2 s) *(user decision 2026-11-30; replaces CR-CUI-16's silent no-op)* |
| **On cooldown** | skill / potion | **No outline, no toast.** The tap is ignored, and a local line "{name} is on cooldown." is written in the chat history, **once per cooldown** for that skill or potion type (later taps during the same cooldown write nothing) *(user decision 2026-11-30; replaces CR-CUI-16 check 4's shake and the consumable GDD's "On cooldown" toast on the bar)*. **Solo** (no chat panel): the same words as a 2 s toast, same once-per-cooldown rule *(user decision 2026-11-30)*. **No sound** *(user decision 2026-11-30)*: the consumable GDD's rejection sound stays for the other blocked taps and the server rejections |
| Locked | skill | Lock-icon pulse + toast "Unlocks at Level {X}." (CR-CUI-14 / 16) |
| Dead | any | Red outline 200 ms (death-overlay.md) *(amended 2026-12-02, user decision: a red outline replaces the slot shake)* |
| No target | skill | Toast "Select a target" (CR-CUI-16 checks 5–6) |
| Out of stock | potion | Red outline + toast "No potions left." (same string as `inventory-screen.md`) |
| Full HP / MP | potion | Red outline + toast "Already at full HP." / "Already at full MP." (Rule 3 Step 1(b)) |

### Server rejections (potions)

Every rejection first clears the predicted cooldown on the type's slots (Rule 3 Step 6b).

| `UseItemRejectedReason` | Response |
|---|---|
| `RejectedNoItem` | Toast "No potions left." |
| `RejectedInvalidTarget` (no MP pool, EC-14) | Toast "You have no MP to restore." |
| `RejectedOnCooldown` | Cooldown line in chat, same once-per-cooldown rule (client and server clocks drifted) |
| `CharacterDead` | Red outline |
| `RejectedInvalidItem`, `ServerError` | Toast "Something went wrong. Try again." |
| `RejectedRateLimited` | Silent |

Skills keep combat-ui.md CR-CUI-18's rejection table, except `OnCooldown` (3): revert and write the once-per-cooldown chat line (no outline). `CasterNotAlive` (9): red outline instead of CR-CUI-18's shake *(amended 2026-12-02, user decision: a red outline replaces the slot shake)*.

---

## Interaction Map

Input: **touch only**, landscape (`.claude/docs/technical-preferences.md`; no gamepad, no keyboard). Every bar control is used by the right thumb **while the left thumb holds the joystick**: slot touches must work alongside the joystick touch (multi-touch).

| Component | Action | Immediate feedback | Outcome |
|---|---|---|---|
| Action slot (skill, ready) | Tap (< 500 ms, moves < 8 dp) | Press scale 0.95 → 1.0; cooldown arc starts (optimistic, CR-CUI-17) | `SkillCastRequest` |
| Action slot (potion, ready) | Tap | Press scale; arc starts on every slot of that effect type; tier sound on `UseItemResult` | `UseItemRequest`; HP / MP bar lerps over ~300 ms to the server value |
| Action slot (blocked) | Tap | Per States → Blocked taps (on cooldown: nothing on the slot, the chat line or solo toast once per cooldown) | No request |
| Action slot (any, including empty or dead) | Long-press ≥ 500 ms | A progress ring fills around the slot from 200 ms; the menu opens at 500 ms | Binding menu for that slot |
| Action slot | Finger moves ≥ 8 dp during the press | Ring cancels | Nothing (CR-CUI-11). **No drag-to-rearrange at MVP** *(user decision 2026-11-30)* |
| Binding menu: icon | 1st tap | Selection ring + caption (name, "Lv {X}", "On S{m}", "×{count}") | — |
| Binding menu: the selected icon | 2nd tap | Menu closes (100 ms); the slot pops 1.0 → 1.1 → 1.0 | Slot bound; layout saved |
| Binding menu: another icon | Tap | Selection moves | — |
| Binding menu: [Empty slot] | Tap | Menu closes | Slot cleared; layout saved |
| Binding menu: [Open bag] | Tap | Menu closes; Inventory opens | `design/ux/inventory-screen.md` |
| Binding menu: outside | Tap | Menu closes | No change; the tap does not reach the world (transparent blocker, CR-CUI-13) |
| Expand toggle | Tap | E2 slides in / out (CR-CUI-7) | Flag persisted (CR-CUI-9) |
| Auto-attack toggle | Tap | Scale punch 1.0 → 1.15 → 1.0 (80 ms); border on / off | `SetAutoAttack(on / off)` |
| Any bar control under a modal screen | — | Not reachable (covered) | — |

A **system interrupt** (incoming call, Control Center swipe) cancels a long-press in progress (`PointerCancelEvent`, CR-CUI-11). A second finger touching another slot during a long-press does not cancel it; that slot handles its own touch.

**No haptics** *(user decision 2026-11-30)*, consistent with the other specs; haptic cues stay a post-launch candidate. auto-attack-combat.md's light haptic on the toggle gets a note in the propagation step.

---

## Events Fired

No analytics events at MVP (same decision as the other specs).

| Player action | Event / message | Payload | Persistent state? |
|---|---|---|---|
| Tap a ready skill | `SkillCastRequest` (exists) | `casterEntityID`, `skillID`, `targetEntityID`, `clientTickNumber` | Server spends MP and starts the cooldown |
| Tap a ready potion | `UseItemRequest` (exists, R-OD) | `requestId`, `itemId`, `quantity = 1` | **Yes — economy:** consumes the item (Inventory `ConsumeItem`) |
| Auto-attack toggle | `SetAutoAttack` (exists, R-OD) | on / off | No |
| Bind, clear, expand / collapse | `SetActionBarLayout` (R-OD, 0xE1A0 confirmed; whole layout, 300 ms after the last change — `design/quick-specs/action-bar-layout-save-2026-11-30.md`) | 8 × `{ kind: Skill / Potion / Empty, id }` + `barIsExpanded` | **Yes — the player's layout, server-side** *(user decision 2026-11-30)* |
| Long-press, menu select, [Open bag], blocked taps, cooldown chat line / toast | None (client only) | — | No |

**Client-internal event — `ActionSlotStateChanged`** `{ slotIndex (0–7), contentKind, contentId, state, cooldownRemaining, stock }`: replaces consumable-use-system.md's `HotbarStateChangedEvent` (2 fixed slots). Fires for any slot on bind / clear, use (predicted cooldown start), rejection (cooldown cleared), cooldown end, and a stock change of a bound potion item (`InventoryChangedEvent`). One potion use fires it once per slot holding a potion of that effect type.

**Persistence gap (OQ-AB-2) — RESOLVED 2026-11-30 by `design/quick-specs/action-bar-layout-save-2026-11-30.md`.** History: combat-ui.md CR-CUI-9 / CR-CUI-15 say `SkillBarLayout` is saved server-side, but no wire message, save field or code exists; Consumable Use had deferred its own potbar save (epic D2) and `inventory-screen.md` made potion assignment device-only at MVP. *User decision 2026-11-30:* the whole layout (skills **and** potions) is saved server-side in the character record, designed by a `/quick-design` (client → server layout message + save field + load validation, consumable-use-system.md EC-10 extended to skills) before the bar's presentation epic.

---

## Transitions & Animations

Art bible 7.4 ("fast in, faster out"). Durations are UI tuning values, not gameplay constants. The Reduce Motion column applies when motion reduction is on (`design/accessibility-requirements.md`).

| What | Animation | Reduce Motion |
|---|---|---|
| Bar enters (zone entry, modal closes) | None — part of the HUD, appears with it | — |
| Expand (S5–S8 + backing) | Slide up 8 dp + fade, 160 ms ease-out (CR-CUI-7 / CR-CUI-8 — the GDD's 200 ms height transition was replaced by this, user decision 2026-11-30) | Fade 120 ms |
| Collapse | Fade + slide down, 100 ms linear (CR-CUI-8) | Fade 100 ms |
| Slot press | Scale 0.95 → 1.0, 80 ms | None |
| Cooldown | Radial arc clockwise from 12 o'clock; whole seconds tick down once a second | Arc stays (information, not motion) |
| Cooldown ends (→ Ready) | Brightness 50% → 100% + one white rim flash, 120 ms | Brightness only |
| Out of stock + cooldown ends | Straight to the 30% Out of stock look, **no flash** (consumable-use-system.md fifth-state note) | Same |
| Restock (Out of stock → Ready) | As "Cooldown ends" | Brightness only |
| ~~Shake~~ Red outline (blocked tap) *(amended 2026-12-02, user decision: a red outline replaces the slot shake)* | 2 dp outline in `--color-danger-alert` for 200 ms; ~~±4 dp horizontal, 3 cycles, 180 ms~~ | Same (no motion to replace) |
| Long-press ring | Ring fills from 200 ms to 500 ms | Ring fills (information) |
| Binding menu open | Fade + scale 0.96 → 1.0, 120 ms ease-out, growing upward from the slot | Fade 100 ms |
| Binding menu close | Fade 100 ms *(amended 2026-12-02, story 008 readiness: was 80 ms; matches the Interaction Map "Menu closes (100 ms)")* | Same |
| Slot bound | Pop 1.0 → 1.1 → 1.0, 160 ms | Brightness pulse |
| Stock badge turns red at 1 | Colour change, no motion | Same |
| Auto-attack toggle | Scale punch 1.0 → 1.15 → 1.0, 80 ms; combat pulse 1.0 → 1.05 → 1.0 per beat (auto-attack-combat.md) | No punch, **no beat pulse** — the gold border only |
| Disabled on death / re-enabled on respawn | Fade to 50% over 150 ms / back over 150 ms at T + 0.7 s | Instant |
| Locked skill tap | Lock-icon pulse 1.0 → 1.2 → 1.0, 200 ms (CR-CUI-16) | Lock tint flash |

Nothing here flashes more than once a second: nothing to add to the photosensitivity audit.

---

## Data Requirements

| Data | Source | R / W | Notes / gaps |
|---|---|---|---|
| Bar layout (8 × skill / potion / empty + `barIsExpanded`) | Character save, server | Read at zone entry; write on change | Saved per `design/quick-specs/action-bar-layout-save-2026-11-30.md` (OQ-AB-2 resolved); not built yet |
| Class skills, icons, unlock levels | Class / Skill System (`IClassRegistry.GetClassSkills`) | Read | — |
| Skill unlocked | Skill System (`SkillUnlockNotification`) | Read | — |
| Skill cooldowns | `SkillCooldownSnapshot` / `SkillCooldownUpdate` | Read | Client side not built (Combat UI is presentation) |
| Potion item data (effect type, tier, icon, `CooldownSeconds`) | Item Database `ConsumableData` + item tier | Read | The S / M / L chip comes from the item's tier; no new field |
| **Potion stock** (total count of the item across the bag) | Client inventory state; `UseItemResult.newInventoryQuantity` | Read | **TD-118 (open):** the zone never sends `InventorySlotUpdate`, so stock from a loot pickup or a shop buy does not reach the client until the next full sync. Potion use itself is fine (`UseItemResult`). **Implementation gate** |
| Potion cooldowns (HP, MP), predicted | Consumable Use client timers | Read / Write (predict) | Not built (Consumable Use epic D1) |
| Current / max HP and MP (full pre-check) | Character Stats (`OnStatChanged`) | Read | — |
| Local player dead | Shared client dead state | Read | **OQ-DO-3** (`death-overlay.md` Gap B): not built |
| Hostile / friendly target selected | Client targeting | Read | — |
| Auto-attack state (off / on / combat / prohibited, beat) | Auto-Attack Combat client state | Read | The toggle writes `SetAutoAttack` |
| Solo or in a party (chat line vs toast) | Client party state (`IsSoloParty`) | Read | **OQ-PP-4** (shared client party state): not built |
| Cooldown chat line | Client chat state (local line) | Write (local only) | **OQ-PCP-1** (client chat state): not built; a new local line type |
| In town + NPC in range (NPC button) | HUD / zone | Read | As `hud.md` |

The UI owns no game state: the bar only displays these values, plus the client-side cooldown prediction the GDD already gives to Consumable Use (Rule 3 Step 2).

---

## Accessibility

Tier: **Standard** (`design/accessibility-requirements.md`, committed).

| Requirement | How the bar meets it |
|---|---|
| Touch targets ≥ 44 pt | Slots 52 dp; [+] and the auto-attack toggle 44 dp; menu cells 52 dp; menu buttons 44 dp tall |
| Spacing ≥ 8 pt | Slot to slot 8 dp; S4 → [+] 8 dp; toggle → [+] 12 dp vertical; toggle → S8 8 dp; NPC button → top skill row 8 dp; menu cells 8 dp. Checked on the iPhone SE (smallest) |
| HUD text ≥ 14 pt floor | Countdown 16 sp bold; tier chip and stock badge **14 sp bold** (one or two characters fit in a 52 dp slot) |
| No colour-only information | Stock red at 1 → the number "1" is the information; out of stock → "0" + 30% icon; cooldown → arc + seconds; tier → written S / M / L; HP vs MP → icon shape; locked → lock icon. **Auto-attack ON:** gold border backed by a **filled** sword icon (outline when OFF). **Prohibited:** Ash border backed by the small diamond mark the charge bar uses (auto-attack-combat.md) |
| Colourblind modes | The red stock badge and the gold / Ash borders take the active palette (red → orange). Shape backups above |
| Motion reduction | Transitions & Animations, Reduce Motion column |
| **Alternative to the hold** (long-press 500 ms) | *(User decision 2026-11-30)* Every binding can be done without a hold, from the Inventory screen: (1) a potion's item card action **"Put on bar"** (replaces "Assign to HP slot / MP slot") opens the **bar editor** with that potion selected — tap a slot to place it; (2) an **"Edit bar"** button on the Inventory screen opens the bar editor: the 8 slots in bar order; tap a slot → the same icon-grid binding menu. No HUD space used. Placement: bottom of the Inventory gear column; the editor shows the slots at their HUD positions (OQ-AB-3 resolved 2026-11-30) |
| Screen reader (VoiceOver deferred post-launch) | Labels defined now: "Slot 3, HP Potion Small, 12 left, ready" · "…, on cooldown, 14 seconds" · "Slot 7, empty, hold to set" · "Slot 8, Whirlwind, locked, unlocks at level 12" · "Auto-attack, on". Focus order: S1 → S4, [+], S5 → S8, auto-attack toggle |
| Timing | Nothing in the bar times out; cooldowns are game rules, not UI timers |

---

## Localization Considerations

| Element | Constraint | +40% risk |
|---|---|---|
| Tier chip S / M / L | **One character** per locale (e.g. German K / M / G); where no clear single letter exists, I / II / III. Never a word | Low (one glyph) |
| Stock badge | Western digits, no grouping. The bag total can pass 99 (20 slots × the stack limit): show up to **999**, then "999+". Fits bottom-right at 14 sp | Low |
| Countdown seconds | Whole numbers, Western digits; one or two characters (longest cooldown 45 s) | None |
| Binding menu caption ("HP Potion (Small) ×12", "Whirlwind · Lv 12 · On S5") | 376 dp line at 14 sp ≈ 45 characters in English. At +40% it may wrap to a second line: the menu grows 20 dp upward and stays clamped. Never truncates | **HIGH** |
| Menu buttons "Empty slot" / "Open bag" | ≈ 170 dp each; wrap to two lines (44 → 60 dp tall) before ever shrinking below 14 sp | Medium |
| Menu title "Set S{n}" | Short; "S{n}" (the slot number) is not translated | Low |
| Toasts ("Hold to set this slot.", "Already at full HP.", "You have no MP to restore.", …) | Toast Notification pattern: wraps to two lines, never truncates | Medium |
| Chat line / solo toast "{name} is on cooldown." | One localized template with a `{name}` placeholder (word order varies by language) | Medium |
| NPC Interaction button ("Enhance", "Shop") | Grows rightward from x 375; room up to the auto-attack toggle at x 615 (232 dp) | Low |
| Screen reader labels | Localized templates with placeholders, never joined fragments | — |

---

## Acceptance Criteria

Server answers are injected through the test harness where noted. "SE" = iPhone SE 3rd gen (667 × 375).

- [ ] **AC-AB-01 (layout)**: SE: S1–S4 at x 375–607, y 315–367; [+] at x 615–659; auto-attack toggle at x 615–659, y 263–307; S5–S8 at y 255–307. The toggle is in the same place collapsed and expanded. In a party of 4, the 3 other-member frames end above y 263 and no frame overlaps the toggle (screenshot). **Notched device** *(added 2026-11-30, ux-review)*: on an iPhone 14 Pro in landscape (both orientations), every bar element, the toggle and an open binding menu sit inside `Screen.safeArea` with the same 8 dp margins; nothing is under the Dynamic Island side or the home indicator (screenshots, collapsed and expanded).
- [ ] **AC-AB-02 (tap response)**: a tap on a ready skill or potion sends its request in the **same frame** as the touch-up; the predicted arc shows on the next rendered frame. With all 8 slots cooling down, the HUD holds 60 fps on the SE (profiler capture).
- [ ] **AC-AB-03 (shared potion cooldown)**: with HP Small on S3 and HP Medium on S6, using S3 starts the same arc and seconds on S3 and S6 in the same frame; an MP slot is unaffected. An injected `UseItemRejected` clears both arcs in the same frame.
- [ ] **AC-AB-04 (stock)**: the badge shows the bag total for that item. `UseItemResult.newInventoryQuantity = 1` turns it red with "1". At 0 the slot shows "0" at 30%, keeps its binding, and does not flash when its cooldown ends. A restock of that item makes the slot Ready (or On cooldown) with no rebinding.
- [ ] **AC-AB-05 (cooldown tap)**: a tap on a cooling-down skill or potion sends nothing (network log), shows no outline, and adds the local line "{name} is on cooldown." to the chat history in a party (a 2 s toast solo) — once: 5 more taps during the same cooldown add nothing; the next cooldown can add it again.
- [ ] **AC-AB-06 (other blocked taps)**: empty slot → "Hold to set this slot."; locked → lock pulse + "Unlocks at Level {X}."; out of stock → red outline + "No potions left."; full HP → red outline + "Already at full HP." No request is sent in any case (network log).
- [ ] **AC-AB-07 (server rejections)**: each injected `UseItemRejectedReason` gives exactly the States → Server rejections response, and the predicted cooldown is cleared every time.
- [ ] **AC-AB-08 (binding)**: long-press 500 ms on any slot opens the grid menu above it, inside the safe area. The first tap on an icon shows its caption; a second tap binds it and closes the menu. [Empty slot] clears the slot. A tap outside changes nothing and does not reach the world. A finger moving ≥ 8 dp, or an incoming call, cancels the long-press. A press released before 500 ms acts as a tap.
- [ ] **AC-AB-09 (mixed and duplicate)**: the 8 slots hold any mix of skills, potions and empties; the same potion on 2 slots, and the same skill on 2 slots, each show the same state on both.
- [ ] **AC-AB-10 (menu content)**: Skills show all 10 class skills in unlock order, locked ones dimmed but bindable. Potions show only items in the bag (HP before MP, S → M → L) plus the slot's own potion if at 0. With no potions: "No potions in your bag."
- [ ] **AC-AB-11 (first fill)**: a new character's first zone entry fills skills from S1, then each bag potion item in the next empty slot. A character with a saved layout is never refilled, even with empty slots.
- [ ] **AC-AB-12 (dead)**: on `DeathStateEntered` the bar and toggle dim to 50% within 150 ms; taps show the red outline and send nothing; long-press binding still works. Input returns at T + 0.7 s after `RespawnConfirmed`.
- [ ] **AC-AB-13 (auto-attack toggle)**: a tap sends `SetAutoAttack` and switches outline ↔ filled sword + gold border; in combat it pulses on each beat; when prohibited the border is Ash with the diamond mark.
- [ ] **AC-AB-14 (navigation)**: [Open bag] closes the menu and opens the Inventory. "Edit bar" and "Put on bar" in the Inventory open the bar editor; a binding made there shows on the HUD bar when the Inventory closes.
- [ ] **AC-AB-15 (town)**: in town the bar shows and the NPC button sits left-aligned at x 375 above the top skill row, with no overlap with the toggle (screenshots, collapsed and expanded).
- [ ] **AC-AB-16 (accessibility)**: every bar target ≥ 44 dp with ≥ 8 dp gaps (measured on the SE); tier chip, stock badge and countdown ≥ 14 sp; with Reduce Motion on, no press scale, lock pulse, punch or beat pulse (there is no shake: 2026-12-02); in each colourblind mode every state can still be told apart by shape or text (screenshots).
- [ ] **AC-AB-17 (persistence)** *(after OQ-AB-2)*: bindings and the expanded flag survive logout and login.

---

## Open Questions

| ID | Question | Owner | Blocks implementation? |
|---|---|---|---|
| **OQ-AB-1** | **GDD propagation** of this spec's decisions: `combat-ui.md` CR-CUI-1 (toggle "Zone D"), 2, 4, 11, 12, 15, 16 checks 1 + 4, 18 code 3, OQ-CUI-1 closed; `consumable-use-system.md` Rules 1–2 (2-slot bar → bar slots), UI Requirements, `HotbarStateChangedEvent` → `ActionSlotStateChanged`, AC-CUS-01–05 / 24 / 28–31, slot-count knob; `auto-attack-combat.md` (toggle placement, haptic); `design/gdd/hud.md` CR-HUD-9 (frames = other members); `design/registry/entities.yaml` `SkillBarLayout` | game-designer + this session | **RESOLVED 2026-11-30** — applied; both GDDs re-reviewed (lean) and Approved the same day |
| **OQ-AB-2** | **RESOLVED 2026-11-30** — `design/quick-specs/action-bar-layout-save-2026-11-30.md` (record field, `SetActionBarLayout` / `ActionBarLayout`, server first-fill, no save error shown — edits ride the normal saves). Was: Layout save: client → server layout message, save field and load validation (consumable-use-system.md EC-10 + combat-ui.md EC-CUI-2). Also decide what the bar does if a save is rejected or lost (keep the local layout? retry? tell the player?). `/quick-design` | network-programmer | No longer (spec written; AC-AB-17 testable once built) |
| **OQ-AB-3** | **RESOLVED 2026-11-30** — "Edit bar" at the bottom of the Inventory gear column; the bar editor shows the 8 slots at their HUD positions (`design/ux/inventory-screen.md` Component Inventory, AC-INVS-19). Was: Inventory screen: "Edit bar" button placement, the bar editor, "Put on bar" replacing "Assign to HP / MP slot" (`design/ux/inventory-screen.md`) | ux-designer | No longer |
| **OQ-AB-4** | Client gates not built: potion timers + prediction (Consumable Use epic D1), dead flag (OQ-DO-3), party state (OQ-PP-4), chat state + the new "cooldown" local line (OQ-PCP-1), stock from pickups and buys (TD-118) | lead-programmer | Yes |
| **OQ-AB-5** | Icons: HP vs MP potion shapes, filled / outline sword, empty-slot outline | art-director | No (placeholders) |
| **OQ-AB-6** | Audio: tier use sounds (HP physical, MP arcane), rejection sound (consumable-use-system.md Visual/Audio) | audio-director | No |
| **OQ-AB-7** | No Settings screen exists yet for Reduce Motion and the colourblind modes (affects every spec) | ux-designer | No for this spec |
| **OQ-AB-8** | UX specs to update: `hud.md` (Zone E, toggle, NPC button left-aligned, party frames, OQ-UX-HUD-3), `death-overlay.md` ("potion bar"), `party-chat-panel.md` (cooldown local line), `interaction-patterns.md` (Action Slot, grid menu variant) | this session | **RESOLVED 2026-11-30** — applied; Shake Feedback pattern duration aligned by the ux-review |
