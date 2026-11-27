# UX Spec: Enhancement Screen (Enhancement NPC)

> **Status**: Approved (lean re-review 2026-11-27: 0 blocking, 3 advisory — all applied same day. First `/ux-review` 2026-11-27: NEEDS REVISION, 2 blocking + 7 advisory — all applied same day). Pre-epic gates: OQ-ENHS-1, OQ-ENHS-2, OQ-ENHS-3, OQ-ENHS-10
> **Author**: Manuel Toscano + ux-designer
> **Last Updated**: 2026-11-27
> **Journey Phase(s)**: Unknown — no `design/player-journey.md`. Assumed: the "return to town → attempt enhancements" step of the core loop (game-concept.md), mood "Dread" (art bible 2.4).
> **Platform Target**: iOS (primary), Android later — touch only, landscape, safe areas (technical-preferences.md)
> **Template**: UX Spec

---

## Purpose & Player Need

The player arrives wanting to **turn a stack of scrolls into a higher `+N` on one piece of gear, and to decide at each step whether the next attempt is worth the risk.** A visit is usually a **run** (user decision 2026-11-27): the player brings several scrolls of one tier and pushes an item level by level until they stop and keep the level, run out of scrolls, or lose the item. Every attempt is a separate bet with its own confirm.

Before each bet the screen shows everything the decision needs (user decision 2026-11-27):

- the success and destruction chances, always both (UI-ENH-5/6)
- the current level and the level a success gives, `+N → +N+1`
- the stat gain on success, e.g. "ATK 24 → 28"
- how many scrolls of this tier are left
- the prestige threshold a success would cross, e.g. "At +7 this weapon glows"

What the screen shows is what the server rolls. There is no hidden pity system and no false safety net. That honesty is the Player Fantasy (enhancement-system.md).

If the screen did not exist or were hard to use, the game's main gold sink and its main source of social status would both fail. A player who can't see the odds, or who confirms by accident, feels cheated rather than unlucky. That breaks the **Earned Power** and **Legendary Gear** pillars at the point where the grind is meant to pay off.

*Provisional:* "stat gain on success" depends on the client being able to compute enhanced values — the same gap as inventory-screen.md OQ-INVS-5. If that decision goes the other way, this line falls back to the level change only.

---

## Player Context on Arrival

| Visit type | When | Before arriving | Emotional state |
|---|---|---|---|
| **First visit** | After the first scroll purchase. Usually early, once Bronze gear and some gold are in hand | Farming, then the NPC Shop | Curious, unaware of the stakes. A **one-time rules card** explains destruction before the screen opens (see below) |
| **Typical (a run)** | At the end of a farming session, with several scrolls of one tier | NPC Shop: just spent gold on scrolls (npc-shop.md, "the ritual stop between grinding and gambling") | Anticipation turning into **dread** (art bible 2.4). Calculating; the odds are known or close to it |
| **High stakes** | Pushing an item already at +6 or higher (destruction chance 65% or more) | Many runs spent reaching this level | Tense and deliberate. Every confirm risks hours of play. The screen must never hurry or startle the player into a tap |
| **Back after a loss** | Returning with new scrolls after a destruction | Re-farming the lost item | Wary and determined. The screen shows the odds exactly as before, with no consolation mechanic |

Arrival is always **voluntary**: the player taps the Enhancement NPC in the town hub. The game never opens this screen by itself. The player is never in combat: enhancement works only in the town hub (CR-ENH-16), so nothing in the world needs watching while the screen is open, unlike the inventory screen.

**One-time rules card** (user decision 2026-11-27): the first time this screen opens for a character, a card appears before the screen. It reads: "Each attempt uses one scroll. Success: the item gains +1. Failure: the item is destroyed — at any level." It is dismissed with "I understand" and never shown again for that character. The same rule stays on the screen as a permanent footnote. The "shown" flag is stored on the device, keyed by character ID (provisional — see Open Questions); after a reinstall the card shows once more, which is harmless.

---

## Navigation Position

**Town hub world → Enhancement NPC → Enhancement screen (full screen).** It is a context-dependent destination. It opens only through the Enhancement NPC in the town hub (CR-ENH-16), never from the inventory screen or the HUD bag. There is no alternate path.

These screens are separate from this one, and none of them can open it: NPC Shop (opening the shop ends this session, CR-ENH-17), Inventory screen (shows the lock on the item in the bag during an attempt).

---

## Entry & Exit Points

| Entry Source | Trigger | Player carries this context |
|---|---|---|
| Enhancement NPC in the town hub | Tap on the NPC model, **or** tap on the HUD **"Enhance"** button. That button appears while the character is within the client interaction range of the NPC (user decision 2026-11-27) | None: the screen opens with no item or scroll selected. The client sends `OpenNPCInteraction(npcId)` and opens the screen on `NPCInteractionOpened`. Before the screen, the rules card shows on this character's first visit (Player Context) |

| Exit Destination | Trigger | Notes |
|---|---|---|
| Town hub world (HUD) | Close (top-right, 44pt) | Sends `CloseNPCInteraction`. **Disabled from Confirm until the result is dismissed** (an attempt can't be abandoned, and the result must be seen, UI-ENH-8). The selection is not kept |
| Town hub world (HUD) | `OpenNPCInteraction` rejected (`RejectedNotInTownHub`), at open or at renewal | Toast: "You need to be in town to enhance." |
| Login / connection screens | Disconnect, session end, zone transfer | The screen closes. An attempt already confirmed still completes on the server (EC-ENH-1); the bag shows the committed outcome after reconnect. See States for the missed result (OQ-ENH-8) |
| (stays open) | App backgrounded, then resumed | Selection kept; the client re-sends `EnhancementPreviewRequest` for it (EC-ENH-5) and renews the session first if needed |

**Session renewal** (user decision 2026-11-27): the server ends the NPC session 300 s after it opens, whatever the player is doing (CR-ENH-17). The client re-sends `OpenNPCInteraction(npcId)` when the session is older than **240 s** (provisional), before its next `EnhancementPreviewRequest` or Confirm. A new open restarts the 300 s (CR-ENH-17). If a Confirm still comes back `RejectedNoNPCSession`, the client re-opens the session and asks the player to tap Confirm again. **Confirm is never re-sent automatically.** The player sees nothing unless re-opening fails, which takes the "need to be in town" exit above.

**No matching scrolls** (user decision 2026-11-27): the screen shows a hint, "No {tier} scrolls. The Merchant sells them.", with no button. The player walks to the shop.

**HUD amendment needed** (`design/ux/hud.md`, not yet applied): a contextual **"Enhance"** button, 44pt, in the right-thumb area above the Zone E skill row (provisional placement). It shows only within the NPC interaction range and only in the town hub. The same button can serve other NPCs later (e.g. "Shop"). The interaction range is not defined anywhere yet (see Open Questions).

---

## Layout Specification

### Information Hierarchy

Ranked (user-approved 2026-11-27):

1. **Selected item**: large icon, name, `+N`, tier name. This is the hero of the screen (art bible 2.4: "the brightest pixel on screen").
2. **Odds**: success % and destruction %, always both and at the same size. Risk Warning Badge when destruction is 35% or more (UI-ENH-6).
3. **What a success gives**: `+N → +N+1`, the stat gain, and the prestige note if a threshold is crossed.
4. **Enhance action** with its scroll: "Iron scroll · 4 left". The scroll is picked automatically.
5. **Item picker**: eligible bag items only.
6. **Rule footnote**: "A failed attempt destroys the item."
7. **Close.**

No gold is shown (an attempt costs none) and no bag fill (an attempt needs no free slot).

### Layout Zones

Option A, "altar + picker strip" (user decision 2026-11-27). The screen is full screen over the town, with the world dimmed behind it (art bible 2.4: world near-black, item in cold white light `#C8D4E8`). The safe area has an 8pt outer margin.

| Zone | Position | Size | Content |
|---|---|---|---|
| **H — Header** | Top, full width | 44pt | Title "Enhance", Close |
| **S — Stage** | Centre, full width | The remaining height (about 227pt on iPhone SE) | Success odds (left) · item frame (centre) · destruction odds (right); below: name and level line, gains line, prestige note |
| **P — Picker strip** | Bottom-left | Height 56pt; width = safe width − Enhance column − 12pt | Eligible items in one horizontally scrolling row, 56pt Item Slots, 8pt gutters; the rule footnote under it (20pt line) |
| **E — Enhance column** | Bottom-right, under the right thumb | 200pt wide | Enhance button, 52pt tall (art bible 7.6, "high-stakes action"), with the scroll line under it |

Fit check, iPhone SE (375pt tall): 8 + 44 (H) + 227 (S) + 8 + 56 (P/E) + 4 + 20 (footnote / scroll line) + 8 = 375. Width: 8 + picker 439 + 12 + 200 + 8 = 667, so the picker shows 6 full slots before it scrolls (6 × 56 + 5 × 8 = 376pt, plus a partly visible 7th slot that hints at scrolling). Item frame: 96pt icon inside a double-border chamfered frame (art bible 3.3 "Enhancement / gear upgrade frames"); the frame gap fills with the badge colour at +4 and above.

**Stage overflow** (user decision 2026-11-27, `/ux-review` B1): the Stage has two parts. The **odds row** (success odds · item frame · destruction odds) is pinned to the top of the Stage and never scrolls. The **lines block** under it ("Waiting for the server…" when shown — always the first line — then name and level line, tier line, gains line, prestige note) scrolls vertically when it is taller than the space left; a 16pt fade at its bottom edge and the standard iOS scroll indicator show that more is below. Header, picker strip, footnote and the Enhance column never scroll. The lines block scrolls back to the top whenever the selection changes and when the Waiting line appears, so that line is always in view (lean re-review 2026-11-27).

- **100% text, iPhone SE:** odds row 104pt (96pt icon + frame) + 4pt gap leaves 119pt for the lines block; name 24 + tier 20 + gains 20 (40 if wrapped) + prestige 20 = 84–104pt. **No scrolling**, except in the Waiting state with a wrapped gains line and a prestige note (124pt): the Waiting line stays at the top and the last 5pt of the prestige note scroll.
- **150% text + 40% expansion, iPhone SE:** the footnote and scroll line grow to 2 lines of 24pt text (56pt instead of 20pt), so the Stage is 375 − 8 − 44 − 8 − 56 − 4 − 56 − 8 = **191pt**. The odds row is 80pt (frame shrunk to 72pt; the odds column — 24pt label + 42pt number — fits beside it), leaving ~107pt for the lines block, which needs ~180pt. **The lines block scrolls; nothing is truncated; the odds, the frame and Enhance stay in view.**

### Component Inventory

| Zone | Component | Content | Interactive | Pattern |
|---|---|---|---|---|
| H | Title | "Enhance" | No | — |
| H | Close | ✕, 44 × 44pt. Disabled from Enhance until the result is dismissed | Yes | — |
| S | Success odds | Label "Success" + `{P_s}%` in Bold. Same size as the destruction odds | No | — |
| S | Destruction odds | Label "Destroyed" + `{P_d}%` in Bold. At `P_d` ≥ 0.35: Risk Warning Badge (⚠ icon + 2pt Danger border; label "High destruction risk") | No | Risk Warning Badge |
| S | Item frame | 96pt icon, double chamfered border, cold white key light; `+N` badge | No | — |
| S | Name and level line | "{Name}  +N → +N+1", and on the line under it "{Tier} · {Slot}" | No | — |
| S | Gains line | One entry per stat that changes: `ATK 40 → 44`; a weapon's elemental damage too. Wraps to a second line | No | Stat Delta Row (compact, inline) |
| S | Prestige note | Only when a success crosses a threshold (table below) | No | — |
| S | Empty-stage hint | No selection: "Choose an item to enhance." + "Equipped items must be unequipped first. Rings and necklaces are upgraded by merging." | No | — |
| P | Picker strip | Eligible bag items only (UI-ENH-7: equipment in the bag, not locked, not Ring / Necklace, `IsUpgradeable`, level < 10), in bag slot order (user decision 2026-11-27: eligible only) | Tap = select | **Item Slot** (from inventory-screen.md) |
| P | Rule footnote | "A failed attempt destroys the item." Secondary Text, always visible | No | — |
| E | Enhance button | Label "Enhance". Disabled when there is no selection, no matching scroll, the preview is pending or rejected, or an attempt is in flight. At `P_d` ≥ 0.35 it opens the risk overlay instead of sending | Yes | Confirm Button with Spinner |
| E | Scroll line | "{Tier} scroll · {n} left" (sum of all matching stacks); none: "No {tier} scrolls. The Merchant sells them." in Primary Text with ⚠ | No | — |
| Overlay | Risk confirmation (`P_d` ≥ 0.35 only) | "Enhance {Name} +N?"; both odds with the Risk Warning Badge; "If it fails, the item is destroyed." Buttons: "Enhance" (destructive) / "Keep" | Yes | Destructive Confirmation Overlay |
| Overlay | Rules card (first visit) | See Player Context. "I understand" | Yes | First-Use Rules Card |
| Overlay | Result | Success / destruction outcome; stays until dismissed (UI-ENH-8). Detailed in States and Transitions | Yes (dismiss) | Outcome Animation |
| Screen | Messages | Rejections, connection issues | No | Toast Notification |

**Scroll choice** (user decision 2026-11-27): automatic. The client uses the lowest bag slot that holds an unlocked scroll whose `TargetGearTier` matches the item's `GearTier`; that index is the `scrollSlotIndex` it sends. The server takes the unit from the lowest stack anyway (CR-ENH-15 step 4).

**Selection after a success** (Purpose, "a run"): the same item stays selected at its new level, and the scroll is picked again, so the next attempt is one decision away. After a destruction the selection clears.

**Prestige note** — shown when a success would reach the level:

| Success reaches | Item | Note |
|---|---|---|
| +4 | any | "At +4 the level badge turns gold." |
| +7 | Weapon | "At +7 this weapon glows." |
| +8 | any | "At +8 the badge turns white." Weapons add: "and the glow brightens." |
| +9 | any | "At +9 the whole server hears of it." (CR-ENH-14) |
| +10 | any | "+10 is the maximum level." |

**`+N` badge colours** (user decision 2026-11-27; overrides VR-ENH-3, applies to every screen): +1–+3 Primary Text, +4–+7 Enhancement Gold `#D4AF37` (≈ 8:1 on Panel Dark), +8–+10 Ascension White `#F0EFE8`, always on the dark plate. The number is the main signal; colour is secondary. Propagation needed: enhancement-system.md VR-ENH-3, inventory-screen.md, Item Slot pattern.

**Confirm flow** (user decision 2026-11-27): below 35% destruction (+0 to +3), Enhance sends the attempt — selecting the item was the first tap, Enhance is the second (CR-ENH-6). At 35% or more, Enhance opens the risk confirmation overlay, and "Enhance" there sends. Every attempt at +4 and above asks again.

### ASCII Wireframe

iPhone SE (667 × 375pt), Iron Sword +6 selected, 4 Iron scrolls:

```
┌───────────────────────────────────────────────────────────────────┐
│ Enhance                                                      [✕]  │
├───────────────────────────────────────────────────────────────────┤
│                                                                   │
│      SUCCESS                 ╔═══════════╗          DESTROYED     │
│        35%                   ║           ║        ⚠  65%          │
│                              ║   ICON    ║     ┄┄┄┄┄┄┄┄┄┄┄┄┄      │
│                              ║      [+6] ║                        │
│                              ╚═══════════╝                        │
│                       Iron Sword   +6 → +7                        │
│                            Iron · Weapon                          │
│                ATK 40 → 44   ·   FIRE 12 → 14                     │
│                     At +7 this weapon glows.                      │
├───────────────────────────────────────────────────────────────────┤
│ [▣+6][+2 ][   ][+1 ][   ][   ][ ›          ┌──────────────────────┐ │
│                                            │       ENHANCE        │ │
│                                            └──────────────────────┘ │
│ A failed attempt destroys the item.          Iron scroll · 4 left  │
└───────────────────────────────────────────────────────────────────┘
 ▣ = selected     ⚠ + dashed border = Risk Warning Badge (P_d ≥ 35%)
```

### Deviations from the Art Bible (recorded 2026-11-27)

| Art bible | This spec | Why |
|---|---|---|
| 7.5: "Enhancement accessed from right panel only, never a separate screen" | Separate NPC-opened screen | An NPC session is required (CR-ENH-16/17); already noted in the art bible 7.5 correction |
| 7.6: Enhance confirm button "full right-panel width" | 200pt wide, 52pt tall, bottom-right | No right panel in this layout; the 52pt height (large high-stakes target) is kept |
| §4 vs enhancement-system.md VR-ENH-3 badge colours disagree | Art bible §4 colours | User decision; VR-ENH-3 to be amended |

---

## States & Variants

| State / Variant | Trigger | What Changes |
|---|---|---|
| **Opening** | Tap on the NPC or the HUD "Enhance" button | The tapped HUD button shows a spinner while `OpenNPCInteraction` is in flight; the screen opens on `NPCInteractionOpened`. First visit for this character: the rules card shows first |
| **Default (nothing selected)** | Screen opens; selection cleared | Stage shows the hint "Choose an item to enhance." + the equipped / rings note. Odds show "—". Enhance disabled |
| **No eligible items** | The bag holds no item that passes UI-ENH-7 | Picker strip empty; stage: "You have nothing to enhance. Weapons and armour in your bag can be enhanced; equipped items must be unequipped first." Enhance disabled |
| **Preview pending** | Item selected (and a matching scroll found) | `EnhancementPreviewRequest` sent; the odds show a small spinner in place of the numbers; Enhance disabled. A reply for an older selection is ignored (it echoes the slot indices). **No reply after 10 s:** the spinner is replaced by "—", toast "Connection issue — try again." (pattern copy), selection kept, Enhance stays disabled. Reselecting the item (or any selection change) sends a new preview |
| **Ready** | `EnhancementStateUpdate` arrives for the current selection | Odds, level line, gains and prestige note shown; Enhance enabled. Risk Warning Badge when `P_d` ≥ 0.35 |
| **No matching scroll** | Selected item, no unlocked scroll of its tier in the bag | No preview is sent (it needs a scroll), so the odds show "—" until the client can read the probability table (Data Requirements gap A, OQ-ENHS-2); after that decision they show the table values. Scroll line: "No {tier} scrolls. The Merchant sells them." Enhance disabled |
| **Risk confirmation** | Enhance tapped with `P_d` ≥ 0.35 | Overlay with both odds; "Enhance" sends, "Keep" / backdrop / back gesture closes it with nothing sent |
| **Suspense beat** | Attempt sent | Commit sound (AR-ENH-5); the frame's key light tightens and the odds dim; picker, Close and Enhance disabled; the item slot shows the lock. Lasts **1.0 s minimum** (user decision 2026-11-27), and longer if the server has not answered. The length is the same for every attempt, so it never hints at the outcome |
| **Waiting (slow server)** | Still no result 10 s after sending | The line "Waiting for the server…" appears directly under the frame, as the first line of the Stage lines block (which scrolls to the top to show it), and **Close becomes enabled**. Enhance stays disabled: the attempt may already be committed, and a second Enhance would be a new bet the player has not seen (pattern deviation — see below). Closing is safe: a result that arrives later is shown over the HUD (Late result), and one that never arrives is caught by the missed-result card |
| **Late result** | `EnhancementAttemptResult` arrives while the screen is closed, or after it was reopened (the item is locked, so it is not in the picker) | **Screen closed:** a one-time card over the HUD with the same copy as the result cards ("Success! {Name} is now +{N}." / "Destroyed. {Name} +{N} is gone."), the outcome sound and haptic, no outcome animation; "Continue" dismisses it. The card waits (see "When the cards over the HUD appear" below). **Screen reopened:** the normal Result state plays (outcome animation, result card), whatever is selected; afterwards the current selection is kept unless it was the enhanced item. Name and level come from the device attempt record |
| **Result: success** | `resultCode = Success` | Success outcome (Transitions); card: "Success! {Name} is now +{N}." with the new badge and stats. At +9: adds "The whole server has been told." Stays until "Continue" (UI-ENH-8). Afterwards the item stays selected at its new level and a new preview is requested (a run) |
| **Result: destruction** | `resultCode = Destruction` | Destruction outcome; card: "Destroyed. {Name} +{N} is gone." with the **empty frame** shown explicitly (UI-ENH-8). Stays until "Continue"; afterwards the selection is cleared |
| **Reached +10** | Success to `MAX_ENHANCEMENT_LEVEL` | After "Continue", the item leaves the picker (no longer eligible); the selection clears and the stage shows "{Name} is at the maximum level, +10." |
| **Scrolls ran out mid-run** | The last matching scroll was used | Selection kept; the scroll line shows the "No {tier} scrolls" hint; Enhance disabled |
| **Bag changed by the server** | `InventorySlotUpdate` while open | Picker redraws. If the selected item's slot changed to a different item or emptied, the selection clears with no message; the scroll is picked again if its stack changed |
| **Missed result** | At the next `InventoryFullSync` for this character (sent on every zone entry, so also after a login or reconnect), a saved attempt record exists | One-time card **over the HUD**, never on the login or connection screens; it waits like the Late result card: "While you were away: {Name} reached +{N}." or "While you were away: {Name} +{N} was destroyed." Nothing shown if nothing happened. See the rule below |
| **Session renewal failed** | Renewal `OpenNPCInteraction` rejected | Screen closes; toast "You need to be in town to enhance." |

**Missed result** (user decision 2026-11-27; closes OQ-ENH-8 on the client side, no server change): just before sending Enhance, the client saves on the device `{characterID, itemID, level, count}`, where `count` is how many bag copies of that `ItemID` at that level and at level + 1 exist. The record is deleted only **once the outcome has been shown and dismissed** — "Continue" on the result card or on the Late result card (user decision 2026-11-27, `/ux-review` B2) — not when `EnhancementAttemptResult` arrives; a rejected attempt (`Rejected*` code) deletes it at once. If the app dies between the result and its dismissal, the record survives and the missed-result card shows it. If a record is still there at the next `InventoryFullSync` for that character, the client compares the counts:

- **More copies at level + 1:** success.
- **Fewer copies at the level and none more at level + 1:** destroyed.
- **Otherwise:** nothing was committed (a crash before the commit restores the pre-attempt bag, EC-ENH-2, and a rolled-back destruction puts the item back at its old level, possibly in another slot, CR-ENH-15). Show nothing.

The client shows the card; the record is deleted when the player taps "OK", like the other outcome cards, so a crash while the card is waiting or shown brings it back at the next sync (lean re-review 2026-11-27). If the record's result has already arrived in this app session (its Late result card is still waiting to be shown), the sync skips the record and that card shows instead, so the player never sees the outcome twice. Comparing counts rather than the slot handles both the rollback's slot change and duplicate items.

**When the cards over the HUD appear** (lean re-review 2026-11-27): the Late result card and the missed-result card are modal and block HUD input until dismissed, so they wait until the HUD is the top screen (no other screen or overlay open) **and** the character is in the town hub. Outside town (for example after a reconnect into a field zone), the card waits until the next town entry; if several are waiting, they show one at a time, oldest first. The record stays on the device while its card waits. The ghost-death card (`design/ux/death-overlay.md`) shares this queue and rule; every waiting record stores `learnedAt` (device time when the client learned of the result) and the queue is ordered by it (cross-reference added 2026-11-27; pattern: Over-HUD Notice Card).

### Server Answers → Player Feedback

Shown as a Toast Notification unless stated otherwise. "Redraw" = clear the selection and re-render from the bag cache, with no message. Previews (`EnhancementPreviewRejected`) and attempts (`EnhancementAttemptResult`) use the same mapping. Final copy: writer pass (Open Questions).

| Code | Feedback |
|---|---|
| `RejectedItemNotFound` | "That item is no longer in your bag." + redraw |
| `RejectedScrollNotFound` | Scroll line re-picked; if none: the "No {tier} scrolls" hint. No toast |
| `RejectedConcurrentAttempt` | "Another enhancement is still finishing." Selection kept |
| `RejectedNoNPCSession` (preview) | Silent session renewal, then the preview is re-sent automatically (it changes nothing on the server). No toast |
| `RejectedNoNPCSession` (attempt) | Silent session renewal, then "Tap Enhance again." (Confirm is never re-sent automatically) |
| `RejectedAtMaxLevel` | "This item is already at +10." + redraw |
| `RejectedNotUpgradeable`, `RejectedAccessoryType`, `RejectedTierMismatch` | "This item can't be enhanced." + redraw (normally unreachable: the picker filters them) |
| unknown code | "Couldn't enhance. Try again." Selection kept |

*GDD note:* UI-ENH-1 says a rejected preview clears the selection. This table refines that per code — `RejectedConcurrentAttempt` and `RejectedNoNPCSession` keep it, `RejectedScrollNotFound` re-picks the scroll — because the item is still valid in those cases. UI-ENH-1 now points here (amended 2026-11-27).

### Deviations from the Pattern Library (recorded 2026-11-27)

| Pattern | This spec | Why |
|---|---|---|
| Confirm Button with Spinner: re-enables after a 10 s timeout | Enhance is **not** re-enabled until a result arrives or the screen is reopened; only Close re-enables | An attempt can't be safely retried: it may already be committed, and a second tap would be a new bet the player has not seen |
| Destructive Confirmation Overlay: used for every Enhancement attempt | Only when `P_d` ≥ 0.35 | User decision 2026-11-27: below 35% the item selection + Enhance already form the two-tap gate (CR-ENH-6); UI-ENH-6 requires the explicit acknowledgment only for high risk |
| Destructive Confirmation Overlay: cancel labelled "Cancel" | "Keep" | Same recorded deviation as inventory-screen.md |

---

## Interaction Map

Input: touch only (technical-preferences.md); no gamepad, no hover. Every tap target is at least 44 × 44pt with 8pt spacing. Audio cue names are placeholders for the Audio System. Haptics use iOS standard feedback generators and respect the system haptics setting.

| Component | Action | Immediate Feedback | Outcome |
|---|---|---|---|
| HUD "Enhance" button / Enhancement NPC model | Tap | Button spinner (or the NPC highlight for a tap on the model); light haptic | `OpenNPCInteraction(npcId)`; the screen opens on `NPCInteractionOpened` (rules card first on this character's first visit) |
| Rules card: "I understand" | Tap | Card closes | Sets the device flag for this character; the screen shows |
| Picker slot (not selected) | Tap | Selection ring; light selection haptic | Selects the item; the scroll is picked; `EnhancementPreviewRequest(item, scroll)` is sent (renewing the session first if older than 240 s); odds show a spinner |
| Picker slot (selected) | Tap | Ring removed | Clears the selection; the stage shows its hint. Nothing sent |
| Picker strip | Horizontal swipe | Strip scrolls (standard iOS momentum) | None. A swipe that starts on a slot never selects it |
| Enhance (`P_d` < 0.35) | Tap | Button spinner; commit sound `sfx_enhance_commit` (AR-ENH-5); medium haptic | `EnhancementAttemptRequest(requestId, item, scroll)`; Suspense beat state |
| Enhance (`P_d` ≥ 0.35) | Tap | Risk confirmation overlay opens | Nothing sent yet |
| Risk overlay: "Enhance" | Tap | Overlay closes; commit sound; medium haptic | Sends the attempt, as above |
| Risk overlay: "Keep" / backdrop / back gesture | Tap | Overlay closes | Nothing sent; selection kept |
| Result card: "Continue" | Tap | Card closes | Success: a new preview for the same item (a run). Destruction: selection cleared. +10: item leaves the picker |
| Missed-result card: "OK" | Tap | Card closes | Deletes the device record |
| Late result card (over the HUD): "Continue" | Tap | Card closes | Deletes the device record |
| Stage lines block | Vertical swipe | Scrolls (only when it overflows, e.g. 150% text) | None |
| Close | Tap | Screen exits (disabled from Enhance until the result is dismissed, except after the 10 s wait) | `CloseNPCInteraction`; back to the HUD |
| Item frame, odds, lines | Tap | — | Nothing (display only) |

Haptics on the outcome: success = iOS "success" notification haptic; destruction = "error" notification haptic followed by a heavy impact. Both fire when the result plays (after the suspense beat), never during it.

---

## Events Fired

No analytics events at MVP (same decision as login-registration.md and inventory-screen.md).

| Player Action | Event / Message | Payload | Persistent state? |
|---|---|---|---|
| Open (NPC tap / HUD button); session renewal | `OpenNPCInteraction` | `npcId` | No — server session flag only (300 s lifetime) |
| Select an item | `EnhancementPreviewRequest` | `itemSlotIndex`, `scrollSlotIndex` | No — validation only, changes nothing (UI-ENH-1) |
| Enhance (direct or from the risk overlay) | `EnhancementAttemptRequest` (wire name of `ConfirmEnhancement`) | `requestId`, `itemSlotIndex`, `scrollSlotIndex` | **Yes — irreversible.** Scroll consumed; item +1 or destroyed; committed by `SaveIrreversibleOutcome` before any result is sent (CR-ENH-11) |
| Close | `CloseNPCInteraction` | — | No |
| Deselect, swipe, Keep, Continue | None | — | No |
| Rules card "I understand" | None (device storage) | `characterID` flag | Device only |
| Enhance (before sending) / result received | None (device storage) | Missed-result record written / deleted | Device only |

**`CancelEnhancement` is never sent.** Selection is client-only: the preview leaves no server state, so there is nothing to cancel. The GDD lists the message (CR-ENH-6, UI-ENH-4); whether to keep it is an Open Question for enhancement-system.md.

---

## Transitions & Animations

Follows art bible 7.4 ("fast in, faster out"), with the outcome timings from its Enhancement rows. Durations are UI tuning values. Reduce Motion: fades instead of slides, no particles, no shake, no looping animation. Flash reduction toggle: flash amplitude −80% (`design/accessibility-requirements.md`).

| Transition | Default | Reduce Motion / Flash reduction |
|---|---|---|
| Screen open | 180 ms ease-out: slides up 24px and fades in; the world behind dims to near-black (art bible 2.4) over the same 180 ms | 180 ms fade only |
| Screen close | 100 ms linear fade; world brightness restores | Same |
| Rules card, missed-result card, risk overlay | Destructive Confirmation Overlay: fade + scale, 200 ms | Fade only |
| Selection, odds, lines change | Instant (static panels do not animate) | Instant |
| Item frame on selection | Icon swaps instantly; the cold key light fades up over 150 ms | Instant |
| Button press | 80 ms scale to 0.94, 80 ms back | No scale |
| Suspense beat | 1.0 s minimum: the key light narrows to the item, the odds dim to 40%, commit sound. Held until the result arrives | Same timing; no light narrowing (static dim) |
| **Success** (user decision 2026-11-27) | 600 ms: Enhancement Gold `#D4AF37` flash over the stage at 60%, ease-in-out with a 200 ms hold at peak; upward spark burst; item frame pulse 1.0 → 1.06 → 1.0; badge changes to the new number in its band colour. Label "▲ Success" in Primary Text bold. Outcome Animation total 1.5 s, not skippable, then the result card | No particles, no pulse; 200 ms label flash; label text moves up 8pt. Flash reduction: gold flash at 12% |
| **Destruction** (user decision 2026-11-27) | 400 ms: dark red `#8B1A1A` vignette over the **whole screen** at 40%, sharp ease-in, linear decay (VR-ENH-5); the item cracks and falls downward, the frame is left **empty**. Label "✕ Destroyed" in Primary Text bold. No scale pulse. Outcome Animation total 1.5 s, not skippable, then the result card | No crack particles; icon fades out over 200 ms; label moves down 8pt. Flash reduction: vignette at 8%. The empty frame is always shown |
| Result card | Appears after the outcome animation: fade, 150 ms | Same |
| Item leaves the picker (destroyed / +10) | Slot fades out, 150 ms; the strip closes the gap | Instant |
| Toasts | Toast Notification pattern | The pattern's own rule |
| Outcome sounds | `sfx_enhance_success` with pitch rising by band — +1–4 moderate, +5–7 higher, +8 and above peak (AR-ENH-1); `sfx_enhance_destroy` (AR-ENH-3). Both play with the outcome, never during the suspense beat. The +9 broadcast sting (AR-ENH-4) belongs to the broadcast surface (OQ-ENHS-11) | Same (sound is not motion) |

**Amendments these decisions need** (applied 2026-11-27 with approval — OQ-ENHS-5): art bible 7.4 — success flash colour `#4A9EE0` → Enhancement Gold, destruction flash screen-wide instead of panel; Outcome Animation pattern — labels in Primary Text with ▲ / ✕ instead of green / red tints (also fixes Danger-on-dark contrast); enhancement-system.md VR-ENH-1 — "item color" success flash → gold.

---

## Data Requirements

This spec says what the screen needs, not how it is delivered; delivery is an architecture decision. The UI owns no game state: it keeps only the selection, the session age, and two device records (rules-card flag, missed-result record).

| Data | Source System | Read / Write | Notes |
|---|---|---|---|
| Bag slots (`ItemID`, quantity, `EnhancementLevel`) for the picker and the scroll pick | Inventory — `InventoryFullSync` + `InventorySlotUpdate` | Read | **No client bag cache yet** (same gap as inventory-screen.md). `InventorySlotUpdate` for the attempt is held until the commit (CR-ENH-11), so the bag never shows an uncommitted outcome |
| Item display and eligibility: `DisplayName`, `IconAddress`, `GearTier`, `GearSlot`, `IsUpgradeable`, `StatModifiers`, `ElementalDamage`, `ScrollData.TargetGearTier` | Item Database (Foundation — client-readable) | Read | Eligibility = UI-ENH-7. Exists |
| Odds `P_s` / `P_d` for the current selection | Enhancement — `EnhancementPreviewRequest` → `EnhancementStateUpdate` / `EnhancementPreviewRejected` | Read | Codecs exist. The UI divides the `ushort` × 10,000 values by 10,000. Shown to one decimal only when not a whole percent (e.g. "12.5%") |
| Odds when there is **no matching scroll** (no preview can be sent) | Enhancement probability table (F-ENH-4) | Read | **Gap A:** the table is server-only (`EnhancementConfig` in ServerLogic). Until the client can read it, the odds show "—" in this state, beside the "No {tier} scrolls" hint |
| Gains line (`ATK 40 → 44`) | Enhancement bonus formula (`IEnhancementBonusProvider`) | Read | **Gap B — same as inventory-screen.md OQ-INVS-5:** server-only. Until decided, the gains line is hidden; the level line stays |
| Prestige note thresholds (4 / 7 / 8 / 9 / 10) | Enhancement tuning (`ENHANCEMENT_GLOW_THRESHOLD`, `PRESTIGE_*`, `MAX_ENHANCEMENT_LEVEL`) and the art bible badge bands | Read | **Gap A** again: the constants live server-side. The +4 / +8 badge bands are art values |
| Session state | Enhancement / NPC — `OpenNPCInteraction` → `NPCInteractionOpened` / `RejectedNotInTownHub`; `CloseNPCInteraction` | Write | Codecs exist. The client tracks the session age for the 240 s renewal |
| Enhancement NPC identity and position (`npcId`, interaction range) | World / zone content | Read | **Gap C:** no spec gives the client the NPC's `npcId` or position, and no interaction range is defined (Open Questions) |
| Attempt | Enhancement — `EnhancementAttemptRequest` → `EnhancementRequestReceived`, `EnhancementAttemptResult` | Write | Codecs exist. `requestId` is client-generated (retransmit dedup) |
| +9 broadcast | Enhancement — `ServerBroadcast_Enhancement9` | Read | Codec exists. Shown by the chat / announcement surface (UI-ENH-3), not by this screen; the result card only says "The whole server has been told." |
| Rules card flag, missed-result record | Device storage (PlayerPrefs), keyed by character ID | Read / Write | Device only |

**Proposed resolution for gaps A and B** (technical director; not decided here): move the pure enhancement data — F-ENH-4 table, thresholds, `BonusPerLevel` and the F-ENH-1/2 formulas — to Foundation, so the client reads the same values the server rolls. This changes no rule: the server stays authoritative and the preview stays the source of truth for the odds once a scroll is available.

---

## Accessibility

Tier: **Standard** (`design/accessibility-requirements.md`, committed).

| Requirement | How this screen meets it |
|---|---|
| Touch targets ≥ 44 × 44pt | Picker slots 56pt; Enhance 200 × 52pt; Close 44pt; overlay and card buttons 44pt tall |
| Touch target spacing ≥ 8pt | 8pt picker gutters; 12pt between the picker and the Enhance column; 8pt between overlay buttons |
| Minimum text size (16pt body, 14pt stat values) | Odds numbers 28pt bold, odds labels 16pt; name line 18pt bold; tier line, gains, prestige note, footnote and scroll line 14–16pt; badges 14pt bold on the dark plate |
| Text size adjustment (100 / 125 / 150%) | All text scales. At 150% on screens under 704pt wide, the item frame shrinks from 96pt to 72pt first, then the gains line wraps, then the Stage lines block scrolls (Layout, "Stage overflow"). The odds and the Enhance button never shrink and never scroll away. Badges cap at 125%. VoiceOver reaches the lines in the scrolling block in focus order (after the odds) |
| Contrast ≥ 4.5:1 body / 3:1 large | All text is Primary Text `#E8E6DF` on Panel Dark (≈ 14:1). Danger and Success colours are used only for borders, icons and flashes, never for text. Badge colours: Enhancement Gold ≈ 8:1, Ascension White ≈ 15:1 |
| Colourblind modes | Flash colours, the Risk Warning border and the badge bands take their colours from the active colourblind palette; every meaning also has a shape or text cue (next row) |
| No colour-only information | Risk: ⚠ icon + the word "Destroyed" + the number. Outcome: "▲ Success" / "✕ Destroyed" text and up / down motion. Selected: ring + thicker border. Level: the number on every badge. Locked during the attempt: lock icon |
| No sustained input | Every action is a single tap; no long-press anywhere. The only swipes scroll (picker strip; Stage lines block at large text) and never trigger an action |
| Motion and flashes | Reduce Motion and flash reduction columns in Transitions & Animations. The destruction vignette drops to 8% under flash reduction; the empty frame stays the main signal |
| No time pressure | Nothing is timed for the player. The 300 s session limit is renewed silently; the suspense beat is fixed and never asks for input |
| Audio independence | Every outcome is shown visually and in text; sounds and haptics only add to it |
| Safe areas | Root is a Safe Area Container |
| Screen reader (VoiceOver deferred post-launch) | Labels and focus order defined now. Focus order: Close → picker slots in strip order → odds → Enhance. Odds label: "Success {n} percent. Destroyed {m} percent." + ", high destruction risk" when badged. Results announced: "Success. {Name} is now plus {N}." / "Destroyed. {Name} plus {N} is gone." Overlays move focus to "Keep" (pattern) |

---

## Localization Considerations

All player-facing strings come from the UI string table (keys and final English copy: writer pass — Open Questions). Budget: +40% length over English.

| Element | Constraint | Priority |
|---|---|---|
| Odds labels ("Success" / "Destroyed") | ≤ 12 characters in English in a ~160pt column; may wrap to 2 lines; the number never wraps | **HIGH** |
| Prestige note | ≤ 40 characters in English; wraps to 2 lines; on screens < 704pt a 2-line note shrinks the item frame to 72pt | **HIGH** |
| Scroll line ("{Tier} scroll · {n} left" / no-scroll hint) | ≤ 28 characters in English in 200pt; the hint may wrap to 2 lines, taking space from the stage | **HIGH** |
| Rule footnote | ≤ 40 characters in English; wraps to 2 lines (the stage gives up 20pt) | **HIGH** |
| Enhance button | ≤ 12 characters in English; one line; never below 16pt | Medium |
| Item name + level line | Item names up to 2 lines, never truncated; `+N → +N+1` stays on the name's last line | Medium |
| Rules card, result cards, missed-result card, toasts | ≤ 60 characters per sentence in English; wrap freely | Medium |
| Numbers | Percentages through locale-aware format strings (e.g. "35 %" in French); `+N` and stat values are format strings with `{n}` placeholders, never concatenated | — |
| +9 broadcast text | Owned by the chat / announcement surface (UI-ENH-3), not this screen | — |

---

## Acceptance Criteria

Each criterion is verifiable by a tester without other documents. "Oldest supported iPhone" = iPhone SE 3rd gen (hud.md device table).

- [ ] **AC-ENHS-01 (performance)**: On the oldest supported iPhone, the screen is fully drawn — header, stage hint and picker strip — within 200 ms of `NPCInteractionOpened` arriving (the 180 ms open animation included).
- [ ] **AC-ENHS-02 (navigation)**: In town, the HUD "Enhance" button appears only within the NPC's interaction range. Tapping it, or tapping the NPC model, opens the screen with nothing selected. Close sends `CloseNPCInteraction` and returns to the HUD. Close cannot be tapped from Enhance until the result card is dismissed, except after the 10 s wait (AC-ENHS-12).
- [ ] **AC-ENHS-03 (first visit)**: A character's first open shows the rules card before the screen; "I understand" shows the screen. Reopening shows no card. A different character on the same device sees the card once.
- [ ] **AC-ENHS-04 (picker)**: With a bag holding an Iron Sword +2, an Iron Ring, a +10 helmet, a scroll stack and a potion, and an equipped weapon, the picker shows only the Iron Sword. Items appear in bag slot order.
- [ ] **AC-ENHS-05 (odds)**: Selecting a +0 item shows "Success 95%" and "Destroyed 5%" at the same size; a +6 item shows 35% / 65%. The ⚠ risk badge shows on a +4 item (35%) and not on a +3 item (20%).
- [ ] **AC-ENHS-06 (confirm flow)**: On a +3 item, one tap on Enhance sends exactly one `EnhancementAttemptRequest` (network log). On a +4 item, Enhance opens the risk overlay and nothing is sent until "Enhance" in the overlay; "Keep" sends nothing and keeps the selection.
- [ ] **AC-ENHS-07 (suspense beat)**: With a server answering in under 50 ms, the outcome does not appear until 1.0 s after the send. With an artificial 3 s delay, it appears when the result arrives.
- [ ] **AC-ENHS-08 (success)**: A success shows the gold flash, "▲ Success" and the card "Success! {Name} is now +{N}." until "Continue". The badge shows the new level in its band colour (gold from +4, white from +8). After Continue the same item stays selected and new odds appear.
- [ ] **AC-ENHS-09 (destruction)**: A destruction shows the screen-wide red vignette, "✕ Destroyed", an empty item frame and the card "Destroyed. {Name} +{N} is gone." until "Continue". After Continue the item is gone from the picker and nothing is selected.
- [ ] **AC-ENHS-10 (scroll pick)**: With Iron scroll stacks of 2 in bag slot 7 and 3 in slot 3, selecting an Iron item shows "Iron scroll · 5 left" and the request carries `scrollSlotIndex = 3`. With no Iron scroll: "No Iron scrolls. The Merchant sells them." and Enhance is disabled.
- [ ] **AC-ENHS-11 (session renewal)**: After the session is 240 s old, selecting an item sends `OpenNPCInteraction` before the preview request. A Confirm answered `RejectedNoNPCSession` re-opens the session and shows "Tap Enhance again."; no second `EnhancementAttemptRequest` is sent until the player taps again.
- [ ] **AC-ENHS-12 (slow server)**: With the result withheld, "Waiting for the server…" appears after 10 s, Close becomes tappable, and Enhance stays disabled. No second request is ever sent.
- [ ] **AC-ENHS-13 (missed result)**: The app is killed after sending; the server commits. At the next login, a success shows "While you were away: {Name} reached +{N}." and a destruction "… was destroyed." With a server crash before the commit, no card appears.
- [ ] **AC-ENHS-14 (rejections)**: Each code in "Server Answers → Player Feedback" shows its mapped text (or none), and the selection is cleared or kept as the table says.
- [ ] **AC-ENHS-15 (max level)**: After a success to +10, the item leaves the picker after Continue, and the stage reads "{Name} is at the maximum level, +10."
- [ ] **AC-ENHS-16 (no stray messages)**: Over a full run (open, 3 selections, 2 attempts, close), the network log shows only `OpenNPCInteraction`, `EnhancementPreviewRequest`, `EnhancementAttemptRequest` and `CloseNPCInteraction` — never `CancelEnhancement`.
- [ ] **AC-ENHS-17 (accessibility)**: On iPhone SE at 150% text, every interactive element is at least 44 × 44pt with at least 8pt to its neighbours, and no text is truncated: with a +6 weapon selected (gains line and prestige note shown), the lines under the item frame scroll to reveal every line, while the success odds, destruction odds, item frame and Enhance button stay fully visible. In greyscale, the risk badge, the outcome and the selection are still distinguishable. With Reduce Motion on: no particles, no slide, no pulse. With flash reduction on, the destruction vignette is at most 8% opacity.
- [ ] **AC-ENHS-18 (late result)**: With the result withheld, close the screen after the 10 s wait, then release the result: a card over the HUD shows the outcome text until "Continue". Repeat, but reopen the screen before releasing it: the outcome animation and result card play on the screen. In both cases, killing the app before "Continue" makes the "While you were away" card appear at the next login; after "Continue", it does not.
- [ ] **AC-ENHS-19 (preview timeout and renewal)**: With the preview reply withheld, the odds change from the spinner to "—" and "Connection issue — try again." appears after 10 s; reselecting the item sends a new preview. A preview answered `RejectedNoNPCSession` is followed by `OpenNPCInteraction` and the same preview again, with no toast.
- [ ] **AC-ENHS-20 (cards over the HUD wait)**: With the result withheld, close the screen after the 10 s wait, open the bag, then release the result: no card appears until the bag is closed. Repeat, but leave town before releasing it: no card appears in the field; it appears on the next town entry, once. With the result withheld, start an attempt, close after 10 s, and kill the server connection so no result arrives; reconnect into a field zone: the "While you were away" card appears only on the next town entry, and after "OK" it does not appear again. With the 10 s wait reached, at 150% text on iPhone SE with a +6 weapon selected, "Waiting for the server…" is visible without scrolling.

---

## Open Questions

| ID | Question | Owner | Gate |
|---|---|---|---|
| **OQ-ENHS-1** | **NPC interaction (gap C)**: how the client learns the Enhancement NPC's `npcId` and position, and the interaction range for the NPC tap and the HUD button. No world-interaction spec exists | technical-director / level-designer | **Blocking** — before the epic |
| **OQ-ENHS-2** | **Pure enhancement data on the client (gaps A, B)**: move the F-ENH-4 table, thresholds, `BonusPerLevel` and F-ENH-1/2 to Foundation? Shared with inventory-screen.md OQ-INVS-5. Until decided: odds "—" without a scroll, no gains line, no prestige note | technical-director | **Decide before the epic** |
| **OQ-ENHS-3** | **Writer pass**: string table keys and final English copy for every string in this spec | writer | **Blocking** — before implementation |
| **OQ-ENHS-4** | `design/ux/hud.md` amendment: contextual "Enhance" button (44pt, right-thumb area above Zone E, town only, in range) | ux-designer | **Done 2026-11-27** (hud.md "NPC Interaction Button", applied with approval) |
| **OQ-ENHS-5** | **Propagation of this spec's decisions**: enhancement-system.md VR-ENH-1 (gold success flash), VR-ENH-3 (badge colours), OQ-ENH-8 resolved here; art bible 7.4 (gold success flash, screen-wide destruction flash); Outcome Animation pattern labels; Item Slot pattern and inventory-screen.md badge colours; pattern deviations (spinner timeout, overlay only at ≥ 35%) | ux-designer | **Done 2026-11-27** (applied with approval; First-Use Rules Card added to the pattern library) |
| **OQ-ENHS-6** | `CancelEnhancement` is never sent (selection is client-only). Keep it in enhancement-system.md and the wire protocol, or remove it? | game-designer / network-programmer | Advisory |
| **OQ-ENHS-7** | Art bible 5.6 shows a gold edge-light from **+4** on any gear; enhancement-system.md CR-ENH-13 shows a glow only on **weapons** from **+7**. The prestige notes here follow the GDD | art-director | Advisory |
| **OQ-ENHS-8** | Rules-card flag stored on the device, keyed by character ID (reappears after a reinstall). Move to the server? | ux-designer | Advisory |
| **OQ-ENHS-9** | Provisional values to check in playtest: 240 s renewal point, 1.0 s suspense beat, 10 s "waiting" threshold | ux-designer | Advisory |
| **OQ-ENHS-10** | **No client bag cache** (shared with inventory-screen.md): the picker and scroll pick need it | network-programmer | **Blocking** — before the epic (shared) |
| **OQ-ENHS-11** | **No surface shows `ServerBroadcast_Enhancement9`** (UI-ENH-3, AR-ENH-4): the HUD chat panel shows only in party mode, and hud.md has no system-announcement element (hud.md OQ-UX-HUD-8) | ux-designer | Blocks the +9 broadcast display only |

**Resolved here:** OQ-ENH-8 (missed result: client-side "While you were away" card, no server change).
