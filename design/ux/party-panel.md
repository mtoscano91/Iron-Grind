# UX Spec: Party Panel

> **Status**: Approved (lean `/ux-review` 2026-11-27: 0 blocking, 2 nits fixed; first `/ux-review` the same day: NEEDS REVISION, 3 blocking + 7 advisory, all fixed). Implementation gated on OQ-PP-1, -3, -4 (and OQ-PP-2 for invite by name)
> **Author**: Manuel Toscano + Claude Code (ux-designer)
> **Last Updated**: 2026-11-27
> **Journey Phase(s)**: Grinding, party combat; no player journey map exists — context taken from `design/gdd/party-system.md` Player Fantasy
> **Platform Target**: iOS (primary), Android later; touch only, landscape (`technical-preferences.md`)
> **Template**: UX Spec
> **GDD Source**: design/gdd/party-system.md (Approved) — UI Requirements (persistent party panel), CR-PS-3/4/5/8/9, Visual/Audio table; design/gdd/death-and-respawn.md CR-DR-15
> **UI Framework**: UI Toolkit — UIDocument / VisualElement / UXML / USS (ADR-005)
> **Scope**: The party management screen and the in-world "tap a player → Invite" entry. The HUD party frames are in `design/ux/hud.md`; the invite banner gets its own spec (`design/ux/invite-banner.md`).

---

## Purpose & Player Need

The Party Panel is where the player sees their whole party and changes it. It shows who is in, at what level, who leads, who is away, and who isn't earning XP and why. It's also where they invite someone, leave, or, as leader, disband. The HUD party frames stay small (96 dp pills, name and HP only, `hud.md`), so this screen holds everything the frames can't.

**The player arrives wanting to** bring someone in ("my friend's online, invite them"), understand their party ("why is Cass greyed out? why did my XP per kill drop?"), or get out of it.

**What goes wrong without it, or with a bad one:**
- The only way to group is tapping a player who is standing nearby. A friend somewhere else in the zone can't be invited, and that undercuts Social Gravity.
- The GDD's frame data (level, leader crown, XP-ineligible mark, Ghost countdown) has nowhere to go. The player sees their XP per kill drop and can't learn why.
- Leave and Disband can't be reached, so a player is stuck in a party they want out of.

**Design commitments that follow from this purpose:**
1. **Roster first.** Each member row shows name, level, role, leader crown, status, and whether they get XP from kills.
2. **Invite is the main action.** An invite-by-name field sits on the screen itself, not behind a menu. The screen pulls people in (Social Gravity). *(User decision 2026-11-27.)*
3. **The XP cost is stated honestly**, in one plain line: "3 sharing XP: 80% each per kill." It's never a warning, because the party's real gain is kill speed (F-PS-1 design intent). *(User decision 2026-11-27.)*
4. **Leave and Disband are secondary**: smaller, set apart from Invite, never next to it.
5. **No social pressure.** The screen has no "find a party" nudges, no counters of players online, and no reminders to group up. Solo stays a first-class way to play (Party System Overview: "without locking the solo player out").

---

## Player Context on Arrival

The player always chooses to open this screen; the game never sends them here.

| # | Arrival | Just before | Assumed state | Design consequence |
|---|---|---|---|---|
| 1 | **Solo, wants a friend** | In town or between pulls; a friend said in another channel "I'm on" | Calm, purposeful | The panel must open when solo, even though the HUD frames are hidden. The name field is the first thing they reach. |
| 2 | **Nearby player** | Sees a player grinding the same mobs | Opportunistic, often mid-grind | They usually **don't open the panel**: tap the player → Invite (in-world entry, Navigation). The panel only has to show the result (pending, joined, refused). |
| 3 | **Curious member** | Noticed a greyed or "OUT" frame, an XP-ineligible notice, or a smaller XP per kill | Puzzled | Each row says *why* in words: "Away 3:12", "In another zone", "No XP: outside level range". The XP-share line explains the drop. |
| 4 | **Leader filling the party** | Mid-grind, maybe **mid-combat** *(allowed, user decision 2026-11-27)* | Time-pressured | The world keeps running, so the screen shows the player's own HP (Inventory precedent). Invite is reached in one tap from opening. |
| 5 | **Leaving** | End of session, or a party that isn't working | Possibly annoyed | Leave is easy to find but can't be hit by accident (placement or confirmation, Layout). |
| 6 | **Dead** | The death countdown is running *(allowed, user decision 2026-11-27; CR-DR-15 keeps party actions open while dead)* | Idle for 5–10 s | Everything works as when alive. Death while the panel is open does **not** close it (unlike the Inventory). The respawn behavior is in States. |
| 7 | **Removed while offline** | Came back to "You were removed from your party while offline." (party-system.md Edge Cases) | Mildly confused | The panel shows the solo state plainly. Nothing to fix. |

**No first-time tutorial** *(user decision 2026-11-27)*. The labels explain themselves. The level-range rule is shown where it bites: in the refusal text and on the ineligible row.

**Frequency.** Several times per session for social players, almost never for solo grinders. It mustn't feel heavy to open for a two-second check.

---

## Navigation Position

**HUD (in world) → Party Panel.** It's a screen pushed on the screen stack, like the Inventory; Layout decides between full screen and a side sheet. It opens from the new **Party button** in Zone C, any time the character is in the world: in or out of combat, alive or dead, solo or in a party *(user decisions 2026-11-27)*. It can't be reached from login or other menus.

**Player card.** This is a HUD layer in Zone B, not a screen. Tapping another player's character in the world shows it with the name, level and an **Invite** button *(user decision 2026-11-27)*. This is CR-PS-4 entry 1. Its "context menu → Party Invite" becomes a one-tap card instead of a menu. Party frame taps are not an entry: they pick a friendly target for healers (`skill-system.md` SingleFriendly).

**HUD amendment needed** (`hud.md`, ask before applying):
- Add the **Party button** to Zone C, left of the bag button: a 32 dp people icon with a 44 dp tap target.
  - iPhone SE fit: the tap target spans x 475–519. The bag button starts at 527, the target frame ends at 423 and the death panel ends at 473.5, so nothing overlaps. The column gets no taller.
  - Accessibility label: "Party" / "Party, {N} members".
- Add the **player card** to Zone B: it shares the slot with the target frame.

**Who can do what** (from the wire rules, `networking-wire-protocol.md` Party System Messages):
- Any member can invite, because `PartyInviteRequest` validation has no leader check. This needs confirming (Open Questions).
- Anyone can leave (`PartyLeaveRequest`).
- Only the leader can disband (`PartyDisbandRequest`; a non-leader gets `PartyInviteResult(NotLeader)`).

---

## Entry & Exit Points

| Entry Source | Trigger | Player carries this context |
|---|---|---|
| HUD | Tap the Party button | The cached party state (latest `PartyStateUpdate`, or solo) and their own HP. A sent invite still waiting for an answer shows as pending. |
| HUD, dead | The same button during the death countdown | The same, plus the countdown (shown in the panel; Layout). |

The **player card** doesn't open the panel. Its Invite sends `PartyInviteRequest` and the answer comes back as a toast. Accepting an invite from the **banner** doesn't open the panel either: the HUD frames appear (`design/ux/invite-banner.md`).

| Exit Destination | Trigger | Notes |
|---|---|---|
| HUD | Close button | Nothing is lost. A pending invite stays pending; its answer arrives as a toast. |
| (stays) | Leave confirmed, or Disband confirmed | The panel stays open and shows the result: solo state, or "Disbanding…" then solo. |
| (stays) | Death while open | It stays open (Player Context #6). |
| (stays) | `RespawnConfirmed` while open | It stays open, and the respawn plays behind it (States). |
| Zone loading screen | Zone change | It closes, as every screen does on a zone change. |
| Reconnect UI / login | Transport lost / session ended | It closes. |

**Player card exits:** Invite (sends, closes), ✕, a tap anywhere else, 5 s with no touch, the player leaving relevance, or the local player's death. It never shows while dead, because world taps select nothing then (`death-overlay.md`).

**One-way exits:** none on the panel itself. Leaving a party is one-way (rejoining needs a new invite); see the confirmation in Layout.

---

## Layout Specification

### Information Hierarchy

1. **The roster.** Every member in join order, including yourself ("You"). Each row shows the role badge, name, level, leader crown, live HP, status in words, and the XP mark.
2. **The XP-share line**: "3 sharing XP: 80% each per kill." Hidden when solo.
3. **Invite**: the name field, the Invite button, and the pending-invite line.
4. **Your own condition**: HP/MP while alive, the respawn countdown while dead.
5. **Leave party / Disband**: set apart and secondary.

*(User decisions 2026-11-27: this order; layout A, full screen in two columns; both Leave and Disband confirm.)*

### Layout Zones

Full screen inside the Safe Area Container, with an 8 dp outer margin and the same frame as the Inventory and the Shop.

| Zone | Position | Size | Content |
|---|---|---|---|
| **H: Header** | Top, full width | 44 dp | Title, vital strip (or the death line), Close |
| **R: Roster** | Left, below H | Width = safe width − 8 − 12 − 220 − 8 (SE: **419 dp**) | Up to 4 member rows (56 dp, 4 dp gaps), then the XP-share line (24 dp) |
| **I: Invite column** | Right, below H | **220 dp** fixed | The "Invite a player" label, name field, Invite button, pending line; Leave / Disband pinned to the bottom |

**Fit, iPhone SE (667 × 375):**
- Width: 8 + 419 + 12 + 220 + 8 = 667.
- Roster height: 44 + 8 + (4 × 56 + 3 × 4 = 236) + 8 + 24 = 320 from the top, inside 375 − 8.
- Invite column: field at y 88–132, Invite button y 140–184, pending line y 192–228. Leave/Disband are pinned at y 323–367.
- **Keyboard:** the iOS landscape keyboard on the SE is about 160–200 pt tall (more if the input bar shows, `login-registration.md` OQ-LR-1). The field's bottom edge (y 132) stays above it with no layout shift. The pending line and the bottom buttons are covered while typing, which is acceptable because they aren't needed while typing.
- Wider phones: R grows; I stays 220.

### Component Inventory

| Zone | Component | Content | Interactive | Pattern |
|---|---|---|---|---|
| H | Title | "Party (3/4)"; solo: "Party" | No | — |
| H | Vital strip | Own HP and MP, thin bars with numbers. The edge flashes red on damage | No | Resource Bar compact variant (as in Inventory) |
| H | Death line (replaces the vital strip while dead) | "Defeated · Respawning in {N} s" / "Defeated · Respawning…". Same clock and 300 ms grace as the death panel (`death-overlay.md`) | No | Status Countdown Panel (inline variant) |
| H | Close | ✕, 44 × 44 | Yes | — |
| R | **Member row** × 1–4 | Line 1: role badge 22 dp, name (14 sp Medium), "(you)" on your own row, crown 👑 on the leader, "Lv.24". Line 2: HP bar 120 × 8 dp (HP Red `#B3262E`) or the status text: "Dead" / "Away 3:12" (Ghost) / "In another zone" (OutOfZone). Right side: "No XP · level range" when `xpEligible = false` | **No** at MVP (no kick or promote messages exist) | **New: Party Member Row** (flag for the library) |
| R | Empty slot row (in a party with < 4) | Faint "Open slot" | No | — |
| R | Solo message (solo only, under your row) | "You're playing solo. Invite someone to form a party." | No | — |
| R | XP-share line | "{N} sharing XP: {P}% each per kill." N = members with `xpEligible`, P from F-PS-1 (90 / 80 / 70). Hidden when solo or when N ≤ 1 | No | — |
| I | Label | "Invite a player" | No | — |
| I | Name field | Placeholder "Character name". 3–16 characters (CR-AUTH-13). Trimmed; no client-side charset check beyond length | Yes | Input Field with Validation |
| I | Invite button | "Invite", 44 dp, primary. Disabled when the field is empty, the party is full, or an invite is in flight | Yes | Confirm Button with Spinner |
| I | Full hint (replaces the field and the button at 4/4) | "Your party is full." | No | — |
| I | Pending line | "Invite sent to Dara: waiting…" / "Dara has another invite; yours is queued." Stays until that invite's answer arrives (no local timer, States) | No | — |
| I bottom | Leave party | Secondary (outlined), 44 dp. Hidden when solo. For the leader of 3–4 the confirmation adds "Leadership passes to {next}." (CR-PS-8). With 2 members the confirmation says "This ends the party." instead (the server disbands a party that drops to one member) | Yes → confirmation | Destructive Confirmation Overlay (primary-style confirm) |
| I bottom | Disband | Secondary, 44 dp, **leader only, 3–4 members**, beside Leave (two buttons of ~106 dp, 8 dp apart) *(user-confirmed 2026-11-27)*. Hidden with 2 members, where Leave already ends the party; Leave then spans the column (220 dp) *(review fix 2026-11-27)* | Yes → confirmation | Same |
| HUD Zone C | **Party button** | 32 dp people icon, 44 dp target | Yes: opens the panel | New HUD element (hud.md amendment) |
| HUD Zone B | **Player card** | 220 × ~104 dp, target-frame anchor. Line 1: name (14 sp Bold) and ✕ (44 dp); line 2: "Lv.{N}"; then [Invite] (44 dp). Party members show "In your party" with no button | Yes | **New: Player Card** (flag for the library) |

**Library follow-ups:**
- The **Party Frame** entry is out of date (120 dp wide, cap 5). It should match `hud.md` (96 × 46 dp, cap 4) and say that frame taps are friendly targeting (`skill-system.md`).

### ASCII Wireframe

iPhone SE 667 × 375, leader view, party of 3:

```
┌───────────────────────────────────────────────────────────────────────────┐
│ Party (3/4)     HP ██████████░░ 812/1000  MP ████░░ 140/300          [✕] │
├───────────────────────────────────────────────┬───────────────────────────┤
│ ┌───────────────────────────────────────────┐ │ Invite a player           │
│ │🛡 Bren 👑               Lv.24             │ │ ┌───────────────────────┐ │
│ │   ███████████░░░                           │ │ │ Character name        │ │
│ ├───────────────────────────────────────────┤ │ └───────────────────────┘ │
│ │✚ Aria (you)             Lv.22             │ │ ┌───────────────────────┐ │
│ │   ████████████████                         │ │ │        Invite         │ │
│ ├───────────────────────────────────────────┤ │ └───────────────────────┘ │
│ │⚔ Cass                   Lv.16             │ │ Invite sent to Dara:      │
│ │   Away 3:12                                │ │ waiting…                  │
│ ├───────────────────────────────────────────┤ │                           │
│ │   Open slot                                │ │                           │
│ └───────────────────────────────────────────┘ │                           │
│ 2 sharing XP: 90% each per kill               │ [Leave party] [ Disband ] │
└───────────────────────────────────────────────┴───────────────────────────┘
  R: 419 dp · rows 56 dp · I: 220 dp · Leave/Disband 106 dp each, y 323–367
```

**Solo:**

```
│ Party                     HP ████████████ 1000/1000 ...                [✕] │
│ ┌───────────────────────────────────────────┐ │ Invite a player           │
│ │✚ Aria (you)             Lv.22             │ │ [ Character name      ]   │
│ │   ████████████████                         │ │ [       Invite        ]   │
│ └───────────────────────────────────────────┘ │                           │
│ You're playing solo. Invite someone to form   │                           │
│ a party.                                      │       (no Leave button)   │
```

**Dead** (only the header changes):

```
│ Party (3/4)     Defeated · Respawning in 6 s                          [✕] │
```

**Player card** (HUD, Zone B, after tapping a player in the world):

```
                ┌──────────────────────────────┐
                │ Dara                      ✕ │
                │ Lv.22                        │
                │ ┌──────────────────────────┐ │
                │ │          Invite          │ │
                │ └──────────────────────────┘ │
                └──────────────────────────────┘   220 × ~104 dp, target-frame anchor
```

**Leave confirmation** (leader):

```
        ┌──────────────────────────────────────────┐
        │            Leave the party?              │
        │ You'll need a new invite to rejoin.      │
        │ Leadership passes to Aria.               │
        │                                          │
        │     [  Cancel  ]      [ Leave party ]    │
        └──────────────────────────────────────────┘
```

With 2 members (leader or not), the body reads "This ends the party." and has no leadership line.

---

## States & Variants

**Panel**

| State / Variant | Trigger | What Changes |
|---|---|---|
| **Solo** | The cached state has `isSoloParty = true` | Title "Party"; only your row; the solo message; no XP line; no Leave/Disband |
| **Party** (default) | 2–4 members | Rows in join order, empty slots as "Open slot", the XP line, Leave (+ Disband for the leader of 3–4) |
| **Two members** | `memberCount = 2` | Disband is hidden for the leader; Leave spans column I. The Leave confirmation reads "Leave the party? This ends the party." with no leadership line, because the server disbands a party that drops to one member (`PartyMembershipStep`) *(review fix 2026-11-27)* |
| **Full** | `memberCount = 4` | The field and Invite button are replaced by "Your party is full." A typed draft is kept and comes back if a slot opens |
| **No party data yet** | Opened before the first `PartyStateUpdate` after a zone load (rare) | The roster shows "Loading party…"; Invite stays usable |
| **Invite in flight** | Invite tapped | Spinner on the button; the field is locked. Answer within 10 s → the next row; none → button and field re-enable, line: "No answer from the server. Try again." (Confirm Button with Spinner timeout) |
| **Invite pending** | `PartyInviteResult(Sent)` or `(Queued)` | Pending line: "Invite sent to Dara: waiting…" / "Dara has another invite; yours is queued." The line stays until that invite's answer arrives, with no local timer: a Queued invite starts its 60 s window only when it reaches the front of the recipient's queue, so its answer can come well after 60 s *(review fix 2026-11-27)*. Invite stays enabled for someone else; the line shows the **latest** invite, and answers to older ones arrive as toasts |
| **Invite answered** | A result, or a `PartyStateUpdate` that contains the invited character | The line shows the answer for 5 s (table below), then clears. **Joined:** the row appears (fade-in), no message |
| **Member change while open** | `PartyStateUpdate` (join, leave, status, leader, XP eligibility) | Rows update at once. The crown moves; Disband appears or disappears with leadership, or when the party size crosses 2. Stale updates are dropped (`IsNewerVersion`, CR-NET-7.5) |
| **Away (Ghost) row** | Slot status Ghost | "Away m:ss". The client stamps the time it **receives** the Ghost status and counts down 295 s (`SESSION_TTL_SECONDS` 300 − the 5 s grace, CR-PS-11), from real time. With no stamp (for example you reconnected yourself), plain "Away". It never shows "0:00": at zero it reads "Away" until the server removes the slot *(user decision 2026-11-27: local estimate, no wire change)* |
| **In another zone row** | OutOfZone | "In another zone"; no HP bar |
| **Dead row** | Dead | "Dead"; HP bar empty |
| **No XP row** | `xpEligible = false` (Online, out of the ±5 range) | "No XP · level range" on that row, your own included. Not shown for Away/Zone/Dead rows, where the status already says why |
| **Leave in flight** | Confirm in the Leave overlay | Spinner on the overlay's confirm; the solo `PartyStateUpdate` closes the overlay → **Solo**, and the line reads "You left the party." for 5 s. No answer in 10 s → the overlay re-enables with "No answer from the server. Try again." |
| **Disbanding** | Confirm in the Disband overlay → `PartyDisbanded` | The overlay closes; the roster dims with "Party disbanded."; the solo update follows within 10 s (CR-PS-9) → **Solo** |
| **Party ended by the other member** | `PartyDisbanded` while the cached snapshot has 2 members | The roster dims with "{Name} left. The party has ended." ({Name} = the other member in the cached snapshot), then **Solo**. Disband is hidden at 2 members, so at 2 a `PartyDisbanded` always means the other member left or their slot expired |
| **Leadership or size changes under an open overlay** | `PartyStateUpdate` with a new leader or member count | Disband overlay and you're no longer leader, or the party dropped to 2: it closes; the line reads "{Name} is now the leader." (leadership) or nothing (size). Leave overlay: the body updates in place (the "passes to" name, or "This ends the party." at 2 members) |
| **You're dead** | Local death state (`death-overlay.md` OQ-DO-3) | The header shows the death line instead of the vital strip. Everything else works |
| **Respawn while open** | `RespawnConfirmed` | The panel stays open; the teleport and fades happen behind it. The header switches back to the vital strip at T + 0.7 s (input return) |
| **Invite banner while open** | `PartyInviteReceived` | The banner draws above the panel (party-system.md UI Requirements: above all layers). Accepting while solo → the panel shows the new party (`invite-banner.md`) |
| **Closed by the session** | Zone change, transport lost, session end | Closes; the typed draft is dropped |

**Invite answers** (panel open: the pending line; panel closed or sent from the player card: a Toast) *(user decision 2026-11-27)*

| Result | Text | Toast when closed? |
|---|---|---|
| `Sent` | "Invite sent to Dara: waiting…" | Only from the player card: "Invite sent to Dara." |
| `Queued` | "Dara has another invite; yours is queued." | Yes |
| Joined (`PartyStateUpdate`) | none (the row appears) | No: the HUD frame appears |
| `Declined` | "Dara declined your invite." Also what the server sends when Dara's invite queue is full, though Dara never saw it (accepted for MVP, OQ-PP-15) | Yes |
| `Expired` | "Dara didn't answer." | Yes |
| `LevelRange` | "Dara is not within your party's level range (±5 of the leader)." | Yes |
| `AlreadyInParty` | "Dara is already in a party." | Yes |
| `PartyFull` | "Your party is full." Only when it answers one of your own pending invites. A result the invite banner takes (its Routing rule, `invite-banner.md` States) never reaches this table | Yes |
| `TargetNotFound` | "No player named Dara is in this zone." (same zone instance only, Data Requirements Gap B) | Yes |
| `NotLeader` (Disband race) | "Only the leader can disband the party." | Yes |

**Matching answers to names** *(review fix 2026-11-27)*. `PartyInviteResult` carries only the character id, and an invite by name has no id when it is sent. So the client keeps a queue of the requests it sent (the asked-for name, and the id when it came from the player card):
- The **first** answer to each request arrives in send order (R-OD is ordered). It is paired with the oldest request still waiting for its first answer. For a by-name request, it carries the resolved id, or 0 for `TargetNotFound` (Gap B). The client then records id → name.
- Later answers (`Declined`, `Expired`, the `Sent` that follows `Queued`) are matched by id.
- A `NotLeader` (id 0) answers a Disband, not an invite, and is never paired with an invite request.
- **The banner goes first** *(invite-banner review fix 2026-11-27)*. While the invite banner is Joining, a result with code `PartyFull`, `LevelRange`, `AlreadyInParty`, `TargetNotFound` or `Expired` whose id equals the banner's inviter answers the player's own Accept and goes to the banner (`invite-banner.md` Routing rule). It is never paired here. The server sends any of those five codes to a player whose Accept failed, not only `PartyFull`.
- **A pending name joins the party**: when `PartyStateUpdate` shows a character in your party that one of your pending lines is waiting on, that line goes away with no message (the invite no longer matters; covers mutual invites, `invite-banner.md` Routing rule, lean review 2026-11-27).

**No answer from the player card**: an invite sent from the card that gets no first answer within 10 s shows the Toast "No answer from the server. Try again." (the card is already closed).

**Your own XP notice** (`PartyXpIneligibleNotice`): a Toast "You are outside your party's level range. XP grants are suspended." (CR-PS-5) whether the panel is open or not, plus the No XP mark on your row.

**Party ended while the panel is closed** *(cross-reference check 2026-11-27, user decision: toasts; party-system.md Visual/Audio "system message displayed")*:
- `PartyDisbanded` → Toast "The party was disbanded." Not shown to the leader who disbanded it (they confirmed it on the panel). With the panel open, the panel line "Party disbanded." is used instead.
- `PartyDisbanded` while the cached snapshot has 2 members → Toast "{Name} left. The party has ended." (panel open: the same text on the panel line). Not shown to the member who left.
- Removed while offline (party-system.md Edge Cases) → Toast "You were removed from your party while offline." **No server message carries this today** (OQ-PP-14). Until one exists, the player just finds the solo state.

**Player card**

| State | Trigger | What Changes |
|---|---|---|
| **Shown** | Tap on another player's character (alive local player) | Name (line 1), level (line 2), Invite; 220 dp wide. Replaces the target frame in Zone B while shown (drawn above the buff tray); your target isn't changed |
| **Party member** | The tapped player is in your party | "In your party", no button |
| **Party full** | You're at 4/4 | Invite disabled; "Your party is full." |
| **Gone** | Invite, ✕, tap elsewhere, 5 s idle, the player leaves relevance, or your death | Closes; the target frame (if any) returns |

Tapping your own character does nothing. Names of members outside the zone: Data Requirements, Gap A.

---

## Interaction Map

Touch only, landscape, no gamepad (`technical-preferences.md`).

| Component | Action | Immediate feedback | Outcome |
|---|---|---|---|
| HUD Party button | Tap | Press state | The panel opens (fade, Transitions). Works alive or dead, in or out of combat, solo or in a party |
| Close ✕ | Tap | Press state | Back to the HUD. A pending invite stays pending |
| Name field | Tap | Caret; the keyboard rises | Typing. Length limited to 16 characters (input stops at 16) |
| Name field | Keyboard "Go" / Return | — | The same as tapping Invite (if enabled); the keyboard closes |
| Name field | Tap outside the field | — | The keyboard closes; the text stays |
| Invite button | Tap | Spinner (Confirm Button with Spinner) | `PartyInviteRequest` sent; answers per States |
| Invite button (disabled) | Tap | Shake (Shake Feedback) | Nothing sent. The reason is visible: empty field / full hint / spinner |
| Member row | Tap | None | Nothing at MVP (no kick or promote messages; Open Questions) |
| Leave party | Tap | Press state | The confirmation overlay opens ("Leave the party?" …; at 2 members "This ends the party.") |
| Disband (leader, 3–4 members) | Tap | Press state | The confirmation overlay opens ("Disband the party? Everyone becomes solo.") |
| Overlay: Cancel / backdrop | Tap | — | The overlay closes; nothing sent |
| Overlay: Leave party / Disband | Tap | Spinner | `PartyLeaveRequest` / `PartyDisbandRequest`; results per States |
| World: another player's character | Tap | — | The player card appears in Zone B |
| Player card: Invite | Tap | The card closes | `PartyInviteRequest`; answer as a toast |
| Player card: ✕ / tap elsewhere | Tap | The card closes | Nothing sent. A tap elsewhere also does what it normally does (for example, selecting an enemy) |

There are no long-presses, swipes or holds.

---

## Events Fired

| Player action | Event fired | Payload |
|---|---|---|
| Invite (panel or player card) | `PartyInviteRequest` (R-OD, 0xE172) | `targetCharacterId`. **The panel path needs a name → id step first** (Data Requirements, Gap B) |
| Leave confirmed | `PartyLeaveRequest` (0xE175) | Empty body |
| Disband confirmed | `PartyDisbandRequest` (0xE176) | Empty body |
| Open / close the panel, the card, the overlays | None | — |

**These requests change persistent party state on the server.** They're all existing, validated server messages; the UI owns no party state. **No analytics at MVP.** "Invites sent / accepted" would be a server-side metric, since the server sees every invite.

---

## Transitions & Animations

Art bible 7.4, the same values as the Inventory screen. Durations are UI tuning values. The Reduce Motion column applies when motion reduction is on (`design/accessibility-requirements.md`).

| Transition | Default | Reduce Motion |
|---|---|---|
| Panel open | 180 ms ease-out cubic: slides up 24 px and fades 0 → 1 (art bible "Panel open"). The panel is opaque once open | 180 ms fade only |
| Panel close | 100 ms linear fade | Same |
| Button press | 80 ms scale to 0.94, 80 ms back | No scale |
| Member joins (row appears) | 180 ms fade-in in its join-order slot | Same (fade) |
| Member leaves (row removed) | 100 ms fade-out; rows below move up instantly | Same |
| Status, level, crown, XP mark, Away timer | Instant (static panels don't animate) | Instant |
| HP bars in rows | Instant fill, like the HUD party frames (`hud.md`) | Instant |
| "Party disbanded." | Roster dims to 50% at once | Same |
| Pending line / answer text | Instant swap; clears after 5 s with a 100 ms fade | Instant clear |
| Damage edge flash (in combat) | As in the Inventory; follows the flash reduction toggle | As in the Inventory |
| Leave / Disband confirmation | Destructive Confirmation Overlay: fade + scale, 200 ms | Fade only |
| Disabled Invite tap | Shake Feedback (300 ms) | 200 ms red border flash (Shake Feedback pattern) |
| Keyboard | System animation. The panel doesn't shift (the field stays above the keyboard, Layout) | System |
| **Player card** | Same as the target frame it shares Zone B with (`hud.md`): appears with a 100 ms ease-out slide-down of 12 dp + fade; leaves with an 80 ms fade | Fade only |

**Sounds:** none of its own. Join and leave sounds belong to the HUD frames (party-system.md Audio: "join sound, leave/disband sound"); they play whether or not the panel is open, and never twice. The invite-received sound belongs to the banner spec.

---

## Data Requirements

| Data | Source | Read / Write | Notes |
|---|---|---|---|
| Members, join order, leader, status, level, XP eligibility, solo flag | `PartyStateUpdate` (R-OD 0xE170), cached by the client party state | Read | Discard stale updates with `IsNewerVersion`; range-check `leaderIndex` |
| Member name | **Gap A**: `PartyMemberSlot.characterName` (new) | Read | Today only `EntityState.characterName` while in the zone |
| Role badge | **Gap A**: `PartyMemberSlot.classType` (new) → `IClassRegistry.GetClass(classType).ArchetypeRole` | Read | No class on the wire today, for anyone |
| Member HP | `PartyMemberHealthUpdate` (R-U, by `entityId`) | Read | In-zone, Online/Dead members only. The first send per pair always arrives, even at full health (party-system.md Story 010 note) |
| Away timer | Client stamp at Ghost receipt + `SESSION_TTL_SECONDS` (300) − grace (5) | Read (local clock) | Estimate (States). Both constants must be readable by the client (**Gap C**) |
| XP-share percent | Eligible count from the slots + `XP_PARTY_DEDUCTION_RATE` (F-PS-1) | Read | **Gap C**: the rate exists only in server code (`src/ServerLogic/PartySystem/PartySystemConfig.cs`) |
| Invite answers | `PartyInviteResult` (0xE177) | Read | The text uses the name the client asked for (client-local), matched per States "Matching answers to names" |
| Own XP notice | `PartyXpIneligibleNotice` (0xE178) | Read | Toast |
| Disband | `PartyDisbanded` (0xE171), then the solo `PartyStateUpdate` | Read | |
| Own HP/MP | Client stat state (as in the Inventory header) | Read | |
| Death line | The client death state (`death-overlay.md` OQ-DO-3) + the countdown | Read | Shared with the death panel |
| Player card name, level | `EntityState` of the tapped player | Read | |
| Invite / leave / disband | `PartyInviteRequest`, **`PartyInviteByNameRequest` (new, Gap B)**, `PartyLeaveRequest`, `PartyDisbandRequest` | Write (server requests) | The UI owns no party state |

**Gap A: names and classes in the party snapshot.** *(User decision 2026-11-27.)* `PartyMemberSlot` gains `string characterName` (≤ 24 UTF-8 bytes, the CR-AUTH-13 / `EntityState` cap) and `byte classType`.
- `PartyStateUpdate` becomes variable length: up to 12 + 4 × 38 = **164 bytes** (from 56). It's sent only on party changes (R-OD), so bandwidth is negligible.
- This also gives the HUD party frames their role badge, which today has no source.
- Needs amendments to `networking-wire-protocol.md` and `party-system.md` (ask first), plus a codec change (OQ-PP-1).

**Gap B: invite by name.** *(User decisions 2026-11-27.)* A new client → server message `PartyInviteByNameRequest { string targetName }`.
- R-OD, in the party block: **0xE179**, inside the R-OD range 0xE000–0xEFFF.
- The server matches the name, case-insensitively, against characters **in the same zone instance**, then runs the same validation as `PartyInviteRequest` (CR-PS-3/4).
- It answers with the existing `PartyInviteResult`. `TargetNotFound` means nobody by that name is in this zone ("No player named Dara is in this zone.").
- Every answer carries the **resolved** character id in `targetCharacterId`, so the client can match later answers (`Declined`, `Expired`) to the typed name. `TargetNotFound` carries 0. The first answer to each request is sent in request order *(review fix 2026-11-27)*.
- Cross-zone invites wait for zone instancing (OQ-PS-1).
- Needs a wire-protocol + party-system amendment (OQ-PP-2).

**Gap C: client-readable party constants.** `XP_PARTY_DEDUCTION_RATE`, `SESSION_TTL_SECONDS` and the ghost grace (5 s, CR-PS-11) must be readable by the client, for example moved to Foundation config, or the XP line and Away timer will drift from the server. Architecture decides how (OQ-PP-3).

**Gap D: no client party state.** The panel, the HUD frames and the player card ("In your party") need one shared client cache:
- the latest `PartyStateUpdate` (with the stale check) and member HP by `entityId`;
- the Ghost receipt stamps;
- the pending invite (id → asked name).

Today no client code reads the party messages (`src/Client` has none). Architecture owns how it's built; this spec only needs it to exist (OQ-PP-4, blocks the epic; it's shared with the HUD party frames). The client death state is also needed (`death-overlay.md` OQ-DO-3).

**Nothing time-critical** beyond the HP bars, which arrive at up to 20 Hz.

---

## Accessibility

Standard tier (`design/accessibility-requirements.md`).

| Requirement | How this screen meets it |
|---|---|
| Touch targets (≥ 44 × 44 pt, 8 pt apart) | Close 44; field 44 tall; Invite 220 × 44; Leave and Disband 106 × 44, 8 apart; player card Invite and ✕ 44; Party button 44. Member rows aren't targets |
| Minimum text size | Row name 14 sp Medium, level 14 sp, status / No XP 13 sp, XP line 13 sp, pending line 13 sp, buttons 16 sp. All above the 11 sp HUD floor |
| Text size (100 / 125 / 150%) | This is a menu screen, so **it scales**. At 150% on the SE the roster no longer fits, so **the roster area scrolls**. The header, the invite field and button, and Leave/Disband never scroll. The field grows to 52 pt. Nothing truncates; the pending line wraps |
| Contrast ≥ 4.5:1 | Primary Text on Panel Dark is about 14:1; Secondary Text (`#9A9DA6`, status lines) on Panel Dark is about 6.3:1. The dimmed "Party disbanded." roster at 50% opacity is decorative; the line itself stays at full opacity |
| No colour-only signals | Status, No XP and leadership are words or icons with labels ("Away 3:12", "No XP · level range", 👑). HP is a bar length |
| Motion reduction | Transitions: fades only, no shake (border flash instead) |
| Flash | Only the in-combat damage edge flash, which follows the flash reduction toggle (as in the Inventory) |
| Time limits | None for the player. The 60 s invite window belongs to the recipient (banner spec) |
| Haptics | None |
| Screen reader (VoiceOver deferred post-launch, as in the sibling specs) | Labels defined now: row "Bren, leader, Guardian, level 24, health 70 percent" / "…, away, about 4 minutes left" / "…, in another zone" / "…, no XP, outside level range". Invite answers are announced once (polite). Party button: "Party" / "Party, 3 members". The disabled Invite says why ("Invite, unavailable, enter a name" / "…party is full") |

---

## Localization Considerations

| Element | English (chars) | Room | +40% fits? | Priority |
|---|---|---|---|---|
| No XP mark ("No XP · level range") beside the 120 dp HP bar on row line 2 (status rows never carry the mark, States) | 19 | ~270 dp at 13 sp (~38 chars) | 27: Yes | Medium |
| Leave party / Disband (106 dp buttons, 3–4 members) | 11 / 7 | ~11 chars at 16 sp | **No** for "Leave party" | **HIGH** |
| Leave party alone (220 dp, 2 members) | 11 | ~24 chars | Yes | Low |
| XP line "3 sharing XP: 80% each per kill." | 32 | ~60 chars in 419 dp | Yes | Medium |
| Pending line (220 dp, wraps) | up to ~57 with a 16-char name | 3 lines before the buttons | Yes (3 lines) | Medium |
| Solo message | 52 | Wraps to 2 lines | Yes | Low |
| Header death line | 28 | Header middle ~400 dp | Yes | Low |
| Confirmation and answer texts | — | Wrap (card / line) | Yes | Low |
| Player card name (line 1) / level (line 2) | up to 16 / 5 | 220 − 44 (✕) − 16 padding = 160 dp at 14 sp Bold | Names aren't translated; "Lv." localizes short | Medium |

**Overflow rules:**
- **Leave / Disband:** if either label doesn't fit 106 dp, the two buttons **stack** (2 × 44 + 8 = 96 dp, pinned to the bottom of column I, y 271–367). The pending line (y 192–246 at 3 lines) stays clear.
- **Row line 2:** if the mark doesn't fit beside the HP bar (longer locales, 150% text), it wraps under the bar, and the row grows to 72 dp (the roster scrolls if needed).
- **Player card:** 220 dp wide, name on line 1 and level on line 2, so a 16-character name never truncates. *(Fixed while writing this section 2026-11-27: at 180 dp a 16-character name, the level and the ✕ didn't fit on one line.)* SE fit: centered at x 223.5–443.5, clear of Zone A (184) and the Party button (475).

**Strings:**
- String-table keys: `party.title`, `party.title_count` {N}, `party.solo`, `party.open_slot`, `party.xp_share` {N}{P}, `party.status_dead` / `_away` {T} / `_away_plain` / `_zone`, `party.no_xp`, `party.invite_label` / `_placeholder` / `_button`, `party.full`, `party.pending_sent` / `_queued` {name}, the 9 answer keys, `party.leave` / `party.disband` + confirmation title/body keys (`party.leave_leader_line` {name}), `party.card_member`, the VO labels.
- **No word order in code**; `{name}` sits inside the strings.
- **Percent and time** use locale formatting ("80 %" in French; m:ss with locale digits).
- **Plural:** "{N} sharing XP" needs plural forms (ICU), and so does the VO "{N} members".
- **Names aren't translated** (ASCII per CR-AUTH-13).
- **Writer pass** on all strings (OQ-PP-5).

---

## Acceptance Criteria

- [ ] **AC-PP-01 (performance)**: The panel is fully shown within **300 ms** of tapping the Party button (180 ms animation) on the oldest supported iPhone. With 4 members in combat, the row HP bars update without dropped frames.
- [ ] **AC-PP-02 (navigation)**:
  - The Party button opens the panel solo, in a party, during combat and while dead.
  - ✕ returns to the HUD.
  - An invite sent before closing still produces its answer as a toast after closing.
- [ ] **AC-PP-03 (roster)**: In a party of Bren (leader, Lv.24), you (Lv.22) and Cass (Lv.16, Away):
  - The rows are in join order, Bren has the crown, and your row says "(you)".
  - Cass shows "Away m:ss".
  - An Online member outside ±5 of the leader shows "No XP · level range".
  - The XP line shows the eligible count and the F-PS-1 percent ("2 sharing XP: 90% each per kill").
- [ ] **AC-PP-04 (invite by name)**:
  - Type a player's name in a different letter case and tap Invite: a spinner, then "Invite sent to {name}: waiting…".
  - When they accept, their row fades in and the line clears, with no toast.
  - The keyboard's Go key does the same as Invite.
- [ ] **AC-PP-05 (answers)**:
  - For each `PartyInviteResult` code (injected), the exact text from the States table shows on the pending line with the panel open, and as a toast with it closed. `Sent` with the panel closed shows a toast only from the player card.
  - After a `Queued` answer, the pending line is still shown 90 s later, and an `Expired` injected then replaces it with "Dara didn't answer.".
  - While the invite banner is Joining on Bren's invite, an injected `PartyInviteResult` (`PartyFull`, `LevelRange` or `Expired`) naming Bren shows nothing on the panel and no panel toast, and doesn't pair with a request of yours still waiting for its first answer.
- [ ] **AC-PP-06 (no answer)**: Withhold the server answer. After 10 s the field and Invite re-enable, and the line reads "No answer from the server. Try again."
- [ ] **AC-PP-07 (full)**: At 4/4 the field and the button are replaced by "Your party is full." A typed draft comes back when a member leaves.
- [ ] **AC-PP-08 (leave)**:
  - Leave opens the confirmation. Cancel sends nothing (network log).
  - Confirm shows the Solo state and "You left the party.".
  - As leader of 3–4, the confirmation names the member who becomes leader (CR-PS-8: lowest non-empty, non-Ghost index).
  - In a party of 2 (as leader or not), the confirmation reads "This ends the party." with no leadership line. After confirming, the other member sees "{your name} left. The party has ended." (toast with the panel closed, panel line with it open).
- [ ] **AC-PP-09 (disband)**:
  - Only the leader of a party of 3 or 4 sees Disband; at 2 members the leader sees Leave alone, 220 dp wide.
  - Confirm → "Party disbanded." and dimmed rows, then the Solo state within 10 s.
  - If leadership moves while the Disband confirmation is open, it closes and "{Name} is now the leader." shows.
- [ ] **AC-PP-10 (Away timer)**:
  - A member disconnects. When their row turns Away, the timer starts at 4:55 (±2 s) and counts down in real time.
  - It never shows "0:00".
  - After your own reconnect, an Away row reads plain "Away".
- [ ] **AC-PP-11 (dead)**: Open the panel while dead: the header shows "Defeated · Respawning in {N} s". Leave it open through the respawn: the panel stays, and the header returns to HP/MP.
- [ ] **AC-PP-12 (player card)**:
  - Tap another player: a 220 dp card with name, level and Invite.
  - Invite → the card closes and the toast "Invite sent to {name}." shows.
  - Tap a party member: "In your party", no button.
  - The card closes after 5 s idle; the previous target frame returns.
  - With the server answer withheld, a card invite shows the toast "No answer from the server. Try again." after 10 s.
  - While dead, tapping a player shows nothing.
- [ ] **AC-PP-13 (solo / empty)**: Solo, the panel shows only your row and the solo message, with no XP line and no Leave.
- [ ] **AC-PP-14 (accessibility)**:
  - On an iPhone SE at 150% text, the roster scrolls; the header, the field, Invite and Leave/Disband stay in place; nothing is truncated.
  - With Reduce Motion on, there's no slide and no shake (a border flash instead).
  - Every target is ≥ 44 × 44 pt (screenshot with a measure overlay).
- [ ] **AC-PP-15 (layout)**:
  - On an iPhone SE and a Dynamic Island iPhone, the Party button doesn't overlap the target frame, the death panel or the bag button.
  - With the keyboard up, the name field is fully visible (screenshots).
- [ ] **AC-PP-16 (localization)**: With +40% pseudo-localized strings, Leave and Disband stack, the No XP mark still fits beside the HP bar at 100% text, and nothing is truncated.
- [ ] **AC-PP-17 (stale data)**: An out-of-order `PartyStateUpdate` (lower `sequenceId`) changes nothing on screen.
- [ ] **AC-PP-18 (own XP notice)**: `PartyXpIneligibleNotice` shows the toast "You are outside your party's level range. XP grants are suspended." and the No XP mark on your row.
- [ ] **AC-PP-19 (disband with the panel closed)**: When the leader of a party of 3–4 disbands, every other member with the panel closed sees the toast "The party was disbanded."; the leader sees no toast.
- [ ] **AC-PP-20 (answer matching)**: Send an invite by name to "dara" from the panel, close it, and send one from the player card to Eli. Inject `Sent` (Dara's id), `Sent` (Eli's id), then `Declined` (Eli's id) and `Expired` (Dara's id): the toasts read "Eli declined your invite." and "Dara didn't answer.", in that order. A by-name invite answered `TargetNotFound` (id 0) shows "No player named dara is in this zone."

---

## Open Questions

| ID | Question / action | Owner | Blocking? |
|---|---|---|---|
| **OQ-PP-1** | Gap A: add `characterName` + `classType` to `PartyMemberSlot` (`networking-wire-protocol.md`, `party-system.md`, codec). Ask before amending | network-programmer | **Yes**, epic |
| **OQ-PP-2** | Gap B: `PartyInviteByNameRequest` (0xE179), same zone instance, case-insensitive, answered by `PartyInviteResult` carrying the resolved id (0 for `TargetNotFound`), first answers in request order. Ask before amending | network-programmer | **Yes**, for invite by name |
| **OQ-PP-3** | Gap C: `XP_PARTY_DEDUCTION_RATE`, `SESSION_TTL_SECONDS` and the ghost grace readable by the client | lead-programmer | **Yes**, for the XP line and the Away timer |
| **OQ-PP-4** | Gap D: one client party state (snapshot, HP by entity, Ghost stamps, pending invite), shared with the HUD frames | lead-programmer / ADR if needed | **Yes**, epic |
| **OQ-PP-5** | Writer pass on all strings | writer | No |
| **OQ-PP-6** | `hud.md` amendment (ask first): (a) the Party button in Zone C, enabled while dead — also add it to the hud.md "Player Dead State" list and the `death-overlay.md` HUD-while-dead table; (b) the player card shares Zone B with the target frame; (c) party frames gain a **leader crown** (12 dp, top-right of the leader's pill) and an **XP-ineligible mark** (name dimmed + a struck "XP" icon) *(user decision 2026-11-27, cross-reference check)*. Level stays panel-only (no room in 96 dp) | ux-designer | **Applied 2026-11-27** (hud.md Party Button, Player Card, frame crown + XP mark, Player Dead State, touch targets; death-overlay.md HUD-while-dead row) |
| **OQ-PP-7** | Pattern library: add **Party Member Row**, **Player Card** and the **inline variant of Status Countdown Panel** (the death line in a header); fix the **Party Frame** entry (96 × 46 dp, cap 4, taps = friendly targeting, crown + XP mark). Ask first | ux-designer | **Applied 2026-11-27** |
| **OQ-PP-8** | Confirm that any member may invite (the wire has no leader check). If leader-only, Invite hides for non-leaders | game-designer | No |
| **OQ-PP-9** | Kick a member / give away leadership: no messages exist. Post-MVP? | game-designer | No |
| **OQ-PP-10** | `party-system.md` amendments (ask first): the CR-PS-4 entry 1 "context menu" becomes the player card; the Ghost reconnect countdown lives in the panel (client estimate), not on the HUD frame; "panel collapses to names + HP during solo" is replaced by the hud.md rule (frames hidden when solo); the Visual/Audio "Member joins" frame row drops **level** from the HUD frame (panel only; crown and XP mark stay on the frame, OQ-PP-6) | game-designer | **Applied 2026-11-27** (dated notes in party-system.md) |
| **OQ-PP-11** | Cross-zone invites (needs OQ-PS-1, zone instancing) | network-programmer | No, post-MVP |
| **OQ-PP-12** | World tap routing when a player and an enemy overlap under the finger. Proposed: the enemy wins (combat first). Part of the "Enemy Tap-to-Target" pattern gap | ux-designer + gameplay-programmer | No (default stands) |
| **OQ-PP-13** | `death-overlay.md` OQ-DO-9 moves to `invite-banner.md`: accept/decline usable while dead, clear of Zone B | ux-designer | **Applied 2026-11-27** (death-overlay.md OQ-DO-9 note) |
| **OQ-PP-14** | "You were removed from your party while offline." (party-system.md Edge Cases) has no server message. Needs a signal at the next session start (for example a flag in the session-start data, like `wasKilledWhileDisconnected`) and a rule for when it shows (only after a TTL removal, not after every logout from a party) | network-programmer + game-designer | No |
| **OQ-PP-15** | When the recipient's invite queue is full, the server answers `Declined` (`PartyInviteService`), so the inviter reads "Dara declined your invite." though Dara never saw it. Accepted for MVP; a separate result code (for example `Busy`) would be a wire change | network-programmer + game-designer | No |
