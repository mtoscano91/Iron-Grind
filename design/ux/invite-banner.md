# UX Spec: Party Invite Banner

> **Status**: Approved (lean `/ux-review` 2026-11-27: 0 blocking, 2 nits fixed; first review NEEDS REVISION, 1 blocking + 4 advisory, all fixed). Implementation gated on OQ-IB-9 (and OQ-IB-1 for the class icon)
> **Author**: Manuel Toscano + Claude Code (ux-designer)
> **Last Updated**: 2026-11-27
> **Journey Phase(s)**: Grinding; no player journey map exists — context taken from `design/gdd/party-system.md` Player Fantasy
> **Platform Target**: iOS (primary), Android later; touch only, landscape (`technical-preferences.md`)
> **Template**: UX Spec
> **GDD Source**: design/gdd/party-system.md (Approved) — UI Requirements (invite banner), CR-PS-3/4; design/gdd/death-and-respawn.md CR-DR-15
> **UI Framework**: UI Toolkit — UIDocument / VisualElement / UXML / USS (ADR-005)
> **Scope**: The banner an invited player sees, its Accept / Decline answer, and the result of that answer. The inviter's side (invite by name, answers) is in `design/ux/party-panel.md`.

---

## Purpose & Player Need

The Invite Banner is how a solo player learns that someone wants them in a party, and how they answer. It appears on its own, over the game, while the player is doing something else, often fighting. Its job is to say **who** is asking (name, level, class) and **how long** the player has to answer (60 s, CR-PS-4). It lets them answer with one tap and doesn't interrupt what they're doing.

**The player arrives wanting to** decide quickly: "Who is this? Do I want to group with them?", and then get back to the fight.

**What goes wrong without it, or with a bad one:**
- Invites go unseen and expire, so groups don't form and Social Gravity loses its main way in.
- A banner that covers the controls or the target frame mid-pull gets someone killed, and invites start to feel like spam.
- A banner without the class or level leaves the player guessing: "a level-3 Guardian" and "a level-24 healer" are very different offers.

**Design commitments that follow from this purpose:**
1. **Who, at a glance:** the inviter's name, level and class icon on one line *(user decision 2026-11-27: class icon kept, which needs a wire field, Data Requirements)*.
2. **One tap to answer.** Accept and Decline answer straight away, with no confirmation, because both can be undone: you can leave a party, and you can be invited again.
3. **It never blocks play.** No pause and no dimming. It never covers the joystick, the skill buttons or the target. Taps outside it go to the game. The GDD's "tapping outside the banner is a no-op" means the tap doesn't *dismiss* the banner; it doesn't mean the banner swallows the tap.
4. **Saying no costs nothing.** Decline is as easy to reach as Accept, and letting the timer run out is a valid answer. There's no guilt wording.
5. **An honest timer:** the countdown runs to the server's expiry tick, not a local guess.

**No spam guard at MVP** *(user decision 2026-11-27)*. Decline is the only tool; the server's per-recipient invite queue cap already limits volume. A block or mute option is an open question.

---

## Player Context on Arrival

The game always sends the player here; they never choose to open it.

| # | Arrival | Just before | Assumed state | Design consequence |
|---|---|---|---|---|
| 1 | **Mid-combat** (most common for a grinder) | Pulling or fighting mobs; thumbs on the joystick and skills | Busy, maybe in danger | Must not cover the controls or the target. Answering can wait while the timer shows how long they have |
| 2 | **Idle**: in town or between pulls | Walking, looting, sorting the bag | Calm | The easy case: read, tap, done |
| 3 | **Expecting it** | A friend said "I'll invite you" in another channel | Waiting, purposeful | Must appear at once and be easy to find, even if the player is on a menu screen |
| 4 | **On a menu screen**: Inventory, Shop, Enhancement, Party Panel (perhaps typing a name with the keyboard up) | Managing items or inviting someone themselves | Focused on the screen | The banner draws above every screen (GDD). It must stay clear of the iOS keyboard and the screen's own buttons under it |
| 5 | **Dead**, with the death countdown running | Just died | Idle for 5–10 s | Accept and Decline work (CR-DR-15). The banner stays clear of the death panel in the top-center slot (`death-overlay.md` OQ-DO-9) |
| 6 | **A second invite right after the first** | Just answered, or let the first expire; a queued invite is delivered next | Mildly surprised | A new banner for the new inviter. It must be clear that it's a *different* person, not the same invite again |
| 7 | **Coming back to the app** | Backgrounded with an invite pending | Returning | If the invite is still valid, show it with the time left. If it has already expired, show nothing |

**One banner for every context** *(user decision 2026-11-27)*. The same full banner shows in combat, out of combat, on menu screens and while dead. There is no compact or deferred combat variant; Layout keeps it clear of the controls and the target instead.

**No first-time tutorial:** the banner explains itself.

**Frequency:** rare for a pure soloer, a few times per session for social players.

---

## Navigation Position

The banner is not a screen and isn't on the screen stack. It lives on its own **top UI layer**, above the HUD and above every pushed screen (Inventory, Shop, Enhancement, Party Panel and their overlays), as the GDD requires ("must render above all other UI layers"). It shows over the world, over menus and while dead.

- It never shows on the login screen, on the zone loading screen or over the reconnect UI, because invites only exist while the character is in a zone.
- The player can't open it; only `PartyInviteReceived` does.
- There is at most one banner at a time, since the server holds one pending invite per recipient and queues the rest (CR-PS-4).
- Only solo players are invited: the server answers `AlreadyInParty` to an inviter whose target is in a party. So the banner never has to say "leave your party first".

---

## Entry & Exit Points

| Entry Source | Trigger | Player carries this context |
|---|---|---|
| Server | `PartyInviteReceived` that isn't a repeat of the banner on screen, with an expiry tick still in the future | Whatever they were doing: world, menu, dead. Nothing is paused |
| Server, a repeat | The same `PartyInviteReceived` again (the 5 s re-send, CR-PS-4): same `inviterCharacterId` **and** same `inviteExpiryTick` as the banner on screen | Ignored. The banner and its timer don't restart. A message from the same inviter with a **different** expiry tick is a new invite (the old one expired on the server and the inviter invited again): the timer restarts from the new tick *(review fix 2026-11-27)* |
| Server, the next invite | `PartyInviteReceived` from a *different* inviter after the previous banner closed | A fresh banner (Player Context #6) |

| Exit Destination | Trigger | Notes |
|---|---|---|
| Back to what they were doing | **Decline** | Closes at once. `PartyInviteResponse(accepted = false)` is sent; the inviter is told (`Declined`) |
| "Joining…" on the banner, then the HUD | **Accept** | `PartyInviteResponse(accepted = true)`. A `PartyStateUpdate` showing the new party → the banner closes, the HUD party frames appear and the join sound plays |
| The reason on the banner, then back | Accept fails: `PartyInviteResult` (`PartyFull`, `LevelRange`, `Expired`) or no answer in 10 s | The banner shows the reason with ✕ and closes after 5 s or on ✕ *(user decision 2026-11-27: on the banner, not a toast)*. Texts in States |
| Back | **Timer reaches 0** (the expiry tick) | Closes with no message: the player saw it and chose not to answer |
| Closed | Zone change, transport lost, session ended | The invite ends with the zone session |
| (stays) | Death, respawn, a screen opening or closing underneath | The banner stays put and keeps working |

**What the server tells the invited player** (`PartyInviteService`):
- Decline is answered to the inviter only.
- A failed Accept is answered to the invited player with `PartyInviteResult`.
- An Accept that matches no pending invite (it expired, or the inviter vanished) is ignored, with no answer. The 10 s no-answer rule covers it.
- Nothing is sent to the invited player when the invite expires or when the inviter disconnects. The banner follows its own expiry tick, and a vanished inviter is only noticed on Accept (Open Questions).

**One-way exits:** Accept and Decline can't be taken back, but neither is costly: you can leave a party, and you can be invited again.

---

## Layout Specification

### Information Hierarchy

1. **Who:** class icon, name, level.
2. **The answer:** Decline on the left, **Accept** on the right (primary, nearer the right thumb; the same order as the confirmation overlays).
3. **Time left:** "42 s" plus a draining bar.
4. **What it is:** "invites you to a party".

*(User decisions 2026-11-27: this order; top-center, push-down placement.)*

### Layout Zones

The banner is one 280 × 106 dp panel, centered horizontally inside the Safe Area Container. Answering an invite is a low-frequency, non-combat tap, so the top of the screen meets the art bible §7.1 thumb-reach rule ("top half: low-frequency taps only"), like dismissing the target frame. The bottom of the screen is ruled out: the joystick spawns anywhere in the left 45% and the skill buttons fill the right.

| Context | Position (iPhone SE 667 × 375) | What moves |
|---|---|---|
| **HUD, alive** | Top-center slot, y 8–114, x 193.5–473.5 | The target frame, buff tray or player card slide down to start at y 122 (8 dp below the banner) while it shows, and return when it closes |
| **HUD, dead** | Directly **below** the death panel: y 120–226 | Nothing; the death panel stays on top (`death-overlay.md` OQ-DO-9) |
| **On a pushed screen** (Inventory, Shop, Enhancement, Party Panel), alive or dead | Top-center, y 8–114 | Nothing. The banner covers the top-middle of the screen while it shows; the screen's ✕ (top-right) stays clear. The screens are opaque, so the HUD's death panel isn't visible there |
| **Over a modal card** (Destructive Confirmation Overlay, Enhancement outcome cards, Blocking Progress Overlay, First-Use Rules Card) | Top-center, y 8–114, above the backdrop | Nothing; the card doesn't move. The banner may cover the top of a centered card (its title or summary) while it shows. Accepted: the card's buttons sit at its bottom and stay clear, and one tap on Decline clears the banner *(review fix 2026-11-27)* |

**Fit checks (SE):**
- Width: it sits between the player's bars (ending at x 184) and the Party button (starting at x 475), the same footprint as the death panel.
- The target frame pushed down: y 122–174, with the buff tray below it, inside the 320 dp safe height.
- Dead: the banner reaches y 226 and overlaps the joystick spawn area (x < 300, y > 150). That's acceptable because movement is disabled while dead.
- Keyboard up (Party Panel name field): the banner at y 8–114 stays above the keyboard (which starts around y 175). On the Party Panel it covers the left ~35 dp of the name field's top edge (field x 439–659, y 88–132). The rest of the field stays tappable *(accepted 2026-11-27)*.
- Wider phones: the banner stays 280 dp, centered.

### Component Inventory

| Component | Content | Interactive | Pattern |
|---|---|---|---|
| Banner panel | Panel Dark background, 1 dp Panel Border plus an accent edge (art bible; art-director) so it reads as "for you". Opaque | No (the panel itself) | **New: Timed Prompt Banner** (flag for the library) |
| Class icon | 20 dp icon for the inviter's class (new wire field, Data Requirements) | No | Same icons as the party frames' role badge |
| Name and level | "Bren · Lv.24": name 14 sp Bold, level 14 sp | No | — |
| Time left | "42 s", 14 sp, tabular digits, right-aligned on line 1. Counts to the expiry tick | No | — |
| Subtitle | "invites you to a party", 14 sp Secondary Text | No | — |
| Decline | Secondary (outlined), 128 × 44 dp, left | Yes | — |
| Accept | Primary, 128 × 44 dp, right. Shows a spinner and "Joining…" after the tap | Yes | Confirm Button with Spinner |
| Time bar | A 4 dp bar along the bottom edge, draining from full to empty | No | — |
| Failure line (replaces the subtitle and the buttons) | The reason, e.g. "Bren's party is full.", 14 sp, wraps up to 3 lines. ✕ (44 dp) replaces the timer | ✕ only | — |

**Internal layout (106 dp):** 8 padding · line 1 (24) · line 2 (18) · 6 · buttons (44) · 2 · time bar (4). Buttons: 128 + 8 + 128 = 264 = 280 − 2 × 8.

### ASCII Wireframe

HUD, alive, with a target selected (iPhone SE):

```
┌ Zone A ─────────┐  ┌──────────────── 280 dp ────────────────┐  ┌ C ──────┐
│ Aria  Lv.22     │  │ 🛡 Bren · Lv.24                   42 s │  │ [👥][🎒]│
│ HP ███████████  │  │ invites you to a party                 │  │ minimap │
│ MP █████        │  │ ┌─────────────┐  ┌───────────────────┐ │  │         │
│ ━━━━━━━━━ XP    │  │ │   Decline   │  │      Accept       │ │  │         │
│                 │  │ └─────────────┘  └───────────────────┘ │  │         │
│                 │  └━━━━━━━━━━━━━━━━━━━━━━━━━━━━░░░░░░░░░░░░┘  │         │
│                 │       ┌ Goblin Lv.18 ──────────┐             │         │
│                 │       │ ████████████░░░░       │  (moved)    │         │
│                 │       └────────────────────────┘             │         │
```

Dead (HUD):

```
                     ┌──────── death panel 280 × 104 ─────────┐
                     │ Defeated · Respawning in 6 s           │
                     └────────────────────────────────────────┘
                     ┌──────────────── banner ────────────────┐
                     │ 🛡 Bren · Lv.24                   42 s │
                     │ invites you to a party                 │
                     │ [   Decline   ]  [      Accept       ] │
                     └━━━━━━━━━━━━━━━━━━━━━━━━━━━━░░░░░░░░░░░░┘   y 120–226
```

Accept failed:

```
┌────────────────────────────────────────┐
│ 🛡 Bren · Lv.24                     ✕  │
│ Bren's party is full.                  │
│                                        │
└────────────────────────────────────────┘   closes after 5 s or on ✕
```

---

## States & Variants

| State / Variant | Trigger | What Changes |
|---|---|---|
| **Shown** (default) | `PartyInviteReceived` from a new inviter, with time left ≥ 1 s | The banner appears (Transitions); Zone B content slides down. The timer counts down to the expiry tick in real time |
| **Arrived too late** | Expiry already passed or < 1 s left (for example, delivered as the app returned from background) | Nothing shows; no response is sent |
| **Repeat** | The same `inviterCharacterId` and the same `inviteExpiryTick` again (the 5 s re-send) | Nothing changes |
| **Re-invited** | The same `inviterCharacterId` with a different `inviteExpiryTick` while the banner shows (the old invite expired on the server a moment before the local timer reached 0, and the inviter invited again) | The timer and bar restart from the new expiry tick; no sound, no animation *(review fix 2026-11-27)* |
| **Last 10 s** | Time left ≤ 10 s | The time bar turns Warning amber. The digits already show the time, so color isn't the only signal. No sound |
| **Joining** | Accept tapped | Accept shows a spinner and "Joining…"; Decline is disabled; the timer stops and hides (the answer decides now) |
| **Joined** | `PartyStateUpdate` showing a real party that contains you | The banner fades out. The HUD party frames appear and the join sound plays (HUD). If the Party Panel is open, it shows the new party (`party-panel.md`) |
| **Join failed** | `PartyInviteResult` for this invite while Joining | The failure line (texts below) and ✕. Closes after 5 s or on ✕ |
| **No answer** | Joining, with nothing within 10 s | Failure line: "Couldn't join. The invite may have ended." |
| **Expired** | Timer reaches 0 | Both buttons disable at 0 and the banner fades out. No message, no response sent (the server expires it) |
| **Replaced** | `PartyInviteReceived` from a *different* inviter while a banner is shown | The old inviter vanished and the server promoted the next queued invite without telling this player (`PartyInviteService.CancelFor`), so the old invite is over. The old banner crossfades to the new one. **While Joining:** the Accept can't have worked (after a successful join the server fails the next queued invite with `AlreadyInParty` and never delivers it), so Joining ends at once and the banner crossfades to the new one; no failure line *(review fix 2026-11-27)*. While showing a failure line, the new banner waits until that one closes |
| **Next invite** | A queued invite is delivered after this banner closed | A fresh banner after a 300 ms gap, so it reads as a new invite, not the same one |
| **Death while shown** | Local death | The banner moves below the death panel (180 ms slide); its timer and buttons keep working (CR-DR-15) |
| **Respawn while shown** | The death panel leaves | The banner moves back up to the top slot (180 ms slide) |
| **Screen opened or closed underneath** | A screen pushes or pops | The banner jumps to that context's position (Layout), with no animation |
| **Closed by the session** | Zone change, transport lost, session ended | Closes at once; no message |

**Join-failure texts** ({Name} = the inviter's name from the banner). A `PartyInviteResult` reaches the invited player only as an answer to their Accept (`PartyInviteService.HandleResponse`), with one of five codes: `PartyFull`, `LevelRange`, `AlreadyInParty`, `TargetNotFound` or `Expired`.

**Routing rule** *(review fix 2026-11-27)*: the same player can also have their own invites waiting on the Party Panel, whose answers use the same message. So the client checks the banner first: while the banner is Joining, a `PartyInviteResult` with one of those five codes and an id equal to the banner's `inviterCharacterId` belongs to the banner. Only results the banner doesn't take go on to the panel's answer pairing (`party-panel.md` "Matching answers to names").

*Mutual invites (accepted edge case, lean review 2026-11-27)*: if the player also has their own invite to the same character waiting on the panel, a result for that invite (for example `Expired`) carries the same id and, while Joining, the banner takes it. The wire can't tell the two apart. Accepted: it needs both invites at once and the answer landing inside the one round trip of Joining. If the join then succeeds, the panel drops its pending line for that name when `PartyStateUpdate` shows that character in the player's party (the invite no longer matters).

| `PartyInviteResult` | Text |
|---|---|
| `PartyFull` | "{Name}'s party is full." |
| `LevelRange` | "You're outside the level range of {Name}'s party." (the range is set by the party's leader, CR-PS-3) |
| `Expired` | "This invite has ended." |
| `TargetNotFound` | "{Name} is no longer here." |
| `AlreadyInParty` / any other | "You can't join this party right now." |

**No empty or loading state:** the banner exists only while an invite does.

---

## Interaction Map

Touch only, landscape, no gamepad (`technical-preferences.md`).

| Component | Action | Immediate feedback | Outcome |
|---|---|---|---|
| Accept | Tap | Press state, then spinner + "Joining…" | `PartyInviteResponse(accepted = true)`; States: Joining |
| Decline | Tap | Press state | `PartyInviteResponse(accepted = false)`; the banner closes |
| Accept / Decline at 0 s, or Decline while Joining | Tap | None (disabled) | Nothing sent |
| ✕ (failure line) | Tap | Press state | The banner closes |
| Banner body (outside the buttons) | Tap | None | Nothing. The panel absorbs the tap, so it doesn't fall through to the world |
| Anywhere outside the banner | Tap / drag | — | Goes to the game or screen as usual. The banner doesn't dismiss (GDD: "tapping outside the banner is a no-op") |

There are no swipes, long-presses or swipe-to-dismiss gestures.

---

## Events Fired

| Player action | Event fired | Payload |
|---|---|---|
| Accept | `PartyInviteResponse` (R-OD) | `inviterCharacterId`, `accepted = true` |
| Decline | `PartyInviteResponse` | `inviterCharacterId`, `accepted = false` |
| Expiry, ✕, close by the session | None | The server expires the invite itself |

**Accept changes persistent party state on the server.** It's an existing, validated server message; the UI owns no party state. **No analytics at MVP.** Invite acceptance rates would be measured on the server, which sees every response.

---

## Transitions & Animations

Art bible 7.4. Durations are UI tuning values. The Reduce Motion column applies when motion reduction is on (`design/accessibility-requirements.md`).

| Transition | Default | Reduce Motion |
|---|---|---|
| Banner appears | 180 ms ease-out: slides down 16 dp and fades 0 → 1 | 180 ms fade |
| Zone B content moves down / back | 180 ms ease-out, in sync with the banner | Instant |
| Banner closes (Decline, Joined, ✕, Expired) | 100 ms fade | Same |
| Replaced by another inviter | 100 ms fade out, 180 ms fade in | Same |
| Next invite after a close | 300 ms gap, then "Banner appears" | Same |
| Moves below the death panel / back up | 180 ms ease-out slide | Instant |
| Time bar | Drains continuously; turns amber at ≤ 10 s (instant color change) | Same |
| Button press | 80 ms scale to 0.94 and back | No scale |
| Accept → Joining | Spinner (Confirm Button with Spinner) | Same |
| Failure line | Instant swap | Same |

**Sound:** the invite-received sound plays once when a banner appears: for a new invite and for the new banner in a Replaced crossfade, never for a repeat. It should be "attention-getting but not alarming" (party-system.md Audio); the actual sound waits for the Audio System GDD. The join sound belongs to the HUD party frames.

**No haptics** *(user decision 2026-11-27)*. Consistent with the other specs; haptic cues stay a post-launch candidate (`accessibility-requirements.md`).

---

## Data Requirements

| Data | Source | Read / Write | Notes |
|---|---|---|---|
| Invite id | `PartyInviteReceived.inviterCharacterId` (R-OD 0xE173), with `inviteExpiryTick` | Read | The pair (inviter, expiry tick) dedupes the 5 s re-send; the inviter id is echoed in the response and matches `PartyInviteResult` answers (Routing rule, States) |
| Inviter name, level | `PartyInviteReceived.inviterName` (≤ 24 UTF-8 bytes) / `.inviterLevel` | Read | |
| Inviter class icon | **Gap A: a new `byte inviterClassType`** in `PartyInviteReceived` → `IClassRegistry.GetClass(classType)` → icon | Read | Not on the wire today (the same gap as `party-panel.md` Gap A). The body becomes 16–40 bytes |
| Time left | At receipt: `(inviteExpiryTick − newest server tick) / TICK_RATE_HZ`, where the newest server tick is the latest envelope `ServerTickNumber` the client has seen after processing that frame's messages, not the invite message's own tick. Then counted down locally on a wall clock that keeps running while the app is suspended | Read | No new clock: `ClientZoneSession` already keeps the last envelope tick. Using the newest tick matters when messages were held in the socket buffer while the app was suspended: the invite's own tick is old, so it would show a full 60 s for an invite that has already expired *(review fix 2026-11-27)*. On resume, time left is recomputed the same way once fresh messages arrive |
| Join result | `PartyStateUpdate` (joined) or `PartyInviteResult` (failure; sent to the invited player only as an answer to Accept, taken by the banner first per the Routing rule) | Read | Via the shared client party state (`party-panel.md` OQ-PP-4), which also holds the current invite |
| Position | The client death state (`death-overlay.md` OQ-DO-3) and the screen stack | Read | Which layout context applies |
| Answer | `PartyInviteResponse` (R-OD 0xE174) | Write (server request) | The UI owns no party state |

**Gap A: the inviter's class.** `PartyInviteReceived` gains `byte inviterClassType` *(user decision 2026-11-27)*. Needs amendments to `networking-wire-protocol.md` and `party-system.md` (ask first), plus a codec change (OQ-IB-1).

**Gap B: the invited player is never told that an invite ended early.** When the inviter disconnects or leaves the zone, the server removes the invite and tells the invited player nothing (`PartyInviteService.CancelFor`). If another invite is queued, the Replaced state covers it. Otherwise the banner keeps counting down a dead invite, and an Accept gets no answer until the 10 s no-answer rule. Proposal (non-blocking, OQ-IB-2): the server also sends `PartyInviteResult(Expired, inviterCharacterId)` to the invited player, and the banner closes with "This invite has ended." on the failure line.

**Nothing real-time** beyond the countdown, which runs on the local clock.

---

## Accessibility

Standard tier (`design/accessibility-requirements.md`).

| Requirement | How the banner meets it |
|---|---|
| Touch targets (≥ 44 × 44 pt, 8 pt apart) | Accept and Decline 128 × 44 dp, 8 dp apart; ✕ 44 × 44 |
| Text size | **Fixed**, like the death panel: HUD text doesn't scale (accessibility-requirements: "HUD text is fixed (layout-constrained)"). So every line is at or above the 14 sp floor for critical HUD text: name 14 sp Bold, level and timer 14 sp, subtitle and failure line 14 sp, buttons 16 sp |
| Contrast ≥ 4.5:1 | Primary Text on Panel Dark about 14:1; Secondary Text (`#9A9DA6`) about 6.3:1. The time bar is ≥ 3:1 against the panel in both its normal and amber colors |
| No colour-only signals | The amber time bar repeats the digits; a failure is in words |
| Reading time (≥ 4 s for auto-dismissing actionable text) | The failure line stays 5 s and can be closed with ✕. The 60 s answer window is the server's rule (CR-PS-4); missing it costs nothing, since you can be invited again |
| Motion reduction | Fades only (Transitions) |
| Flash | None |
| Haptics | None (Transitions) |
| Screen reader (VoiceOver deferred post-launch, as in the sibling specs) | Labels defined now. Announced once on appearing (assertive): "Party invite from Bren, Guardian, level 24. 60 seconds to answer." Buttons: "Accept invite from Bren" / "Decline invite from Bren". Joining and the failure text are announced once (polite) |

---

## Localization Considerations

| Element | English (chars) | Room | +40% fits? | Priority |
|---|---|---|---|---|
| Line 1: icon + name (16 chars max, CR-AUTH-13) + " · Lv.24" + "60 s" | ~28 | 264 dp at 14 sp | Names aren't translated; "Lv." and "s" localize short: Yes | Medium |
| Subtitle "invites you to a party" | 22 | ~35 chars at 14 sp | 31: Yes | Low |
| Decline / Accept / "Joining…" | 7 / 6 / 8 | ~12 chars at 16 sp in 112 dp | 10–11: Yes | Medium |
| Failure texts (longest: "You're outside the level range of {Name}'s party.", ~66 chars with a 16-char name) | ~66 | 2 lines; room for 3 (70 dp) | 3 lines: Yes | Medium |

**Overflow rules:**
- The failure line wraps up to 3 lines; nothing truncates.
- A name never truncates: 16 ASCII characters fit line 1 beside the level and the timer.

**Strings:**
- String-table keys: `invite.subtitle`, `invite.accept`, `invite.decline`, `invite.joining`, `invite.time_left` {N}, the five failure keys with {name}, `invite.no_answer`, `invite.ended`, the VO labels.
- **No word order in code**; `{name}` sits inside the strings.
- Seconds use locale digits; "{N} s" needs plural forms in the VO label (ICU).
- **Names aren't translated** (ASCII per CR-AUTH-13).
- **Writer pass** on all strings (OQ-IB-3).

---

## Acceptance Criteria

- [ ] **AC-IB-01 (performance)**: The banner is fully shown within **200 ms** of `PartyInviteReceived` arriving (180 ms animation), with no dropped frames during combat on the oldest supported iPhone.
- [ ] **AC-IB-02 (content)**: An invite from Bren (Guardian, Lv.24) shows the class icon, "Bren · Lv.24", "invites you to a party", and a timer starting at 60 s (±1 s) that counts down in real time.
- [ ] **AC-IB-03 (placement, alive)**: On an iPhone SE and a Dynamic Island iPhone, the banner sits top-center and doesn't overlap the player's bars or the Party button. A selected target's frame and the buff tray move below it and return when it closes (screenshots).
- [ ] **AC-IB-04 (dead)**: While dead, the banner sits directly below the death panel. Accept works. After the respawn, the banner moves back to the top slot.
- [ ] **AC-IB-05 (accept)**:
  - Accept → spinner and "Joining…" → the banner closes, the HUD party frames appear, and the join sound plays once.
  - With the Party Panel open, the panel shows the new party.
- [ ] **AC-IB-06 (decline)**: Decline closes the banner at once. The network log shows `PartyInviteResponse(accepted = false)`, and the inviter sees "{name} declined your invite."
- [ ] **AC-IB-07 (repeat)**:
  - A second, identical `PartyInviteReceived` (same inviter, same expiry tick) changes nothing: the timer doesn't restart and no second sound plays.
  - A `PartyInviteReceived` from the same inviter with a later expiry tick, injected while the banner shows, restarts the timer from the new tick, with no sound.
- [ ] **AC-IB-08 (expiry)**:
  - At 0 s both buttons disable and the banner fades out, with no message and no response sent (network log).
  - An invite arriving with < 1 s left shows nothing.
- [ ] **AC-IB-09 (join failures)**:
  - After Accept, each injected `PartyInviteResult` code shows its exact text from the States table; the failure closes after 5 s or on ✕.
  - With the answer withheld, "Couldn't join. The invite may have ended." appears after 10 s.
  - With the player's own invite to Dara still waiting for its first answer on the Party Panel, accepting Bren's invite and injecting `PartyInviteResult(LevelRange, Bren)` shows the level-range text on the banner. The panel's pending line for Dara doesn't change.
- [ ] **AC-IB-10 (replaced)**:
  - An invite from a different inviter while a banner shows crossfades to the new banner, and the invite sound plays once.
  - While "Joining…", the new inviter's invite ends Joining at once and the banner crossfades to it, with no failure line.
  - While a failure line shows, the new banner waits until the failure line closes.
- [ ] **AC-IB-11 (next invite)**: After Decline, a queued invite's banner appears after a visible gap (≥ 300 ms).
- [ ] **AC-IB-12 (play not blocked)**: With the banner shown, the joystick, the skill buttons and target selection work as usual. A tap on the banner's body does nothing and doesn't reach the world.
- [ ] **AC-IB-13 (screens)**: Over the Inventory and the Party Panel, the banner sits top-center, and the screen's ✕ stays reachable. With the Party Panel keyboard up, the banner is fully visible.
- [ ] **AC-IB-14 (accessibility)**:
  - Every target is ≥ 44 × 44 pt (screenshot with a measure overlay).
  - All banner text is ≥ 14 sp.
  - With Reduce Motion on, there's no slide: fades only.
- [ ] **AC-IB-15 (localization)**: With +40% pseudo-localized strings nothing truncates, and the longest failure text wraps to at most 3 lines.
- [ ] **AC-IB-16 (background)**:
  - Background the app for 20 s with 50 s left; on return the timer shows about 30 s.
  - An invite delivered on resume whose expiry tick is already behind the newest server tick shows nothing.

---

## Open Questions

| ID | Question / action | Owner | Blocking? |
|---|---|---|---|
| **OQ-IB-1** | Gap A: `byte inviterClassType` in `PartyInviteReceived` (`networking-wire-protocol.md`, `party-system.md`, codec). Ask before amending | network-programmer | **Yes**, for the class icon |
| **OQ-IB-2** | Gap B: tell the invited player when an invite ends early (`PartyInviteResult(Expired, inviterCharacterId)` to the target from `CancelFor`) | network-programmer | No |
| **OQ-IB-3** | Writer pass on all strings | writer | No |
| **OQ-IB-4** | Pattern library: add **Timed Prompt Banner** (top-layer prompt with a server-ended timer, two answers, an in-place result line). Ask first | ux-designer | **Applied 2026-11-27** |
| **OQ-IB-5** | `hud.md` amendment (ask first): the banner takes the top-center slot and pushes the target frame, buff tray and player card down; while dead it sits below the death panel. Closes `death-overlay.md` OQ-DO-9 | ux-designer | **Applied 2026-11-27** (hud.md Party Invite Banner section + Player Dead State line; death-overlay.md OQ-DO-9 closed) |
| **OQ-IB-6** | `party-system.md` notes (ask first): "tapping outside the banner is a no-op" means it doesn't dismiss, and taps pass through to the game; the class icon needs the new field (OQ-IB-1); the UX flag points to this spec | game-designer | **Applied 2026-11-27** (dated note under the invite banner bullets; UX flag) |
| **OQ-IB-7** | Block or mute invites (post-MVP; none at MVP, user decision 2026-11-27) | game-designer | No |
| **OQ-IB-8** | The invite-received sound asset (Audio System GDD, not yet authored) | audio-director | No |
| **OQ-IB-10** | Review fix 2026-11-27: `networking-wire-protocol.md` `PartyInviteResult` direction note said the accepting player gets only `PartyFull`; the server sends `PartyFull`, `LevelRange`, `AlreadyInParty`, `TargetNotFound` or `Expired` | ux-designer | **Applied 2026-11-27** (note corrected; `party-panel.md` routing line and AC-PP-05 widened) |
| **OQ-IB-9** | The shared client party state (`party-panel.md` OQ-PP-4) and the client death state (`death-overlay.md` OQ-DO-3) | lead-programmer | **Yes**, epic |
