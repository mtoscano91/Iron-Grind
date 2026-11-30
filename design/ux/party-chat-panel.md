# UX Spec: Party Chat Panel

> **Status**: Approved (lean `/ux-review` 2026-11-27: 0 blocking, 3 nits fixed; first review NEEDS REVISION, 3 blocking + 5 advisory fixed). Implementation gated on OQ-PCP-1 (and OQ-PCP-2 for the throttle seconds)
> **Author**: Manuel Toscano + Claude Code (ux-designer)
> **Last Updated**: 2026-11-30 (new local line "{name} is on cooldown." from `design/ux/action-bar.md`; shows in the preview strips on narrow like any line); 2026-11-27
> **Journey Phase(s)**: Grinding; no player journey map exists — context taken from `design/gdd/party-chat.md` Player Fantasy
> **Template**: UX Spec
> **Requirements input**: `design/gdd/party-chat.md` (UI Requirements, Visual/Audio Requirements, CR-PC-1 client display, CR-PC-5, EC-PC-10, EC-PC-11); `design/gdd/combat-ui.md` CR-CUI-21 / F-CUI-3 (chat corridor width); `design/ux/hud.md` Zone D
> **Platform**: iOS, touch only, landscape (`.claude/docs/technical-preferences.md`)

---

## Purpose & Player Need

The player arrives wanting to **know what the party just said without stopping**, and to **say something short back** ("low mp", "go", "gg") while losing as little control time as possible.

Priorities, in order:
1. **Reading never costs a tap and never takes a combat tap.** The reading surface is passive: a tap on it never opens the keyboard.
2. **One deliberate tap to start typing** (Compose). Sending keeps the keyboard up for quick follow-ups.
3. **Your own line shows at once and never disappears silently**: sending → sent, or failed in place with the reason (`party-chat.md` CR-PC-1).
4. **Presence without noise**: a soft sound and a border flash on new messages; the background dims in combat, the text never does.

If it were missing or awkward: the party is four HP bars and a timer (`party-chat.md` Player Fantasy); callouts arrive too late to change the next pull; an accidental keyboard mid-fight costs a timing window.

Not this screen's job: world / zone chat (Vertical Slice), whispers, history across sessions (the server keeps none, CR-PC-5), moderation (CR-PC-6), system announcements (`hud.md` OQ-HUD-8).

---

## Player Context on Arrival

| # | Moment | Player state | What they want | Design answer |
|---|---|---|---|---|
| 1 | Just joined a party (accepted an invite on the banner, or someone accepted theirs) | Pleased | To see that the chat is there | The chat appears, empty. No tutorial, no welcome line |
| 2 | Mid-fight, a line arrives | Divided attention, time-pressured | To read it at a glance, with no tap | A soft sound and a border flash. The text is always at full opacity; only the background dims after 4 s in combat |
| 3 | Between pulls | Relaxed | To reply "ok" / "gg" fast | One tap on Compose. The keyboard stays up after Send for follow-ups |
| 4 | Dead (CR-DR-15) | Waiting, social | To talk while out | Fully usable (`death-overlay.md` AC-DO-06) |
| 5 | A full screen is open (Inventory, Shop, Enhancement, Party Panel) | Busy | Not to be interrupted | Lines are kept in the buffer and the sound still plays. On return the newest lines show (States) |
| 6 | Reconnected after a drop | Unsure what was missed | To know chat works again | The chat starts empty with the local line "Reconnected to party chat." (CR-PC-5) |
| 7 | The party ends while typing (EC-PC-11) | Mid-sentence | — | The draft is dropped, the local line "Party has disbanded." shows, then the chat closes |

Arrival is never forced: the game never opens the keyboard or the chat by itself.

---

## Navigation Position

**Lives at:** HUD → Zone D (party mode only). It is not a screen and never goes on the screen stack.

**Two layouts**, picked from the chat corridor width (`combat-ui.md` F-CUI-3: safe-area width − 292 dp skill bar − joystick zone width; threshold `CHAT_CORRIDOR_MIN_WIDTH_DP` = 140):
- **Wide** (corridor ≥ 140 dp, which needs a safe-area width of at least ≈ 786 dp (785.5): Pro Max / Plus-size phones, e.g. iPhone 14 Pro Max ≈ 156 dp): the panel from `party-chat.md` UI Requirements in the corridor, with Compose in its top-right corner.
- **Narrow** (corridor < 140 dp, e.g. iPhone SE ≈ 75 dp, iPhone 14 Pro ≈ 112 dp): **passive preview lines** at the upper-left, over the top of the joystick area, which touches pass through, plus a **Compose button** in the corridor. *(User decision 2026-11-27; this is this spec's form of the combat-ui.md CR-CUI-21 "combat-collapsed mode": it applies whenever the corridor is narrow, in or out of combat.)*

The narrow layout is the **main** one: with the joystick zone at 45% of the safe width, the corridor is 0.55 × safe width − 292 dp, so every iPhone except the Pro Max / Plus sizes gets it *(review fix 2026-11-27; the earlier "14 Pro ≈ 172 dp" was wrong)*.

**One mode on top of either layout: Typing.** The keyboard is up and the chat is raised above it. Entered only by Compose; left by dismissing the keyboard.

**Hidden:** solo (`IsSoloParty`), under any pushed screen (they are opaque), during zone loading.
**Shown over:** nothing pushes it except the keyboard. The death panel and the invite banner sit top-center and never overlap it.

**Other specs that reference it:** `hud.md` Zone D; `death-overlay.md` (usable while dead); `invite-banner.md` (top-center, no overlap).

---

## Entry & Exit Points

**The chat shows:**

| Entry Source | Trigger | Player carries this context |
|---|---|---|
| Party System | `PartyStateUpdate` shows the player in a real party (they were solo) | The chat appears empty, instantly (`hud.md`: no appear animation) |
| Zone Instancing | Zone loaded while still in a party | The chat appears with the lines kept from before the zone change |
| Session | Reconnected after a Ghost session | The chat appears empty with the local line "Reconnected to party chat." (CR-PC-5) |
| Screen stack | A pushed screen closes | The chat reappears. The newest lines show (narrow layout: the preview fade timer restarts, States) |

**Typing mode starts:**

| Entry Source | Trigger | Player carries this context |
|---|---|---|
| Compose button | Tap | The keyboard rises, the chat is raised above it, the caret is in the field, and any draft is restored |

**Typing mode ends:**

| Exit Destination | Trigger | Notes |
|---|---|---|
| Chat at rest | The keyboard close button, or the system dismissing the keyboard | The draft stays in the field |
| Chat at rest | The first tap on the game world | Closes the keyboard only. The tap is consumed and doesn't reach the world *(decision 2026-11-27)* |
| Hidden (pushed screen) | A pushed screen opens (for example the Party button, still above the keyboard) | The keyboard closes; the draft is kept |

**The chat hides:**

| Exit Destination | Trigger | Notes |
|---|---|---|
| Solo HUD | The party ends: Leave, Disband, removed, or the last other member leaves (`IsSoloParty` becomes true) | If typing, the keyboard closes at once and the draft is dropped. The local line "Party has disbanded." then shows for 2 s in every case: as a preview strip (narrow, even if no strips were showing) or as the newest panel line (wide). Compose is disabled during those 2 s. Then the chat fades out (100 ms). Lines and draft are cleared (EC-PC-11). No request is sent |
| Pushed screen | Inventory, Shop, Enhancement, Party Panel open | Hidden under the opaque screen. Lines keep arriving into the buffer |
| Zone loading | A zone change starts | Hidden. Lines and draft are kept *(decision 2026-11-27)*. Messages sent to the player during the transfer are not delivered (`OutOfZone`, CR-PC-2) |
| Login / title | Transport lost or session ended | Hidden; everything cleared |

No exit is one-way: the chat always comes back while the player is in a party.

---

## Layout Specification

### Information Hierarchy

1. **The newest line**: who said it and what (`Name: text`).
2. **The state of the player's own line**: sending, or failed with the reason. Sent lines look like everyone else's.
3. **Compose**: the way in to typing.
4. **Older lines**: scroll back (discoverable, not shown at once).
5. **The counter**: only while typing.
6. **Local lines** ("Reconnected to party chat.", "Party has disbanded.", and — added 2026-11-30, `design/ux/action-bar.md` — "{name} is on cooldown." written once per cooldown when the player taps a cooling-down action bar slot; client-only, never sent): styled as system lines, never as a player's message.

### Layout Zones

All positions are inside the Safe Area Container. The examples use the iPhone SE (667 × 375, no insets), like the other HUD specs. *(User decisions 2026-11-27: narrow = preview lines + Compose; wide = the GDD panel; typing = split layout on every device; text 14 sp default; 50-message history.)*

**Narrow layout, at rest** (corridor < 140 dp):

| Zone | Position (SE) | Content |
|---|---|---|
| Preview lines | x 8–184 (under the HP cluster, which ends at y 88 and x 184), starting at y 96 and growing downward | The newest 3 messages, newest at the bottom. Each message takes at most 2 lines, ending in "…" if longer. Each message fades out 8 s after it arrives. **Touches pass through** (`PickingMode.Ignore`), so the joystick can still spawn under them |
| Compose button | 44 × 44 dp, centered in the corridor: x 315.5–359.5, y 323–367 (corridor x 300–375 between the joystick zone, the left 45%, and the skill bar, which starts at x 375) | Pencil icon |

**Wide layout, at rest** (corridor ≥ 140 dp):

| Zone | Position | Content |
|---|---|---|
| Chat panel | From the joystick zone's right edge + 8 dp to the skill bar's left edge − 8 dp; bottom edge 8 dp above the safe-area bottom; 88 dp tall (4 lines at 14 sp + 8 dp padding top and bottom) | The scrollable history, newest at the bottom. Background Panel Dark at 70%, 30% in combat after 4 s without new messages (Context-Adaptive Overlay). Taps scroll or restore the background, and never open the keyboard |
| Compose button | 44 × 44 dp, sitting on the panel's top-right corner (its bottom edge on the panel's top edge, right edges aligned) | Pencil icon |

**Typing mode, every device**:

| Zone | Position (SE, keyboard top ≈ y 176) | Content |
|---|---|---|
| History column | x 8–184, from y 96 down to the input row's bottom edge (≈ y 166): 3–4 lines at 14 sp | The full history, scrollable. Replaces the preview lines (narrow) or stands in for the panel (wide, which hides while typing) |
| Input row | x 193–467, 44 dp tall, bottom edge 10 dp above the keyboard's top edge (≈ y 122–166) | Field with the counter inside its right end (x 193–371), Send (x 375–419), close keyboard ⌄ (x 423–467) |

The input row's position comes from the keyboard frame at runtime, never a fixed value (Keyboard-Slide Layout Shift). With a taller keyboard (another keyboard, emoji), the row rises and the history column gets shorter; the column keeps at least 1 line.

**Fit and conflicts (SE):**
- The preview lines and the history column stay left of x 193, so they never touch the death panel or the invite banner (x 193.5–473.5) or the target frame (Zone B).
- The input row (y ≈ 122–166) sits below the death panel (y 8–112) and the alive invite banner (y 8–114).
- **The invite banner on top of the input row:** while dead, the banner sits at y 120–226 on the top UI layer, so it covers the input row while it shows. A target frame pushed down by the alive banner (y 122–174) goes **behind** the input row. Accepted: the banner is short-lived and one tap clears it *(decision 2026-11-27)*.
- **A taller keyboard** (emoji, third-party, a predictive bar): the input row follows the keyboard up and can reach the death panel (bottom y 112) or the alive invite banner (bottom y 114). The input row is then drawn **on top of** them; only the dead-state invite banner is drawn over the input row. The row always follows the keyboard. The history column shows while at least one line fits between y 96 and the row's top; otherwise it hides and only the row shows *(review fix 2026-11-27; wording corrected by the lean re-review)*.
- **Loot notifications (Zone G)** would cover Compose at the bottom-center. They move up so that their bottom edge is 8 dp above **the top of Compose** on both layouts: narrow, notification y 263–315; wide, Compose sits on the panel's top edge, so the notification starts 8 dp above that (a centered 220 dp notification overlaps Compose's x range on the 14 Pro Max: x ≈ 356–576 vs ≈ 529–573) *(decision 2026-11-27, corrected by the review the same day; `hud.md` amendment, Open Questions)*.
- At 20 sp (the largest text setting): preview lines take about 26 dp each, so 3 two-line messages could reach y ≈ 252. That is inside the joystick area, but touches pass through. The wide panel shows 3 lines instead of 4; the history column shows 2–3.

### Component Inventory

| Component | Content | Interactive | Pattern |
|---|---|---|---|
| Message line | `Name: text`. Name 14 sp Bold, text 14 sp Regular, both Primary Text `#E8E6DF`, 1 dp dark text shadow. Names longer than 96 dp end in "…" (`party-chat.md`). Wraps within the width, no horizontal scroll | No | Persistent Chat Panel |
| Own line, sending | The same line at 60% opacity with a small clock icon after the text | No | New state (flag for the library: Persistent Chat Panel line states) |
| Own line, failed | Full opacity, a Danger ⚠ icon before the name, and a second line in 14 sp Danger text: "Not sent: {reason}" (States) | No | Same |
| Local line | Italic 14 sp Secondary Text, no name ("Reconnected to party chat.") | No | Same |
| Preview strip (narrow) | One message line on a Panel Dark 60% strip | No, touches pass through | **New: Chat Preview Lines** (flag for the library) |
| Chat panel (wide) | Background + scrolling history | Scroll; a tap restores the background | Persistent Chat Panel, Context-Adaptive Overlay |
| History column (typing) | Panel Dark 70% background + scrolling history | Scroll | Persistent Chat Panel |
| Compose button | Pencil icon 24 dp in a 44 dp target, Panel Dark 70% circle, 1 dp Panel Border | Yes | Compose Button |
| Input field | Single line, 14 sp, placeholder "Message your party" | Yes | Input Field with Validation |
| Counter | "{n}/128", 14 sp, tabular digits, inside the field's right end | No | Character Counter |
| Send button | 44 × 44 dp, arrow icon, primary style | Yes | — |
| Close keyboard button | 44 × 44 dp, ⌄ icon, secondary style | Yes | — |

### ASCII Wireframe

Narrow at rest (SE 667 × 375, in a party, alive):

```
┌──────────────────────────────────────────────────────────────────┐
│[Zone A: name, HP, MP, charge, XP]  [Zone B: target]   [P][B][map]│
│ x 8-184, y 8-88                                       [party fr.]│
│▓Bren: low mp          ▓  ← preview strips, x 8-184, from y 96    │
│▓Cass: pull after this ▓     touch-through, each fades 8 s        │
│▓You: ok               ▓                                          │
│                                                                  │
│      (joystick spawn area, left 45%)          [SK1][SK2]  [AA]   │
│                             [✎]               [SK3][SK4]  [AR]   │
│                    Compose x 315-359, y 323-367                  │
└──────────────────────────────────────────────────────────────────┘
```

Wide at rest (corridor ≥ 140 dp):

```
│                                   [✎]                            │
│ (joystick zone)  ┌────────────────────┐   [SK1][SK2]  [AA]       │
│                  │Bren: low mp        │   [SK3][SK4]  [AR]       │
│                  │Cass: pull after... │                          │
│                  │You: ok             │                          │
│                  └────────────────────┘ ← 8 dp above bottom      │
```

Typing (SE, keyboard up):

```
┌──────────────────────────────────────────────────────────────────┐
│[Zone A: HP cluster]  [death panel / target frame]     [P][B][map]│
│                                                       [party fr.]│
│Bren: low mp         ┌──────────────────────────────────────┐     │
│Cass: pull after this│[Message your party       12/128][➤][⌄]│     │
│You: ok  ◷           └──────────────────────────────────────┘     │
├──────────────────────────────────────────────────────────────────┤
│                         iOS keyboard                             │
└──────────────────────────────────────────────────────────────────┘
```

---

## States & Variants

*(User decisions 2026-11-27: failures inline on the player's own line, no separate throttle toast; 10 s no-echo timeout; a throttled text returns to an empty field; Send stays enabled at exactly 128 codepoints.)*

**The chat as a whole:**

| State / Variant | Trigger | What Changes |
|---|---|---|
| **Empty** | Just joined, or after a reconnect | Narrow: only Compose shows. Wide: the panel shows the placeholder "Party chat" (14 sp italic, Secondary Text) |
| **New line from another member** | `PartyChatMessage` whose `senderEntityId` isn't the player's | The line is added at the bottom. A soft sound plays, except while typing (`party-chat.md` Visual/Audio). A 0.3 s border flash on the panel (wide), the new preview strip (narrow), or the history column (typing). Narrow at rest: the line shows as a preview strip and fades after 8 s; with 3 strips showing, the oldest goes |
| **Scrolled up** | The player scrolled the history away from the bottom (wide panel, or the history column while typing) | New lines don't move the view. A "New ↓" chip (12 sp, 20 dp tall visual) shows at the bottom-right corner, inside an invisible 44 × 44 dp tap area, so it hides little of a short column; a tap on it jumps to the bottom. Reaching the bottom or sending removes it |
| **Combat dimming** (wide) | The local player's cycle timer is running and no new line came for 4 s | The panel background fades 70% → 30%. The text stays at full opacity. Back to 70% at once on a new line or a tap on the panel (Context-Adaptive Overlay). The narrow layout has no background to dim; its strips fade on their own timers |
| **Hidden under a screen** | A pushed screen is open | Lines go into the buffer and the sound still plays. On return: narrow shows up to the 3 newest lines that arrived while hidden as preview strips, with fresh 8 s timers; wide scrolls to the bottom. Nothing shows if nothing arrived |
| **Full history** | A 51st message arrives (`CHAT_HISTORY_DISPLAY_COUNT` = 50) | The oldest line is dropped. A scrolled-up view keeps its place on the remaining lines |
| **Dead** | Local death | No change: read, compose and send all work (CR-DR-15, `death-overlay.md` AC-DO-06) |
| **Reconnected / party ended** | See Entry & Exit | The local lines "Reconnected to party chat." / "Party has disbanded." |

**The player's own line** (`party-chat.md` CR-PC-1):

| State | Trigger | What Changes |
|---|---|---|
| **Sending** | Send tapped | The line appears at once at the bottom, at 60% opacity with a small clock icon after the text |
| **Sent** | The echo `PartyChatMessage` (the player's own `senderEntityId`) arrives | Full opacity, no icon: it looks like any other line. The echo is matched to the **oldest waiting line with the same text** (matching queue below) |
| **Failed** | `PartyChatRejected`, `PartyChatThrottled`, or no echo within 10 s | Full opacity with a Danger ⚠ before the name and a second line "Not sent: {reason}." in 14 sp Danger text. The line stays in the history; it never disappears. `PartyChatRejected` and `PartyChatThrottled` carry no text, so they are matched to the **oldest waiting line** |
| **Late answer** | An answer arrives for a line that already failed with "no answer from the server" | Echo: the line becomes Sent (the ⚠ and the second line fade out, 100 ms). Rejection or throttle: its reason text replaces "no answer from the server."; a late throttle doesn't shake Send or refill the field *(review fix 2026-11-27)* |

**Matching queue:** every request the player sends gets at most one answer, and R-OD keeps them in order, so the client keeps a first-in, first-out queue of **waiting lines**: a line joins on Send and leaves when its answer arrives. A line that fails with "no answer" **stays in the queue**, so a late answer still lands on it and never on the next line. The queue is emptied, and lines still Sending become "no answer", on a zone change, a reconnect and the party ending (answers from the old connection can't arrive). The server only leaves a request unanswered on a solo party or a disband race (the chat is closing anyway) or a malformed or spoofed request (a client bug), so the queue stays in step.

| Cause | Reason text |
|---|---|
| `MessageTooLong` | "Not sent: too long." |
| `InvalidEncoding`, `InvalidContent` | "Not sent: invalid characters." |
| `MessageEmpty` | "Not sent: empty message." |
| `SenderNotEligible` | "Not sent: you can't chat right now." |
| `PartyChatThrottled` | "Not sent: sending too quickly." Also: Send shakes once (Shake Feedback); Send is disabled and shows the seconds left, estimated locally (below); if the field is empty, the failed text is put back into it so that retrying is one tap |
| No echo within 10 s | "Not sent: no answer from the server." |

*The client prevents the first four (Typing below), so they only appear if client and server disagree.*

**Throttle estimate:** the client keeps the arrival times of its own last `PARTY_CHAT_RATE_MAX` (5) echoes. After a throttle, Send stays disabled until the oldest of them is `PARTY_CHAT_RATE_WINDOW_SECONDS` (10) + 0.5 s old (at least 1 s). The 0.5 s margin covers the server's clock running ahead of the echo arrival. The button shows the whole seconds left ("3").

**Typing:**

| State | Trigger | What Changes |
|---|---|---|
| **Empty field** | Field empty, or spaces only | Send disabled. The counter shows "0/128" |
| **Typing** | Text in the field | Send enabled. The counter shows the codepoint count, Secondary Text |
| **Near the limit** | ≥ 118 codepoints | Counter in Warning amber |
| **At the limit** | 128 codepoints, or the next character would pass `PARTY_CHAT_MAX_BYTES` (384) | Counter in Danger red and Bold. Input stops: further characters are not accepted. **Send stays enabled**: a message at the limit is valid (`party-chat.md` AC-PC-6b). *(Corrects the Character Counter pattern, which disabled Send at the limit.)* |
| **Paste** | Pasted text | Line breaks and other control characters become spaces; the text is cut at whichever limit comes first, at a character boundary |
| **On send** | Send or Return | Leading and trailing spaces are trimmed, the request goes out, the field clears and the keyboard stays up |

---

## Interaction Map

Input: touch only, no gamepad or hardware keyboard (`.claude/docs/technical-preferences.md`). All targets are at least 44 × 44 dp.

| Component | Action | Immediate Feedback | Outcome |
|---|---|---|---|
| Compose button | Tap | Pressed state, the standard UI tap sound | Typing mode: the keyboard rises, the caret is in the field, any draft is restored |
| Preview strips (narrow) | Any touch | None | Passes through to the game (joystick, targeting) |
| Chat panel (wide) | Drag | The history scrolls | Scrolled-up state if it leaves the bottom |
| Chat panel (wide) | Tap | — | Restores the 70% background if dimmed. Never opens the keyboard |
| "New ↓" chip | Tap | — | Jumps to the bottom; the chip goes |
| History column (typing) | Drag | The history scrolls | — |
| History column (typing) | Tap | None | Nothing; the keyboard stays up |
| Input field | Tap | Caret moves | — |
| Input field | Keyboard Return | As Send | Sends if Send is enabled; otherwise nothing |
| Send button | Tap (enabled) | Pressed state | `PartyChatRequest`; the own line appears as Sending; the field clears; the keyboard stays up |
| Send button | Tap (disabled) | None | Nothing |
| Close keyboard ⌄ | Tap | Pressed state | Typing ends; the draft stays |
| Game world (while typing) | First tap | — | Closes the keyboard only; the tap doesn't reach the world |
| HUD buttons above the keyboard (while typing): bag, map, Party, party frames, target frame | Tap | As normal | They work as normal (they are not the game world). One that opens a screen closes the keyboard and keeps the draft (Entry & Exit) *(review fix 2026-11-27)* |
| Sender name | Tap | None | Nothing at MVP *(decision 2026-11-27; OQ-PCP-6)* |
| Failed line | Tap | None | Nothing (a throttled text is already back in the field, States) |

## Events Fired

| Player Action | Event Fired | Payload / Data |
|---|---|---|
| Send (button or Return) | `PartyChatRequest` (R-OD, `0xE191`) | `textBytes`: the trimmed field text, UTF-8 |
| Every other action | None | Local UI only |

No analytics events. No persistent state is written: the history, the draft and the throttle estimate live in client memory only.

## Transitions & Animations

Art bible §7.4. Durations are UI tuning values. Under Reduce Motion, positional movement is removed and fades are kept.

| Element | Animation | Reduce Motion |
|---|---|---|
| Chat appear | Instant (`hud.md`) | Same |
| Chat hide | 100 ms linear fade (`hud.md`) | Same |
| Preview strip in | 120 ms ease-out fade + 8 dp rise | Fade only |
| Preview strip out | 300 ms fade, 8 s after the message arrived | Same |
| New line in the panel or column | Added at the bottom; the view scrolls 120 ms | Instant scroll |
| New-line border flash | 0.3 s fade of the border highlight (`party-chat.md` Visual/Audio) | Same (no motion) |
| Combat dimming | Background 70% → 30% over 400 ms; back over 100 ms | Same |
| Typing in / out | The input row and history column follow the keyboard's own duration and curve (Keyboard-Slide Layout Shift). Narrow: preview strips crossfade into the column, 150 ms | Instant; crossfade kept |
| Sending → Sent | 100 ms opacity 60% → 100%; the clock icon fades | Same |
| Rejection while typing | 0.3 s red tint on the input field (`party-chat.md` Visual/Audio) | Same |
| Throttle | Send shakes once (Shake Feedback) | No shake; the red tint and the line say it |
| "New ↓" chip | 100 ms fade in / out | Same |

---

## Data Requirements

| Data | Source | Read / Write | Notes |
|---|---|---|---|
| Messages | `PartyChatMessage` (R-OD `0xE192`): `senderEntityId`, `senderName` (server-sourced, ≤ 24 UTF-8 bytes), `textBytes` | Read | Into a client chat state (**Gap A**), 50-message buffer (`CHAT_HISTORY_DISPLAY_COUNT`) |
| Own entity id | The client session's local player entity | Read | Tells the player's own echo from other members' lines |
| Rejections, throttle | `PartyChatRejected` (`0xE193`, reason byte), `PartyChatThrottled` (`0xE194`, empty) | Read | Matched to the oldest waiting line (matching queue, States) |
| In a party | The shared client party state (`party-panel.md` OQ-PP-4; **Gap A**) | Read | Shows / hides the chat; party end clears it |
| Limits | `PartyChatWireConstants.PARTY_CHAT_MAX_BYTES` (384), `.PARTY_CHAT_MAX_CODEPOINTS` (128), in Foundation | Read | Already client-readable |
| Throttle constants | `PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT` (5), `.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT` (10), **ServerLogic only** | Read | **Gap B**: the throttle estimate needs them on the client: move them to Foundation next to the limits, or mirror them |
| In combat (wide dimming) | The local player's auto-attack cycle timer (`party-chat.md` UI Requirements) | Read | **Gap C**: the client has no such signal today. Until it exists, the wide panel doesn't dim |
| Corridor width | `combat-ui.md` F-CUI-3: safe-area width − 292 dp − joystick zone width | Read | Picks the narrow or wide layout |
| Keyboard frame | Unity `TouchScreenKeyboard.area` at runtime | Read | Places the input row and sizes the history column. The field sets `hideMobileInput = true` (UI Toolkit `TextField`); otherwise iOS adds its own text bar above the keyboard, duplicating the input row and changing the keyboard area *(review fix 2026-11-27)* |
| Screen stack, zone loading | The UI root's screen stack; Zone Instancing | Read | Hide / show |
| Text size | Settings (no spec yet) | Read | Default 14 sp; layout holds 12–20 (OQ-PCP-3) |
| New-message sound | Audio System GDD (not yet authored) | — | OQ-PCP-4 |
| Send | `PartyChatRequest` (R-OD `0xE191`) | Write (server request) | The UI owns no game state. The chat buffer is presentation state, cleared per CR-PC-5 and on party end |

---

## Accessibility

Standard tier (`design/accessibility-requirements.md`).

- **Text size:** 14 sp default (the accessibility doc's chat default). The layout holds every size from 12 to 20 sp (Layout, fit notes). The setting itself belongs to the Settings spec (OQ-PCP-3).
- **Contrast:** chat text ≥ 4.5:1 against its backing at the lowest opacity it reaches (30% wide panel, 60% preview strips), over the brightest zone backdrop. A 1 dp dark text shadow is always on.
- **Never color alone:** Sending = clock icon (plus 60% opacity); Failed = ⚠ plus words; the counter = the number, and input stops at the limit. Amber and red only reinforce.
- **Never sound alone:** a new line is always visible (line + border flash); the sound is extra.
- **Touch targets:** every interactive element is ≥ 44 × 44 dp.
- **Screen reader** (UI Toolkit `AccessibilityRole`, never bitwise-combined, `hud.md`): Compose = Button "Compose message"; Send = Button "Send"; ⌄ = Button "Close keyboard"; the field = TextField "Message your party". New lines from other members are announced politely as "{Name}: {text}"; a failure is announced as its reason text.
- **Reduce Motion:** Transitions table.
- **Reading time:** preview strips stay 8 s (above the 4 s minimum); everything stays in the history, which Compose opens.

---

## Localization Considerations

| Element | Limit | Priority | Notes |
|---|---|---|---|
| **Player-typed text** (any script, emoji) | 128 codepoints / 384 bytes | **HIGH** | The UI ships in English, but players can type anything. The chat font needs a fallback chain covering CJK, emoji and accented Latin, or lines render as missing-glyph boxes |
| Field placeholder "Message your party" | ≈ 128 dp (field minus counter) | **HIGH** | Ends in "…" if longer at +40% |
| "Not sent: {reason}." lines | 176 dp column (narrow / typing) | Medium | Wrap up to 3 lines at +40% |
| Local lines ("Reconnected to party chat.", "Party has disbanded.", "{name} is on cooldown." — one template with a {name} placeholder, 2026-11-30) | Panel / column width | Medium | Wrap |
| "Party chat" placeholder (wide panel) | Panel width | Low | One line |
| "New ↓" chip | Grows with its text | Low | — |
| Sender names | 96 dp | — | Cut with "…" (`party-chat.md`) |
| Counter "{n}/128", seconds on Send | Digits only | — | No locale formatting |
| Right-to-left scripts | — | — | Not at MVP (OQ-PCP-7) |

---

## Acceptance Criteria

Server answers are injected through the test harness where noted. "SE" = iPhone SE 3rd gen (667 × 375); "14 Pro Max" = iPhone 14 Pro Max (the wide layout; corridor = 0.55 × safe-area width − 292 dp, so the 14 Pro, ≈ 112 dp, gets the narrow layout).

- [ ] **AC-PCP-01 (appear / hide)**:
  - Solo: no chat element shows.
  - Joining a party: the chat appears in the same frame the `PartyStateUpdate` is applied, with no animation.
  - The party ends (with or without lines showing): "Party has disbanded." shows for 2 s with Compose disabled, then the chat fades out (100 ms). Rejoining shows an empty chat and an empty field.
  - The party ends while typing: the keyboard closes in the same frame, the draft is gone, and no `PartyChatRequest` is sent.
- [ ] **AC-PCP-02 (layout pick)**:
  - SE: preview strips start at x 8, y 96 and stay left of x 184; Compose is at x 315.5–359.5, y 323–367 (screenshot).
  - 14 Pro Max: the panel fills the corridor, its bottom edge 8 dp above the safe-area bottom, with Compose on its top-right corner (screenshot).
- [ ] **AC-PCP-03 (passive reading)**:
  - SE: a touch starting on a preview strip spawns the joystick and moves the character.
  - 14 Pro Max: a tap on the panel never opens the keyboard; while dimmed, it restores the 70% background.
- [ ] **AC-PCP-04 (new line)**: A line from another member appears at the bottom with the sound and a 0.3 s border flash. No sound while typing. SE: the strip fades out 8 s after it arrived; a 4th line removes the oldest strip.
- [ ] **AC-PCP-05 (typing)**:
  - Compose raises the keyboard. The input row's bottom edge is 10 dp above the keyboard's top edge, and the history column shows. The HP cluster and the death panel (when dead) are not covered (screenshots, SE and 14 Pro Max).
  - After Send the field is empty and the keyboard is still up.
  - With the keyboard up, the first tap on the world closes it, and the character doesn't move or target. ⌄ also closes it. The draft is back after the next Compose.
- [ ] **AC-PCP-06 (own line)**:
  - Send shows the line at once (same frame) at 60% with the clock icon; the echo turns it into a normal line.
  - Each injected `PartyChatRejected` reason shows its exact text from States.
  - An injected `PartyChatThrottled` shows "Not sent: sending too quickly.", shakes Send, disables Send with the seconds left counting down, and puts the text back into an empty field.
  - With the echo withheld, the line fails with "Not sent: no answer from the server." after 10 s.
  - No own line ever disappears from the history.
- [ ] **AC-PCP-07 (matching)**:
  - Send A, then B. An injected `PartyChatRejected` fails A while B still shows Sending; B's echo then turns B into a normal line.
  - Send A with its echo held back 12 s: at 10 s A fails with "no answer from the server."; send B; on release, A's echo turns A into a normal line, and an injected `PartyChatRejected` then fails B, not A.
- [ ] **AC-PCP-08 (limits)**:
  - 128 ASCII characters: the counter reads 128/128 in red, Send is enabled, and the message is sent and echoed.
  - A 129th character is not accepted.
  - Emoji: input stops at 96 (the 384-byte limit) with the counter red.
  - Pasted text with a line break arrives as one line with a space.
  - A field with only spaces keeps Send disabled; leading and trailing spaces are trimmed on send.
- [ ] **AC-PCP-09 (history)**: Scrolled up, a new line doesn't move the view and the "New ↓" chip shows at the bottom-right corner; tapping within 44 × 44 dp of it jumps to the bottom. After 51 messages the oldest is gone.
- [ ] **AC-PCP-10 (combat dimming, 14 Pro Max; after Gap C)**: In combat with no new line for 4 s, the panel background is at 30% and the text unchanged; a new line brings it back to 70%.
- [ ] **AC-PCP-11 (hidden under a screen)**: With the Inventory open, 2 lines arrive: the sound plays twice. On closing the Inventory (SE), both show as preview strips with fresh 8 s timers.
- [ ] **AC-PCP-12 (dead)**: While dead, the chat reads, composes and sends as when alive.
- [ ] **AC-PCP-13 (reconnect, zone change)**: After a reconnect from Ghost, the chat is empty with "Reconnected to party chat.". After a zone change, the earlier lines and the draft are still there.
- [ ] **AC-PCP-14 (performance, SE)**: Adding a line, and scrolling a 50-line history, cause no frame over 16.6 ms (profiler). The caret is in the field within 100 ms of tapping Compose (not counting the system keyboard animation).
- [ ] **AC-PCP-15 (accessibility)**:
  - At 12, 14 and 20 sp nothing clips (screenshots).
  - With Reduce Motion on, strips and the input row don't slide.
  - VoiceOver reads Compose, Send, Close keyboard and the field by their labels, and announces a new line as "{Name}: {text}".
  - Chat text measures ≥ 4.5:1 against the 30% panel and the 60% strips over the brightest zone backdrop.
- [ ] **AC-PCP-16 (localization)**: With +40% pseudo-localized strings, the placeholder ends in "…" and failure lines wrap to at most 3 lines. A line in Japanese with emoji renders with no missing-glyph boxes.

---

## Open Questions

| ID | Question | Owner | Blocking? |
|---|---|---|---|
| **OQ-PCP-1** | **Gap A**: a client chat state (buffer, own-line states, matching) and the shared client party state (`party-panel.md` OQ-PP-4). `src/Client` has neither | lead-programmer | **Yes**, epic |
| **OQ-PCP-2** | **Gap B**: the throttle constants (`PartyChatThrottle`, ServerLogic only) need to be readable on the client: move them to Foundation next to `PartyChatWireConstants`, or mirror them | lead-programmer | **Yes**, for the throttle seconds only |
| **OQ-PCP-3** | The chat text-size setting (Small 12 / Default 14 / Large 20; the accessibility doc's two rows disagree: 14 vs 16 default) belongs to a Settings spec, not yet written | ux-designer | No |
| **OQ-PCP-4** | The new-message sound asset (Audio System GDD, not yet authored) | audio-director | No |
| **OQ-PCP-5** | **Gap C**: a client signal for "the local player's cycle timer is running". Until it exists, the wide panel doesn't dim | gameplay-programmer | No |
| **OQ-PCP-6** | Tap a sender name to inspect (`senderEntityId`): post-MVP; the Player Card's only action (Invite) is useless for a party member | game-designer | No |
| **OQ-PCP-7** | Right-to-left scripts in player text: post-MVP | localization-lead | No |
| **OQ-PCP-8** | **`hud.md` amendment** (ask first): Zone D text 11 sp → 14 sp; "~170 dp on SE" → the narrow layout; "6 lines / 12-message history" → 4 lines / 50; the typing layout; Zone G loot notifications start 8 dp above the top of Compose (both layouts; corrected by the review 2026-11-27); OQ-HUD-7 (thumb reach) answered here: Compose is one low-frequency tap, and the keyboard replaces the combat controls while typing | ux-designer | **Applied 2026-11-27** |
| **OQ-PCP-9** | **`party-chat.md` notes** (ask first): `CHAT_HISTORY_DISPLAY_COUNT` = 50 closes OQ-PC-4; the "Sending too quickly" toast is replaced by the inline failure line + Send shake; the keyboard-active layout is the split layout, not a raised panel; narrow screens use preview lines + Compose | game-designer | **Applied 2026-11-27** (dated notes; OQ-PC-4 closed; UX flag) |
| **OQ-PCP-10** | **`combat-ui.md` CR-CUI-21 note** (ask first): the "combat-collapsed mode" is this spec's narrow layout, chosen by corridor width in and out of combat | ux-designer | **Applied 2026-11-27** |
| **OQ-PCP-11** | **Pattern library** (ask first): Character Counter (Send stays enabled at exactly the limit); new **Chat Preview Lines**; Persistent Chat Panel line states (Sending / Failed / local line) and the "New ↓" chip; Keyboard-Slide Layout Shift split-typing variant; Compose Button corridor position on narrow screens | ux-designer | **Applied 2026-11-27** |
| **OQ-PCP-12** | The chat font's fallback chain (CJK, emoji, accented Latin) for player-typed text | art-director + ui-programmer | No (before ship) |
