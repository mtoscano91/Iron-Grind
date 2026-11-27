# UX Spec: NPC Shop (Merchant)

> **Status**: Approved (lean re-review 2026-11-27: 0 blocking, 2 advisory — both applied same day. First `/ux-review` 2026-11-27: NEEDS REVISION, 3 blocking + 8 advisory — all applied same day). Pre-epic gates: OQ-SHOP-1, OQ-SHOP-2, OQ-SHOP-3, OQ-SHOP-4
> **Author**: Manuel Toscano + ux-designer
> **Last Updated**: 2026-11-27
> **Journey Phase(s)**: Unknown — no `design/player-journey.md`. Assumed: the "return to town" step of the core loop — sell the session's loot, then buy scrolls before the Enhancement NPC (npc-shop.md Overview, "the ritual stop between grinding and gambling").
> **Platform Target**: iOS (primary), Android later — touch only, landscape, safe areas (technical-preferences.md)
> **Template**: UX Spec

---

## Purpose & Player Need

The player arrives wanting to **turn the session's loot into gold, then turn gold into the next enhancement attempts (scrolls) and the next farming session's sustain (potions).** A visit has two beats, in this order (npc-shop.md Player Fantasy):

1. **Sell-off: an accounting, not a decision.** Clear out vendor trash and off-tier gear, and watch the gold total rise. The screen makes selling fast: a whole stack sells by default, and each sale shows the exact gold credited.
2. **Buy: the commitment.** With the final balance known, the player picks a scroll tier and a quantity. Before tapping Buy, the screen shows everything the decision needs (user decisions 2026-11-27):
   - the price per unit and the total for the chosen quantity, live
   - the gold balance, and how many units that balance can buy
   - **how many of that item the player already carries** ("You have 3")
   - **which scroll tiers match gear the player can enhance**, equipped or in the bag ("Fits your gear" on the Iron scroll row; the row label names the tier). Only gear a scroll can actually be used on counts: not a Ring or Necklace, `IsUpgradeable`, below +10 (the enhancement-system.md UI-ENH-7 eligibility, minus the "in the bag, unlocked" part). This is a statement of fact, not a recommendation. Every tier stays listed in the same order and at the same weight.
   - for scrolls, that the purchase **cannot be refunded** (CR-SHOP-11)

The screen earns trust by refusing to manipulate. It has no sale banners, no "popular" badges and no highlighted tier, and stock is always infinite. Prices are the prices. The calm is deliberate: it sets up the Enhancement NPC as the dangerous room (npc-shop.md Player Fantasy).

If the screen did not exist or were hard to use, the grind would have no exit. Gold would pile up without becoming enhancement attempts, which breaks **Earned Power**. A wrong-tier scroll bought by mistake can't be refunded, and that reads as a trap, which is the opposite of the shop's whole tone.

---

## Player Context on Arrival

| Visit type | When | Before arriving | Emotional state |
|---|---|---|---|
| **First visit** | First return to town, with some Bronze drops and starting gold | Farming the beginner zone | Curious, and doesn't yet know what scrolls are for. The tier hint ("Fits your gear" on the Bronze scroll row) and the scroll description point the way, so no tutorial card is needed |
| **Typical (end of session)** | After a farming session, bag full or nearly full | Farming, then walking into the town hub | Tired and satisfied, doing the accounting. Wants the sell-off over in a few taps, then a calm buy decision |
| **Potion restock** | Mid-session, potions low | Combat, then a trip back to town | Hurried. Buys only; wants potions in two taps and to leave |
| **Back from the Enhancement NPC** | In the middle of a run: out of scrolls, or just lost an item | The Enhancement screen ("No {tier} scrolls. The Merchant sells them.") | Keyed up after successes, or wary after a loss. Buys only, one scroll tier |
| **Bag full** | The HUD bag button shows "FULL" and loot is waiting on the ground | Farming | Mildly urgent. Wants slots freed fast |

Arrival is always **voluntary**: the player taps the Merchant or the HUD "Shop" button in the town hub. The game never opens this screen by itself. The town hub is a safe zone (CR-SHOP-4 rule 7), so nothing in the world needs watching while the screen is open.

**Opening tab** (user decision 2026-11-27; refines CR-SHOP-3 step 4): the screen opens on **Sell** when the bag holds at least one unlocked item with `SellPriceGold > 0`, and on **Buy** otherwise. Sell-first stays the rule for the typical visit, and buy-only visits (restock, back from enhancement, first visit with nothing to sell) don't land on an empty tab. *Applied to npc-shop.md CR-SHOP-3 step 4 (2026-11-27, OQ-SHOP-6).*

---

## Navigation Position

**Town hub world → Merchant (NPC) → NPC Shop screen (full screen, Buy and Sell tabs).** It is a context-dependent destination. It opens only through the Merchant in the town hub (CR-SHOP-1, CR-SHOP-3 step 2), never from the inventory screen, the Enhancement screen or the HUD bag. There is no alternate path.

These screens are separate from this one, and none of them can open it: the Enhancement screen (its "The Merchant sells them" hint is text only, with no button), the Inventory screen (shows the bag, has no Sell; inventory-screen.md), and the HUD (shows gold; it updates from the same `GoldSyncEvent`). Opening the shop ends any Enhancement NPC session (CR-SHOP-3 step 3). In practice the player has already closed that screen to reach the Merchant.

---

## Entry & Exit Points

| Entry Source | Trigger | Player carries this context |
|---|---|---|
| Merchant in the town hub | Tap on the NPC model, **or** tap on the HUD **"Shop"** button (hud.md NPC Interaction Button, shown while within the interaction range of the Merchant) | Nothing is selected. The client sends `OpenNPCInteraction(shopNpcId)` and opens the screen on `NPCInteractionOpened`, on the Sell or Buy tab (Player Context, "Opening tab") |

| Exit Destination | Trigger | Notes |
|---|---|---|
| Town hub world (HUD) | Close (top-right, 44pt) | Sends `CloseNPCInteraction`. **Disabled while a Buy or Sell is waiting for its result** (user decision 2026-11-27), re-enabled 10 s after sending if no answer has come. Selection and tab are not kept |
| Town hub world (HUD) | `OpenNPCInteraction` rejected (`RejectedNotInTownHub`), at open or at renewal | Toast: "You need to be in town to trade." |
| Login / connection screens | Disconnect, session end, zone transfer | The screen closes. A purchase cut off between the gold debit and the item grant is refunded by the server at reconnect (ADR-001 reconciliation); the gold and bag shown after reconnect are the truth |
| (stays open) | App backgrounded, then resumed | Tab and selection kept. The session is renewed before the next request if needed. Selector maxima are recalculated from the cached balance and bag |

**Session renewal** (same rule as enhancement-screen.md): the server ends the NPC session 300 s after it opens, whatever the player is doing (CR-SHOP-4). The client re-sends `OpenNPCInteraction(shopNpcId)` when the session is older than **240 s** (provisional), before its next `BuyRequest` or `SellRequest`. A new open restarts the 300 s (AC-NS-35). If a Buy or Sell still comes back `RejectedNoNPCSession`, the client re-opens the session and **re-sends the same request once, with a new `requestId`** (user decision 2026-11-27). This is safe: the session check runs before any gold moves (CR-SHOP-5 step 9a, CR-SHOP-7 step 15a). The player sees only a longer spinner. If re-opening fails, the "need to be in town" exit applies. A second `RejectedNoNPCSession` shows "Connection issue — try again." **Renewal and re-send happen only while this screen is open** (next paragraph).

**Answers that arrive after Close** (`/ux-review` B1, 2026-11-27): once `CloseNPCInteraction` has been sent, the client **never** renews the session and **never** re-sends a request for this screen — a late `RejectedNoNPCSession` is dropped. Otherwise a late answer could re-open the shop session after the player left, which would also end an Enhancement NPC session opened in the meantime (CR-SHOP-3 step 3). Late answers change nothing on screen except through the data they always bring: gold and bag update from `GoldSyncEvent` / `InventorySlotUpdate` on the HUD and in the bag. A late **success** also shows one HUD toast — "Bought {qty} × {Name}." / "Sold for +☿ {goldEarned}." — so the player learns what the gold did. A late **rejection** shows nothing (nothing changed).

**HUD amendment** (applied to `design/ux/hud.md` 2026-11-27, OQ-SHOP-6): the NPC Interaction Button's label for the Merchant is **"Shop"**, accessibility label "Shop — talk to the Merchant".

---

## Layout Specification

### Information Hierarchy

Ranked (user-approved 2026-11-27):

- **Both tabs:** gold balance (always visible, npc-shop.md UI Requirements), tab switcher, Close.
- **Sell tab:** 1. the bag (all 20 slots, sellable items tappable) → 2. the selected sale: item, quantity, **total gold for this sale**, "(Base price only)" for enhanced gear → 3. Sell.
- **Buy tab:** 1. the catalog (Scrolls, then Potions; price, "You have N", tier hint) → 2. the selected purchase: quantity, **total cost**, how many the balance can buy → 3. Buy.

### Layout Zones

Option A, "content + deal panel" (user decision 2026-11-27). Full screen over the town, inside the Safe Area Container, 8pt outer margin. Both tabs share one shape; only the content column and the panel's contents change.

| Zone | Position | Size | Content |
|---|---|---|---|
| **H — Header** | Top, full width | 44pt | Tab switcher (left), gold (right), Close |
| **L — Content column** | Left, below H | Bag width: 5 × 56pt + 4 × 8pt = **312pt** (64pt cells, 352pt, when the safe width is ≥ 704pt **and** the safe height is ≥ 372pt — same breakpoint as inventory-screen.md; `/ux-review` A3: an 844 × 390 iPhone has a 369pt safe height and keeps 56pt cells) | Sell: the bag grid. Buy: the catalog list (scrolls vertically). A 32pt footer under both: "Bag 17 / 20" |
| **D — Deal panel** | Right, below H, remaining width | SE: 651 − 312 − 12 = **327pt** | Selected item, price, stepper, total, action button pinned to the bottom (under the right thumb) |

Fit check, iPhone SE (375pt tall): 8 + 44 + 248 (4 × 56 + 3 × 8) + 32 footer + 8 + 35 spare = 375. With 64pt cells: 8 + 44 + 280 + 32 + 8 = 372pt, hence the safe-height condition. Buy list on SE: 248pt shows a 28pt section header and about 3.4 rows of 64pt; the rest scrolls. Deal panel height 307pt; its content at 100% text is about 252pt (icon header 56, two info lines 40, stepper 52, total 24, affordability 20, Sell/Buy 44, gaps 16), so **no scrolling at 100%**. At larger text sizes the panel's content scrolls above the pinned button, which never moves (same rule as the Enhancement Stage).

### Component Inventory

| Zone | Component | Content | Interactive | Pattern |
|---|---|---|---|---|
| H | Tab switcher | "Sell" · "Buy", 44pt tall, ≥ 88pt wide each; the active tab underlined plus Bold (not colour alone) | Yes | Tabbed Panel |
| H | Gold | `☿ 1,234,567` (HUD format); updates on every `GoldSyncEvent` | No | — |
| H | Close | ✕, 44 × 44pt. Disabled while a Buy or Sell is in flight (≤ 10 s) | Yes | — |
| L (Sell) | Bag grid | All 20 slots in slot order (user decision 2026-11-27). Sellable: normal Item Slot. **Unsellable** (scrolls, `SellPriceGold = 0`): 40% dim, no tap. **Locked** (mid-enhancement): lock icon + dim, no tap. Empty: empty cell | Tap = select / deselect | Item Slot, Locked Item State |
| L (Buy) | Catalog list | Section headers "Enhancement Scrolls", "Potions" (28pt); 10 rows (AC-NS-30), 64pt each, catalog order | Tap = select | Scrollable Item List, Item Row |
| L (Buy) | Catalog row | 40pt icon · line 1 (16pt): row label + price `☿ 150` right-aligned · line 2 (16pt, Secondary Text): "You have 3"; scroll rows add " · Fits your gear" when the player owns gear that scroll can be used on (Purpose: not Ring / Necklace, `IsUpgradeable`, below +10; equipped or in the bag). **Row label** (`/ux-review` B2, user decision 2026-11-27): potions use their `DisplayName` ("HP Potion (Small)"); scrolls use a short string-table label — "Bronze scroll", "Iron scroll", "Steel scroll", "Dark Steel scroll" — because the full names (up to 29 characters) do not fit the ~178pt left for the name. The full `DisplayName` shows in the deal panel and the confirmation overlay | Yes | Item Row (two-line variant) |
| L | Footer | "Bag 17 / 20"; at 20 "FULL" (inventory-screen.md styling). On Buy it warns before a potion purchase fails | No | — |
| D | Empty hint | Sell: "Tap an item to sell it." + "Equipped gear must be unequipped to sell it." (`/ux-review` A8). Buy: "Choose an item to buy." | No | — |
| D | Item header | 48pt icon; name + `+N`; line 2 "{Tier} · {Slot}", "Potion" or "Enhancement scroll · {Tier}" | No | — |
| D (Sell) | Price line | "Sells for ☿ 45 each". Enhanced gear adds "(Base price only)" (CR-SHOP-9, AC-NS-41) | No | — |
| D (Buy) | Price + description | "☿ 150 each" · the Item Database description (one line, e.g. "Used at the Enhancement NPC on Iron gear.") | No | — |
| D | Quantity stepper | − / value / +, 44pt targets, hold-to-repeat (CR-SHOP-6 rule 12). **Sell**: starts at the whole stack, plus "1" and "All" shortcuts (user decision 2026-11-27); hidden for single items. **Buy**: starts at 1, no shortcut; range 1–`selectorMax` | Yes | Quantity Selector |
| D | Total line | Sell: "You get +☿ 90". Buy: "Total ☿ 300" | No | Quantity Selector (live total) |
| D (Buy) | Affordability line | "You can afford 8" (`selectorMax`, F-NS-4); at the cap: "Up to 99 per purchase"; at 0: "Not enough gold" | No | — |
| D | Action button | "Sell" / "Buy", full panel width, 44pt. Disabled: nothing selected, quantity 0, Buy with `selectorMax = 0`, or a request in flight (spinner) | Yes | Confirm Button with Spinner |
| Overlay | Scroll purchase confirmation | CR-SHOP-11: "Confirm Purchase" · "{Name} × {qty} — ☿ {total}. **This purchase cannot be refunded.**" ({Name} = full `DisplayName`) · "Confirm" / "Cancel". "Confirm" uses the **normal primary button style, not the Danger style**: the purchase is final but not destructive (`/ux-review` A7) | Yes | Destructive Confirmation Overlay (non-destructive confirm style) |
| Screen | Messages | Rejections, connection issues | No | Toast Notification |

**Sell price visibility in the grid:** the per-unit price is shown in the deal panel, not on each cell. The 56pt cells already carry icon, quantity and `+N` badges, and price text on 20 cells would be unreadable. The price is one tap away and always shown before Sell.

**Deviations from npc-shop.md** (recorded 2026-11-27; applied to the GDD the same day, OQ-SHOP-6):

| npc-shop.md | This spec | Why |
|---|---|---|
| CR-SHOP-7 rule 14: scrolls never appear in the Sell tab | Whole bag shown; unsellable items dimmed, not tappable | User decision: items stay where the player expects them; bag grid reused unchanged |
| UI Requirements: each Sell slot shows its per-unit sell price | Price in the deal panel only | Unreadable on 56pt cells |
| CR-SHOP-8: − / + only | Sell adds "1" / "All" shortcuts; Buy has none | User decision: fast partial/full sells; no one-tap "spend everything" on Buy |

### ASCII Wireframe

iPhone SE (667 × 375pt). **Sell tab** — Iron Helm +3 selected; a stack of 5 HP potions, an Iron scroll (dimmed), an item locked mid-enhancement:

```
┌───────────────────────────────────────────────────────────────────┐
│ [ SELL ]   Buy                                  ☿ 1,234,567  [✕]  │
├────────────────────────────────┬──────────────────────────────────┤
│ [Swd][x5 ][░Sc░][   ][▣Hl]     │ [ICON] Iron Helm  +3             │
│ [   ][🔒 ][Rng ][x12][   ]     │        Iron · Helmet             │
│ [Bts][   ][    ][   ][   ]     │ Sells for ☿ 45 each              │
│ [   ][   ][    ][   ][   ]     │ (Base price only)                │
│                                │                                  │
│                                │ You get +☿ 45                    │
│ Bag 17 / 20                    │ [             SELL             ] │
└────────────────────────────────┴──────────────────────────────────┘
 ▣ = selected   ░Sc░ = scroll, dimmed (unsellable)   🔒 = locked
 Single item → no stepper. A stack shows: [1] [−]  5  [+] [All]
```

**Buy tab** — Iron Enhancement Scroll selected, quantity 2:

```
┌───────────────────────────────────────────────────────────────────┐
│  Sell   [ BUY ]                                 ☿ 1,234,567  [✕]  │
├────────────────────────────────┬──────────────────────────────────┤
│ ENHANCEMENT SCROLLS            │ [ICON] Iron Enhancement Scroll   │
│ [i] Bronze scroll        ☿ 90  │        Enhancement scroll · Iron │
│     You have 0                 │ ☿ 150 each                       │
│ [i]▣Iron scroll         ☿ 150  │ Used at the Enhancement NPC …    │
│     You have 3 · Fits your gear│ [−]           2            [+]   │
│ [i] Steel scroll        ☿ 230  │ Total ☿ 300                      │
│     You have 0                 │ You can afford 8                 │
│ Bag 17 / 20               ⌄    │ [             BUY              ] │
└────────────────────────────────┴──────────────────────────────────┘
 ⌄ = the list scrolls (Dark Steel, then POTIONS). Rows are 64pt; ASCII
 rows are compressed. Row line 2 in full: "You have 3 · Fits your gear"
 (16pt, 27 characters; ~31 fit in the ~256pt beside the icon)
```

---

## States & Variants

| State / Variant | Trigger | What Changes |
|---|---|---|
| **Opening** | Merchant or HUD "Shop" tapped | Spinner on the HUD button. The screen opens on `NPCInteractionOpened`. Rejection gives the "need to be in town" toast and no screen |
| **Default, Sell** | Opened with a sellable item in the bag | Bag grid; deal panel shows "Tap an item to sell it." |
| **Default, Buy** | Opened with nothing sellable, or Buy tapped | Catalog list; deal panel shows "Choose an item to buy." |
| **Nothing to sell** | Sell tab with no unlocked item where `SellPriceGold > 0` (empty bag, only scrolls, or all locked) | Grid as usual (dimmed or empty). Panel: "Nothing here to sell." Sell disabled |
| **Selected (Sell)** | Sellable slot tapped | Panel shows the item, price, stepper (stacks only, starting at the whole stack), "You get +☿ N", Sell enabled |
| **Selected (Buy)** | Catalog row tapped | Panel shows the item, price, description, stepper at 1, total, affordability line. Buy enabled if `selectorMax ≥ 1` |
| **Can't afford** | Buy selection with `selectorMax = 0` | Stepper disabled at 1; affordability line "Not enough gold"; Buy disabled. The row stays selectable (prices are always visible) |
| **Bag space warning** | Buy selection whose quantity can't fit the bag (client check: free slots plus room in partial stacks of the same item vs `StackLimit`) | Line in the panel: "⚠ Not enough bag space for {qty}." **Buy stays enabled** (user decision 2026-11-27). The server is the gate and refunds on failure |
| **Scroll confirm** | Buy tapped on a scroll (`SellPriceGold = 0`) | Destructive Confirmation Overlay (CR-SHOP-11). Cancel keeps the selection and quantity (AC-NS-40); Confirm sends |
| **In flight** | `BuyRequest` / `SellRequest` sent | Action button shows a spinner and is disabled; stepper, tabs, grid, list and Close disabled. No optimistic change to gold or bag (UI Requirements) |
| **No answer after 10 s** | No result or rejection 10 s after sending | "Connection issue — the result will show when it arrives." Close, both tabs, the grid, the list and the stepper re-enable (`/ux-review` A5). **The action button of the pending kind stays disabled until its answer arrives** — Buy while a Buy is pending, Sell while a Sell is pending (same deviation as enhancement-screen.md): a second tap would send a new `requestId` and could buy twice. The other kind works (a Sell while a Buy is pending cannot duplicate the Buy). A disconnect closes the screen (Entry & Exit) |
| **Answer after Close** | `BuyResult` / `SellResult` / `Rejected*` arriving after `CloseNPCInteraction` | No renewal, no re-send. A success shows one HUD toast ("Bought {qty} × {Name}." / "Sold for +☿ {goldEarned}."); a rejection shows nothing. Gold and bag update from their own sync messages (Entry & Exit, "Answers that arrive after Close") |
| **Sold** | `SellResult` | Coin sound; gold cross-fades up with the "+☿" delta (Transitions); panel line "Sold for +☿ {goldEarned}" (3 s). Whole stack sold: selection clears. Part sold: same slot stays selected, stepper resets to the remaining stack |
| **Bought** | `BuyResult` | Chime; gold cross-fades down with the "−☿" delta (Transitions); panel line "Bought {qty} × {Name}" (3 s); the row's "You have N" and the affordability line update. Selection kept, **quantity back to 1** (a large purchase is never repeated by one more tap) |
| **Rejected** | A `Rejected*` message | Spinner stops; see the table below |
| **Session renewing** | Session older than 240 s, or `RejectedNoNPCSession` | Invisible: a longer spinner only (Entry & Exit) |
| **Bag or gold changed elsewhere** | `InventorySlotUpdate` / `GoldSyncEvent` while open (e.g. a party gold share; an enhancement lock ending) | Grid, "You have N", affordability and the selected sale update in place. A selected Sell slot that changed item or became locked deselects. **If the new `selectorMax` is below the chosen Buy quantity, the quantity drops to `selectorMax`** (to 1 with Buy disabled at 0), the same correction CR-SHOP-6 rule 13 makes after a rejection (`/ux-review` A4). A Sell quantity above a shrunken stack drops to the new stack size |

### Server Answers → Player Feedback

| Answer | When | Player sees |
|---|---|---|
| `RejectedInsufficientFunds` | Stale balance | Low tone; Buy button shakes (Shake Feedback); total turns red for 1 s; stepper jumps to the new `selectorMax` from the `GoldSyncEvent` (CR-SHOP-6 rule 13). Toast "Not enough gold." |
| `RejectedInventoryFull` | No room after the debit (refunded) | Toast: "Your bag is full. No gold was spent." |
| `RejectedItemMismatch` / `RejectedSlotLocked` | The slot changed or got locked after selection | Toast: "That item changed. Check your bag." Selection clears |
| `RejectedNoNPCSession` | Session expired | Silent renew and re-send once; a second one gives "Connection issue — try again." |
| `RejectedRateLimited` | Over 10 requests/s | Toast: "Too fast — try again." |
| `RejectedInvalidQuantity` / `RejectedItemNotInCatalog` / `RejectedInvalidSlot` / `RejectedUnsellable` | Client bug or stale data only (the UI prevents them) | Toast: "Something went wrong — try again." Logged with the code |
| `RejectedNotInTownHub` | At open or renewal | Screen closes; toast "You need to be in town to trade." |

**Gold cap on Sell**: when `goldEarned` is lower than price × quantity (the pouch is at the cap), the line reads "Sold for +☿ {goldEarned}" with the real amount (npc-shop.md Edge Cases, "honest feedback"). The HUD "Gold pouch is full" toast fires on its own.

### Deviations from the Pattern Library (recorded 2026-11-27)

| Pattern | This spec | Why |
|---|---|---|
| Confirm Button with Spinner: "re-enables only on server response" | Close, tabs, grid/list and stepper re-enable after 10 s; the pending kind's action button stays disabled until its answer | Same as enhancement-screen.md: the player can leave, but can't send a second request that might buy twice |

---

## Interaction Map

Input: touch only (technical-preferences.md); no gamepad, no hover. Every tap target is at least 44 × 44pt with 8pt spacing. Audio cue names are placeholders for the Audio System. Haptics use the iOS standard generators and respect the system haptics setting.

| Component | Action | Immediate Feedback | Outcome |
|---|---|---|---|
| HUD "Shop" button / Merchant model | Tap | Button spinner (or the NPC highlight); light haptic; open sound (cloth / wood, npc-shop.md V/A) | `OpenNPCInteraction(shopNpcId)`; the screen opens on `NPCInteractionOpened`, on Sell or Buy (Player Context) |
| Tab "Sell" / "Buy" | Tap | Underline + Bold move; light selection haptic | Switches the content column and panel. **Each tab keeps its own selection** while the screen is open. Disabled while in flight (until the 10 s wait) |
| Bag slot, sellable (Sell) | Tap | Selection ring; light selection haptic | Selects; panel fills; stepper at the whole stack. Nothing sent |
| Bag slot, selected | Tap | Ring removed | Deselects; panel hint. Nothing sent |
| Bag slot, dimmed (scroll) / locked / empty | Tap | — | Nothing (not tappable) |
| Catalog row | Tap | Row highlight; light selection haptic | Selects; panel fills; quantity 1. Nothing sent |
| Catalog row, selected | Tap | — | Stays selected (Buy always needs a selection) |
| Catalog list | Vertical swipe | Scrolls (iOS momentum) | None. A swipe that starts on a row never selects it |
| Stepper − / + | Tap | Value changes; total updates live; light tick haptic | Quantity ±1. At the bound the button is disabled (greyed) |
| Stepper − / + | Hold | After 500 ms repeats at 3/s; after 1,500 ms at 10/s (CR-SHOP-6 rule 12); no haptic during repeat | Stops at the bound or on release |
| Stepper "1" / "All" (Sell, stacks only) | Tap | Value jumps; light tick | Quantity 1 / the whole stack |
| Sell | Tap | Button spinner; everything else disabled | `SellRequest(requestId, slotIndex, itemId, quantity)` (renewing the session first if older than 240 s) |
| Buy (potion) | Tap | Button spinner | `BuyRequest(requestId, itemId, quantity)` |
| Buy (scroll) | Tap | Confirmation overlay opens | Nothing sent yet (AC-NS-39) |
| Scroll overlay: "Confirm" | Tap | Overlay closes; button spinner | `BuyRequest` as above |
| Scroll overlay: "Cancel" / backdrop | Tap | Overlay closes | Nothing sent; selection and quantity kept (AC-NS-40) |
| Deal panel content | Vertical swipe | Scrolls (only when it overflows, e.g. 150% text) | None |
| Close | Tap | Screen fades out (100 ms); close sound | `CloseNPCInteraction`; back to the HUD. Disabled in flight (≤ 10 s) |
| Gold, header, footer, panel text | Tap | — | Nothing (display only) |

Outcome haptics: Sold / Bought = iOS "success" notification haptic (light). Rejection = "warning" notification haptic.

---

## Events Fired

No analytics events at MVP (same decision as the other specs).

| Player Action | Event / Message | Payload | Persistent state? |
|---|---|---|---|
| Open (Merchant / HUD button); session renewal | `OpenNPCInteraction` | `shopNpcId` | No — server session flag only (300 s) |
| Sell | `SellRequest` | `requestId`, `slotIndex`, `itemId`, `quantity` | **Yes — economy.** Items removed, gold credited (CR-SHOP-7) |
| Buy (potion; scroll after Confirm) | `BuyRequest` | `requestId`, `itemId`, `quantity` | **Yes — economy.** Gold debited, items granted; `PendingPurchase` record (ADR-001) |
| Close | `CloseNPCInteraction` | — | No (fire-and-forget) |
| Select, deselect, tab, stepper, Cancel | None | — | No — client only |

`requestId`: a per-session counter (ADR-001). A silent re-send after `RejectedNoNPCSession` uses a **new** `requestId` (Entry & Exit). That is safe because the rejected request changed nothing.

---

## Transitions & Animations

Follows art bible 7.4 ("fast in, faster out") and the shop's tone: "no screen shake, no particle effects, no fanfare. The quiet exchange is the design" (npc-shop.md V/A). Durations are UI tuning values. The Reduce Motion column applies when the motion reduction setting is on (`design/accessibility-requirements.md`).

| Transition | Default | Reduce Motion |
|---|---|---|
| Screen open | 180 ms, ease-out cubic: slides up 24px and fades 0 → 1 (art bible "Panel open"; this is the GDD's "slides in from bottom edge"); open sound | 180 ms fade only |
| Screen close | 100 ms linear fade; close sound (npc-shop.md: "mirror of open"). No slide on close (art bible 7.4 overrides the GDD's "slides out") | Same |
| Tab switch | Content column and panel **cut** (art bible: screen transitions cut); the underline moves in 120 ms, ease-out | Underline jumps |
| Selection ring, row highlight, panel content | Instant | Instant |
| Button press | 80 ms scale to 0.94, 80 ms back | No scale |
| Stepper value, total, affordability | Instant (numbers don't lerp) | Instant |
| **Gold balance change** | The number cross-fades to the new value in 150 ms (GDD "numeric fade-through"); a delta label **"+☿ 45"** (Success Green) or **"−☿ 300"** (Primary Text) appears to the left of it, then fades after 1.5 s (user decision 2026-11-27). The sign carries the meaning, not the colour. No bounce, no flash | Number changes instantly; delta shown 1.5 s with no fade |
| "Sold for …" / "Bought …" panel line | 150 ms fade in, 3 s hold, 100 ms fade out | Appears / disappears with no fade |
| Slot changed by the server (sale, purchase, other) | Icon swaps instantly plus a 150 ms brightness flash (as in inventory-screen.md) | No flash |
| `RejectedInsufficientFunds` | Shake Feedback on Buy; total red for 1 s | No shake; total red for 1 s |
| Scroll confirmation overlay | Destructive Confirmation Overlay: fade + scale, 200 ms | Fade only |
| Toasts | Toast Notification pattern | The pattern's own Reduce Motion rule |

No looping animation anywhere on this screen.

**Deviation recorded:** npc-shop.md Visual/Audio says "window slides out" on close and "gold counter ticks". Art bible 7.4 wins (fade close; the number does not count). *Applied to npc-shop.md Visual/Audio Requirements (2026-11-27, OQ-SHOP-6).*

---

## Data Requirements

The screen owns no game state. Gold and the bag change only through server answers (no optimistic updates, npc-shop.md UI Requirements).

| Data | Source System | Read / Write | Notes |
|---|---|---|---|
| Gold balance | Currency System, `GoldSyncEvent` (client cache, same as the HUD) | Read | Drives the header, `selectorMax` (F-NS-4) and the affordability line. May be stale; the server is the gate |
| Bag: 20 slots (item, quantity, lock, enhancement level) | Inventory System, `InventoryFullSync` + `InventorySlotUpdate` (client bag view, as inventory-screen.md) | Read | Sell grid, "You have N", tier hint (bag part), bag-space warning, opening tab, footer "Bag 17 / 20" |
| Equipped gear tiers | Equipment System (client gear view, as inventory-screen.md) | Read | Tier hint (equipped part) |
| Item display data: name, icon, tier, `ItemCategory`, `SellPriceGold`, `StackLimit`, description, `ScrollData.TargetGearTier` | Item Database (Foundation, already on the client) | Read | Sell price and "(Base price only)" come from here; enhancement never changes sell price (CR-SHOP-9) |
| **Shop catalog: the 10 items, buy prices, order** | NPC Shop (`NpcShopCatalog` asset, `Assets/data/Shop/NpcShopCatalog.asset`) | Read | ⚠ **Gap A:** the catalog type and asset are server-only (`IronGrind.ServerLogic`). Proposed: move the pure catalog data type to Foundation so client and server load the same asset (the same proposal as enhancement-screen.md's `EnhancementConfig`). Alternative: send the catalog in `NPCInteractionOpened`. **Architecture decision — OQ-SHOP-1** |
| `QUANTITY_SELECTOR_CAP` (99) | NPC Shop tuning knob | Read | Must be shared with the server like the catalog (Gap A) |
| Merchant `shopNpcId`, world position, interaction range | Town hub / NPC data | Read | ⚠ **Gap B:** same gap as enhancement-screen.md OQ-ENHS-1 (NPC id, position, range); the server doesn't check `npcId` at open today |
| Session age (for the 240 s renewal) | Client, from the `NPCInteractionOpened` arrival time | Client-only | Not game state |
| `requestId` counter | Client, per session (ADR-001) | Client-only | — |
| Buy / Sell | NPC Shop server (`BuyRequest`, `SellRequest`) | **Write (economy)** | Server-authoritative; ADR-001 `PendingPurchase` + dedup. The UI sends intent only |
| Results / rejections | `BuyResult`, `SellResult`, `Rejected*` (`0xE180`–`0xE18D`) | Read | Codecs exist in Foundation (`src/Foundation/Networking/WireProtocol`) |

---

## Accessibility

Tier: **Standard** (`design/accessibility-requirements.md`, committed).

| Requirement | How this screen meets it |
|---|---|
| Touch targets ≥ 44 × 44pt | Bag cells 56pt; catalog rows 64pt tall, full column width; tabs 44 × ≥ 88pt; stepper −, +, "1", "All" 44pt; Sell / Buy full panel width × 44pt; Close 44pt; overlay buttons 44pt tall |
| Touch target spacing ≥ 8pt | 8pt bag gutters; rows separated by 1pt dividers but each row's target is the whole row with no gap between targets of different meaning; 12pt between content column and panel; 8pt between stepper buttons and between overlay buttons |
| Minimum text size (16pt body, 14pt values) | Item name 18pt bold; prices, totals, panel lines 16pt; row line 2 ("You have N · Fits your gear") 16pt (`/ux-review` A6: it is menu body text); badges 14pt bold on the dark plate; gold 16pt |
| Text size adjustment (100 / 125 / 150%) | All text scales. Catalog rows grow in height (line 2 may wrap) and the list scrolls. The deal panel content scrolls above the pinned Sell / Buy button, which never moves (Layout). Badges cap at 125%. Tab labels stay on one line (Localization) |
| Contrast ≥ 4.5:1 body / 3:1 large | Text is Primary / Secondary Text on Panel Dark. The "+☿" delta in Success Green is paired with its sign; red for the total under `RejectedInsufficientFunds` is a 1 s accent next to the toast "Not enough gold." Dimmed (unsellable) cells are decorative state, not text |
| No colour-only information | Active tab: underline + Bold. Selected: ring + thicker border. Unsellable: dim, no tap, and the deal panel never offers it. Locked: lock icon. Bag full: the word "FULL". Gold delta: the sign. Warnings: ⚠ + text |
| No sustained input | Every action is a tap. Hold-to-repeat on the stepper is optional: every value can be reached by taps. **Advisory:** buying 99 potions by taps alone takes 98 taps. The user chose no Max on Buy, so this is accepted for MVP and logged as OQ-SHOP-5 |
| Motion and flashes | Reduce Motion column in Transitions & Animations; no flashes beyond the 150 ms slot brightness flash (removed under Reduce Motion) |
| No time pressure | Nothing is timed for the player; the 300 s session limit renews silently |
| Audio independence | Every result is shown as text (panel line, toast) and in the gold value; sounds and haptics only add to it |
| Safe areas | Root is a Safe Area Container |
| Screen reader (VoiceOver deferred post-launch) | Labels and focus order defined now. Focus order: tabs → Close → content (grid in slot order / list in catalog order) → deal panel (top to bottom) → action button. Bag cell: "{Name}, {quantity}, plus {N}, sells for {price} each" / "…, can't be sold" / "…, locked, being enhanced". Row: "{full DisplayName}, {price} gold, you have {N}[, fits your gear]" (the full name, not the short scroll label). Stepper: adjustable element, "Quantity, {n}". Results announced: "Sold for {n} gold." / "Bought {qty} {Name}." The scroll overlay moves focus to "Cancel" (pattern) |

---

## Localization Considerations

All player-facing strings come from the UI string table (keys and final English copy: writer pass, OQ-SHOP-3). Budget: +40% length over English.

| Element | Constraint | Priority |
|---|---|---|
| Tab labels ("Sell" / "Buy") | ≤ 8 characters in English; one line in ≥ 88pt; the tab grows (up to 140pt) before the text shrinks; never below 16pt | **HIGH** |
| Catalog row line 1 (row label + price) | Row label ≤ 20 characters in English (about 22 fit at 16pt in the ~178pt beside the icon and the ~70pt price; the longest today: "HP Potion (Medium)", 18; "Dark Steel scroll", 17); the scroll labels are their own string-table keys (`/ux-review` B2); a longer name wraps to 2 lines (the row grows), never truncated; the price never wraps | **HIGH** |
| Catalog row line 2 ("You have N · Fits your gear") | ≤ 28 characters in English (31 fit at 16pt in ~256pt); at +40% or larger text it wraps and the row grows | **HIGH** |
| Sell / Buy button | ≤ 10 characters in English; one line; never below 16pt | Medium |
| Panel lines ("Sells for ☿ 45 each", "(Base price only)", "You can afford 8", "⚠ Not enough bag space for 20.") | ≤ 32 characters in English in 327pt; wrap to 2 lines; the panel scrolls above the pinned button | Medium |
| Scroll confirmation overlay | Body ≤ 80 characters in English plus the item name; wraps freely | Medium |
| Toasts, empty hints | ≤ 60 characters per sentence; wrap freely | Medium |
| Numbers and currency | Prices, totals and gold through the same locale-aware number format as the HUD (`☿ 1,234,567` / `☿ 1.234.567`); "+☿ 45" / "−☿ 300" and "{qty} × {Name}" are format strings with placeholders, never concatenated | — |
| Item names and descriptions | Item Database `DisplayName` / `Description` (localized there, not in this screen's table) | — |

---

## Acceptance Criteria

Each criterion is verifiable by a tester without other documents. "Oldest supported iPhone" = iPhone SE 3rd gen (hud.md device table).

- [ ] **AC-SHOP-01 (performance)**: On the oldest supported iPhone, the screen (header, content column, deal panel hint) is fully drawn within 200 ms of `NPCInteractionOpened` arriving (180 ms open animation included). Switching tabs redraws within one frame.
- [ ] **AC-SHOP-02 (navigation)**: In town, the HUD "Shop" button appears only within the Merchant's interaction range. Tapping it, or the Merchant model, opens the screen with nothing selected. Close sends `CloseNPCInteraction` and returns to the HUD.
- [ ] **AC-SHOP-03 (opening tab)**: With an unlocked sword in the bag, the screen opens on Sell. With a bag holding only scrolls and a locked item, it opens on Buy. With an empty bag, it opens on Buy.
- [ ] **AC-SHOP-04 (sell grid)**: The Sell grid shows all 20 slots in bag order. A scroll is dimmed and tapping it does nothing; an item mid-enhancement shows a lock and tapping it does nothing; a sword is selectable.
- [ ] **AC-SHOP-05 (sell flow)**: Selecting a stack of 12 Small HP potions shows the stepper at 12 and "You get +☿ 24". "1" sets 1 (+☿ 2), "All" sets 12. Tapping Sell at 5 sends one `SellRequest` with quantity 5; on `SellResult` the gold shows "+☿ 10" beside it, the panel shows "Sold for +☿ 10", and the same slot stays selected with the stepper at 7. Selling all 12 clears the selection.
- [ ] **AC-SHOP-06 (enhanced gear price)**: A +7 Iron Sword shows "Sells for ☿ 30 each" and "(Base price only)", the same price as a +0 Iron Sword.
- [ ] **AC-SHOP-07 (buy list)**: The Buy tab lists exactly 10 items, under the headers "Enhancement Scrolls" (Bronze, Iron, Steel, Dark Steel) then "Potions" (HP and MP, Small / Medium / Large). No equipment. Each row shows its price and "You have N" matching the bag. With an Iron sword equipped and Bronze boots in the bag, only the "Iron scroll" and "Bronze scroll" rows show "Fits your gear". With only an Iron Ring and a +10 Steel sword, no row shows it. Scroll rows read "Bronze scroll", "Iron scroll", "Steel scroll", "Dark Steel scroll"; selecting one shows its full name in the deal panel.
- [ ] **AC-SHOP-08 (selector max)**: With ☿ 1,000, the Dark Steel scroll's + stops at 2 and the panel shows "You can afford 2". With ☿ 50,000, Small HP potion's + stops at 99 ("Up to 99 per purchase"). With ☿ 2, Small HP potion shows "Not enough gold" and Buy is disabled. Starting at 1 with ☿ 50,000, holding + for 2.5 s reaches at least 12 (1 on press, about 3 between 0.5 s and 1.5 s, about 5 per half-second after 1.5 s). The 99 cap is reached by holding, never passed.
- [ ] **AC-SHOP-09 (scroll confirm)**: Tapping Buy on 2 Iron scrolls opens "Confirm Purchase · Iron Enhancement Scroll × 2 — ☿ 300. This purchase cannot be refunded." with nothing sent (network log). Cancel sends nothing and keeps the scroll selected at 2. Confirm sends one `BuyRequest`. Buying potions sends at once with no overlay.
- [ ] **AC-SHOP-10 (buy result)**: After `BuyResult` the gold cross-fades to the new value with "−☿ 300" beside it, "You have N" on the row rises by the quantity, the panel shows "Bought 2 × Iron Enhancement Scroll", and the stepper is back to 1. Gold never changes before `BuyResult` arrives.
- [ ] **AC-SHOP-11 (in flight and slow server)**: After tapping Sell or Buy, the button shows a spinner and tabs, stepper, grid/list and Close are disabled. With the answer withheld, Close, tabs, grid/list and stepper re-enable after 10 s with "Connection issue — the result will show when it arrives."; the action button of the pending kind stays disabled, and no second request of that kind is ever sent.
- [ ] **AC-SHOP-12 (session renewal)**: When the session is 240 s old, Sell or Buy sends `OpenNPCInteraction` before the request. A request answered `RejectedNoNPCSession` is followed by `OpenNPCInteraction` and the same request once more with a new `requestId`, with no toast; a second `RejectedNoNPCSession` shows "Connection issue — try again."
- [ ] **AC-SHOP-13 (rejections)**: Each answer in "Server Answers → Player Feedback" shows its mapped text and effects. For `RejectedInsufficientFunds` the Buy button shakes, the total is red for 1 s, and the stepper moves to the new maximum. For `RejectedInventoryFull` the toast reads "Your bag is full. No gold was spent." and the gold value is unchanged.
- [ ] **AC-SHOP-14 (bag space warning)**: With 0 free slots and no partial stack of Small HP potions, selecting Small HP potion shows "⚠ Not enough bag space for 1." and Buy stays enabled. With one Small HP stack at 98/99 and 0 free slots, quantity 1 shows no warning and quantity 2 shows the warning.
- [ ] **AC-SHOP-15 (gold cap)**: With gold at ☿ 9,999,990 (GOLD_CAP ☿ 9,999,999), selling an Iron Sword worth ☿ 30 shows "Sold for +☿ 9" and the gold reads ☿ 9,999,999.
- [ ] **AC-SHOP-16 (accessibility)**: On iPhone SE at 150% text, every interactive element is at least 44 × 44pt with at least 8pt to its neighbours, no text is truncated, the deal panel scrolls while Sell / Buy stays in view, and the tab labels stay on one line. In greyscale the active tab, selection, lock, unsellable state and gold delta are still distinguishable. With Reduce Motion on, no slide, no shake, no fades on the gold value.
- [ ] **AC-SHOP-17 (answer after Close)**: Withhold the answer to a Buy of 2 Iron scrolls; after 10 s tap Close, then release a `BuyResult`: the HUD shows one toast "Bought 2 × Iron Enhancement Scroll." and the HUD gold drops by ☿ 300. Repeat but release `RejectedNoNPCSession` instead: no toast, and the network log shows **no** `OpenNPCInteraction` and no second `BuyRequest` after the `CloseNPCInteraction`. Repeat, opening the Enhancement NPC before releasing it: its session is not ended (an attempt confirmed next is accepted).
- [ ] **AC-SHOP-18 (pending kind only)**: Withhold the answer to a Buy; after 10 s, switch to Sell: a sellable item can be selected and sold, while back on Buy the Buy button is still disabled until the Buy answer arrives.
- [ ] **AC-SHOP-19 (gold drops while selected)**: With ☿ 1,000, select the Iron scroll at quantity 6; inject a `GoldSyncEvent` lowering gold to ☿ 400: the quantity drops to 2 and "You can afford 2" shows. Lower it to ☿ 100: quantity 1, "Not enough gold", Buy disabled.

---

## Open Questions

| ID | Question | Owner | Gate |
|---|---|---|---|
| **OQ-SHOP-1** | **Catalog on the client (Gap A)**: move the `NpcShopCatalog` data type (and `QUANTITY_SELECTOR_CAP`) to Foundation, or send the catalog in `NPCInteractionOpened`? | technical-director | **Blocking**, before the epic |
| **OQ-SHOP-2** | **Merchant id, position, interaction range (Gap B)**: shared with enhancement-screen.md OQ-ENHS-1; the server doesn't check `npcId` today | technical-director / level-designer | **Blocking**, before the epic (shared) |
| **OQ-SHOP-3** | **Writer pass**: string keys and final English copy | writer | **Blocking**, before implementation |
| **OQ-SHOP-4** | **No client bag cache** (shared with inventory-screen.md and OQ-ENHS-10) | network-programmer | **Blocking**, before the epic (shared) |
| **OQ-SHOP-5** | Buying 99 by taps alone takes 98 taps (no Max on Buy, user decision). Revisit after playtest | ux-designer | Advisory |
| **OQ-SHOP-6** | **Propagation of this spec's decisions**: npc-shop.md CR-SHOP-3 step 4 (opening tab), CR-SHOP-7 rule 14 + UI Requirements (whole bag, dimmed unsellable, price in panel; OQ-NS-2 resolved: slot order), CR-SHOP-8 ("1" / "All"), Visual/Audio (fade close, gold fade-through + delta); hud.md NPC Interaction Button label "Shop"; pattern library (Quantity Selector "1/All" shortcut variant; Item Slot "dimmed unsellable" state; NPC Shop in "Used In") | ux-designer | **Done 2026-11-27** (applied with approval; also AC-NS-41 reworded: "(Base price only)" in the deal panel) |
| **OQ-SHOP-7** | Provisional values to check in playtest: 240 s renewal, 10 s wait, 3 s result line, 1.5 s gold delta | ux-designer | Advisory |

**Resolved here:** OQ-NS-2 (Sell tab order: bag slot order, whole bag shown).
