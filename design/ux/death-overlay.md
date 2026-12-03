# UX Spec: Death Overlay

> **Status**: Approved (lean `/ux-review` 2026-11-27: APPROVED, 0 blocking + 3 advisory — applied). Implementation gated on OQ-DO-2 and OQ-DO-3
> **Author**: Manuel Toscano + Claude Code (ux-designer)
> **Last Updated**: 2026-12-03 (auto-attack toggle dead tap: red outline instead of shake, user decision at Combat UI Story 009 readiness; bag button keeps the shake); 2026-11-30 (potion bar rows → action bar potion slots, long-press binding allowed while dead — `design/ux/action-bar.md`); 2026-11-27 (SE wireframe cross-reference note from `design/ux/party-chat-panel.md`; earlier: OQ-DO-9 closed by `design/ux/invite-banner.md`; earlier: after approval: Party button row in the HUD-while-dead table and OQ-DO-9 note, from `design/ux/party-panel.md` — cross-reference only, no design change)
> **Journey Phase(s)**: Any in-world phase (grinding, party combat); no player journey map exists — context taken from `design/gdd/death-and-respawn.md` Player Fantasy
> **Template**: UX Spec
> **GDD Source**: design/gdd/death-and-respawn.md (Approved) — UI Requirements, Visual/Audio Events 1–4, CR-DR-15/16/17, EC-DR-1, EC-DR-9
> **UI Framework**: UI Toolkit — UIDocument / VisualElement / UXML / USS (ADR-005)

---

## Purpose & Player Need

The Death Overlay tells the player three things the moment their character dies: **they were defeated**, **when they will be back** (a countdown of seconds), and **where they will be** (in town). It is display-only. It has no buttons and no "respawn now" (CR-DR-17), because the wait is the cost of dying.

**The player arrives wanting to** understand what just happened and how long they are out, and then to use the pause as they choose: watch the party keep fighting, type in party chat, look at their gear, or simply wait.

**What goes wrong without it, or with a bad one:**
- Without it, the player keeps tapping dead skills and the joystick, and reads the silence as a frozen game.
- With one that is too loud (a skull, a cinematic, a full-screen block), death feels like the disaster, and that undercuts the deliberate imbalance where the enhancement anvil holds the real risk.
- With one that covers the bottom-center, the party chat is out of reach. That is the "call for backup" moment the design wants.

**Design commitments that follow from this purpose:**
1. **Quiet.** One semi-transparent panel and two lines of text. No sound during the countdown.
2. **Honest about the wait.** The countdown never freezes at "0 s". It switches to "Respawning…" until the server confirms.
3. **Says where you wake up.** A second line, "You'll wake up in town.", so the walk back is no surprise. It uses no new data: the respawn point is always the town (CR-DR-14).
4. **Doesn't get in the way of chat.** Party chat (Zone D) stays visible and usable for the whole countdown. The overlay doesn't point at it. *(User decision 2026-11-27: no social nudge. Using chat is the player's choice, as the Player Fantasy says: "either is an honest response".)*
5. **No killer shown at MVP.** "Defeated by …" would need a new wire field. It is noted as a post-MVP idea, not designed here.

---

## Player Context on Arrival

The player never opens this screen. The game always sends them here, at a moment they didn't choose.

| # | Arrival | Just before | Assumed state | Design consequence |
|---|---|---|---|---|
| 1 | Solo death in the field | Grinding: joystick plus skill or potion taps | Startled, rhythm broken, **hands still moving** | The overlay must survive 1–2 s of stray taps. A tap on it does nothing. Taps on the disabled skill bar get the existing slot shake (combat-ui.md). |
| 2 | Death in a party | Party combat continues | Same, plus watching the party | The zone view and the party frames (Zone C) stay readable. Chat (Zone D) stays usable. |
| 3 | Death with the Inventory screen open | Looking at the bag in the field | Surprised | `inventory-screen.md` closes the screen on death. The overlay appears over the HUD as in #1/#2. |
| 4 | Reconnect while still dead (EC-DR-1) | App backgrounded or network drop mid-countdown, then the zone reloads | Confused ("did I die?") | The overlay appears as soon as the world is shown, with the **remaining** seconds (`respawnTicksRemaining`). At 0 it opens straight into "Respawning…". |
| 5 | **Back after a ghost death** (CR-GH-6) | Disconnected; the character fought on as a ghost and died; the server already placed it in town. The player comes back by a reconnect **or by a fresh login** (app killed, session expired) — the fresh login is the common case | Confused ("why am I in town?"), may be annoyed about lost XP | No countdown. The **Ghost-death card** appears instead: a one-time card over the HUD after the world loads in town. The client learns of the death from the persisted `wasKilledWhileDisconnected` flag at session start, so both ways back show it (Data Requirements). It reads "You fell while you were away. You woke up in town." and "Rewards earned while you were away were lost.", with an OK button. *(User decision 2026-11-27.)* It follows the same "cards over the HUD" rule as the `enhancement-screen.md` Late result card: it waits until the HUD is the top screen, and if several cards are waiting they show one at a time, oldest first. |

**No first-time tutorial.** The panel text explains itself, and death is common enough to be learned on the first one.

**Frequency.** Several times per session while a player is learning a zone, rarely once they've outgrown it. The panel must not become tiring: no sound while the countdown runs, no animation beyond the fade, and the same short text every time.

---

## Navigation Position

**HUD (in world) → Death Overlay.** It is a layer inside the HUD (a `VisualElement` in the HUD's UIDocument, ADR-005), not a screen pushed on the screen stack. The HUD stays live and visible around it. It can't be reached from any menu, and the player has no way to open it or to leave it: `DeathStateEntered` opens it and `RespawnConfirmed` ends it.

The **Ghost-death card** is a separate one-time card over the HUD in town. It uses the same mechanism as the `enhancement-screen.md` outcome cards.

**While dead, the HUD changes as follows.** Each change comes from its own source rule; this spec only collects them:

| HUD element | While dead | Source |
|---|---|---|
| Joystick (Zone F), auto-run toggle | No movement; touches do nothing | death-and-respawn.md States table "Can Move: No" |
| Skill bar, auto-attack toggle (Zone E) | Disabled; a tap on a slot shows the red outline *(amended 2026-12-02, user decision: action bar slots show a 200 ms red outline instead of shaking — `design/ux/action-bar.md`)*; a tap on the auto-attack toggle shows the same red outline *(amended 2026-12-03, user decision at Combat UI Story 009 readiness)* | combat-ui.md AC-CUI-14 |
| Potion bar *(2026-11-30: potions are action bar slots — `design/ux/action-bar.md`; covered by the skill bar row)* | Disabled; a tap shows the red outline (as above); long-press binding still works | consumable-use-system.md EC-8 |
| Charge bar | Hidden | hud.md CR-HUD-19 |
| Target frame | Cleared | hud.md CR-HUD-19 |
| Target selection (taps on enemies or party frames) | Selects nothing, so the target frame can't return to Zone B on top of the death panel | This spec; combat is prohibited anyway (CR-DR-3) |
| **Bag button (Zone C)** | **Dimmed to 50% and does nothing.** The "FULL" badge stays readable | **User decision 2026-11-27.** Amends CR-DR-15 (see below) |
| **Party button (Zone C)** | **Enabled**: the Party Panel opens while dead | `design/ux/party-panel.md` (added 2026-11-27); CR-DR-15 keeps party actions open |
| Party frames, minimap, Zone A bars | Visible and live. Own HP bar at 0 | CR-DR-15 |
| Party chat (Zone D) | **Fully usable**: read, compose, send | CR-DR-15; Purpose commitment 4 |

**GDD amendment needed (ask before applying it):** CR-DR-15 in `death-and-respawn.md` lists "open inventory and character stat panels in read-only mode". At MVP that becomes "inventory and character panels are not available while dead (bag button disabled; `design/ux/death-overlay.md`)". The UI Requirements sentence "swipe up from below the overlay to reveal underlying panels" is removed. Tracked in Open Questions.

---

## Entry & Exit Points

| Entry Source | Trigger | Player carries this context |
|---|---|---|
| HUD, alive | `DeathStateEntered(entityId, respawnTimerSeconds)` for the local player | The countdown seed (5–10 s). Any open full-screen UI is closed first (Inventory, per `inventory-screen.md`). |
| Zone load after a reconnect (EC-DR-1) | `ZoneStateSnapshot` shows the local player with `isInDeadState = true` | `respawnTicksRemaining`, converted to whole seconds and rounded up. At 0 the overlay opens in "Respawning…". |
| Session start after a ghost death (CR-GH-6) | Any session start — reconnect or fresh login — whose session-start data has `wasKilledWhileDisconnected = true` | Nothing else. Shows the **Ghost-death card** once the world has loaded in town, not the countdown. |

| Exit Destination | Trigger | Notes |
|---|---|---|
| HUD, alive in town | `RespawnConfirmed` | The panel fades out, then the camera fades to black (0.3 s), moves to the town point, and fades in (0.2 s). **Touch input comes back only after the fade-in ends** (Event 4). One-way: the death is over. |
| Login screen with the "You were disconnected" banner | The session ends with no reconnect left while dead (`ZoneClosed`, `ServerShutdown`, `AdminKick`, evicted) | The overlay is removed at once. At the next login the character loads alive with full HP (EC-DR-2 / EC-DR-7), so no death screen follows. |
| Reconnect UI (owned by networking/login) | Transport lost mid-countdown | The overlay is removed. After reconnect, the snapshot decides: still dead means it reopens with the remaining seconds (entry row 2); already respawned means the normal HUD in town, with no card. |
| (stays) | App backgrounded and resumed with the session alive | The countdown is computed from **elapsed real time** since entry, not from frames, so it shows the correct remaining value on resume, or "Respawning…". |
| HUD | **Ghost-death card**: OK | The card's record is cleared. It is never shown again for that death. |

**One-way exits:** the respawn (it can't be undone, and nothing is lost) and the session end (to login).

**Client path after a ghost death:** whatever the session layer does (a successful reconnect, or `ZoneSessionEnded(GhostDeath)` and a return to login — the two networking GDDs disagree, OQ-DO-2), the card is driven only by the session-start flag, so it shows at the next world load in town either way. The login screen needs no special case: if it shows "You were disconnected", the card explains the rest after login. See Data Requirements, Gap A.

---

## Layout Specification

### Information Hierarchy

1. **"DEFEATED"**: the state. This is the heading, the largest text on the panel. Together with the world going dark (the vignette, Event 1) and the character turning grey, it is read in well under a second.
2. **"Respawning in 7 s"**: when. It ticks once per second. In the gap it reads "Respawning…".
3. **"You'll wake up in town."**: where. Smaller, secondary.
4. *Not on the panel, kept unobstructed:* the fight continuing (the world view), the party (Zone C frames) and chat (Zone D).

*(User decisions 2026-11-27: this order; panel at top-center.)*

### Layout Zones

The panel occupies **Zone B (top-center)**. While the player is dead, Zone B is otherwise empty: the target frame is cleared (CR-HUD-19), and Status Effects strips the buffs on the next server tick (CR-SE-10). Every other HUD zone keeps its position. Their dead-state behavior is in the Navigation Position table.

- **Anchor:** horizontally centered in the safe area, 8 dp below the top safe-area edge (the same anchor as the target frame).
- **Size:** **280 dp wide × 104 dp tall** (fixed width; height from content).
  - 12 dp top padding, the 28 dp heading row, a 4 dp gap, the 24 dp countdown row, a 4 dp gap, the 20 dp town row, and 12 dp bottom padding.
- **Fit proof, iPhone SE (667 dp wide, no insets):**
  - The panel spans x 193.5–473.5 and y 8–112.
  - Zone A (the resource cluster, ~176 dp wide from x 8) ends at x ~184, which leaves a 9.5 dp gap.
  - The bag button's tap target starts at x 527, a 53.5 dp gap.
  - The party frames (x ≥ 563, from y 96) don't overlap.
  - On notched iPhones the safe width is larger, so the gaps only grow.
- **Z-order:**
  - The panel sits above the world, the vignette and the buff tray (which may still be fading out for a tick).
  - It sits below cards over the HUD and below the reconnect UI.
  - The chat keyboard (Keyboard-Slide Layout Shift) never reaches the top of the screen, so the two never collide.
- **GDD amendment needed** (bundled with the CR-DR-15 one, ask first): `death-and-respawn.md` UI Requirements and Event 2 change from "bottom third" to "top-center, Zone B (`design/ux/death-overlay.md`)". The single line "DEFEATED — Respawning in [N]s" is split into a heading line and a countdown line.

### Component Inventory

| Component | Type | Content | Interactive | Pattern |
|---|---|---|---|---|
| Death panel | Container: chamfered rectangle (Art Bible §3.3), Panel Dark `#1A1C1F` at 70%, Panel Border `#3A3D44` 1 dp | The three labels below | **Absorbs taps, does nothing** (`PickingMode.Position`, no handler), so stray combat taps don't reach the world behind it | **New: Status Countdown Panel** (flag for the library) |
| Heading | Label | "DEFEATED". Bold 22 sp, Ascension White `#F0EFE8`, centered | No | — |
| Countdown | Label | "Respawning in {N} s" / "Respawning…". Medium 18 sp, Ascension White, centered, tabular digits so the line doesn't jitter | No | — |
| Town line | Label | "You'll wake up in town." Medium 14 sp, Primary Text `#E8E6DF`, centered | No | — |
| Death vignette | Full-screen, not part of the panel | Black, eases to 40% opacity in 0.3 s (Event 1). It belongs to the death VFX; it's listed here only for z-order | No | — (VFX, `vfx_death_vignette.mat`) |
| **Ghost-death card** | Modal card over the HUD | Title "You fell while you were away"; body "You woke up in town. Rewards earned while you were away were lost."; button "OK" (primary, ≥ 44 dp) | Yes: OK | Same card as the `enhancement-screen.md` Late result card. **Not in the library yet**: flag a pattern called **"Over-HUD Notice Card"** |

### ASCII Wireframe

iPhone SE landscape, dead in a party:

```
Safe area 667 × 375 (SE, no insets)
┌──────────────────────────────────────────────────────────────────────┐
│[A] Aria ▪ Lv.14 ☿ 12,480  ┌─────────────────────────────┐ [🎒]  ┌MAP─┐│
│ [░░░░░░░░░░░ HP ░] 0     │          DEFEATED           │ dim   │    ││
│ [████████ MP ██]         │      Respawning in 6 s      │       └────┘│
│ [░░░░░░░░░ XP ░░░]        │   You'll wake up in town.   │      ┌Party┐│
│                           └─────────────────────────────┘      │Bren ││
│        ░ ░ ░ ░ ░ (vignette 40%, whole screen) ░ ░ ░ ░ ░         │▓▓▓░ ││
│                                                                 │Cass ││
│                        (you, greyscale)      (party fighting)   │▓▓░░ ││
│                                                                 └─────┘│
│                          ┌─Party chat (usable)───┐                    │
│  (joystick: inert)       │ Bren: hang on         │  [SK1][SK2] [ATK] │
│                          │ Cass: pulling back    │  [SK3][SK4] [RUN] │
│ [RUN]                    │ [Type…]          [✎]  │   all dimmed      │
│                          └───────────────────────┘   tap → outline   │
└──────────────────────────────────────────────────────────────────────┘
  Panel: 280 × 104 dp, x 193.5–473.5, y 8–112 · absorbs taps, no action
```

*Cross-reference 2026-11-27 (`design/ux/party-chat-panel.md`): on the SE the chat corridor is too narrow for the panel drawn above, so the chat shows as passive preview lines under the HP cluster (x 8–184, from y 96) plus a Compose button in the corridor. While typing, the input row sits at about y 122–166, below this panel. No change to this spec's design.*

**Gap state** (local count reached 0, still waiting for `RespawnConfirmed`):

```
┌─────────────────────────────┐
│          DEFEATED           │
│        Respawning…          │
│   You'll wake up in town.   │
└─────────────────────────────┘
```

**Ghost-death card** (over the HUD, in town, modal):

```
┌───────────────────────────────────────┐
│     You fell while you were away      │
│                                       │
│   You woke up in town. Rewards        │
│   earned while you were away were     │
│   lost.                               │
│                                       │
│              [   OK   ]               │
└───────────────────────────────────────┘
```

---

## States & Variants

**Death panel**

| State / Variant | Trigger | What Changes |
|---|---|---|
| **Counting** (default) | `DeathStateEntered(respawnTimerSeconds = S)` | Panel shown: "DEFEATED" / "Respawning in {N} s" / "You'll wake up in town.". N starts at S and drops by 1 each real-time second (computed from elapsed time since entry, never from frames). The last number shown is 1. |
| **Gap** | The local count reaches 0 with no `RespawnConfirmed`, **plus a 300 ms grace** | During the grace the line keeps "Respawning in 1 s", so the normal few-frame lateness of the confirm never flashes the gap text (review A3). After it, the countdown line reads **"Respawning…"** and stays that way, whatever the wait. Either `RespawnConfirmed` or the transport layer's timeout (which hands over to the reconnect UI) ends it. *(User decision 2026-11-27: no long-gap text; EC-DR-9's "Locating respawn point…" is not shown, because the client can't tell the cause. GDD amendment, bundled.)* |
| **Reconnect while dead** (EC-DR-1) | Zone snapshot with `isInDeadState = true` | Opens in Counting with N = ⌈`respawnTicksRemaining` / 20⌉. If that is 0, it opens straight in Gap. No death thud and no vignette ease-in: the vignette is already at 40% and there's no sound, because this is a resumed death, not a new one. |
| **Early confirm** | `RespawnConfirmed` arrives while N ≥ 1 is still shown (rounding, clock drift, reconnect rounding up) | The respawn exit runs at once. The number is not counted down first. The server is the authority. |
| **Repeated entry** | A second `DeathStateEntered` while the panel is shown (shouldn't happen, CR-DR-2) | Re-seed N from the new value. No new thud, no new vignette ease-in. |
| **Not for me** | `DeathStateEntered` / `RespawnConfirmed` with `entityId ≠ localPlayerEntityId` | Nothing shown or changed. The anomaly is logged (wire protocol). |
| **Confirm without panel** | `RespawnConfirmed` arrives with no panel shown (for example a reconnect race) | The camera fade sequence still runs, because the position does change. There's no panel to fade. |
| **Dies again at once** (EC-DR-4) | `DeathStateEntered` right after a respawn | A fresh Counting entry, with thud and vignette. The respawn fade finishes first. Towns are safe zones, so this is a content bug, not a design case. |
| **Party disbands while dead** (CR-DR-21) | `IsSoloParty` becomes true | The chat panel hides (solo mode, hud.md). The death panel is unchanged. |
| **Death while composing chat** | The keyboard is up when `DeathStateEntered` arrives | The keyboard and the draft stay. Chat is allowed while dead. The panel is at the top, clear of the keyboard. |
| **Death with Inventory open** | `inventory-screen.md` exit row | The screen closes, then the panel enters. |
| **Session ends while dead** | No reconnect left | The panel is removed at once; the login screen takes over (Entry & Exit). |
| **Transport lost while dead** | Connection drop | The panel is removed; the reconnect UI takes over; on return the snapshot decides (Entry & Exit). |

**Ghost-death card**

| State | Trigger | What Changes |
|---|---|---|
| **Pending** | Session-start data with `wasKilledWhileDisconnected = true` | A device record `{characterID, kind: ghostDeath, learnedAt}` is saved at once (`learnedAt` = device time when the client received it). Nothing is shown yet. The server clears its flag after sending it, so the device record is what survives a crash. |
| **Shown** | The world has loaded in town, the HUD is the top screen, and no other over-HUD card is showing. Waiting cards of every kind (this one, enhancement Late / missed result) are ordered by `learnedAt`, oldest first | The modal card blocks HUD input until OK. |
| **Dismissed** | OK | The record is deleted. A crash before OK brings the card back at the next world load. |

**No empty, loading or locked states.** The panel always has its three lines. **No platform variant at MVP**: iOS only, and Android will use the same layout.

---

## Interaction Map

Touch only, landscape, no gamepad (`technical-preferences.md`).

| Component | Action | Immediate feedback | Outcome |
|---|---|---|---|
| Death panel | Tap / any touch | None | Absorbed: nothing reaches the world behind it |
| World, enemies, party frames | Tap | None | No target is selected (Navigation table) |
| Joystick area (Zone F) | Touch / drag | None. The joystick doesn't spawn | No movement |
| Auto-run toggle | Tap | None (shown dimmed) | No change. **Auto-run is switched off at death**, so the character doesn't start running when it wakes in town *(user-confirmed 2026-11-27)* |
| Skill slots, auto-attack toggle | Tap | Slots: red outline 200 ms *(amended 2026-12-02, user decision: action bar slots show a 200 ms red outline instead of shaking — `design/ux/action-bar.md`)*; toggle: red outline 200 ms too *(amended 2026-12-03, Story 009 readiness)* | No request sent |
| Potion bar *(2026-11-30: action bar potion slots)* | Tap | Red outline (as above) | No `UseItemRequest` sent |
| Bag button (Zone C) | Tap | Shake (Shake Feedback) | The Inventory doesn't open |
| Party chat (Zone D) | All normal chat gestures | As in the chat spec | Works as when alive |
| Ghost-death card: OK | Tap | Button press state | The card closes and the device record is deleted. HUD input comes back |

There's nothing to hold, swipe or long-press. **No respawn button exists** (CR-DR-17).

---

## Events Fired

| Player action | Event fired | Payload |
|---|---|---|
| Any tap on the panel, world, joystick or bag | None | — |
| Skill / potion tap while dead | None (combat-ui.md / consumable rules: no request) | — |
| Ghost-death card OK | None (deletes the local device record only) | — |

**The screen sends nothing to the server.** It only reacts to `DeathStateEntered`, `RespawnConfirmed`, the zone snapshot and the session-start flag `wasKilledWhileDisconnected`. It writes no persistent game state. **No analytics at MVP**, the same as the sibling specs. A later "deaths per zone / time to re-engage" metric belongs to the server, which already knows every death.

---

## Transitions & Animations

The GDD sets the principle (Visual/Audio): *the death moment is the main visual event, not the countdown UI*. So the panel arrives **after** the death moment lands. It uses fades only, with no slides, following "fast in, faster out" (Art Bible §7.4).

**Death timeline** (t = 0 at `DeathStateEntered`):

| t | What happens | Source |
|---|---|---|
| 0 | Dull thud (`sfx_death_hit_01`), own character greyscale, enhancement glow off, vignette eases in to 40% over 0.3 s | GDD Event 1 |
| 0.3 s | **Panel fades in, 180 ms ease-out, no slide** | This spec (Art Bible §7.4 open timing without the slide; quiet entry) |
| every second | The number changes **instantly**: no tick, pulse or sound | Art Bible §7.4 "stat number updates instant"; GDD "no audio during countdown" |
| gap | The line becomes "Respawning…" instantly | — |

**Respawn timeline** (T = `RespawnConfirmed`; `EntityRespawned` arrives in the same tick):

| t | What happens | Source |
|---|---|---|
| T | **Panel fades out, 100 ms linear.** The camera starts its 0.3 s fade to black | Art Bible §7.4 close; GDD Event 4 |
| T + 0.3 s | Under full black: the character is placed at the town point, the vignette is removed, greyscale is removed, and the glow is restored | GDD Event 4 |
| T + 0.3 s | The camera fades in over 0.2 s. The **gold pulse ring (0.4 s) and the chime start now, not under the black**, so the player sees and hears their own return | This spec (GDD says "brief warm pulse", timing not tied to the fade) |
| **T + 0.7 s** | The pulse ends → **touch input returns** | GDD: "All effects clear before the player regains input" *(kept as written, user 2026-11-27: the extra 0.2 s after the fade is not noticeable in a safe town and swallows death-reflex taps)* |

**Reconnect while dead:** the panel and the vignette appear at once at full value. No thud, no ease-in.

**Ghost-death card:** opens with a fade and a 200 ms scale (the enhancement missed-result card treatment) and closes with a 100 ms fade.

**Reduced motion (Standard tier option):**
- The panel is unchanged; it's already fade-only.
- The card fades only, without the scale.
- **The gold pulse ring fades in place without expanding.**
- The camera fades stay, because they hide the teleport, which is the motion-sickness risk itself.

**Flash safety:** the respawn is one dark-to-light change (0.3 s down, 0.2 s up), with no repetition, so it is well under the 3 flashes/s Harding threshold. The flash reduction toggle doesn't change it. This is noted for the accessibility flash audit, which names the "death/respawn screen flash".

---

## Data Requirements

| Data | Source | Read / Write | Notes |
|---|---|---|---|
| Death started, countdown seed (5–10 s) | `DeathStateEntered.respawnTimerSeconds` (R-OD, to this client only) | Read | Display-only. The server's tick comparison is authoritative |
| Respawn done | `RespawnConfirmed` (+ `EntityRespawned` position, same tick) | Read | Ends the panel and starts the camera sequence |
| Dead on reconnect + remaining time | `ZoneStateSnapshot` → local player's `EntityState.isInDeadState` / `respawnTicksRemaining` | Read | **Already in the wire codec** (`src/Foundation/Networking/WireProtocol/EntityState.cs`; OQ-ZI-2 done on the server side) |
| Ghost death happened | Session-start data `wasKilledWhileDisconnected` (networking-session.md CR-NET-6.4 step 3), **persisted** on the character | Read | **Gap A**, below |
| Local player entity id | Client session | Read | For the `entityId` checks |
| Party / solo, chat | Party System → HUD (existing) | Read | Only to know whether the chat panel shows. No new data |
| Ghost-death record `{characterID, kind, learnedAt}` | Device storage (like the enhancement records) | Write (local only) | Never sent to the server |

**Gap A: the ghost-death flag must be persisted and reach the client at every session start.** *(User decision 2026-11-27, `/ux-review`: persisted flag via the handshake.)* `networking-session.md` already defines `wasKilledWhileDisconnected` in the session-start data, with the client showing a "defeated while offline" notice — this card is that notice. But today:
- the flag lives in the **session record**, which is gone after the session expires, so a **fresh login** (app killed, the common case) never sees it;
- it is not on the wire: the server → client session-start message's extra fields are pending (`networking-wire-protocol.md` `SessionReady`, OQ-NC-SER-2), and the server value is still a stub (`src/ServerLogic/Networking/ConnectionStateMachine/ConnectionStateMachine.cs`);
- `networking-ghost-session.md` CR-GH-6 steps 4 and 6 (session expires, reconnect answered by `ZoneSessionEnded(GhostDeath)`) contradict `networking-session.md`'s ghost-death steps 5–6 (reconnect succeeds, already respawned).

**Needed (OQ-DO-2, networking + persistence):** (1) ghost death sets a flag on the **character record**; (2) every session start — reconnect or fresh login — sends it to the client in the session-start data; (3) the server clears it once sent; (4) the two networking GDDs agree on what a reconnect after a ghost death does. The card works with either answer to (4). On receipt the client saves the device record at once (States), so a crash after the server cleared its flag still shows the card.

**Gap B: no single client "local player is dead" state.** The skill bar, potion bar, bag button, joystick, auto-run, target selection, charge bar and target frame all need one shared flag. Today no client code consumes `DeathStateEntered` or `RespawnConfirmed`. **Needed:** one client-side death state, set by `DeathStateEntered` or by the snapshot's `isInDeadState`, and cleared by `RespawnConfirmed` *at T + 0.7 s for input* (as distinct from *at T for the panel*). The HUD and combat UI read it. Architecture owns how it's built; this spec only needs it to exist (OQ-DO-3, blocks the epic).

**Nothing time-critical** beyond the 1 s countdown, which is computed locally from elapsed real time. **The UI owns no game state.**

---

## Accessibility

Standard tier (`design/accessibility-requirements.md`).

| Requirement | How this screen meets it |
|---|---|
| Touch targets (≥ 44 × 44 pt, 8 pt apart) | The panel has no targets. The card's OK button is ≥ 44 pt tall and at least 120 pt wide. |
| Minimum text size | Panel: 22 / 18 / 14 sp, which is at or above the 14 pt floor for critical HUD text. Card: title 18 pt Bold, body 16 pt, button 16 pt. |
| Text size adjustment (100 / 125 / 150%) | **The panel is fixed size**, because HUD text doesn't scale (accessibility-requirements: "HUD text is fixed (layout-constrained)"); its default sizes already pass. **The card scales.** At 150% on an iPhone SE the body wraps to about 5 lines and the card grows in height (about 230 pt, which fits the 320 pt safe height). No text is truncated. |
| Contrast ≥ 4.5:1 | Worst case: the panel over pure white scenery with no vignette. The effective background is about `#5F5F5F` (Panel Dark at 70% over white), giving **~5.5:1** for Ascension White and ~5.1:1 for Primary Text. With the 40% vignette it is ~9:1. Both pass. |
| No colour-only signals | The state is in words ("DEFEATED", the number, "Respawning…"). Greyscale and the vignette add to the words; they don't replace them. The dimmed bag shakes when tapped; the dimmed skill slots and auto-attack toggle show a red outline (amended 2026-12-02 / 2026-12-03). |
| Motion reduction | Transitions section: fades only; the pulse ring doesn't expand; the card has no scale. |
| Flash safety | One dark-to-light transition with no repetition (Transitions). Listed for the flash audit. |
| Haptics | None. Death is quiet. *(The enhancement outcomes use haptics; death deliberately doesn't.)* |
| Screen reader (VoiceOver deferred post-launch, as in the sibling specs) | Labels and announcements are defined now, from the GDD: **announce once on entry**, "Defeated. Respawning in {N} seconds."; **once on exit**, "Respawned."; **no announcement for each tick** (live-region updates suppressed). The countdown label can be focused to read its current value. In the gap, the label reads "Defeated. Respawning." The card: title, then body, then the button "OK"; focus starts on the title. |
| Hearing | Two sounds (thud, chime), and both repeat information that's on screen. Nothing is sound-only. |

---

## Localization Considerations

| Element | English (chars) | Room at fixed size | +40% fits? | Priority |
|---|---|---|---|---|
| Heading "DEFEATED" | 8 | ~19 chars at 22 sp Bold in 256 dp (280 − 2 × 12 padding) | Yes | Low |
| Countdown "Respawning in {N} s" | 17 | ~25 chars at 18 sp | 24: **just** | **HIGH** |
| Gap "Respawning…" | 11 | ~25 | Yes | Low |
| Town line "You'll wake up in town." | 23 | ~33 chars at 14 sp | 32: **just** | **HIGH** |
| Card title | 28 | Wraps; the card grows | Yes | Low |
| Card body | ~70 | Wraps; the card grows | Yes | Low |

**Overflow rule (panel):** HUD text doesn't shrink and **the panel never widens**: 280 dp is already close to the limit for a centered panel on the iPhone SE (the free band x 192–519 is not centered on the screen, so a centered panel can be at most ~283 dp before it meets Zone A). If a translated line doesn't fit, it **wraps to a second line** and the panel grows taller by one line (24 dp for the countdown, 20 dp for the town line). There's no conflict below it: Zone A ends at x ~184 and the party frames start at x 563. Nothing is truncated or ellipsized. *(Review B2 2026-11-27: the earlier "widen to 320 dp" overlapped Zone A.)*

**Strings:**
- All strings are string-table keys: `death.heading`, `death.countdown` with `{N}`, `death.gap`, `death.town`, `death.vo_entry` with `{N}`, `death.vo_gap`, `death.vo_exit`, and `death.ghost_title`, `death.ghost_body`, `death.ghost_ok`.
- **No word order is built in code.** `{N}` sits inside the localized string, and the unit "s" belongs to the translation, so "7 Sek." or "7 s" both work.
- **Plurals:** the visible line avoids plurals by using the unit abbreviation. The VoiceOver entry string ("{N} seconds") needs plural forms (ICU / CLDR).
- **Numbers:** whole seconds 1–10, with locale digits.
- **Final copy:** the text here is working copy. The writer should do a pass on all of it (OQ-DO-4, the same as OQ-SHOP-3).

---

## Acceptance Criteria

- [ ] **AC-DO-01 (performance)**: The panel is fully visible (fade-in done) within **500 ms** of `DeathStateEntered` arriving: the 300 ms death moment plus the 180 ms fade, on the oldest supported iPhone. The countdown text never stutters or skips a number while the party fight continues behind it.
- [ ] **AC-DO-02 (core: countdown)**: With `respawnTimerSeconds = 7`:
  - The panel shows "DEFEATED", "Respawning in 7 s" and "You'll wake up in town.".
  - The number drops by 1 each second down to 1.
  - If `RespawnConfirmed` is withheld, "1 s" stays for 300 ms past the count's end, then the line reads "Respawning…"; it never shows "0 s".
  - With `RespawnConfirmed` arriving 0–250 ms after the count's end (normal latency), "Respawning…" never appears (screen recording, 10 deaths).
  - Withhold `RespawnConfirmed` for 30 s: the text doesn't change.
- [ ] **AC-DO-03 (core: respawn exit)**: On `RespawnConfirmed`:
  - The panel fades out and the camera fades to black and back.
  - The character is at the town point, in colour, with the gold ring and the chime.
  - Input stays blocked until the gold ring's end, 0.7 s after `RespawnConfirmed`, and works right after. Verified by a PlayMode test (inject `RespawnConfirmed`; a simulated tap before the ring's end event moves nothing, one after it does) or by a timestamped input log — not by hand.
- [ ] **AC-DO-04 (early confirm)**: Send `RespawnConfirmed` while "Respawning in 3 s" is showing. The exit runs at once, without counting down.
- [ ] **AC-DO-05 (navigation: what's blocked)**: While dead:
  - Joystick drags don't move the character, and the joystick doesn't appear.
  - Skill slot, potion slot and auto-attack toggle taps show the red outline (toggle amended 2026-12-03); none sends anything (check the network log).
  - The bag button is dimmed, shakes, and doesn't open the Inventory.
  - Tapping an enemy or a party frame shows no target frame.
  - Taps on the panel itself do nothing.
- [ ] **AC-DO-06 (chat works)**: In a party, while dead, the party chat is visible. The player can open the keyboard, type and send, and the others receive the message. Composing when death arrives keeps the keyboard and the draft.
- [ ] **AC-DO-07 (auto-run)**: With auto-run on, die. After the respawn the character stands still in town and the toggle is off.
- [ ] **AC-DO-08 (inventory open)**: With the Inventory open in the field, die. The screen closes and the panel appears.
- [ ] **AC-DO-09 (reconnect while dead)**:
  - Die, cut the connection for 3 s, and reconnect. The panel reappears with the remaining whole seconds (±1), without the thud or the vignette ease-in.
  - Reconnect after the countdown ran out but before the respawn: the panel opens in "Respawning…".
  - Reconnect after the respawn: the HUD is normal in town, with no panel and no card.
- [ ] **AC-DO-10 (backgrounded)**: Die, background the app for 4 s, then resume. The number shown matches the real time left (±1), or reads "Respawning…".
- [ ] **AC-DO-11 (ghost death card)**: Disconnect in the field and let the character die as a ghost.
  - **Reconnect path:** bring the connection back within the session TTL. If the session layer returns you to the login screen instead (`ZoneSessionEnded(GhostDeath)`, OQ-DO-2 item 4), log in again. Once the world is loaded in town, the card "You fell while you were away" appears once. OK closes it.
  - **Fresh login path:** repeat, but kill the app and log in after the session TTL has expired. The card appears once after the world loads in town.
  - Kill the app after the session starts but before tapping OK: the card returns at the next world load.
  - After OK it never returns, and a later normal login shows no card.
- [ ] **AC-DO-12 (card waits)**: With a ghost-death card and an enhancement missed-result card both pending, they show one at a time, in the order the client learned of them (`learnedAt`, oldest first), and only while the HUD is the top screen.
- [ ] **AC-DO-13 (session ends while dead)**: Close the zone while dead. The panel is removed and the login screen shows. The next login loads the character alive with full HP and no death panel.
- [ ] **AC-DO-14 (wrong entity)**: A `DeathStateEntered` or `RespawnConfirmed` with another entity's id changes nothing on screen.
- [ ] **AC-DO-15 (accessibility)**:
  - On an iPhone SE, the panel's text is fully visible, untruncated, with ≥ 4.5:1 contrast over the brightest scenery in the starting zone (screenshot plus contrast tool).
  - The card at 150% text has no truncation and its OK button is ≥ 44 × 44 pt.
  - With Reduced Motion on, the card doesn't scale and the gold ring doesn't expand.
- [ ] **AC-DO-16 (layout)**: On an iPhone SE and on a Dynamic Island iPhone, the panel overlaps neither Zone A, the bag button, the minimap nor the party frames, with 4 party members (screenshot).
- [ ] **AC-DO-17 (quiet)**: No sound plays and no haptic fires between the thud and `RespawnConfirmed`.

---

## Open Questions

| ID | Question / action | Owner | Blocking? |
|---|---|---|---|
| **OQ-DO-1** | **`death-and-respawn.md` amendments** (ask before applying): (a) CR-DR-15: inventory and character panels are not available while dead at MVP (bag button disabled); (b) UI Requirements + Event 2: the panel goes **top-center, Zone B**, split into a heading line and a countdown line, plus the town line; (c) remove "captures all touch input within its bounds … swipe up from below the overlay"; (d) EC-DR-9: the client shows "Respawning…", not "Locating respawn point…"; (e) Event 4: the pulse ring and chime start at the camera fade-in; (f) text sizes: heading 22 sp, countdown 18 sp, town line 14 sp (GDD said "minimum 22sp"; user decision 2026-11-27) | game-designer (via this session) | **Applied 2026-11-27** |
| **OQ-DO-2** | Ghost-death flag (Data Requirements, Gap A; user decision 2026-11-27): persist `wasKilledWhileDisconnected` on the **character record** at ghost death; send it in the session-start data at every session start (reconnect or fresh login — `SessionReady` fields, OQ-NC-SER-2); clear it once sent; and reconcile `networking-ghost-session.md` CR-GH-6 steps 4/6 with `networking-session.md` ghost-death steps 5–6. Needs amendments to those GDDs, to `networking-ghost-character-state.md` (CGS-5 step 1 and the ghost-death / reconnect race steps write the flag to the session record; CGS-5 step 6 and the race AC reject the reconnect with `ZoneSessionEnded(GhostDeath)`; AC-CGS-2 checks the session record) and to `character-persistence.md` (ask before applying) | network-programmer + character persistence owner | Yes, for the ghost-death card (AC-DO-11) |
| **OQ-DO-3** | One client-side "local player is dead" state. It is set by `DeathStateEntered` or the snapshot's `isInDeadState`, and cleared for input at T + 0.7 s. The HUD, combat UI, potion bar, bag button, joystick, auto-run and target selection all read it. Today no client code consumes the death messages | lead-programmer / ADR if needed | Yes, before the epic |
| **OQ-DO-4** | Writer pass on all strings (panel, VoiceOver, card) | writer | No (working copy ships if needed) |
| **OQ-DO-5** | Pattern library: add **Status Countdown Panel** (non-interactive panel, server-ended countdown, gap text) and **Over-HUD Notice Card** (the one-time modal card over the HUD; it formalizes the enhancement Late / missed-result cards and this ghost-death card, with the "wait for HUD top + town, oldest first" rule) | ux-designer | **Applied 2026-11-27** (`enhancement-screen.md` card rule now names the ghost-death card) |
| **OQ-DO-6** | **`hud.md` amendment** (ask before applying): a "while dead" section listing Zone B occupied by the death panel, the bag button dimmed and shaking, target selection blocked, auto-run switched off at death, and the joystick not spawning | ux-designer | **Applied 2026-11-27** (hud.md "Player Dead State") |
| **OQ-DO-9** | The Party Invite Banner spec (`design/ux/invite-banner.md`, not yet written) must keep accept / decline usable while dead (CR-DR-15) and stay clear of Zone B, where the death panel sits. *(2026-11-27: `party-panel.md` covers the Party Panel while dead; this item now belongs to the invite banner spec, `party-panel.md` OQ-PP-13)* | ux-designer (Invite Banner spec) | **Closed 2026-11-27** by `design/ux/invite-banner.md`: the banner sits directly below the death panel while dead and Accept / Decline work |
| **OQ-DO-7** | Post-MVP: "Defeated by {Mob} Lv.{N}". Needs a killer field on `DeathStateEntered` | game-designer + network-programmer | No, post-MVP |
| **OQ-DO-8** | Flash audit: add the respawn fade to the photosensitivity audit list (`accessibility-requirements.md` names "death/respawn screen flash") | accessibility-specialist | No |
